#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// One match a day, and a season that carries over between launches. A "launch" here is a new
/// SeasonManager reading the player's saved files; days move by replacing its clock.
/// </summary>
public static class DailyMatchTests
{
    private const string PlayerId = "__unit_test_daily_match__";

    private static int _passed;
    private static int _failed;
    private static readonly List<string> Failures = new List<string>();
    private static readonly HashSet<string> SeasonIds = new HashSet<string>();
    private static readonly List<GameObject> Created = new List<GameObject>();
    private static DateTime _now;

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
        SeasonIds.Clear();
        _now = new DateTime(2030, 3, 1, 9, 0, 0);

        Debug.Log("===== DailyMatchTests: starting =====");

        bool hadPlayer = PlayerPrefs.HasKey(PlayerIdProvider.PlayerPrefsKey);
        string previousPlayer = PlayerPrefs.GetString(PlayerIdProvider.PlayerPrefsKey);
        ProgressionService progression = null;

        try
        {
            PlayerIdProvider.Set(PlayerId);
            progression = GetOrCreateProgressionService();

            Test_Schedule();
            Test_ConfigIsRead(progression);
            Test_OneMatchADayAcrossLaunches(progression);
            Test_SeasonEndAndTheNextSeason(progression);
            Test_NoLimit(progression);
        }
        catch (Exception exception)
        {
            Fail("Unexpected exception: " + exception);
        }
        finally
        {
            Clear(progression);
            foreach (var id in SeasonIds)
                File.Delete(Path.Combine(FilePathResolver.GetRoot(), "seasons", id + ".json"));
            foreach (var go in Created)
                UnityEngine.Object.DestroyImmediate(go);
            Created.Clear();

            if (hadPlayer)
                PlayerIdProvider.Set(previousPlayer);
            else
            {
                PlayerPrefs.DeleteKey(PlayerIdProvider.PlayerPrefsKey);
                PlayerPrefs.Save();
            }
        }

        Debug.Log($"===== DailyMatchTests: {_passed} passed, {_failed} failed =====");
        if (_failed > 0)
            Debug.Log("FAILURES:\n - " + string.Join("\n - ", Failures));

