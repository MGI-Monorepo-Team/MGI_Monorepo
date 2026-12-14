#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

/// <summary>
/// Editor smoke checks for the Progression screens. They open the real scene, give it a fixed
/// season and a throwaway player, and read back what each screen shows: hub, bracket, XP list
/// and chart, rewards, plus the Facilities progression panel.
///
/// This is not Play Mode: it does not check layout, wrapping, fonts or animation, so a changed
/// screen still needs a look in the Game view.
/// </summary>
public static class ProgressionSceneSmokeTests
{
    private const string ScenePath = "Assets/Scenes/Progression/UIPackageScene.unity";
    private const string FacilitiesScenePath = "Assets/Scenes/Facilities/FacilitiesOverview.unity";
    private const string PlayerId = "__smoke_test_progression_scene__";

    private static int _passed;
    private static int _failed;
    private static readonly List<string> Failures = new List<string>();

    public static void RunAll()
    {
        bool passed = RunSuite().Passed;
        if (Application.isBatchMode)
            EditorApplication.Exit(passed ? 0 : 1);
    }

    public static TestSuiteRunResult RunSuite()
    {
        _passed = 0;
        _failed = 0;
        Failures.Clear();

        Debug.Log("===== ProgressionSceneSmokeTests: starting =====");

        bool hadPlayer = PlayerPrefs.HasKey(PlayerIdProvider.PlayerPrefsKey);
        string previousPlayer = PlayerPrefs.GetString(PlayerIdProvider.PlayerPrefsKey);
        var instanceProperty = typeof(SeasonManager).GetProperty(nameof(SeasonManager.Instance));
        var previousManager = SeasonManager.Instance;
        ProgressionService progression = null;

        try
        {
            PlayerIdProvider.Set(PlayerId);

            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Assert(scene.IsValid() && scene.isLoaded, "Scene: the Progression scene opens");

            var screens = FindComponent<ScreenManager>(scene);
            var manager = FindComponent<SeasonManager>(scene);
            Assert(screens != null, "Scene: ScreenManager is present");
            Assert(manager != null, "Scene: SeasonManager is present");
            if (screens == null || manager == null)
                return Finish();

            Test_Wiring(scene, screens);
            Test_Buttons(scene);

            progression = GetOrCreateProgressionService();
            progression.ClearPlayerProgression(PlayerId);
            progression.GetState(PlayerId, createIfMissing: true);

            // Stand in for the running game: a fixed mid-season table, with no random results.
            instanceProperty.SetValue(null, manager);
            SetField(manager, "progressionService", progression);
            SetField(manager, "seasonData", BuildSeason());
            SetField(screens, "seasonManager", manager);

            Test_HubForANewPlayer(screens, progression);
            AddHistory(progression);
            Test_HubAfterPlaying(screens, progression);
            Test_Bracket(screens, manager);
            Test_XpList(screens, progression);
            Test_XpChart(screens);
            Test_XpChartOverALongCareer(screens, manager, progression);
            Test_MatchResult(scene, screens);
            Test_Rewards(screens, progression);
            Test_ButtonsOnceTodaysMatchIsPlayed(screens);
            Test_FacilitiesPanel(progression);
        }
        catch (Exception exception)
        {
            Fail("Unexpected exception: " + exception);
        }
        finally
        {
            instanceProperty.SetValue(null, previousManager);
            progression?.ClearPlayerProgression(PlayerId);
            if (hadPlayer)
                PlayerIdProvider.Set(previousPlayer);
            else
            {
                PlayerPrefs.DeleteKey(PlayerIdProvider.PlayerPrefsKey);
                PlayerPrefs.Save();
            }

            // The scene was changed in memory only; drop it so it cannot be saved by accident.
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }

        return Finish();
    }

    private static TestSuiteRunResult Finish()
    {
        Debug.Log($"===== ProgressionSceneSmokeTests: {_passed} passed, {_failed} failed =====");
        if (_failed > 0)
            Debug.Log("FAILURES:\n - " + string.Join("\n - ", Failures));

        return new TestSuiteRunResult(_passed, _failed, Failures);
    }

