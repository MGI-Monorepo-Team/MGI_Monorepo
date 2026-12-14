using UnityEngine;
using TMPro;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.UI;


public class ScreenManager : MonoBehaviour
{
    [Header("Screens")]
    public GameObject screenHub;
    public GameObject screenBracket;
    public GameObject screenXP;
    public GameObject screenSimFeedback;
    public GameObject screenRewards;

    [Header("Hub UI References")]
    public TextMeshProUGUI xpText;
    public TextMeshProUGUI weekText;
    public TextMeshProUGUI remainingMatchesText;
    public TextMeshProUGUI rankText; 
    public TextMeshProUGUI tierText; 
    public TextMeshProUGUI offenseText;
    public TextMeshProUGUI defenseText;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI opponentText;
    public TextMeshProUGUI resultText;
    public TextMeshProUGUI xpEarnedText;
    public TextMeshProUGUI rewardText;

    // The hub's "Progress Rewards: ..." line. If left unassigned it is found by name on the hub
    // screen, which comes from the Screen_Hub prefab.
    public TextMeshProUGUI rewardsLineText;
    private const string RewardsLineObjectName = "RewardsLine";

    // The hub's "Current Goals" list, found the same way as the rewards line.
    public TextMeshProUGUI goalsText;
    private const string GoalsListPath = "Goals Panel/GoalsList";



    [Header("Optional References (if available)")]
    public BracketUI bracketUI;
    public XPUI xpUI;
    public RewardsUI rewardsUI;

    private SeasonManager seasonManager;

 
    void Awake()
    {
        StartCoroutine(WaitForSeasonManager());
    }

    private IEnumerator WaitForSeasonManager()
    {
        while (SeasonManager.Instance == null)
            yield return null;

        seasonManager = SeasonManager.Instance;

        seasonManager.OnSeasonDataUpdated += UpdateAllScreens;


        UpdateAllScreens();
    }

    private void OnDestroy()
    {
        if (seasonManager != null)
            seasonManager.OnSeasonDataUpdated -= UpdateAllScreens;
    }

   
    void Start()
    {
        ShowHub();
    }

    public void ShowHub()
    {
        ShowScreen(screenHub);
        UpdateHubDisplay();
    }

    public void ShowBracket()
    {
        ShowScreen(screenBracket);
        bracketUI?.RefreshBracket();
    }

    public void ShowXP()
    {
        ShowScreen(screenXP);
        xpUI?.ResetToListView();
    }

    public void ShowRewards()
    {
        ShowScreen(screenRewards);
        rewardsUI?.RefreshRewards();
    }

    public void ShowSimFeedback()
    {
        // No match to play: stay where the player is rather than show the last result again.
        if (seasonManager == null || !seasonManager.CanSimulateWeek) return;

        OnSimulateNextWeek();
        ShowScreen(screenSimFeedback);

    }

    private void ShowScreen(GameObject screen)
    {
        if (screenHub != null) screenHub.SetActive(false);
        if (screenBracket != null) screenBracket.SetActive(false);
        if (screenXP != null) screenXP.SetActive(false);
        if (screenSimFeedback != null) screenSimFeedback.SetActive(false);
        if (screenRewards != null) screenRewards.SetActive(false);

        screen.SetActive(true);
    }


    public void UpdateAllScreens()
    {
        if (seasonManager == null) return;


        UpdateHubDisplay();
        xpUI?.Refresh();
        bracketUI?.RefreshBracket();
    }

    private const int LeagueLineFontSize = 18;

    // This line used to be fixed prefab text ("Bronze Tier (Next: Silver @ 1000)") that never
    // changed and named tiers the game does not have.
    private void UpdateRewardsLine()
    {
        if (rewardsLineText == null && screenHub != null)
        {
            var line = screenHub.transform.Find(RewardsLineObjectName);
            if (line != null) rewardsLineText = line.GetComponent<TextMeshProUGUI>();
        }

        if (rewardsLineText == null || seasonManager == null) return;

        string text = DescribeTierProgress(seasonManager.AllTiers, seasonManager.PlayerTier);
        if (text != null) rewardsLineText.text = text;
    }

