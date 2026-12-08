#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Integration tests for the Facilities XP gate (facilities_config.json "xp_upgrade_gates"):
/// the player's XP caps how far a facility can be upgraded. The gate reads XP, not Progression
/// tier names, so these tests also prove tier names are ignored.
///
/// Exercises the real FacilitiesService, ProgressionService, CoachesService and EconomyService
/// together - no mocks. XP is seeded with the duplicate_card_common source, which Facilities and
/// Coaches both exempt from their bonuses, so gate thresholds are hit exactly. match_win XP is used
/// only where the test is about a Facilities or Coaches boost changing when a threshold is reached.
///
/// Gate values are read from the config, so retuning the thresholds does not require editing the tests.
/// The suite also fails if a gate threshold stops matching a Progression tier threshold.
///
/// Run with:
/// ./run-tests.sh facilities-xp-gate
/// or: Unity -batchmode -projectPath <path> -executeMethod FacilitiesXpGateIntegrationTests.RunAll -quit -logFile <path>
/// </summary>
public static class FacilitiesXpGateIntegrationTests
{
    private const string SeedSource = "duplicate_card_common";
    private const string MatchSource = "match_win";
    private const float XpTolerance = 0.01f;

    private const string LadderPlayerId = "__integration_test_xp_gate_ladder__";
    private const string LowestGatePlayerId = "__integration_test_xp_gate_lowest__";
    private const string BoundaryPlayerId = "__integration_test_xp_gate_boundary__";
    private const string TopGatePlayerId = "__integration_test_xp_gate_top__";
    private const string GrandfatherPlayerId = "__integration_test_xp_gate_grandfather__";
    private const string CorruptPlayerId = "__integration_test_xp_gate_corrupt__";
    private const string TierNamePlayerId = "__integration_test_xp_gate_tier_name__";
    private const string CareerXpPlayerId = "__integration_test_xp_gate_career_xp__";
    private const string FilmBasePlayerId = "__integration_test_xp_gate_film_l1__";
    private const string FilmBoostPlayerId = "__integration_test_xp_gate_film_l2__";
    private const string NoCoachPlayerId = "__integration_test_xp_gate_no_coach__";
    private const string CoachPlayerId = "__integration_test_xp_gate_coach__";

    private static readonly string[] AllPlayerIds =
    {
        LadderPlayerId, LowestGatePlayerId, BoundaryPlayerId, TopGatePlayerId, GrandfatherPlayerId,
        CorruptPlayerId, TierNamePlayerId, CareerXpPlayerId, FilmBasePlayerId, FilmBoostPlayerId,
        NoCoachPlayerId, CoachPlayerId
    };

    private struct Gate
    {
        public float MinXp;
        public int MaxLevel;
    }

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
        Log("===== FacilitiesXpGateIntegrationTests: starting =====");

        var progression = GetOrCreateProgressionService();
        var facilities = new FacilitiesService();
        var economy = new EconomyService();

        var gates = LoadXpGates();
        Assert(gates.Count >= 2, "Setup: facilities_config.json defines at least two xp_upgrade_gates");
        Assert(gates.Count > 0 && gates[0].MinXp == 0f, "Setup: the first gate starts at 0 XP");
        Assert(gates.Zip(gates.Skip(1), (a, b) => b.MinXp > a.MinXp && b.MaxLevel > a.MaxLevel).All(ok => ok),
            "Setup: gate XP thresholds and max levels both strictly increase");
        Assert(gates.All(g => g.MinXp == Mathf.Floor(g.MinXp)),
            "Setup: gate thresholds are whole numbers of XP");
        // Progression (tier thresholds) and Facilities (gate thresholds) are separate config files.
        // Retuning one without the other would make a tier and its upgrade unlock disagree.
        // Progression may have extra tiers between gates, so only gates -> tiers is required.
        var tierStarts = progression.GetAllTiers().Values.Select(t => (float)t.min_xp).ToList();
        var unaligned = gates.Where(g => !tierStarts.Contains(g.MinXp)).Select(g => g.MinXp).ToList();
        Assert(tierStarts.Count > 0 && unaligned.Count == 0,
            "Alignment: every Facilities gate threshold is a Progression tier threshold " +
            $"(unmatched: {string.Join(", ", unaligned)}; tiers start at: {string.Join(", ", tierStarts.OrderBy(x => x))})");