    private static void Test_Wiring(Scene scene, ScreenManager screens)
    {
        Assert(screens.screenHub != null && screens.screenBracket != null && screens.screenXP != null
            && screens.screenSimFeedback != null && screens.screenRewards != null, "Wiring: all five screens are assigned");
        Assert(screens.xpText != null && screens.weekText != null && screens.remainingMatchesText != null
            && screens.rankText != null, "Wiring: the hub's XP, week, remaining and rank texts are assigned");
        Assert(screens.bracketUI != null && screens.xpUI != null && screens.rewardsUI != null,
            "Wiring: ScreenManager can reach the bracket, XP and rewards screens");

        var xp = screens.xpUI;
        Assert(xp != null && xp.currentXPText != null && xp.xpListParent != null && xp.xpEntryPrefab != null,
            "Wiring: XP screen header, list and row prefab are assigned");

        var rewards = screens.rewardsUI;
        Assert(rewards != null && rewards.titleText != null && rewards.tableParent != null && rewards.rowPrefab != null,
            "Wiring: rewards title, table and row prefab are assigned");

        var bracket = screens.bracketUI;
        Assert(bracket != null && bracket.titleText != null && bracket.tableParent != null && bracket.rowPrefab != null
            && bracket.rankInfoText != null, "Wiring: bracket title, table, row prefab and rank line are assigned");

        var feedback = FindComponent<SimulationFeedbackUI>(scene);
        Assert(feedback != null && feedback.opponentText != null && feedback.resultText != null
            && feedback.xpEarnedText != null && feedback.btnBackToHub != null,
            "Wiring: match result texts and back button are assigned");
    }

    private static void Test_Buttons(Scene scene)
    {
        var called = new HashSet<string>();
        var broken = new List<string>();
        foreach (var button in scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<Button>(true)))
        {
            for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            {
                var target = button.onClick.GetPersistentTarget(i);
                string method = button.onClick.GetPersistentMethodName(i);
                if (target == null || string.IsNullOrEmpty(method)
                    || !target.GetType().GetMethods().Any(m => m.Name == method))
                    broken.Add($"{button.name} -> {method}");
                else
                    called.Add(method);
            }
        }