    /// <summary>
    /// "Progress Rewards: Pro Tier (Next: All-Star @ 100)", or "... (highest tier reached)" on
    /// the top tier. Names and thresholds come from progression.json. Null if the tier is
    /// unknown (for example while the config is not loaded).
    /// </summary>
    public static string DescribeTierProgress(IReadOnlyDictionary<string, TierData> tiers, string currentTierKey)
    {
        if (tiers == null || string.IsNullOrEmpty(currentTierKey) || !tiers.TryGetValue(currentTierKey, out var current))
            return null;

        var next = NextTier(tiers, currentTierKey);
        string progress = next != null
            ? $"Next: {next.display_name} @ {next.min_xp}"
            : "highest tier reached";

        return $"Progress Rewards: {current.display_name} Tier ({progress})";
    }

    /// <summary>
    /// "XP: 30 / 50" - career XP against the next tier's threshold, or just "XP: 180" once the
    /// top tier is reached. This used to be a fixed "/1000" that matched no threshold.
    /// </summary>
    public static string DescribeXp(IReadOnlyDictionary<string, TierData> tiers, string currentTierKey, int xp)
    {
        var next = NextTier(tiers, currentTierKey);
        return next != null ? $"XP: {xp} / {next.min_xp}" : $"XP: {xp}";
    }

    /// <summary>
    /// The hub's "Current Goals": what moves the player up (or keeps them) in the league this
    /// season, and how much career XP the next tier still needs. Built only from rules in
    /// progression.json; a line is left out if its rules are unavailable. Null if both are.
    /// </summary>
    public static string DescribeGoals(IReadOnlyDictionary<string, TierData> tiers, string currentTierKey,
        float xp, LeagueRankConfig league, string leagueKey)
    {
        var lines = new List<string>();

        int rank = league?.IndexOf(leagueKey) ?? -1;
        if (rank >= 0)
        {
            if (rank < league.ladder.Count - 1 && league.promote_top > 0)
                lines.Add($"Finish top {league.promote_top} to reach {league.ladder[rank + 1].display_name}");
            else if (rank > 0 && league.relegate_bottom > 0)
                lines.Add($"Avoid the bottom {league.relegate_bottom} to stay {league.ladder[rank].display_name}");
        }

        var next = NextTier(tiers, currentTierKey);
        if (next != null)
        {
            // Rounded up, so a player a fraction short is never told they need 0 more XP.
            int needed = Mathf.Max(1, Mathf.CeilToInt((float)System.Math.Round(next.min_xp - xp, 3)));
            lines.Add($"Earn {needed} more XP to reach {next.display_name}");
        }
        else if (tiers != null && tiers.ContainsKey(currentTierKey ?? string.Empty))
        {
            lines.Add("Highest XP tier reached");
        }

        return lines.Count > 0 ? string.Join("\n", lines.Select(line => "\u2022 " + line)) : null;
    }

    private static TierData NextTier(IReadOnlyDictionary<string, TierData> tiers, string currentTierKey)
    {
        if (tiers == null || string.IsNullOrEmpty(currentTierKey) || !tiers.TryGetValue(currentTierKey, out var current))
            return null;

        return tiers.Values.Where(t => t.min_xp > current.min_xp).OrderBy(t => t.min_xp).FirstOrDefault();
    }

    public const string PlayTomorrowLabel = "PLAY TOMORROW";
    public const string SeasonCompleteLabel = "SEASON COMPLETE";

    private readonly Dictionary<TextMeshProUGUI, string> simulateLabels = new Dictionary<TextMeshProUGUI, string>();