        if (gates.Count < 2)
        {
            Log("Aborting: not enough gates to test.");
            return new TestSuiteRunResult(_passed, _failed, Failures);
        }

        ResetAll(progression, facilities, economy);

        Test_XpLadder_CapRisesExactlyAtEachThreshold(progression, facilities, gates);
        Test_LowestGate_BlockedUpgradeSpendsNothingAndExplainsWhy(facilities, economy, gates);
        Test_CrossingThreshold_UnlocksTheNextUpgradeImmediately(progression, facilities, economy, gates);
        Test_TopGate_FarBeyondLastThreshold_MaxLevelStillStops(progression, facilities, economy, gates);
        Test_ExistingLevelsAboveTheCap_AreKeptNotDowngraded(facilities, economy, gates);
        Test_MissingOrCorruptProgressionFile_CountsAsZeroXp(facilities, gates);
        Test_TierNameIsIgnored_OnlyXpDecidesTheCap(facilities, gates);
        Test_CareerXp_IsPreferredWhenPresent(facilities, gates);
        Test_FacilityBoost_CanTipThePlayerOverTheNextThreshold(progression, facilities, economy, gates);
        Test_CoachBonus_TipsThresholdEarlier_AndFiringDoesNotUndoIt(progression, facilities, economy, gates);

        ResetAll(progression, facilities, economy);

        Log($"===== FacilitiesXpGateIntegrationTests: {_passed} passed, {_failed} failed =====");
        if (_failed > 0)
            Log("FAILURES:\n - " + string.Join("\n - ", Failures));

