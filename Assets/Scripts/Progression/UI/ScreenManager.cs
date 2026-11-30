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

        var next = tiers.Values.Where(t => t.min_xp > current.min_xp).OrderBy(t => t.min_xp).FirstOrDefault();
        string progress = next != null
            ? $"Next: {next.display_name} @ {next.min_xp}"
            : "highest tier reached";

        return $"Progress Rewards: {current.display_name} Tier ({progress})";
    }

    public void UpdateHubDisplay()
    {
        if (seasonManager == null)
        {
            Debug.LogWarning("ScreenManager: SeasonManager not initialized yet");
            return;
        }

        // Update XP display
        xpText.text = $"XP: {seasonManager.PlayerXP}/1000";

        if (weekText != null)
            weekText.text = $"Week: {seasonManager.CurrentWeek}/10";
        if (remainingMatchesText != null)
        {
            int remaining = 10 - seasonManager.CurrentWeek;
            remainingMatchesText.text = $"Remaining: {remaining}";
        }

        if (tierText != null)
            tierText.text = $"Tier: {seasonManager.PlayerTier}";

        UpdateRewardsLine();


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
