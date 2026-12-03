"""Season standings with ties, from tests/scenarios/standings_scenarios.json.

Rule (PR #94, SeasonStandings.PlacementOf): rank by points, then wins. A team's placement is one more than
the number of teams strictly ahead of it, so teams level on both share the better placement (1, 2, 2, 4).
Points are wins x 2. There is no point differential or team_id step. The C# tests are meant to read the same file.

This file checks the JSON three ways: the file is internally consistent, a small reference model written from the
rule reproduces every placement, and the Python engine's shared_placement() and season reward agree with it.
"""
import json
import random
from pathlib import Path

import pytest

from gos import engine
from gos.config_loader import load_repository_config

SCENARIO_FILE = Path(__file__).parent / "scenarios" / "standings_scenarios.json"
DOC = json.loads(SCENARIO_FILE.read_text(encoding="utf-8"))
CONST = DOC["constants"]
SCENARIOS = DOC["scenarios"]
IDS = [s["scenario_id"] for s in SCENARIOS]
LEVEL_ZERO = {"weight_room": 0, "film_room": 0, "rehab_center": 0}
REWARDS = {row["placement"]: row["xp"] for row in CONST["season_xp_rewards"]}


def _by_id(sid):
    return next(s for s in SCENARIOS if s["scenario_id"] == sid)


def _placements(teams):
    """Reference model, written from the rule: 1 + teams strictly ahead on points, then wins."""
    def ahead(a, b):
        return a["points"] > b["points"] or (a["points"] == b["points"] and a["wins"] > b["wins"])
    return {t["team_id"]: 1 + sum(1 for o in teams if o is not t and ahead(o, t)) for t in teams}


def _expected(s):
    return {row["team_id"]: row for row in s["expected"]["standings"]}


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_schema_shape(s):
    """Structure a C# reader relies on: ids, versions, named fields, the same teams in input and expected."""
    assert s["schema_version"] == DOC["schema_version"]
    assert len(set(IDS)) == len(IDS)
    assert {"input", "expected"} <= set(s)
    teams = s["input"]["teams"]
    assert len({t["team_id"] for t in teams}) == len(teams)
    for t in teams:
        assert set(t) == {"team_id", "is_player", "wins", "losses", "points", "point_diff"}
    assert [r["team_id"] for r in s["expected"]["standings"]] == [t["team_id"] for t in teams]
    for row in s["expected"]["standings"]:
        assert set(row) == {"team_id", "placement", "season_xp"}


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_input_is_a_complete_season(s):
    """Points are wins x 2, every game has one winner, and the league's point differential nets to zero."""
    inp = s["input"]
    teams = inp["teams"]
    for t in teams:
        assert t["points"] == t["wins"] * CONST["points_per_win"]
        assert t["wins"] + t["losses"] == inp["games_per_team"]
    assert sum(t["wins"] for t in teams) == sum(t["losses"] for t in teams)
    assert sum(t["point_diff"] for t in teams) == 0
    assert CONST["draws_possible"] is False and CONST["points_per_loss"] == 0
    assert sum(1 for t in teams if t["is_player"]) == 1


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_placements_match_reference_rule(s):
    got = _placements(s["input"]["teams"])
    assert got == {tid: row["placement"] for tid, row in _expected(s).items()}


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_engine_shared_placement_matches(s):
    """The Python engine's shared_placement (the model of SeasonStandings.PlacementOf) agrees with the file."""
    teams = s["input"]["teams"]
    rec = {i: {"w": t["wins"]} for i, t in enumerate(teams)}
    exp = _expected(s)
    for i, t in enumerate(teams):
        assert engine.shared_placement(rec, i) == exp[t["team_id"]]["placement"]


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_season_xp_matches_rewards(s):
    """1st 50, 2nd 30, 3rd 15, nothing below. Tied teams get the reward of the shared placement."""
    for row in s["expected"]["standings"]:
        assert row["season_xp"] == REWARDS.get(row["placement"], 0)
        # with every facility at level 0 the engine's reward is exactly the base amount
        base = engine.XP["season"].get(row["placement"], 0)
        assert engine.apply_xp_bonuses(base, engine.match_xp_multiplier(LEVEL_ZERO)) == row["season_xp"]


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_storage_order_does_not_change_placement(s):
    """The PR #94 bug: the player's team is stored last and used to lose every tie."""
    teams = s["input"]["teams"]
    base = _placements(teams)
    rng = random.Random(7)
    for order in (list(reversed(teams)), teams[1:] + teams[:1], rng.sample(teams, len(teams))):
        assert _placements(order) == base
        rec = {i: {"w": t["wins"]} for i, t in enumerate(order)}
        assert {t["team_id"]: engine.shared_placement(rec, i) for i, t in enumerate(order)} == base


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_point_differential_and_team_id_never_break_a_tie(s):
    """Changing point_diff or renaming a team changes no placement."""
    teams = s["input"]["teams"]
    base = _placements(teams)
    flipped = [dict(t, point_diff=-t["point_diff"]) for t in teams]
    assert _placements(flipped) == base
    renamed = [dict(t, team_id=f"z{len(teams) - i}") for i, t in enumerate(teams)]
    assert sorted(_placements(renamed).values()) == sorted(base.values())