        return new TestSuiteRunResult(_passed, _failed, Failures);
    }

    // ---------------- Tests ----------------

    /// <summary>
    /// Walks one player up the whole XP ladder and checks the cap one XP below and exactly at every
    /// gate threshold. Also proves the gate re-reads XP each time (same service instance, no cache).
    /// </summary>
    private static void Test_XpLadder_CapRisesExactlyAtEachThreshold(
        ProgressionService progression, FacilitiesService facilities, List<Gate> gates)
    {
        string id = LadderPlayerId;

        AssertEqual(gates[0].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "Ladder: a brand-new player (no progression file) gets the lowest gate's cap");

        float seeded = 0f;
        for (int i = 1; i < gates.Count; i++)
        {
            int threshold = (int)gates[i].MinXp;

            int belowThreshold = threshold - 1 - (int)seeded;
            if (belowThreshold > 0)
                SeedXp(progression, id, belowThreshold);
            seeded = threshold - 1;

            AssertEqual(gates[i - 1].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
                $"Ladder: at {threshold - 1} XP the cap is still {gates[i - 1].MaxLevel}");

            SeedXp(progression, id, 1);
            seeded = threshold;

            AssertEqual(gates[i].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
                $"Ladder: at exactly {threshold} XP the cap rises to {gates[i].MaxLevel}");
        }
    }

    /// <summary>
    /// A player below the first raised gate with plenty of coins still can't go past the lowest cap.
    /// The blocked attempt must not touch coins or level, and the reason must say how much XP is needed.
    /// </summary>
    private static void Test_LowestGate_BlockedUpgradeSpendsNothingAndExplainsWhy(
        FacilitiesService facilities, EconomyService economy, List<Gate> gates)
    {
        string id = LowestGatePlayerId;
        int lowestCap = gates[0].MaxLevel;
        economy.AddCurrency(id, 2_000_000, 0, 0, "integration_test_seed");

        for (int level = 1; level < lowestCap; level++)
        {
            Assert(facilities.TryUpgradeFacility(id, "film_room", out var up),
                $"LowestGate: upgrade to level {level + 1} is allowed up to the cap");
            AssertEqual(level + 1, up?.level ?? -1, $"LowestGate: Film Room reaches level {level + 1}");
        }

        Assert(!facilities.CanUpgradeFacility(id, "film_room", out string reason),
            $"LowestGate: CanUpgradeFacility is false once the room is at the lowest cap ({lowestCap})");
        Assert(reason != null && reason.Contains($"{(int)gates[1].MinXp} XP") && reason.Contains($"level {lowestCap + 1}"),
            $"LowestGate: block reason names the XP needed and the level (got: \"{reason}\")");

        int coinsBefore = economy.GetWallet(id).coins;
        bool upgraded = facilities.TryUpgradeFacility(id, "film_room", out var blocked);
        Assert(!upgraded, "LowestGate: TryUpgradeFacility is rejected above the cap even with 2M coins");
        AssertEqual(lowestCap, blocked?.level ?? -1, "LowestGate: level is unchanged after the blocked attempt");
        AssertEqual(coinsBefore, economy.GetWallet(id).coins, "LowestGate: the blocked attempt spent no coins");

        // The cap is per player XP, not per room: an untouched room can still be upgraded.
        Assert(facilities.CanUpgradeFacility(id, "weight_room", out _),
            "LowestGate: a different room still at level 1 can be upgraded");
    }

    /// <summary>
    /// The player's real XP path: reach the next threshold, and the very next upgrade that was blocked
    /// succeeds and charges exactly its configured cost.
    /// </summary>
    private static void Test_CrossingThreshold_UnlocksTheNextUpgradeImmediately(
        ProgressionService progression, FacilitiesService facilities, EconomyService economy, List<Gate> gates)
    {
        string id = BoundaryPlayerId;
        int lowestCap = gates[0].MaxLevel;
        int threshold = (int)gates[1].MinXp;
        economy.AddCurrency(id, 2_000_000, 0, 0, "integration_test_seed");

        SeedXp(progression, id, threshold - 1);
        for (int level = 1; level < lowestCap; level++)
            facilities.TryUpgradeFacility(id, "film_room", out _);

        Assert(!facilities.TryUpgradeFacility(id, "film_room", out _),
            $"Boundary: at {threshold - 1} XP the next Film Room upgrade is blocked");

        SeedXp(progression, id, 1);

        var preview = facilities.GetNextUpgradePreview(id, "film_room");
        Assert(preview != null, "Boundary: a next-level preview exists for Film Room");
        int coinsBefore = economy.GetWallet(id).coins;
        Assert(facilities.TryUpgradeFacility(id, "film_room", out var upgraded),
            $"Boundary: at {threshold} XP the same upgrade now succeeds with no restart or reload");
        AssertEqual(lowestCap + 1, upgraded?.level ?? -1, "Boundary: Film Room reaches the first level above the lowest cap");
        AssertEqual(coinsBefore - (preview?.upgradeCost ?? 0), economy.GetWallet(id).coins,
            "Boundary: exactly the configured upgrade cost is charged");
    }

    /// <summary>
    /// XP far beyond the last gate must not break anything. Once the room reaches max level,
    /// the reason must be "maximum level", not an XP message.
    /// </summary>
    private static void Test_TopGate_FarBeyondLastThreshold_MaxLevelStillStops(
        ProgressionService progression, FacilitiesService facilities, EconomyService economy, List<Gate> gates)
    {
        string id = TopGatePlayerId;
        economy.AddCurrency(id, 2_000_000, 0, 0, "integration_test_seed");
        SeedXp(progression, id, (int)gates[gates.Count - 1].MinXp + 5000);

        AssertEqual(gates[gates.Count - 1].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "TopGate: XP far past the last threshold keeps the top gate's cap");

        int upgrades = 0;
        while (upgrades < 10 && facilities.TryUpgradeFacility(id, "film_room", out _))
            upgrades++;

        var progress = facilities.GetFacilityProgress(id, "film_room");
        AssertEqual(4, upgrades, "TopGate: Film Room goes from level 1 to its max level in 4 upgrades");
        AssertEqual(5, progress?.level ?? -1, "TopGate: Film Room ends at level 5");

        Assert(!facilities.CanUpgradeFacility(id, "film_room", out string reason), "TopGate: no further upgrade at max level");
        Assert(reason != null && reason.Contains("maximum level") && !reason.Contains("XP"),
            $"TopGate: the reason is about max level, not XP (got: \"{reason}\")");
    }

    /// <summary>
    /// Saves made before the gate existed (or edited by hand) may hold levels above the cap.
    /// The gate must only stop further upgrades, never lower or reject what is already there.
    /// </summary>
    private static void Test_ExistingLevelsAboveTheCap_AreKeptNotDowngraded(
        FacilitiesService facilities, EconomyService economy, List<Gate> gates)
    {
        string id = GrandfatherPlayerId;
        int lowestCap = gates[0].MaxLevel;
        int aboveCap = lowestCap + 2;
        economy.AddCurrency(id, 2_000_000, 0, 0, "integration_test_seed");
        WriteFacilityLevels(id, film: aboveCap, weight: 1, rehab: 1);

        AssertEqual(aboveCap, facilities.GetFacilityProgress(id, "film_room")?.level ?? -1,
            $"Grandfather: Film Room saved at level {aboveCap} is kept for a low-XP player");
        Assert(facilities.GetProgressionXpMultiplier(id, MatchSource)
               > facilities.GetProgressionXpMultiplier(LowestGatePlayerId, MatchSource),
            "Grandfather: the above-cap room still feeds XP (higher match multiplier than a cap-level room)");

        int coinsBefore = economy.GetWallet(id).coins;
        Assert(!facilities.TryUpgradeFacility(id, "film_room", out var state),
            "Grandfather: no further upgrade on the room that is already above the cap");
        AssertEqual(aboveCap, state?.level ?? -1, "Grandfather: level still unchanged after the blocked attempt");
        AssertEqual(coinsBefore, economy.GetWallet(id).coins, "Grandfather: nothing spent on the blocked attempt");

        Assert(facilities.TryUpgradeFacility(id, "weight_room", out var weight),
            "Grandfather: a different room still below the cap upgrades normally");
        AssertEqual(2, weight?.level ?? -1, "Grandfather: Weight Room reaches level 2");
    }

    /// <summary>
    /// With no progression file, or an unreadable one, the gate must count 0 XP (the lowest cap)
    /// instead of throwing or leaving the player uncapped.
    /// </summary>
    private static void Test_MissingOrCorruptProgressionFile_CountsAsZeroXp(
        FacilitiesService facilities, List<Gate> gates)
    {
        string id = CorruptPlayerId;
        string stateFile = FilePathResolver.GetProgressionPath(id, "progression_state.json");

        Assert(!File.Exists(stateFile), "Fallback: the test player starts with no progression file");
        AssertEqual(gates[0].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "Fallback: a missing progression file counts as 0 XP");

        File.WriteAllText(stateFile, "{ this is not valid json");
        AssertEqual(gates[0].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "Fallback: an unreadable progression file counts as 0 XP");

        File.WriteAllText(stateFile, "{ \"player_id\": \"" + id + "\", \"current_tier\": \"legend\" }");
        AssertEqual(gates[0].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "Fallback: a progression file with no XP field counts as 0 XP");

        File.Delete(stateFile);
    }

    /// <summary>
    /// The gate must depend on XP only. A tier name that is wrong, missing from any list, or brand new
    /// (e.g. a future tier between two existing ones) must not change the cap.
    /// </summary>
    private static void Test_TierNameIsIgnored_OnlyXpDecidesTheCap(FacilitiesService facilities, List<Gate> gates)
    {
        string id = TierNamePlayerId;
        string stateFile = FilePathResolver.GetProgressionPath(id, "progression_state.json");
        int top = gates.Count - 1;

        WriteProgressionState(stateFile, id, tier: "legend", xp: 0);
        AssertEqual(gates[0].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "TierName: tier 'legend' with 0 XP still gets the lowest cap");

        WriteProgressionState(stateFile, id, tier: "rookie", xp: gates[top].MinXp);
        AssertEqual(gates[top].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "TierName: tier 'rookie' with top-gate XP still gets the top cap");

        WriteProgressionState(stateFile, id, tier: "semi_pro_not_in_any_config", xp: gates[1].MinXp);
        AssertEqual(gates[1].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "TierName: an unknown new tier name does not remove the cap - XP decides");

        File.Delete(stateFile);
    }

    /// <summary>
    /// When Progression provides career_xp (XP that survives season resets), the gate uses it
    /// instead of the season-scoped current_xp.
    /// </summary>
    private static void Test_CareerXp_IsPreferredWhenPresent(FacilitiesService facilities, List<Gate> gates)
    {
        string id = CareerXpPlayerId;
        string stateFile = FilePathResolver.GetProgressionPath(id, "progression_state.json");
        int top = gates.Count - 1;

        File.WriteAllText(stateFile,
            "{ \"player_id\": \"" + id + "\", \"current_xp\": 0, \"career_xp\": " + gates[top].MinXp + " }");
        AssertEqual(gates[top].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "CareerXp: high career_xp unlocks the top cap even though current_xp was reset to 0");

        File.WriteAllText(stateFile,
            "{ \"player_id\": \"" + id + "\", \"current_xp\": " + gates[top].MinXp + ", \"career_xp\": 0 }");
        AssertEqual(gates[0].MaxLevel, facilities.GetMaxFacilityLevelForPlayerXp(id),
            "CareerXp: career_xp wins over current_xp when both are present");

        File.Delete(stateFile);
    }

    /// <summary>
    /// Facilities -> Progression -> Facilities. The same match win is worth more XP with an upgraded
    /// Film Room. Seeded so a Level-1 Film Room stays just below the first raised gate but a Level-2
    /// Film Room reaches it, and the gate cap differs accordingly.
    /// </summary>
    private static void Test_FacilityBoost_CanTipThePlayerOverTheNextThreshold(
        ProgressionService progression, FacilitiesService facilities, EconomyService economy, List<Gate> gates)
    {
        const int baseXp = 20;
        float threshold = gates[1].MinXp;
        int seed = (int)threshold - 21;
        if (seed < 0)
        {
            Assert(false, "FacilityTip: the first raised gate is too low for this scenario (needs at least 21 XP)");
            return;
        }

        // Control: Film Room stays at level 1.
        SeedXp(progression, FilmBasePlayerId, seed);
        float baseMultiplier = facilities.GetProgressionXpMultiplier(FilmBasePlayerId, MatchSource);
        progression.AddXp(FilmBasePlayerId, baseXp, MatchSource, Guid.NewGuid().ToString());
        float baseXpTotal = progression.GetState(FilmBasePlayerId).current_xp;

        // Boosted: Film Room upgraded to level 2 first.
        economy.AddCurrency(FilmBoostPlayerId, 2_000_000, 0, 0, "integration_test_seed");
        Assert(facilities.TryUpgradeFacility(FilmBoostPlayerId, "film_room", out _), "FacilityTip: Film Room upgrade to level 2");
        SeedXp(progression, FilmBoostPlayerId, seed);
        float boostMultiplier = facilities.GetProgressionXpMultiplier(FilmBoostPlayerId, MatchSource);
        progression.AddXp(FilmBoostPlayerId, baseXp, MatchSource, Guid.NewGuid().ToString());
        float boostXpTotal = progression.GetState(FilmBoostPlayerId).current_xp;

        Assert(boostMultiplier > baseMultiplier, "FacilityTip: an upgraded Film Room has a higher match multiplier");
        AssertApprox(seed + baseXp * baseMultiplier, baseXpTotal, "FacilityTip: control XP = seed + base x level-1 multiplier");
        AssertApprox(seed + baseXp * boostMultiplier, boostXpTotal, "FacilityTip: boosted XP = seed + base x level-2 multiplier");

        Assert(baseXpTotal < threshold && boostXpTotal >= threshold,
            $"FacilityTip: scenario sits on the gate (control {baseXpTotal:0.00} < {threshold} <= boosted {boostXpTotal:0.00})");
        Assert(facilities.GetMaxFacilityLevelForPlayerXp(FilmBoostPlayerId)
               > facilities.GetMaxFacilityLevelForPlayerXp(FilmBasePlayerId),
            "FacilityTip: the boosted player's facility cap is higher than the control's");
    }

    /// <summary>
    /// Coaches -> Progression -> Facilities. A hired coach raises win XP, so the same win can push the
    /// player past the next gate (and a higher facility cap). Firing the coach later changes future
    /// XP only; it must never undo XP already earned, the cap, or any facility level already bought.
    /// </summary>
    private static void Test_CoachBonus_TipsThresholdEarlier_AndFiringDoesNotUndoIt(
        ProgressionService progression, FacilitiesService facilities, EconomyService economy, List<Gate> gates)
    {
        const int baseXp = 20;
        const string teamId = "xp_gate_test_team";
        float threshold = gates[1].MinXp;
        int seed = (int)threshold - 21;
        if (seed < 0)
        {
            Assert(false, "CoachTip: the first raised gate is too low for this scenario (needs at least 21 XP)");
            return;
        }

        // Control: no coach.
        SeedXp(progression, NoCoachPlayerId, seed);
        progression.AddXp(NoCoachPlayerId, baseXp, MatchSource, Guid.NewGuid().ToString());
        float noCoachXp = progression.GetState(NoCoachPlayerId).current_xp;

        // Coached: hire an offensive coach, same XP path.
        economy.AddCurrency(CoachPlayerId, 10_000_000, 0, 0, "integration_test_seed");
        var offenceCoach = CoachesService.GetAvailableCoaches(CoachPlayerId).FirstOrDefault(c => c?.coach_type == "O");
        Assert(offenceCoach != null, "CoachTip: an offensive coach is available to hire");
        if (offenceCoach == null) return;

        Assert(CoachesService.TryHireCoach(teamId + "_coached", offenceCoach.coach_id, out _, CoachPlayerId),
            "CoachTip: hiring the offensive coach succeeds");
        float coachBonus = CoachesService.GetCoachXpBonusPercent(CoachPlayerId, MatchSource);
        Assert(coachBonus > 0f, $"CoachTip: the coach adds a positive win bonus ({coachBonus:0.0000})");

        float multiplier = facilities.GetProgressionXpMultiplier(CoachPlayerId, MatchSource);
        SeedXp(progression, CoachPlayerId, seed);
        progression.AddXp(CoachPlayerId, baseXp, MatchSource, Guid.NewGuid().ToString());
        float coachedXp = progression.GetState(CoachPlayerId).current_xp;

        AssertApprox(seed + baseXp * multiplier * (1f + coachBonus), coachedXp,
            "CoachTip: coached XP = seed + base x Facilities multiplier x (1 + coach bonus), Facilities applied first");
        Assert(noCoachXp < threshold && coachedXp >= threshold,
            $"CoachTip: scenario sits on the gate (no coach {noCoachXp:0.00} < {threshold} <= coached {coachedXp:0.00})");
        Assert(facilities.GetMaxFacilityLevelForPlayerXp(CoachPlayerId)
               > facilities.GetMaxFacilityLevelForPlayerXp(NoCoachPlayerId),
            "CoachTip: the coached player's facility cap is higher than the player without a coach");

        // Use the unlocked cap, then fire the coach.
        int capBeforeFiring = facilities.GetMaxFacilityLevelForPlayerXp(CoachPlayerId);
        int levelBeforeFiring = 1;
        while (levelBeforeFiring < capBeforeFiring
               && facilities.TryUpgradeFacility(CoachPlayerId, "film_room", out var up))
            levelBeforeFiring = up.level;
        AssertEqual(capBeforeFiring, levelBeforeFiring, "CoachTip: coached player upgrades Film Room up to the unlocked cap");
        float xpBeforeFiring = progression.GetState(CoachPlayerId).current_xp;

        Assert(CoachesService.FireCoach("O", CoachPlayerId), "CoachTip: firing the coach succeeds");
        AssertEqual(0f, CoachesService.GetCoachXpBonusPercent(CoachPlayerId, MatchSource), "CoachTip: bonus is 0 after firing");

        AssertApprox(xpBeforeFiring, progression.GetState(CoachPlayerId).current_xp,
            "CoachTip: firing the coach does not remove XP already earned");
        AssertEqual(levelBeforeFiring, facilities.GetFacilityProgress(CoachPlayerId, "film_room")?.level ?? -1,
            "CoachTip: firing the coach does not lower facility levels");
        AssertEqual(capBeforeFiring, facilities.GetMaxFacilityLevelForPlayerXp(CoachPlayerId),
            "CoachTip: firing the coach does not change the facility cap");

        float afterMultiplier = facilities.GetProgressionXpMultiplier(CoachPlayerId, MatchSource);
        progression.AddXp(CoachPlayerId, baseXp, MatchSource, Guid.NewGuid().ToString());
        AssertApprox(xpBeforeFiring + baseXp * afterMultiplier, progression.GetState(CoachPlayerId).current_xp,
            "CoachTip: after firing, a win is back to the Facilities-only rate");
    }

    // ---------------- Helpers ----------------

    private static void SeedXp(ProgressionService progression, string playerId, int xp)
    {
        progression.AddXp(playerId, xp, SeedSource, Guid.NewGuid().ToString());
    }

    private static List<Gate> LoadXpGates()
    {
        string path = Path.Combine(Application.streamingAssetsPath, "Facilities", "facilities_config.json");
        var gates = JObject.Parse(File.ReadAllText(path))["xp_upgrade_gates"] as JArray;
        if (gates == null) return new List<Gate>();

        return gates
            .Select(g => new Gate { MinXp = g.Value<float>("min_xp"), MaxLevel = g.Value<int>("max_level") })
            .OrderBy(g => g.MinXp)
            .ToList();
    }

    private static void WriteProgressionState(string path, string playerId, string tier, float xp)
    {
        File.WriteAllText(path,
            "{ \"player_id\": \"" + playerId + "\", \"current_tier\": \"" + tier + "\", \"current_xp\": " + xp + " }");
    }

    private static void WriteFacilityLevels(string playerId, int film, int weight, int rehab)
    {
        string path = FilePathResolver.GetFacilitiesPath(playerId, "player_facilities.json");
        string json =
            "{ \"schema_version\": \"1.0\", \"player_facilities\": [ { \"player_id\": \"" + playerId + "\", " +
            "\"facilities\": { " +
            "\"film_room\": { \"level\": " + film + " }, " +
            "\"weight_room\": { \"level\": " + weight + " }, " +
            "\"rehab_center\": { \"level\": " + rehab + " } } } ] }";
        File.WriteAllText(path, json);
    }

    private static void ResetAll(ProgressionService progression, FacilitiesService facilities, EconomyService economy)
    {
        foreach (string id in AllPlayerIds)
        {
            progression.ClearPlayerProgression(id);
            facilities.ResetFacilityState(id);
            CoachesService.ResetPlayerCoachState(id);
            economy.ResetWallet(id);
        }
    }

    private static ProgressionService GetOrCreateProgressionService()
    {
        if (ProgressionService.Instance != null) return ProgressionService.Instance;
        var service = new GameObject("FacilitiesXpGateIntegration_ProgressionSvc").AddComponent<ProgressionService>();
        ForceAwake(service);
        ForcePrivateMethod(service, "LoadProgressionConfig");
        return service;
    }

    private static void ForceAwake(MonoBehaviour target)
    {
        var method = target.GetType().GetMethod("Awake", BindingFlags.NonPublic | BindingFlags.Instance);
        try
        {
            method?.Invoke(target, null);
        }
        catch (TargetInvocationException ex) when (ex.InnerException is InvalidOperationException)
        {
            // DontDestroyOnLoad is invalid in edit-mode batch tests; singleton assignment already happened.
        }
    }

    private static void ForcePrivateMethod(object target, string methodName)
    {
        target.GetType().GetMethod(methodName, BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(target, null);
    }

    private static void Assert(bool condition, string name)
    {
        if (condition)
        {
            _passed++;
            Log($"PASS: {name}");
            return;
        }

        _failed++;
        Failures.Add(name);
        Log($"FAIL: {name}");
    }

    private static void AssertEqual<T>(T expected, T actual, string name)
    {
        bool equal = EqualityComparer<T>.Default.Equals(expected, actual);
        Assert(equal, equal ? name : $"{name} (expected {expected}, got {actual})");
    }

    private static void AssertApprox(float expected, float actual, string name)
    {
        bool equal = Mathf.Abs(expected - actual) <= XpTolerance;
        Assert(equal, equal ? name : $"{name} (expected {expected:0.000}, got {actual:0.000})");
    }

    private static void Log(string message)
    {
        Debug.Log($"[FacilitiesXpGateIntegrationTests] {message}");
    }
}
#endif
