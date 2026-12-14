using UnityEngine;
using System.Collections.Generic;
using System.Linq;
using System;
using System.Collections;

public class SeasonManager : MonoBehaviour
{
    public static SeasonManager Instance { get; private set; }

    private SeasonSaveData seasonData;
    private ISeasonBackend backend;
    private ProgressionUIController uiController;
    private ProgressionService progressionService;

    // 🔔 Event fired whenever backend data changes (UI listens to this)
    public event Action OnSeasonDataUpdated;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        DontDestroyOnLoad(gameObject);
    }

    private void Start()
    {
        // Initialize the progression service
        progressionService = ProgressionService.Instance;
        if (progressionService == null)
        {
            var progressionGo = new GameObject("ProgressionService");
            progressionService = progressionGo.AddComponent<ProgressionService>();
        }

        // Initialize the backend (using LocalSeasonBackend by default, can be swapped with ApiClient)
        backend = LocalSeasonBackend.Instance;
        if (backend == null)
        {
            Debug.LogError("[SeasonManager] Failed to initialize backend");
            return;
        }

        uiController = FindObjectOfType<ProgressionUIController>();

        ResumeOrCreateSeason();
    }

    // --- Exposed Properties ---
    public int CurrentWeek => seasonData?.current_week ?? 0;
    public int TotalWeeks => seasonData?.total_weeks ?? 0;

    /// <summary>
    /// Whether a match can be played now: today's match is unused, and either the season has
    /// weeks left or (with a daily limit) the next season is due.
    /// </summary>
    public bool CanSimulateWeek =>
        seasonData != null && !PlayedTodaysMatches && (!IsSeasonComplete || MatchesPerDay > 0);

    public bool IsSeasonComplete => seasonData != null && seasonData.current_week >= seasonData.total_weeks;

    /// <summary>True once today's matches are used up (never, if there is no daily limit).</summary>
    public bool PlayedTodaysMatches
    {
        get
        {
            var playerId = PlayerTeam?.player_id;
            return MatchesPerDay > 0 && !string.IsNullOrEmpty(playerId)
                && SeasonSchedule.Load(playerId).MatchesPlayedOn(Now()) >= MatchesPerDay;
        }
    }

    private int MatchesPerDay => progressionService != null ? progressionService.GetMatchesPerDay() : 0;

    /// <summary>The current time; replaced in tests to move between days.</summary>
    public Func<DateTime> Now = () => DateTime.Now;

    private static readonly string[] OpponentNames = { "Jets", "Hawks", "Sharks", "Bears", "Lions", "Giants", "Eagles" };

    /// <summary>
    /// Picks up the player's saved season. A new one starts when there is none, or when the
    /// saved one is finished - but not on the day of its last match, so the final table stays
    /// up until the next match is available.
    /// </summary>
    public void ResumeOrCreateSeason()
    {
        string playerId = PlayerIdProvider.Get();
        var saved = backend.LoadSeason(SeasonSchedule.Load(playerId).current_season_id);
        seasonData = saved;

        if (saved == null || (IsSeasonComplete && !PlayedTodaysMatches))
        {
            CreateNewSeason();
            return;
        }

        NotifySeasonReady();
    }

    private void CreateNewSeason()
    {
        backend.CreateSeason(new List<string>(OpponentNames), "YOU", data =>
        {
            seasonData = data;

            var playerId = PlayerTeam.player_id;
            var schedule = SeasonSchedule.Load(playerId);
            schedule.current_season_id = data.season_id;
            schedule.Save(playerId);

            NotifySeasonReady();
        });
    }

    private void NotifySeasonReady()
    {
        OnSeasonDataUpdated?.Invoke();
        uiController?.OnSeasonDataReady();
    }

    public List<TeamSaveData> Teams => seasonData?.teams ?? new List<TeamSaveData>();
    public TeamSaveData PlayerTeam => seasonData?.teams?.FirstOrDefault(t => t.is_player_team);

    /// <summary>XP rounded to the nearest whole number, for display only.</summary>
    public int PlayerXP => XpFormat.ToDisplay(PlayerXPExact);

    /// <summary>
    /// Full-precision XP. Use this (not PlayerXP) for comparisons such as tier
    /// unlocks, so logic agrees with ProgressionService's own tier calculation.
    /// </summary>
    public float PlayerXPExact
    {
        get
        {
            var playerId = PlayerTeam?.player_id;
            if (string.IsNullOrEmpty(playerId)) return 0f;

            var state = progressionService?.GetState(playerId, createIfMissing: false);
            return state?.current_xp ?? 0f;
        }
    }

    public int PlayerRank
    {
        get
        {
            if (Teams == null || Teams.Count == 0) return 0;

            // Shared with the season-end XP reward (SeasonStandings), so the rank shown here is
            // the placement that gets paid. Teams tied on points and wins share the better rank.
            return SeasonStandings.PlacementOf(Teams, PlayerTeam);
        }
    }

    /// <summary>
    /// The player's career league rank key (for example "silver"), carried across seasons
    /// and moved by season-end promotion and relegation. Null if league ranks are unavailable.
    /// </summary>
    public string PlayerLeagueRankKey
    {
        get
        {
            var playerId = PlayerTeam?.player_id;
            return string.IsNullOrEmpty(playerId) ? null : progressionService?.GetLeagueRank(playerId);
        }
    }

    /// <summary>The league ladder and promotion/relegation rules. Null if unavailable.</summary>
    public LeagueRankConfig LeagueRankRules => progressionService?.GetLeagueRankConfig();

    /// <summary>Display name of the league rank (for example "Silver"); empty if unavailable.</summary>
    public string PlayerLeagueRank => progressionService?.GetLeagueRankDisplayName(PlayerLeagueRankKey) ?? string.Empty;

    public string PlayerTier
    {
        get
        {
            var playerId = PlayerTeam?.player_id;
            if (string.IsNullOrEmpty(playerId)) return "rookie";

            var state = progressionService?.GetState(playerId, createIfMissing: false);
            return state?.current_tier ?? "rookie";
        }
    }

    public TierData CurrentTierData
    {
        get
        {
            var playerId = PlayerTeam?.player_id;
            if (string.IsNullOrEmpty(playerId)) return null;

            return progressionService?.GetCurrentTier(playerId);
        }
    }

    public Dictionary<string, TierData> AllTiers
    {
        get
        {
            return progressionService?.GetAllTiers() ?? new Dictionary<string, TierData>();
        }
    }

    public List<XpHistoryEntry> XpHistoryEntries
    {
        get
        {
            var playerId = PlayerTeam?.player_id;
            if (string.IsNullOrEmpty(playerId)) return new List<XpHistoryEntry>();

            var state = progressionService?.GetState(playerId, createIfMissing: false);
            if (state?.xp_history == null) return new List<XpHistoryEntry>();

            return state.xp_history
                .Where(e => string.IsNullOrEmpty(e.player_id) ||
                            string.Equals(e.player_id, playerId, StringComparison.Ordinal))
                .ToList();
        }
    }

    public List<string> XpHistory
    {
        get
        {
            var playerId = PlayerTeam?.player_id;
            if (string.IsNullOrEmpty(playerId)) return new List<string>();

            var result = new List<string>();
            foreach (var entry in XpHistoryEntries)
            {
                result.Add($"{entry.timestamp}: +{XpFormat.ToDisplay(entry.xp_gained)} XP ({entry.source})");
            }
            return result;
        }
    }

    /// <summary>
    /// XP earned in the most recently simulated week, rounded for display: the match XP plus
    /// that week's training XP. (The last history entry is no longer the match once a weekly
    /// training grant follows it, so this can't just read the last entry.)
    /// </summary>
    public int LastXpGained => XpFormat.ToDisplay(LastWeekXp(XpHistoryEntries));

    public static bool IsMatchSource(string source) =>
        !string.IsNullOrEmpty(source) && source.StartsWith("match_", StringComparison.OrdinalIgnoreCase);

    /// <summary>Index of the most recent match entry, or -1 if there is none.</summary>
    public static int LastMatchIndex(IReadOnlyList<XpHistoryEntry> entries)
    {
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            if (IsMatchSource(entries[i].source)) return i;
        }
        return -1;
    }

    /// <summary>
    /// Full-precision XP for the latest week: the most recent match entry plus the training
    /// entries that follow it. Entries from other sources (e.g. CCAS duplicates) are excluded.
    /// </summary>
    public static float LastWeekXp(IReadOnlyList<XpHistoryEntry> entries)
    {
        int matchIndex = LastMatchIndex(entries);
        if (matchIndex < 0) return 0f;

        float total = entries[matchIndex].xp_gained;
        for (int i = matchIndex + 1; i < entries.Count; i++)
        {
            if (!string.Equals(entries[i].source, "training", StringComparison.OrdinalIgnoreCase)) break;
            total += entries[i].xp_gained;
        }
        return total;
    }

    /// <summary>
    /// True if the most recent match XP grant was a win (source: match_win).
    /// </summary>
    public bool WasLastMatchWin
    {
        get
        {
            var source = LastMatchXpSource;
            return !string.IsNullOrEmpty(source)
                && source.IndexOf("win", StringComparison.OrdinalIgnoreCase) >= 0
                && source.IndexOf("loss", StringComparison.OrdinalIgnoreCase) < 0;
        }
    }

    public string LastMatchXpSource
    {
        get
        {
            var entries = XpHistoryEntries;
            int index = LastMatchIndex(entries);
            return index >= 0 ? entries[index].source : null;
        }
    }

    // --- Backend Integration ---
    public void SimulateNextWeek(Action<SeasonSaveData> callback = null)
    {
        if (seasonData == null)
        {
            Debug.LogError("❌ Cannot simulate week: Season data not initialized");
            return;
        }

        if (backend == null)
        {
            Debug.LogError("❌ Cannot simulate week: Backend not initialized");
            return;
        }

        if (!CanSimulateWeek)
        {
            Debug.LogWarning(PlayedTodaysMatches
                ? "Cannot simulate week: today's match has been played."
                : $"Cannot simulate week: season complete ({CurrentWeek}/{TotalWeeks} weeks played).");
            return;
        }

        // The game was left open past the day a season ended: move on to the next one.
        if (IsSeasonComplete) CreateNewSeason();

        // Simulate the week asynchronously
        backend.SimulateWeek(seasonData, updatedData =>
        {
            seasonData = updatedData;
            Debug.Log($"✅ Week {seasonData.current_week} simulated.");

            // Before the UI is told, so it already sees today's match as used.
            var playerId = PlayerTeam?.player_id;
            if (!string.IsNullOrEmpty(playerId))
            {
                var schedule = SeasonSchedule.Load(playerId);
                schedule.RecordMatch(Now());
                schedule.Save(playerId);
            }
            
            // Notify UI
            OnSeasonDataUpdated?.Invoke();
            callback?.Invoke(seasonData);
        },
        error =>
        {
            Debug.LogError($"❌ SimulateWeek error: {error}");
        });
    }

    public void RefreshUI()
    {
        OnSeasonDataUpdated?.Invoke();
        uiController?.OnSeasonDataReady();
    }
}
