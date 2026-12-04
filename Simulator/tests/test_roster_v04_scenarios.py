"""Roster cases for model v0.4, from tests/scenarios/roster_v04_scenarios.json.

Given the cards a player owns, which of the 14 slots get filled and what strength results.
Rules: each slot gets the best owned card for its position, filled in slot order qb, rb, ol1-3, r1-2, dl1-3, db1-2, s1-2.
A card fills one slot only (duplicates pay XP and do not count as a second copy). A slot with no owned card for its position
is tier 0. Only tier 1 QBs exist. Strength is the v0.3 formula: unit = average tier x 20, times the coach bonus.

This file checks the JSON three ways: the card facts match the real catalog, a small reference model written from the
rules reproduces every expected slot and strength, and the Python engine (starter_collection, lineup, strength) agrees.
The C# tests are meant to read the same file.
"""
import json
from collections import Counter
from pathlib import Path

import pytest

from gos import engine

SCENARIO_FILE = Path(__file__).parent / "scenarios" / "roster_v04_scenarios.json"
COACH_FILE = Path(__file__).parent / "scenarios" / "coach_scenarios.json"
DOC = json.loads(SCENARIO_FILE.read_text(encoding="utf-8"))
CONST = DOC["constants"]
SCENARIOS = DOC["scenarios"]
IDS = [s["scenario_id"] for s in SCENARIOS]
SLOT_ORDER = [(row["slot"], row["position"]) for row in CONST["slot_order"]]
TOL_STRENGTH, TOL_UNIT = CONST["tolerance_strength"], CONST["tolerance_unit"]
LEVEL_ZERO = {"weight_room": 0, "film_room": 0, "rehab_center": 0}

def _by_id(sid):
    return next(s for s in SCENARIOS if s["scenario_id"] == sid)


def _reference_slots(owned):
    """Written from the rules: distinct cards only, best first, into the slots in order. Returns {slot: tier}."""
    by_pos = {}
    for o in owned:
        by_pos.setdefault(o["position"], []).append(o["tier"])
    for tiers in by_pos.values():
        tiers.sort(reverse=True)
    return {slot: (by_pos[pos].pop(0) if by_pos.get(pos) else 0) for slot, pos in SLOT_ORDER}


def _strength(tier, bonus):
    unit = lambda slots: sum(tier[s] for s in slots) / len(slots) * CONST["tier_scale"]
    o, d, st = unit(CONST["offence_slots"]), unit(CONST["defence_slots"]), unit(list(tier))
    return (CONST["weight_offence"] * o * (1 + bonus["O"] / 100) + CONST["weight_defence"] * d * (1 + bonus["D"] / 100)
            + CONST["weight_special_teams"] * st * (1 + bonus["ST"] / 100)), {"O": o, "D": d, "ST": st}


def _bonus(s):
    return {row["role"]: row["bonus_pct"] for row in s["input"]["coach_bonus_pct"]}


def _engine_roster(s):
    owned = Counter()
    for o in s["input"]["owned_cards"]:
        owned[o["card_uid"]] += o["quantity"]
    return engine.lineup_tiers(engine.lineup(owned))


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_schema_shape(s):
    """Structure a C# reader relies on: ids, versions, 14 slots in order, 3 coach roles, named card fields."""
    assert s["schema_version"] == DOC["schema_version"]
    assert len(set(IDS)) == len(IDS)
    assert {"input", "expected"} <= set(s)
    assert [(r["slot"], r["position"]) for r in s["expected"]["slots"]] == SLOT_ORDER
    assert [r["role"] for r in s["input"]["coach_bonus_pct"]] == ["O", "D", "ST"]
    assert [r["unit"] for r in s["expected"]["unit_ratings"]] == ["O", "D", "ST"]
    uids = [o["card_uid"] for o in s["input"]["owned_cards"]]
    assert len(set(uids)) == len(uids), "each owned card appears once, with a quantity"
    for o in s["input"]["owned_cards"]:
        assert set(o) == {"card_uid", "name", "team", "position", "tier", "quantity"} and o["quantity"] >= 1


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_cards_match_the_real_catalog(s):
    """Every owned card's name, team, position and tier is the catalog's."""
    for o in s["input"]["owned_cards"]:
        c = engine.CARDS[o["card_uid"]]
        assert (c["name"], c["team"], c["position5"], c["cardTier"]) == (o["name"], o["team"], o["position"], o["tier"])


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_slots_match_the_rules(s):
    """Reference model from the written rules reproduces the expected slots, filled flags and counts."""
    got = _reference_slots(s["input"]["owned_cards"])
    exp = s["expected"]
    assert got == {r["slot"]: r["tier"] for r in exp["slots"]}
    assert all(r["filled"] == (r["tier"] > 0) for r in exp["slots"])
    assert exp["slots_filled"] == sum(1 for r in exp["slots"] if r["filled"])
    assert exp["distinct_cards_not_placed"] == len(s["input"]["owned_cards"]) - exp["slots_filled"]


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_unit_ratings_and_strength(s):
    tier = {r["slot"]: r["tier"] for r in s["expected"]["slots"]}
    strength, units = _strength(tier, _bonus(s))
    for row in s["expected"]["unit_ratings"]:
        assert units[row["unit"]] == pytest.approx(row["rating"], abs=TOL_UNIT)
    assert strength == pytest.approx(s["expected"]["strength"], abs=TOL_STRENGTH)


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_engine_lineup_matches(s):
    """engine.lineup (the v0.4 lineup) gives the expected tier in every slot."""
    got = _engine_roster(s)
    assert got == {r["slot"]: r["tier"] for r in s["expected"]["slots"]}


