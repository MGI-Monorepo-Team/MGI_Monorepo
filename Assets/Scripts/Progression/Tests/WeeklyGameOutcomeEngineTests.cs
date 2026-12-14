#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Contract tests for the C# A4 weekly engine. Coach inputs and expected values
/// are loaded from the shared Python/C# scenario file, rather than copied here.
/// </summary>
public static class WeeklyGameOutcomeEngineTests
{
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
        Debug.Log("===== WeeklyGameOutcomeEngineTests: starting =====");

        try
        {
            Test_SharedCoachScenarios();
            Test_WeeklyOutputHasOneRowPerTeamAndIsSeeded();
            Test_RosterRejectsWrongPositionAndRepeatedCard();
        }
        catch (Exception exception)
        {
            Fail("Unhandled test exception: " + exception);
        }

        Debug.Log($"===== WeeklyGameOutcomeEngineTests: {_passed} passed, {_failed} failed =====");
        if (_failed > 0) Debug.LogError("FAILURES:\n - " + string.Join("\n - ", Failures));
        return new TestSuiteRunResult(_passed, _failed, Failures);
    }

    private static void Test_SharedCoachScenarios()
    {
        SharedCoachScenarioFile file = LoadSharedCoachScenarios();
        Assert(file?.scenarios != null && file.scenarios.Length > 0,
            "Shared scenarios: coach scenario file loads");
        if (file?.scenarios == null) return;
        AssertEqual(2, file.schema_version, "Shared scenarios: file uses the expected schema version");

        foreach (SharedCoachScenario scenario in file.scenarios)
        {
            AssertEqual(2, scenario.schema_version,
                $"{scenario.scenario_id}: scenario uses the expected schema version");
            var team = ToWeeklyTeamInput(scenario);
            TeamStrengthSummary actual = WeeklyGameOutcomeEngine.CalculateStrength(team);

            foreach (SharedUnitRating expected in scenario.expected.unit_ratings ?? Array.Empty<SharedUnitRating>())
            {
                float actualRating = expected.unit == "O" ? actual.offence_rating :
                    expected.unit == "D" ? actual.defence_rating : actual.special_teams_rating;
                AssertNear(expected.rating, actualRating, 0.0002f,
                    $"{scenario.scenario_id}: {expected.unit} rating matches shared scenario");
            }

            AssertNear(scenario.expected.strength, actual.strength, 0.0002f,
                $"{scenario.scenario_id}: strength matches shared scenario");

            foreach (SharedWinProbability expected in scenario.expected.win_probability ?? Array.Empty<SharedWinProbability>())
            {
                float home = WeeklyGameOutcomeEngine.CalculateHomeWinProbability(actual.strength, expected.opponent_strength);
                float away = 1f - WeeklyGameOutcomeEngine.CalculateHomeWinProbability(expected.opponent_strength, actual.strength);
                AssertNear(expected.home, home, 0.0005f,
                    $"{scenario.scenario_id}: home probability matches shared scenario");
                AssertNear(expected.away, away, 0.0005f,
                    $"{scenario.scenario_id}: away probability matches shared scenario");
            }
        }
    }

    private static SharedCoachScenarioFile LoadSharedCoachScenarios()
    {
        string projectRoot = Directory.GetParent(Application.dataPath).FullName;
        string path = Path.Combine(projectRoot, "Simulator", "tests", "scenarios", "coach_scenarios.json");
        if (!File.Exists(path))
        {
            Fail("Shared scenarios: coach_scenarios.json was not found at " + path);
            return null;
        }

        try
        {
            return JsonUtility.FromJson<SharedCoachScenarioFile>(File.ReadAllText(path));
        }
        catch (Exception exception)
        {
            Fail("Shared scenarios: could not read coach_scenarios.json: " + exception.Message);
            return null;
        }
    }

    private static WeeklyTeamInput ToWeeklyTeamInput(SharedCoachScenario scenario)
    {
        if (scenario?.input?.roster == null)
            throw new ArgumentException("Shared scenario is missing roster input.");

        return new WeeklyTeamInput
        {
            team_id = "shared-" + scenario.scenario_id,
            is_player_team = true,
            active_roster = scenario.input.roster.Select(card => new ActiveRosterCard
            {
                slot_id = card.slot,
                card_id = scenario.scenario_id + "-" + card.slot,
                position = PositionForSlot(card.slot),
                card_tier = card.tier
            }).ToArray(),
            coaches = (scenario.input.coaches ?? Array.Empty<SharedCoachInput>()).Select(coach => new ActiveCoach
            {
                role = coach.role,
                coach_id = string.IsNullOrEmpty(coach.coach_name) ? coach.role + "-empty" : coach.coach_name,
                stats = (coach.stats ?? Array.Empty<SharedCoachStat>()).Select(stat => stat.value).ToArray()
            }).ToArray()
        };
    }

    private static string PositionForSlot(string slot)
    {
        switch (slot)
        {
            case "qb": return "QB";
            case "rb": return "RB";
            case "ol1":
            case "ol2":
            case "ol3": return "OL";
            case "r1":
            case "r2": return "R";
            case "dl1":
            case "dl2":
            case "dl3": return "DL";
            case "db1":
            case "db2": return "DB";
            case "s1":
            case "s2": return "S";
            default: throw new ArgumentException("Unknown roster slot: " + slot);
        }
    }

    private static void Test_WeeklyOutputHasOneRowPerTeamAndIsSeeded()
    {
        var home = StarterTeam("home", true, 2, new[] { 1f, 1f, 1f, 1f });
        var away = StarterTeam("away", false, 1, null);
        var first = WeeklyGameOutcomeEngine.SimulateMatch(home, away, "season-1", 1, 2, 1234);
        var repeated = WeeklyGameOutcomeEngine.SimulateMatch(home, away, "season-1", 1, 2, 1234);

        AssertEqual(2, first.Count, "Weekly output: emits two team rows");
        Assert(first.Select(record => record.event_id).Distinct().Count() == 2,
            "Weekly output: each team row has a unique idempotency key");
        Assert(first.All(record => record.match_id == "season-1:W01:G02"),
            "Weekly output: rows share one stable match ID");
        Assert(first.Count(record => record.result == "W") == 1 && first.Count(record => record.result == "L") == 1,
            "Weekly output: exactly one team wins");
        Assert(first[0].result == repeated[0].result && first[1].result == repeated[1].result,
            "Weekly output: a fixed seed is reproducible");
        Assert(string.IsNullOrEmpty(typeof(WeeklyGameOutcomeRecord).GetField("coin_reward")?.Name),
            "Weekly output: Economy reward amount is not owned by the simulator");
    }

    private static void Test_RosterRejectsWrongPositionAndRepeatedCard()
    {
        var invalidPosition = StarterTeam("invalid-position", true, 2, null);
        invalidPosition.active_roster[0].position = "RB";
        AssertThrows(() => WeeklyGameOutcomeEngine.CalculateStrength(invalidPosition),
            "Roster validation: rejects a card in the wrong position slot");

        var repeatedCard = StarterTeam("repeated-card", true, 2, null);
        repeatedCard.active_roster[1].card_id = repeatedCard.active_roster[0].card_id;
        AssertThrows(() => WeeklyGameOutcomeEngine.CalculateStrength(repeatedCard),
            "Roster validation: rejects using the same owned card twice");
    }

    private static WeeklyTeamInput StarterTeam(string teamId, bool isPlayer, int nonQuarterbackTier, float[] coachStats)
    {
        string[] slots = { "qb", "rb", "ol1", "ol2", "ol3", "r1", "r2", "dl1", "dl2", "dl3", "db1", "db2", "s1", "s2" };
        var positions = new Dictionary<string, string>
        {
            { "qb", "QB" }, { "rb", "RB" }, { "ol1", "OL" }, { "ol2", "OL" }, { "ol3", "OL" },
            { "r1", "R" }, { "r2", "R" }, { "dl1", "DL" }, { "dl2", "DL" }, { "dl3", "DL" },
            { "db1", "DB" }, { "db2", "DB" }, { "s1", "S" }, { "s2", "S" }
        };

        return new WeeklyTeamInput
        {
            team_id = teamId,
            is_player_team = isPlayer,
            active_roster = slots.Select(slot => new ActiveRosterCard
            {
                slot_id = slot,
                card_id = teamId + "-" + slot,
                position = positions[slot],
                card_tier = slot == "qb" ? 1 : nonQuarterbackTier
            }).ToArray(),
            coaches = coachStats == null ? Array.Empty<ActiveCoach>() : new[]
            {
                new ActiveCoach { role = "O", coach_id = teamId + "-o", stats = coachStats },
                new ActiveCoach { role = "D", coach_id = teamId + "-d", stats = coachStats },
                new ActiveCoach { role = "ST", coach_id = teamId + "-st", stats = coachStats }
            }
        };
    }

    private static void AssertThrows(Action action, string name)
    {
        try { action(); Fail(name + " (no exception)"); }
        catch (ArgumentException) { Pass(name); }
    }

    private static void AssertNear(float expected, float actual, float tolerance, string name)
    {
        Assert(Math.Abs(expected - actual) <= tolerance, $"{name} (expected {expected}, got {actual})");
    }

    private static void AssertEqual<T>(T expected, T actual, string name)
    {
        Assert(EqualityComparer<T>.Default.Equals(expected, actual), $"{name} (expected {expected}, got {actual})");
    }

    private static void Assert(bool condition, string name)
    {
        if (condition) Pass(name); else Fail(name);
    }

    private static void Pass(string name)
    {
        _passed++;
        Debug.Log("[WeeklyGameOutcomeEngineTests] PASS: " + name);
    }

    private static void Fail(string name)
    {
        _failed++;
        Failures.Add(name);
        Debug.LogError("[WeeklyGameOutcomeEngineTests] FAIL: " + name);
    }

    [Serializable]
    private class SharedCoachScenarioFile
    {
        public int schema_version;
        public SharedCoachScenario[] scenarios;
    }

    [Serializable]
    private class SharedCoachScenario
    {
        public string scenario_id;
        public int schema_version;
        public SharedScenarioInput input;
        public SharedScenarioExpected expected;
    }

    [Serializable]
    private class SharedScenarioInput
    {
        public SharedRosterCard[] roster;
        public SharedCoachInput[] coaches;
    }

    [Serializable]
    private class SharedRosterCard
    {
        public string slot;
        public int tier;
    }

    [Serializable]
    private class SharedCoachInput
    {
        public string role;
        public string coach_name;
        public SharedCoachStat[] stats;
    }

    [Serializable]
    private class SharedCoachStat
    {
        public float value;
    }

    [Serializable]
    private class SharedScenarioExpected
    {
        public SharedUnitRating[] unit_ratings;
        public float strength;
        public SharedWinProbability[] win_probability;
    }

    [Serializable]
    private class SharedUnitRating
    {
        public string unit;
        public float rating;
    }

    [Serializable]
    private class SharedWinProbability
    {
        public float opponent_strength;
        public float home;
        public float away;
    }
}
#endif