def test_named_patterns_from_the_design_notes():
    """The cases the team asked for, spelled out."""
    def places(sid):
        return [row["placement"] for row in _by_id(sid)["expected"]["standings"]]
    assert places("T1") == [1, 2, 2, 4]                      # two-way tie for 2nd
    assert places("T2") == [1, 1, 1, 4]                      # three-way tie for 1st
    t3 = {r["team_id"]: r for r in _by_id("T3")["expected"]["standings"]}
    assert t3["Creature"]["placement"] == t3["Hellion"]["placement"] == 3
    assert t3["Creature"]["season_xp"] == t3["Hellion"]["season_xp"] == 15      # tie at 3rd, both get 15 XP


def test_tied_for_first_leaves_no_second_place():
    assert [r["placement"] for r in _by_id("T4")["expected"]["standings"]] == [1, 1, 3, 4]
    assert [r["placement"] for r in _by_id("T7")["expected"]["standings"]] == [1, 1, 3, 4, 4, 6, 7, 7]


def test_player_level_with_the_leader_gets_first_place():
    """T6: the player (stored last) is level with the leader and is paid the 1st-place reward."""
    t6 = {r["team_id"]: r for r in _by_id("T6")["expected"]["standings"]}
    assert t6["Hellion"]["placement"] == 1 and t6["Hellion"]["season_xp"] == REWARDS[1]
    assert _by_id("T6")["input"]["teams"][-1]["is_player"] is True


def test_tied_teams_have_different_point_diffs_in_the_file():
    """Guards the scenarios: where teams tie, point_diff and team_id order must not already agree with the placement."""
    for sid in ("T1", "T3"):
        s = _by_id(sid)
        exp = _expected(s)
        tied = [t for t in s["input"]["teams"] if sum(1 for r in exp.values() if r["placement"] == exp[t["team_id"]]["placement"]) > 1]
        assert len({t["point_diff"] for t in tied}) == len(tied)
    t1 = {t["team_id"]: t for t in _by_id("T1")["input"]["teams"]}
    # Hellion is ahead on point_diff, Elemental is first by team_id: no tie-break could separate them the same way
    assert t1["Hellion"]["point_diff"] > t1["Elemental"]["point_diff"] and "Elemental" < "Hellion"


def test_reward_constants_match_the_live_progression_config():
    """The JSON's reward table equals progression.json, so a changed reward breaks this test, not the game silently."""
    rules = load_repository_config().progression["xp_reward_rules"]["season_rewards"]
    assert REWARDS == {1: rules["1st"], 2: rules["2nd"], 3: rules["3rd"]}
    assert REWARDS == engine.XP["season"]