    // Every button that plays a match, on any screen, is switched off while no match can be
    // played and says why.
    private void UpdateSimulateButtons()
    {
        if (seasonManager == null) return;

        bool canPlay = seasonManager.CanSimulateWeek;
        string blockedLabel = seasonManager.PlayedTodaysMatches ? PlayTomorrowLabel : SeasonCompleteLabel;

        foreach (var screen in new[] { screenHub, screenBracket, screenXP, screenSimFeedback, screenRewards })
        {
            if (screen == null) continue;

            foreach (var button in screen.GetComponentsInChildren<Button>(true))
            {
                if (!PlaysAMatch(button)) continue;

                button.interactable = canPlay;

                var label = button.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label == null) continue;
                if (!simulateLabels.ContainsKey(label)) simulateLabels[label] = label.text;
                label.text = canPlay ? simulateLabels[label] : blockedLabel;
            }
        }
    }

    private static bool PlaysAMatch(Button button)
    {
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
        {
            string method = button.onClick.GetPersistentMethodName(i);
            if (method == nameof(ShowSimFeedback) || method == nameof(OnSimulateNextWeek)) return true;
        }

        return false;
    }

    private void UpdateGoals()
    {
        if (goalsText == null && screenHub != null)
        {
            var list = screenHub.transform.Find(GoalsListPath);
            if (list != null) goalsText = list.GetComponent<TextMeshProUGUI>();
        }

        if (goalsText == null || seasonManager == null) return;

        string text = DescribeGoals(seasonManager.AllTiers, seasonManager.PlayerTier, seasonManager.PlayerXPExact,
            seasonManager.LeagueRankRules, seasonManager.PlayerLeagueRankKey);
        if (text != null) goalsText.text = text;
    }

    public void UpdateHubDisplay()
    {
        if (seasonManager == null)
        {
            Debug.LogWarning("ScreenManager: SeasonManager not initialized yet");
            return;
        }

        // Update XP display
        xpText.text = DescribeXp(seasonManager.AllTiers, seasonManager.PlayerTier, seasonManager.PlayerXP);

        if (weekText != null)
            weekText.text = $"Week: {seasonManager.CurrentWeek}/{seasonManager.TotalWeeks}";
        if (remainingMatchesText != null)
        {
            int remaining = Mathf.Max(0, seasonManager.TotalWeeks - seasonManager.CurrentWeek);
            remainingMatchesText.text = $"Remaining: {remaining}";
        }

        if (tierText != null)
            tierText.text = $"Tier: {seasonManager.PlayerTier}";

        UpdateRewardsLine();
        UpdateGoals();
        UpdateSimulateButtons();


        if (rankText != null)
        {
            // The hub's rank box is one narrow row (200 x 50): on one line the league name
            // wrapped three times over the XP text below it. A smaller second line fits.
            string league = seasonManager.PlayerLeagueRank;
            rankText.text = $"Rank: {seasonManager.PlayerRank} / {seasonManager.Teams.Count}"
                + (string.IsNullOrEmpty(league) ? string.Empty : $"\n<size={LeagueLineFontSize}>{league} League</size>");
        }

    }
    public void OnSimulateNextWeek()
{
    if (seasonManager == null)
    {
        Debug.LogWarning("SimulationFeedbackUI: SeasonManager not ready.");
        return;
    }

    if (!seasonManager.CanSimulateWeek) return;

    seasonManager.SimulateNextWeek(updatedSeason =>
    {
        
        var opponent = updatedSeason.teams.Find(t => !t.is_player_team);
        bool playerWon = seasonManager.WasLastMatchWin;

        // Generate boosts first
        int offenseBoost = Random.Range(5, 15);
        int defenseBoost = Random.Range(3, 10);


        // Add null checks for all UI elements
        opponentText?.SetText(opponent != null ? $"Opponent: {opponent.team_name}" : "Opponent: -");

        if (titleText != null)
        {
            titleText.SetText($"MATCH SIMULATION RESULT - WEEK {updatedSeason.current_week}");
        }
        
        if (opponentText != null)
        {
            opponentText.SetText(opponent != null ? $"Opponent: {opponent.team_name}" : "Opponent: -");
        }
        
        if (resultText != null)
        {
            resultText.SetText(playerWon ? "Result: WIN" : "Result: LOSS");
            resultText.color = playerWon ? Color.green : Color.red;
        }

        int xp_earned = seasonManager.LastXpGained;
        if (xpEarnedText != null)
        {
            xpEarnedText.SetText($"XP Gained: {xp_earned}");
        }

        if (offenseText != null)
        {
            offenseText.SetText($"Offense: +{offenseBoost}%");
        }
        
        if (defenseText != null)
        {
            defenseText.SetText($"Defense: +{defenseBoost}%");
        }

        // update hub screen
        UpdateHubDisplay();

        // optionally auto-return to hub after short delay
        // StartCoroutine(ReturnToHubAfterDelay(2.5f)); // Increased delay so user can see results
    });
}
        private IEnumerator ReturnToHubAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        ShowHub();
    }

}