        AssertEqual(string.Empty, string.Join(", ", broken), "Buttons: no button points at a missing target or method");
        foreach (var method in new[] { "ShowHub", "ShowBracket", "ShowXP", "ShowRewards", "ShowSimFeedback", "ToggleChartView" })
            Assert(called.Contains(method), $"Buttons: some button calls {method}");
    }

    private static void Test_HubForANewPlayer(ScreenManager screens, ProgressionService progression)
    {
        var tiers = SortedTiers(progression);
        var league = progression.GetLeagueRankConfig();
        screens.ShowHub();

        Assert(screens.screenHub.activeSelf && !screens.screenBracket.activeSelf, "Hub: it is the screen on show");
        AssertEqual($"XP: 0 / {tiers[1].min_xp}", screens.xpText.text, "Hub: XP counts toward the next tier");
        AssertEqual("Week: 5/10", screens.weekText.text, "Hub: week comes from the season");
        AssertEqual("Remaining: 5", screens.remainingMatchesText.text, "Hub: remaining weeks come from the season");
        Assert(screens.rankText.text.StartsWith("Rank: 2 / 4") && screens.rankText.text.Contains(league.ladder[0].display_name + " League"),
            "Hub: season standing and league are shown");
        AssertEqual(ScreenManager.DescribeTierProgress(progression.GetAllTiers(), "rookie"), screens.rewardsLineText?.text,
            "Hub: the rewards line shows the current tier");
        AssertEqual($"• Finish top {league.promote_top} to reach {league.ladder[1].display_name}\n"
            + $"• Earn {tiers[1].min_xp} more XP to reach {tiers[1].display_name}",
            screens.goalsText?.text, "Hub: goals come from the league and tier rules");
    }

    // Two played weeks, then enough extra to sit in the second tier.
    private static void AddHistory(ProgressionService progression)
    {
        int secondTier = SortedTiers(progression)[1].min_xp;
        progression.AddXp(PlayerId, 3, "match_win", "smoke:week:1:match");
        progression.AddXp(PlayerId, 1, "weekly_training", "smoke:week:1:training");
        progression.AddXp(PlayerId, 2, "match_loss", "smoke:week:2:match");
        progression.AddXp(PlayerId, secondTier, "weekly_training", "smoke:week:2:training");
        progression.AddXp(PlayerId, 2, "season_reward", "smoke:season_reward");
    }

    private static void Test_HubAfterPlaying(ScreenManager screens, ProgressionService progression)
    {
        var tiers = SortedTiers(progression);
        float exact = SavedXp(progression);
        int xp = XpFormat.ToDisplay(exact);
        screens.ShowHub();

        AssertEqual($"XP: {xp} / {tiers[2].min_xp}", screens.xpText.text, "Hub: XP and its target follow the player up a tier");
        Assert(screens.goalsText != null && screens.goalsText.text.Contains($"Earn {Mathf.CeilToInt(tiers[2].min_xp - exact)} more XP to reach {tiers[2].display_name}"),
            "Hub: the XP goal follows the player up a tier");
    }

    private static void Test_Bracket(ScreenManager screens, SeasonManager manager)
    {
        Empty(screens.bracketUI.tableParent);
        screens.ShowBracket();

        var rows = Rows(screens.bracketUI.tableParent);
        AssertEqual(manager.Teams.Count, rows.Count, "Bracket: one row per team");
        Assert(rows.Count > 0 && rows[0].Length >= 6 && rows[0][0] == "1", "Bracket: the leader is ranked first");
        AssertEqual("You are currently ranked 2nd", screens.bracketUI.rankInfoText.text, "Bracket: the rank line matches the table");
    }

    private static void Test_XpList(ScreenManager screens, ProgressionService progression)
    {
        Empty(screens.xpUI.xpListParent);
        screens.ShowXP();

        var rows = Rows(screens.xpUI.xpListParent);
        AssertEqual(5, rows.Count, "XP list: one row per history entry");
        if (rows.Count == 5 && rows.All(r => r.Length >= 3))
        {
            AssertEqual("Week 2,Week 2,Week 2,Week 1,Week 1", string.Join(",", rows.Select(r => r[0])), "XP list: newest first, labelled by week");
            AssertEqual("Season Reward", rows[0][1], "XP list: a source key is written as words");
            AssertEqual("Match Win", rows[4][1], "XP list: a win is named");
            Assert(rows[4][2].Contains("+3 XP"), "XP list: the XP gained is shown");
        }
        else
            Fail("XP list: rows do not have their three text fields");

        var state = progression.GetState(PlayerId, createIfMissing: false);
        string tierName = progression.GetAllTiers()[state.current_tier].display_name;
        AssertEqual($"Total XP: {XpFormat.ToDisplay(state.current_xp)}, Tier: {tierName}", screens.xpUI.currentXPText.text,
            "XP list: the header shows total XP and tier");

        var tiers = SortedTiers(progression);
        AssertEqual($"Next Tier: {tiers[2].display_name} at {tiers[2].min_xp} XP", screens.xpUI.nextTierText?.text,
            "XP screen: the next tier and its XP come from the config");
        AssertEqual("Unlocks: " + string.Join(", ", tiers[2].unlock_features.Select(f => f.Replace('_', ' '))),
            screens.xpUI.unlocksText?.text, "XP screen: what the next tier unlocks");
        AssertEqual($"Tiers Reached: 2 of {tiers.Count}", screens.xpUI.tiersReachedText?.text, "XP screen: tiers reached");

        var top = tiers[tiers.Count - 1];
        XPUI.DescribeTiers(progression.GetAllTiers(), "legend", out var nextTier, out var unlocks, out var reached);
        AssertEqual("Highest Tier Reached", nextTier, "XP screen: the top tier has no next tier");
        Assert(unlocks != null && unlocks.StartsWith("Unlocked: ") && unlocks.Contains(top.unlock_features[0].Replace('_', ' ')),
            "XP screen: the top tier shows what it unlocked");
        AssertEqual($"Tiers Reached: {tiers.Count} of {tiers.Count}", reached, "XP screen: all tiers reached at the top");
    }

    private static void Test_XpChart(ScreenManager screens)
    {
        Empty(screens.xpUI.xpListParent);
        screens.xpUI.ToggleChartView();

        var chart = screens.xpUI.xpListParent.Find("ChartRow");
        Assert(chart != null, "XP chart: the chart is drawn");
        AssertEqual(2, chart != null ? chart.childCount : 0, "XP chart: one bar per played week");
    }

    // A second throwaway player, so the long history does not change what the later checks see.
    private static void Test_XpChartOverALongCareer(ScreenManager screens, SeasonManager manager, ProgressionService progression)
    {
        const string veteranId = PlayerId + "_veteran";
        var team = manager.PlayerTeam;
        try
        {
            progression.ClearPlayerProgression(veteranId);
            progression.GetState(veteranId, createIfMissing: true);
            int weeks = XPUI.MaxChartWeeks + 5;
            for (int week = 1; week <= weeks; week++)
                progression.AddXp(veteranId, 1, "match_loss", $"long:week:{week}:match");
            team.player_id = veteranId;

            Empty(screens.xpUI.xpListParent);
            screens.xpUI.Refresh(); // still in chart view

            var chart = screens.xpUI.xpListParent.Find("ChartRow");
            AssertEqual(XPUI.MaxChartWeeks, chart != null ? chart.childCount : 0, "XP chart: a long history is cut to what fits");
            var last = chart != null ? chart.GetChild(chart.childCount - 1).Find("WeekLabel") : null;
            AssertEqual($"W{weeks}", last?.GetComponent<TextMeshProUGUI>().text, "XP chart: the newest week is the one kept");
        }
        finally
        {
            team.player_id = PlayerId;
            progression.ClearPlayerProgression(veteranId);
        }
    }

    private static void Test_MatchResult(Scene scene, ScreenManager screens)
    {
        var feedback = FindComponent<SimulationFeedbackUI>(scene);
        if (feedback == null) return; // already reported by Test_Wiring

        screens.screenSimFeedback.SetActive(true);
        Invoke(feedback, "RefreshUsingSeasonData");

        AssertEqual("MATCH SIMULATION RESULT - WEEK 5", feedback.titleText.text, "Match result: the week comes from the season");
        AssertEqual("Result: LOSS", feedback.resultText.text, "Match result: the last match is shown");
        Assert(!feedback.opponentText.gameObject.activeSelf, "Match result: no made-up opponent is shown");
        AssertEqual("\u2022 Record: 4 W - 1 L", feedback.offenseText.text, "Match result: the season record replaces the fake boost");
        AssertEqual("\u2022 Standing: 2nd of 4", feedback.defenseText.text, "Match result: the standing replaces the fake boost");
        AssertEqual("Tier: Pro", feedback.rewardText.text, "Match result: the tier is named, not keyed");

        var texts = screens.screenSimFeedback.GetComponentsInChildren<TextMeshProUGUI>().Select(t => t.text).ToList();
        Assert(texts.Contains("Season So Far:") && !texts.Any(t => t.Contains("Boost") || t.Contains("%")),
            "Match result: no stat boosts are claimed");
        screens.screenSimFeedback.SetActive(false);
    }

    private static void Test_Rewards(ScreenManager screens, ProgressionService progression)
    {
        var tiers = SortedTiers(progression);
        Empty(screens.rewardsUI.tableParent);
        screens.ShowRewards();

        var rows = Rows(screens.rewardsUI.tableParent);
        AssertEqual(tiers.Count, rows.Count, "Rewards: one row per tier");
        Assert(rows.Count == tiers.Count && rows.Select(r => r[0]).SequenceEqual(tiers.Select(t => t.display_name)),
            "Rewards: tiers are listed lowest first");
        Assert(rows.Count > 0 && rows[rows.Count - 1][1] == $"{tiers[tiers.Count - 1].min_xp}+ XP",
            "Rewards: the top tier has an open-ended range");
        AssertEqual($"REWARDS — {XpFormat.ToDisplay(SavedXp(progression))} XP", screens.rewardsUI.titleText.text, "Rewards: the title shows total XP");
    }

    private static void Test_ButtonsOnceTodaysMatchIsPlayed(ScreenManager screens)
    {
        var buttons = new[] { screens.screenHub, screens.screenBracket, screens.screenSimFeedback }
            .SelectMany(screen => screen.GetComponentsInChildren<Button>(true))
            .Where(b => Enumerable.Range(0, b.onClick.GetPersistentEventCount()).Any(i =>
                b.onClick.GetPersistentMethodName(i) == "ShowSimFeedback" || b.onClick.GetPersistentMethodName(i) == "OnSimulateNextWeek"))
            .ToList();
        Assert(buttons.Count >= 3, "Daily limit: the hub, bracket and result screens each have a play button");
        var labels = buttons.Select(b => b.GetComponentInChildren<TextMeshProUGUI>(true).text).ToList();

        var schedule = SeasonSchedule.Load(PlayerId);
        schedule.RecordMatch(DateTime.Now);
        schedule.Save(PlayerId);
        screens.ShowHub();
        Assert(buttons.All(b => !b.interactable), "Daily limit: every play button is off once today's match is played");
        Assert(buttons.All(b => b.GetComponentInChildren<TextMeshProUGUI>(true).text == ScreenManager.PlayTomorrowLabel),
            "Daily limit: the buttons say when to come back");

        File.Delete(FilePathResolver.GetProgressionPath(PlayerId, "season_state.json"));
        screens.ShowHub();
        Assert(buttons.All(b => b.interactable), "Daily limit: the buttons come back with a new day's match");
        Assert(labels.SequenceEqual(buttons.Select(b => b.GetComponentInChildren<TextMeshProUGUI>(true).text)),
            "Daily limit: with their own labels");
    }

    private static void Test_FacilitiesPanel(ProgressionService progression)
    {
        var tiers = SortedTiers(progression);
        float exact = SavedXp(progression);

        Scene scene = EditorSceneManager.OpenScene(FacilitiesScenePath, OpenSceneMode.Single);
        var panel = FindComponent<ProgressionSummaryPanel>(scene);
        Assert(panel != null && panel.outputText != null, "Facilities: the progression panel is present and wired");
        if (panel == null || panel.outputText == null)
            return;

        panel.Refresh();
        string text = panel.outputText.text;
        Assert(text.Contains($"Current Tier: {tiers[1].display_name}"), "Facilities: the panel shows the current tier");
        Assert(text.Contains($"Total XP: {XpFormat.ToDisplay(exact)}"), "Facilities: the panel shows total XP");
        Assert(text.Contains($"Next Tier: {tiers[2].display_name} ({XpFormat.ToDisplay(tiers[2].min_xp - exact)} XP to go)"),
            "Facilities: the panel shows the next tier");
    }

    // Read from the save rather than added up here: facility bonuses raise what each grant is worth.
    private static float SavedXp(ProgressionService progression) =>
        progression.GetState(PlayerId, createIfMissing: false).current_xp;

    private static SeasonSaveData BuildSeason()
    {
        var season = new SeasonSaveData
        {
            season_id = "smoke-season",
            current_week = 5,
            total_weeks = 10,
            teams = new List<TeamSaveData>()
        };

        int[] points = { 10, 6, 4, 8 }; // the last team is the player's: second of four
        for (int i = 0; i < points.Length; i++)
        {
            bool isPlayer = i == points.Length - 1;
            season.teams.Add(new TeamSaveData
            {
                team_id = "smoke-team-" + i,
                player_id = isPlayer ? PlayerId : "smoke-ai-" + i,
                team_name = isPlayer ? "PlayerTeam" : "AiTeam" + i,
                is_player_team = isPlayer,
                stats = new TeamStatsSaveData { points = points[i], wins = points[i] / 2, losses = 5 - points[i] / 2 }
            });
        }

        return season;
    }

    private static ProgressionService GetOrCreateProgressionService()
    {
        var existing = ProgressionService.Instance;
        if (existing != null) return existing;

        var service = new GameObject("ProgressionService_SmokeHarness").AddComponent<ProgressionService>();
        try
        {
            Invoke(service, "Awake");
        }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
        {
            // "DontDestroyOnLoad can only be used in play mode": Instance is already set.
        }

        Invoke(service, "LoadProgressionConfig"); // Awake() stopped before reaching it
        return service;
    }

    private static List<TierData> SortedTiers(ProgressionService progression) =>
        progression.GetAllTiers().Values.OrderBy(t => t.min_xp).ToList();

    // The screens clear their tables with Destroy(), which only works in Play Mode, so the
    // scene's sample rows are removed first.
    private static void Empty(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
            UnityEngine.Object.DestroyImmediate(parent.GetChild(i).gameObject);
    }

    private static List<string[]> Rows(Transform parent) =>
        parent.Cast<Transform>()
            .Select(row => row.GetComponentsInChildren<TextMeshProUGUI>().Select(t => t.text).ToArray())
            .ToList();

    private static T FindComponent<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true)).FirstOrDefault();

    private static void SetField(object target, string name, object value) =>
        target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

    private static void Invoke(object target, string method) =>
        target.GetType().GetMethod(method, BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(target, null);

    private static void Assert(bool condition, string message)
    {
        if (condition) _passed++;
        else Fail(message);
    }

    private static void AssertEqual<T>(T expected, T actual, string message)
    {
        Assert(EqualityComparer<T>.Default.Equals(expected, actual), $"{message} (expected '{expected}', got '{actual}')");
    }

    private static void Fail(string message)
    {
        _failed++;
        Failures.Add(message);
        Debug.Log("FAIL: " + message);
    }
}
#endif