        return new TestSuiteRunResult(_passed, _failed, Failures);
    }

    private static void Test_Schedule()
    {
        var day = new DateTime(2030, 3, 10, 23, 50, 0);
        var schedule = new SeasonSchedule();
        AssertEqual(0, schedule.MatchesPlayedOn(day), "Schedule: nothing played yet");

        schedule.RecordMatch(day);
        AssertEqual(1, schedule.MatchesPlayedOn(day), "Schedule: today's match is counted");
        AssertEqual(0, schedule.MatchesPlayedOn(day.AddMinutes(15)), "Schedule: a new day starts at midnight");
        AssertEqual(1, schedule.MatchesPlayedOn(day.AddDays(-3)), "Schedule: setting the clock back does not reopen the match");

        schedule.RecordMatch(day.AddDays(-3));
        AssertEqual("2030-03-10", schedule.last_match_date, "Schedule: the latest day played is kept");
    }

    private static void Test_ConfigIsRead(ProgressionService progression)
    {
        var path = Path.Combine(Application.streamingAssetsPath, "Progression", "progression.json");
        var configured = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(path))["season_rules"]["matches_per_day"];
        AssertEqual((int)configured, progression.GetMatchesPerDay(), "Config: matches_per_day is read from progression.json");
    }

    private static void Test_OneMatchADayAcrossLaunches(ProgressionService progression)
    {
        Clear(progression);
        SetMatchesPerDay(progression, 1);

        var first = Launch(progression);
        string seasonId = SeasonId(first);
        AssertEqual(0, first.CurrentWeek, "Daily: a first launch starts a new season");
        Assert(first.CanSimulateWeek, "Daily: the first match can be played");

        Play(first);
        AssertEqual(1, first.CurrentWeek, "Daily: the match is played");
        Assert(!first.CanSimulateWeek && first.PlayedTodaysMatches, "Daily: a second match the same day is refused");
        float xp = first.PlayerXPExact;
        Play(first);
        AssertEqual(1, first.CurrentWeek, "Daily: asking again plays nothing");
        AssertEqual(xp, first.PlayerXPExact, "Daily: asking again pays no XP");

        var table = Table(first);
        var again = Launch(progression);
        AssertEqual(seasonId, SeasonId(again), "Resume: relaunching keeps the same season");
        AssertEqual(1, again.CurrentWeek, "Resume: the week is kept");
        AssertEqual(table, Table(again), "Resume: every team's record is kept");
        Assert(!again.CanSimulateWeek, "Resume: relaunching does not give another match");

        _now = _now.AddDays(1);
        Assert(again.CanSimulateWeek, "Daily: the next day brings the next match");
        Play(again);
        AssertEqual(2, again.CurrentWeek, "Daily: it is played");
    }

    private static void Test_SeasonEndAndTheNextSeason(ProgressionService progression)
    {
        Clear(progression);
        SetMatchesPerDay(progression, 1);
        _now = _now.AddDays(1);

        var manager = Launch(progression);
        string seasonId = SeasonId(manager);
        PlaySeason(manager);
        AssertEqual(manager.TotalWeeks, manager.CurrentWeek, "Season end: ten days play ten weeks");
        AssertEqual(1, progression.GetState(PlayerId).league_rank_history.Count, "Season end: the league result is applied once");

        var sameDay = Launch(progression);
        AssertEqual(seasonId, SeasonId(sameDay), "Season end: the finished table stays up for the rest of the day");
        Assert(!sameDay.CanSimulateWeek, "Season end: nothing more to play that day");

        _now = _now.AddDays(1);
        var nextDay = Launch(progression);
        Assert(SeasonId(nextDay) != seasonId, "Season end: the next day starts a new season");
        AssertEqual(0, nextDay.CurrentWeek, "Season end: the new season starts at week 0");

        // Left open overnight instead of relaunched.
        PlaySeason(nextDay);
        string finished = SeasonId(nextDay);
        Assert(!nextDay.CanSimulateWeek, "Left open: the season is over for today");
        _now = _now.AddDays(1);
        Assert(nextDay.CanSimulateWeek, "Left open: the next day a match is available");
        Play(nextDay);
        Assert(SeasonId(nextDay) != finished && nextDay.CurrentWeek == 1, "Left open: it is week 1 of a new season");
    }

    private static void Test_NoLimit(ProgressionService progression)
    {
        Clear(progression);
        SetMatchesPerDay(progression, 0);
        try
        {
            var manager = Launch(progression);
            string seasonId = SeasonId(manager);
            for (int i = 0; i < manager.TotalWeeks; i++) Play(manager);
            AssertEqual(manager.TotalWeeks, manager.CurrentWeek, "No limit: a whole season can be played at once");
            Assert(!manager.CanSimulateWeek, "No limit: a finished season has nothing left");
            Assert(SeasonId(Launch(progression)) != seasonId, "No limit: the next launch starts a new season");
        }
        finally
        {
            SetMatchesPerDay(progression, 1);
        }
    }

    private static SeasonManager Launch(ProgressionService progression)
    {
        var go = new GameObject("SeasonManager_DailyHarness");
        Created.Add(go);
        var manager = go.AddComponent<SeasonManager>();
        manager.Now = () => _now;
        SetField(manager, "progressionService", progression);
        SetField(manager, "backend", LocalSeasonBackend.Instance);
        manager.ResumeOrCreateSeason();
        SeasonIds.Add(SeasonId(manager));
        return manager;
    }

    private static void Play(SeasonManager manager)
    {
        manager.SimulateNextWeek();
        SeasonIds.Add(SeasonId(manager));
    }

    private static void PlaySeason(SeasonManager manager)
    {
        while (manager.CurrentWeek < manager.TotalWeeks)
        {
            int before = manager.CurrentWeek;
            Play(manager);
            if (manager.CurrentWeek == before) throw new InvalidOperationException("No match was played");
            if (manager.CurrentWeek < manager.TotalWeeks) _now = _now.AddDays(1);
        }
    }

    private static string SeasonId(SeasonManager manager) =>
        ((SeasonSaveData)typeof(SeasonManager).GetField("seasonData", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(manager)).season_id;

    private static string Table(SeasonManager manager) =>
        string.Join("; ", manager.Teams.Select(t => $"{t.team_name} {t.stats.wins}-{t.stats.losses} {t.stats.points}"));

    private static void Clear(ProgressionService progression)
    {
        progression?.ClearPlayerProgression(PlayerId);
        File.Delete(FilePathResolver.GetProgressionPath(PlayerId, "season_state.json"));
    }

    // The loaded config, not the file: lets the no-limit setting be tested without editing it.
    private static void SetMatchesPerDay(ProgressionService progression, int value)
    {
        var config = typeof(ProgressionService).GetField("_progressionConfig", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(progression);
        config.GetType().GetProperty("MatchesPerDay").SetValue(config, value);
    }

    private static ProgressionService GetOrCreateProgressionService()
    {
        var existing = ProgressionService.Instance;
        if (existing != null) return existing;

        var service = new GameObject("ProgressionService_DailyHarness").AddComponent<ProgressionService>();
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