@pytest.mark.parametrize("s", SCENARIOS, ids=IDS)
def test_engine_strength_matches(s):
    """engine.strength on the engine's lineup, with the scenario's coach bonuses and no facilities."""
    team = {"roster": _engine_roster(s), "facilities": dict(LEVEL_ZERO),
            "coaches": {role: {"bonus": b} for role, b in _bonus(s).items()}}
    assert engine.strength(team) == pytest.approx(s["expected"]["strength"], abs=TOL_STRENGTH)


def test_engine_strength_matches_the_file_when_the_roster_is_given_directly():
    """Same strength check without lineup(): feed the expected slots straight to the engine, so a failure here is in
    strength() and not in lineup()."""
    for s in SCENARIOS:
        team = {"roster": {r["slot"]: r["tier"] for r in s["expected"]["slots"]}, "facilities": dict(LEVEL_ZERO),
                "coaches": {role: {"bonus": b} for role, b in _bonus(s).items()}}
        assert engine.strength(team) == pytest.approx(s["expected"]["strength"], abs=TOL_STRENGTH), s["scenario_id"]


def test_starter_scenario_is_the_engine_starter_collection():
    """R1 owns exactly the cards engine.starter_collection gives the player team (Hellion, tier 2, tier 1 QB)."""
    s = _by_id("R1")
    owned = Counter({o["card_uid"]: o["quantity"] for o in s["input"]["owned_cards"]})
    assert owned == engine.starter_collection("Hellion", engine.CONFIG["player_start_roster_tier"])
    assert sum(owned.values()) == 14 and s["expected"]["slots_filled"] == 14


def test_starter_scenario_is_the_same_team_as_coach_scenario_s1():
    """R1 with the starter coaches has the strength coach scenario S1 states."""
    s1 = next(x for x in json.loads(COACH_FILE.read_text(encoding="utf-8"))["scenarios"] if x["scenario_id"] == "S1")
    assert _by_id("R1")["expected"]["strength"] == pytest.approx(s1["expected"]["strength"], abs=TOL_STRENGTH)
    s1_tiers = {r["slot"]: r["tier"] for r in s1["input"]["roster"]}
    assert s1_tiers == {r["slot"]: r["tier"] for r in _by_id("R1")["expected"]["slots"]}


def test_empty_collection_has_no_strength():
    exp = _by_id("R2")["expected"]
    assert exp["slots_filled"] == 0 and exp["strength"] == 0.0
    assert all(not r["filled"] and r["tier"] == 0 for r in exp["slots"])


def test_best_card_goes_to_the_first_slot_of_its_position():
    """R4: OL 5, 4, 3 (tier 2 benched); R 5, 3; RB takes the tier 4 card; slots follow slot order."""
    tiers = {r["slot"]: r["tier"] for r in _by_id("R4")["expected"]["slots"]}
    assert [tiers["ol1"], tiers["ol2"], tiers["ol3"]] == [5, 4, 3]
    assert [tiers["r1"], tiers["r2"]] == [5, 3]
    assert tiers["rb"] == 4
    assert [tiers["dl1"], tiers["dl2"], tiers["dl3"]] == [3, 2, 2]
    assert [tiers["db1"], tiers["db2"]] == [5, 1]
    assert [tiers["s1"], tiers["s2"]] == [4, 0]
    assert _by_id("R4")["expected"]["distinct_cards_not_placed"] == 3


def test_duplicates_do_not_fill_a_second_slot_in_the_file():
    """R5 as written: OL 5, 3, 2 and DB 4, 0 even though quantities are 2 and 3."""
    s = _by_id("R5")
    tiers = {r["slot"]: r["tier"] for r in s["expected"]["slots"]}
    assert [tiers["ol1"], tiers["ol2"], tiers["ol3"]] == [5, 3, 2]
    assert [tiers["db1"], tiers["db2"]] == [4, 0]
    assert [o["quantity"] for o in s["input"]["owned_cards"] if o["position"] in ("OL", "DB")][:1] == [2]
    assert s.get("note")


def test_only_tier_one_qbs_exist():
    """Catalog fact behind R6: every QB card is tier 1, so the QB slot can never be above tier 1."""
    assert {c["cardTier"] for c in engine.CARDS.values() if c["position5"] == "QB"} == {1}
    tiers = {r["slot"]: r["tier"] for r in _by_id("R6")["expected"]["slots"]}
    assert tiers["qb"] == 1 and _by_id("R6")["expected"]["distinct_cards_not_placed"] == 1


def test_best_roster_is_the_catalog_maximum():
    """R7: tier 5 is the highest non-QB tier in the catalog, and the coach bonuses are the catalog maximum per role."""
    top = {pos: max(c["cardTier"] for c in engine.CARDS.values() if c["position5"] == pos)
           for pos in {p for _, p in SLOT_ORDER}}
    s = _by_id("R7")
    for r in s["expected"]["slots"]:
        assert r["tier"] == top[r["position"]]
    pool = engine.coach_pool()
    best = {role: max(c["bonus"] for c in pool if c["type"] == role) for role in ("O", "D", "ST")}
    assert best == {"O": 30, "D": 30, "ST": 26}
    assert _bonus(s) == best


def test_slot_order_matches_the_engine():
    assert [s for s, _ in SLOT_ORDER] == engine.OFFENCE_SLOTS + engine.DEFENCE_SLOTS
    assert dict(SLOT_ORDER) == engine.SLOT_POS
