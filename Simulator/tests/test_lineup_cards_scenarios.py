"""Card identity cases from tests/scenarios/lineup_cards_scenarios.json (phase 2 task 9 and 11).

Checks the card facts against the catalog, then that engine.lineup places the expected card in every slot,
engine.lineup_text writes the expected journey value, and the validator accepts or rejects each lineup_cards case.
"""
import json
from collections import Counter
from pathlib import Path

import pytest

from gos import engine
from gos.validate import check_journey

DOC = json.loads((Path(__file__).parent / "scenarios" / "lineup_cards_scenarios.json").read_text(encoding="utf-8"))
SCENARIOS, CASES = DOC["scenarios"], DOC["validator_cases"]


def _owned(s):
    owned = Counter()
    for o in s["input"]["owned_cards"]:
        owned[o["card_uid"]] += o["quantity"]
    return owned


@pytest.mark.parametrize("s", SCENARIOS, ids=[s["scenario_id"] for s in SCENARIOS])
def test_card_facts_match_the_catalog(s):
    for o in s["input"]["owned_cards"]:
        c = engine.CARDS[o["card_uid"]]
        assert (c["name"], c["team"], c["position5"], c["cardTier"]) == (o["name"], o["team"], o["position"], o["tier"])


def test_slot_order_is_the_engine_slot_order():
    assert [r["slot"] for r in DOC["constants"]["slot_order"]] == engine.OFFENCE_SLOTS + engine.DEFENCE_SLOTS


@pytest.mark.parametrize("s", SCENARIOS, ids=[s["scenario_id"] for s in SCENARIOS])
def test_engine_places_the_expected_card_in_every_slot(s):
    owned = _owned(s)
    cards = engine.lineup(owned)
    assert cards == {r["slot"]: r["card_uid"] for r in s["expected"]["lineup"]}
    assert engine.lineup_text(cards) == s["expected"]["lineup_cards"]
    assert sorted(set(owned) - set(cards.values())) == sorted(s["expected"]["benched"])


@pytest.mark.parametrize("case", CASES, ids=[c["case_id"] for c in CASES])
def test_validator_checks_repeated_cards(case, journey):
    journey[0]["lineup_cards"] = case["lineup_cards"]
    errors = [e for e in check_journey(journey) if "lineup slot" in e]
    assert (errors == []) == case["valid"]
    assert errors == [f"run {journey[0]['run']} S{journey[0]['season']} W{journey[0]['week']}: card {u} is in more than one lineup slot"
                      for u in case["repeated_cards"]]
