using System.Collections;
using UnityEngine;
using TMPro;
using UnityEngine.UI;

public class SimulationFeedbackUI : MonoBehaviour
{
    [Header("UI Elements")]
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI opponentText;
    public TextMeshProUGUI resultText;
    public TextMeshProUGUI xpEarnedText;
    public TextMeshProUGUI rewardText;
    public TextMeshProUGUI offenseText;
    public TextMeshProUGUI defenseText;

    private const string PanelTitlePath = "Goals Panel/GoalsTitle";

    [Header("Buttons")]
    public Button btnSimNextWeek;
    public Button btnBackToHub;

    // SeasonManager is a singleton that's safe to read anytime once it exists.
    // Resolving it live (instead of caching a reference set by a coroutine) avoids
    // a startup race: if this GameObject gets deactivated by ScreenManager.Start()
    // before the old wait-and-cache coroutine resolved, the cached reference was
    // left permanently null and OnSimulateNextWeek() would silently no-op forever.
    private SeasonManager seasonManager => SeasonManager.Instance;
    private ScreenManager screenManager;
    private SeasonManager subscribedManager;

    void OnEnable()
    {
        screenManager = FindObjectOfType<ScreenManager>();

        if (btnBackToHub != null)
        {
            btnBackToHub.onClick.RemoveAllListeners();
            btnBackToHub.onClick.AddListener(() => screenManager?.ShowHub());
        }

        RefreshUsingSeasonData();
        StartCoroutine(SubscribeToSeasonManager());
    }

    void OnDisable()
    {
        StopAllCoroutines();
        if (subscribedManager != null)
        {
            subscribedManager.OnSeasonDataUpdated -= OnSeasonDataUpdated;
            subscribedManager = null;
        }
    }

    private IEnumerator SubscribeToSeasonManager()
    {
        while (SeasonManager.Instance == null)
            yield return null;

        subscribedManager = SeasonManager.Instance;
        subscribedManager.OnSeasonDataUpdated += OnSeasonDataUpdated;

        RefreshUsingSeasonData();
    }

    private void OnSeasonDataUpdated()
    {
        // called when SeasonManager got fresh data
        RefreshUsingSeasonData();
    }

    // Everything the screen shows is set here, so it reads the same whether it was opened from
    // the hub or refreshed by its own "Sim next week" button.
    private void RefreshUsingSeasonData()
    {
        if (seasonManager == null) return;

        int wk = seasonManager.CurrentWeek;
        int xp_earned = seasonManager.LastXpGained;

        if (titleText != null) titleText.SetText($"MATCH SIMULATION RESULT - WEEK {wk}");
        if (xpEarnedText != null) xpEarnedText.SetText($"XP Gained: {xp_earned}");
        if (resultText != null)
        {
            resultText.SetText(seasonManager.WasLastMatchWin ? "Result: WIN" : "Result: LOSS");
            resultText.color = seasonManager.WasLastMatchWin ? Color.green : Color.red;
        }
        if (rewardText != null) rewardText.SetText($"Tier: {seasonManager.CurrentTierData?.display_name}");

        // The weekly simulation does not pair teams, so there is no opponent to name, and there
        // are no stat boosts. The panel shows the season so far instead of made-up values.
        if (opponentText != null) opponentText.gameObject.SetActive(false);

        var player = seasonManager.PlayerTeam;
        if (player?.stats == null) return;

        var panelTitle = transform.Find(PanelTitlePath);
        if (panelTitle != null) panelTitle.GetComponent<TextMeshProUGUI>()?.SetText("Season So Far:");
        if (offenseText != null) offenseText.SetText($"\u2022 Record: {player.stats.wins} W - {player.stats.losses} L");
        if (defenseText != null) defenseText.SetText($"\u2022 Standing: {SeasonStandings.Ordinal(seasonManager.PlayerRank)} of {seasonManager.Teams.Count}");
    }

    public void OnSimulateNextWeek()
    {
        if (seasonManager == null)
        {
            Debug.LogWarning("SimulationFeedbackUI: SeasonManager not ready.");
            return;
        }

        if (!seasonManager.CanSimulateWeek)
        {
            if (btnSimNextWeek != null) btnSimNextWeek.interactable = false;
            return;
        }

        btnSimNextWeek.interactable = false;

        // Use SeasonManager to simulate — it will fetch progression and trigger OnSeasonDataUpdated
        seasonManager.SimulateNextWeek(updatedSeason =>
        {
            RefreshUsingSeasonData();

            // update hub screen and re-enable button
            screenManager?.UpdateHubDisplay();
            btnSimNextWeek.interactable = seasonManager.CanSimulateWeek;

            // optionally auto-return to hub after short delay
            StartCoroutine(ReturnToHubAfterDelay(1.2f));
        });
    }

    private IEnumerator ReturnToHubAfterDelay(float delay)
    {
        yield return new WaitForSeconds(delay);
        screenManager?.ShowHub();
    }
}
