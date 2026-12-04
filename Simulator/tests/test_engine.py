"""End to end: the real engine's output must pass every contract check."""
import copy
import random

import pytest

from gos import engine
from gos.cli import main
from gos.validate import validate_batch

WEEKS = engine.CONFIG["weeks_per_season"]


@pytest.fixture(scope="module")
def results_run():
    return engine.run(runs=3, seasons=4, seed=7, mode="results")


def test_engine_output_passes_validation(results_run):
    games, seasons, journey = results_run
    assert validate_batch(games, seasons, journey, weeks_per_season=WEEKS) == []


def test_lump_mode_passes_validation():
    games, seasons, journey = engine.run(runs=2, seasons=3, seed=7, mode="lump")
    assert validate_batch(games, seasons, journey, weeks_per_season=WEEKS) == []


def test_row_counts(results_run):
    games, seasons, journey = results_run
    teams = len(engine.TEAMS)
    assert len(games) == 3 * 4 * teams * WEEKS      # runs x seasons x teams x weeks
    assert len(seasons) == 3 * 4 * teams
    assert len(journey) == 3 * 4 * WEEKS


def test_same_seed_gives_identical_output():
    assert engine.run(1, 2, seed=11) == engine.run(1, 2, seed=11)


def test_coin_rewards_do_not_shift_match_results():
    """Each job has its own random stream: more coins buys different packs, but the match
    draws stay put. Week 1 of each run (before any spending) is identical, and so is every
    game the player is not in. Later player games may differ: a stronger team is a real effect.
    AI growth is off here: with it on, AI teams earn coins too, which is also a real effect."""
    player = engine.CONFIG["player_team"].lower()

    def results(overrides=None):
        games, _, _ = engine.run(2, 3, seed=11, model="0.4", overrides={"ai_growth": "none", **(overrides or {})})
        return [(g["match_id"], g["team_id"], g["result"], g["points_for"]) for g in games
                if (g["season_id"].endswith("S01") and g["week"] == 1) or player not in (g["team_id"], g["opponent_id"])]

    assert results() == results({"coins_per_win": engine.CONFIG["coins_per_win"] * 3})


def test_override_changes_coins_paid():
    _, _, journey = engine.run(1, 1, seed=3, overrides={"coins_per_game": 7000, "coins_per_win": 0})
    assert {r["coins_earned"] for r in journey} == {7000}


def test_overrides_accept_json_style_placement_keys():
    assert engine.settings({"coins_placement": {"1": 5}})["coins_placement"] == {1: 5}


@pytest.mark.parametrize("overrides, message", [
    ({"coins_per_wins": 1}, "unknown setting 'coins_per_wins'"),
    ({"coins_per_win": "lots"}, "must be int"),
    ({"coins_per_win": True}, "must be int"),
])
def test_bad_overrides_are_rejected(overrides, message):
    with pytest.raises(ValueError, match=message):
        engine.run(1, 1, seed=3, overrides=overrides)


def test_run_never_changes_module_config():
    before = copy.deepcopy(engine.CONFIG)
    engine.run(1, 1, seed=3, overrides={"coins_per_win": 1, "coins_placement": {1: 9}})
    assert engine.CONFIG == before


def test_different_seed_gives_different_output():
    assert engine.run(1, 2, seed=11)[0] != engine.run(1, 2, seed=12)[0]


def test_lump_mode_pays_no_result_coins():
    _, _, journey = engine.run(1, 2, seed=3, mode="lump")
    assert all(r["coins_earned"] == 0 for r in journey)


def _team(tier=3, coaches=None):
    return {"roster": {s: tier for s in engine.OFFENCE_SLOTS + engine.DEFENCE_SLOTS},
            "coaches": coaches or {}, "facilities": {f: 0 for f in engine.FACILITIES}}


def test_facilities_do_not_change_match_strength():
    """Prof. Easley, Oct 22: leave facilities out of match strength for now."""
    team = _team()
    before = engine.strength(team)
    team["facilities"] = {f: 5 for f in engine.FACILITIES}
    assert engine.strength(team) == pytest.approx(before)


def test_coach_bonus_follows_contract_v1():
    """round(avg of the 4 role stats x 5), as in CoachData.cs."""
    rec = {"coach_id": "c1", "coach_name": "Test", "coach_type": "O",
           "passing_efficiency": 4, "rush": 6, "red_zone_conversion": 5, "play_variation": 5}
    coach = engine.coach_from_record(rec)
    assert (coach["rating"], coach["bonus"]) == (5.0, 25)   # Jashwant's write-up example


def test_coach_catalog_bonus_range():
    pool = engine.coach_pool()
    assert len(pool) == 499
    for ctype, hi in (("O", 30), ("D", 30), ("ST", 26)):
        bonuses = [c["bonus"] for c in pool if c["type"] == ctype]
        assert (min(bonuses), max(bonuses)) == (5, hi)


def test_empty_coach_slot_counts_as_zero():
    assert engine.strength(_team(coaches={})) == pytest.approx(engine.strength(_team()))


def test_coach_bonus_scales_its_unit():
    o30 = {"name": "x", "type": "O", "rating": 6.0, "bonus": 30}
    base = engine.unit(_team()["roster"], engine.OFFENCE_SLOTS)
    gained = engine.strength(_team(coaches={"O": o30})) - engine.strength(_team())
    assert gained == pytest.approx(engine.CONFIG["w_offence"] * base * 0.30)


def test_xp_order_facility_first_then_coach_no_floor():
    """ProgressionService.ApplyXpBonuses: facility multiplier, then coach bonus, max(1, xp), no floor."""
    assert engine.apply_xp_bonuses(15, 1.0) == 15
    assert engine.apply_xp_bonuses(15, 1.2) == pytest.approx(18.0)
    assert engine.apply_xp_bonuses(15, 1.2, 0.0808) == pytest.approx(15 * 1.2 * 1.0808)
    assert engine.apply_xp_bonuses(0.5, 1.1) == 1.0          # minimum of 1


def test_coach_xp_bonus_rules():
    o = {"type": "O", "rating": 1.0}
    d = {"type": "D", "rating": 1.0}
    assert engine.coach_win_bonus({}) == 0
    assert engine.coach_win_bonus({"O": o}) == pytest.approx(0.0304)
    assert engine.coach_win_bonus({"O": o, "D": d}) == pytest.approx(0.0808)   # with O+D synergy


def test_player_starts_with_the_agreed_setup():
    games, _, _ = engine.run(1, 1, seed=1)
    row = next(g for g in games if g["is_player_team"])
    assert (row["offence_coach"], row["defence_coach"], row["special_teams_coach"]) == (
        "Aldo Donelli", "Ed Khayat", "Aaron Kromer")
    assert row["coach_bonus_applied_percent"] == 15.0


def test_default_model_is_v04():
    assert engine.run(1, 1, seed=5) == engine.run(1, 1, seed=5, model="0.4")


def test_unknown_model_is_rejected():
    for retired in ("0.1", "0.2", "0.3"):
        with pytest.raises(ValueError, match="unknown model"):
            engine.run(1, 1, seed=5, model=retired)


def test_cli_writes_files(tmp_path, capsys):
    assert main(["--runs", "1", "--seasons", "1", "--out", str(tmp_path)]) == 0
    assert (tmp_path / "game_outcomes.csv").exists()
    assert "OK:" in capsys.readouterr().out


# ---------------------------------------------------------------- PR #94 XP rules
def test_xp_amounts_come_from_progression_json():
    assert (engine.XP["played"], engine.XP["win"], engine.XP["loss"], engine.XP["training"]) == (5, 10, 2, 2)
    assert engine.XP["season"] == {1: 50, 2: 30, 3: 15}


def test_training_xp_uses_the_weight_room():
    # level 2: strength 0.08 + conditioning 0.04 + fatigue resistance 0.03 (facilities_config.json)
    assert engine.training_xp_multiplier({"weight_room": 2, "film_room": 5, "rehab_center": 0}) == pytest.approx(1.15)


def test_tiers_and_facilities_come_from_config():
    assert engine.TIERS == (("rookie", 0), ("pro", 50), ("all_star", 100), ("legend", 150))
    assert engine.TIER_GATES == {"rookie": 2, "pro": 3, "all_star": 4, "legend": 5}
    assert [cost for cost, _ in engine.FACILITIES["weight_room"]] == [12000, 30000, 65000, 120000, 250000]


def test_tied_teams_share_the_better_placement():
    """SeasonStandings.PlacementOf: 1, 2, 2, 4."""
    rec = {0: {"w": 8}, 1: {"w": 6}, 2: {"w": 6}, 3: {"w": 2}}
    assert [engine.shared_placement(rec, i) for i in rec] == [1, 2, 2, 4]


# ---------------------------------------------------------------- v0.4 team growth
def test_hire_cost_matches_coaches_service():
    assert engine.hire_cost({"salary": 1}) == 19231
    assert engine.hire_cost({"salary": 15}) == 288462


def test_starter_collection_gives_the_v03_starter_roster():
    owned = engine.starter_collection("Hellion", 2)
    roster = engine.lineup_tiers(engine.lineup(owned))
    assert sum(owned.values()) == 14
    assert roster["qb"] == 1 and all(roster[s] == 2 for s in roster if s != "qb")


def test_lineup_takes_the_best_owned_card_per_position():
    owned = engine.starter_collection("Hellion", 2)
    better = next(u for u, c in engine.CARDS.items() if c["position5"] == "OL" and c["cardTier"] == 5)
    owned[better] += 1
    roster = engine.lineup_tiers(engine.lineup(owned))
    assert sorted(roster[s] for s in ("ol1", "ol2", "ol3")) == [2, 2, 5]


def test_v04_passes_validation_and_the_player_team_grows():
    games, seasons, journey = engine.run(runs=2, seasons=5, seed=7, model="0.4")
    assert validate_batch(games, seasons, journey, weeks_per_season=WEEKS) == []
    first = next(r["team_strength"] for r in journey if r["run"] == 1)
    last = [r["team_strength"] for r in journey if r["run"] == 1][-1]
    assert last > first
    assert any("pack:" in r["upgrades_bought"] for r in journey)


def test_csv_total_xp_never_rounds_up_into_the_next_tier():
    assert engine.floor_xp(149.996) == 149.99
    assert engine.floor_xp(0.29) == 0.29 and engine.floor_xp(1.15) == 1.15


def test_v04_still_buys_facilities():
    _, _, journey = engine.run(runs=3, seasons=5, seed=7, model="0.4")
    end = [r for r in journey if r["season"] == 5 and r["week"] == WEEKS]
    assert all(r["weight_room"] + r["film_room"] + r["rehab_center"] > 0 for r in end)


def test_replacing_a_hired_coach_refunds_half_its_cost():
    assert engine.fire_refund({"paid": 19231}) == 9616   # Mathf.RoundToInt(9615.5), round half to even
    assert engine.fire_refund({"name": "starter"}) == 0  # starters were never paid
    assert engine.tier_of(149.996) == "all_star"


def test_a_duplicate_card_fills_only_one_slot():
    owned = engine.Counter({next(u for u, c in engine.CARDS.items() if c["position5"] == "OL" and c["cardTier"] == 5): 3})
    roster = engine.lineup_tiers(engine.lineup(owned))
    assert sorted(roster[s] for s in ("ol1", "ol2", "ol3")) == [0, 0, 5]


# ---------------------------------------------------------------- task 7: AI growth
def _ai_strength(seasons, season):
    rows = [r["team_strength"] for r in seasons if not r["is_player_team"] and r["season_id"].endswith(f"S{season:02d}")]
    return sum(rows) / len(rows)


def test_default_ai_setup_is_same_policy_at_a_tenth_from_tier_2():
    assert (engine.CONFIG["ai_growth"], engine.CONFIG["ai_growth_rate"], engine.CONFIG["ai_tiers"]) == ("same_policy", 0.1, [2])
    assert engine.run(2, 2, seed=7) == engine.run(2, 2, seed=7, overrides={
        "ai_growth": "same_policy", "ai_growth_rate": 0.1, "ai_tiers": [2]})


PHASE_1_AI = {"ai_growth": "none", "ai_tiers": [1, 2, 3, 4, 5]}


def _outcome_hash(overrides):
    """Hash of what a run decides: results, scores, strengths, placements, XP, wallets, purchases."""
    import hashlib, json
    games, seasons, journey = engine.run(2, 2, seed=7, overrides=overrides)
    key = ([(g["match_id"], g["team_id"], g["result"], g["points_for"], g["points_against"], g["team_strength"]) for g in games],
           [(r["season_id"], r["team_id"], r["placement"], r["team_strength"]) for r in seasons],
           [(r["season_id"], r["week"], r["total_xp"], r["wallet"], r["upgrades_bought"]) for r in journey])
    return hashlib.sha256(json.dumps(key).encode()).hexdigest()


def test_phase_1_ai_setup_still_reproduces_the_old_default():
    """The default before the AI setup change (static AI, random tiers 1 to 5), pinned from
    commit b14550c. If this fails, the old behaviour changed, not just the default."""
    assert _outcome_hash(PHASE_1_AI) == "4f044312d26663257fab1fdf4894969c9295d00ba0dcbd971af97fb7da319f45"


def test_ai_growth_same_policy_raises_ai_strength():
    _, seasons, _ = engine.run(4, 5, seed=7, overrides={"ai_growth": "same_policy"})
    assert validate_batch(*engine.run(2, 2, seed=7, overrides={"ai_growth": "same_policy"}), weeks_per_season=WEEKS) == []
    assert _ai_strength(seasons, 5) > _ai_strength(seasons, 1)
    _, static, _ = engine.run(4, 5, seed=7, overrides={"ai_growth": "none"})
    assert _ai_strength(static, 5) == pytest.approx(_ai_strength(static, 1))


def test_unknown_ai_growth_is_rejected():
    with pytest.raises(ValueError, match="unknown ai_growth"):
        engine.run(1, 1, seed=7, overrides={"ai_growth": "fast"})


def test_roster_collection_keeps_the_dealt_tiers():
    roster = {s: (1 if s == "qb" else 1 + i % 5) for i, s in enumerate(engine.OFFENCE_SLOTS + engine.DEFENCE_SLOTS)}
    owned = engine.roster_collection("Droid", roster)
    assert sum(owned.values()) == len(roster)
    assert all(engine.CARDS[u]["team"] == "Droid" for u in owned)
    got = engine.lineup_tiers(engine.lineup(owned))
    for pos in set(engine.SLOT_POS.values()):
        slots = [sl for sl in roster if engine.SLOT_POS[sl] == pos]
        assert sorted(got[sl] for sl in slots) == sorted(roster[sl] for sl in slots)


# ---------------------------------------------------------------- AI growth rate and catch_up
def test_new_ai_settings_at_their_defaults_change_nothing():
    defaults = {"ai_growth": "same_policy", "ai_growth_rate": 0.1, "ai_tiers": [2],
                "ai_catch_up_gap": 10.0, "ai_catch_up_boost": 2.0}
    assert engine.run(2, 2, seed=7, overrides=defaults) == engine.run(2, 2, seed=7)


def test_growth_rate_zero_keeps_ai_as_dealt_and_higher_rate_grows_faster():
    _, none, _ = engine.run(3, 4, seed=7, overrides={"ai_growth": "none"})
    _, zero, _ = engine.run(3, 4, seed=7, overrides={"ai_growth": "same_policy", "ai_growth_rate": 0})
    assert _ai_strength(zero, 4) == pytest.approx(_ai_strength(none, 4))  # no coins, nothing bought
    _, one, _ = engine.run(3, 4, seed=7, overrides={"ai_growth": "same_policy", "ai_growth_rate": 1.0})
    _, three, _ = engine.run(3, 4, seed=7, overrides={"ai_growth": "same_policy", "ai_growth_rate": 3.0})
    assert _ai_strength(three, 1) > _ai_strength(one, 1)


def test_catch_up_is_same_policy_when_nobody_is_far_enough_behind():
    far = {"ai_growth": "catch_up", "ai_catch_up_gap": 1e9, "ai_catch_up_boost": 5.0}
    assert engine.run(2, 3, seed=7, overrides=far) == engine.run(2, 3, seed=7, overrides={"ai_growth": "same_policy"})


def test_catch_up_boost_for_everyone_equals_a_scaled_growth_rate():
    everyone = {"ai_growth": "catch_up", "ai_catch_up_gap": -1e9, "ai_catch_up_boost": 2.0, "ai_growth_rate": 1.5}
    scaled = {"ai_growth": "same_policy", "ai_growth_rate": 3.0}
    assert engine.run(2, 3, seed=7, overrides=everyone) == engine.run(2, 3, seed=7, overrides=scaled)


def test_ai_coin_scale_applies_the_boost_only_past_the_gap():
    me, weak, close = _team(tier=4), _team(tier=2), _team(tier=4)
    cfg = engine.settings({"ai_growth": "catch_up", "ai_growth_rate": 0.5, "ai_catch_up_gap": 10.0, "ai_catch_up_boost": 4.0})
    assert engine.strength(me, cfg) - engine.strength(weak, cfg) > 10
    assert engine.ai_coin_scale(cfg, me, weak) == 2.0      # 0.5 x 4
    assert engine.ai_coin_scale(cfg, me, close) == 0.5     # level with the player: rate only
    same = engine.settings({"ai_growth": "same_policy", "ai_growth_rate": 0.5})
    assert engine.ai_coin_scale(same, me, weak) == 0.5     # no boost outside catch_up


@pytest.mark.parametrize("key", ["ai_growth_rate", "ai_catch_up_boost"])
def test_negative_ai_multipliers_are_rejected(key):
    with pytest.raises(ValueError, match="must be 0 or more"):
        engine.settings({key: -1.0})


# ---------------------------------------------------------------- task 8: player types
def _spender(coins):
    """A rookie team with the starter roster and coaches, no Facilities, and `coins`."""
    team = {"facilities": {f: 0 for f in engine.FACILITIES}, "roster": {},
            "coaches": {t: engine.coach_by_name(n) for t, n in engine.CONFIG["player_start_coaches"].items()}}
    state = {"coins": coins, "xp": 0.0, "owned": engine.starter_collection("Hellion", 2)}
    return team, state


def _spend(policy, coins, **settings):
    team, state = _spender(coins)
    cfg = engine.settings({"spend_policy": policy, **settings})
    bought, _ = engine.SPEND_POLICIES[policy](random.Random(1), state, team, engine.coach_pool(), cfg)
    return bought, state["coins"]


def test_greedy_is_the_default_spend_policy():
    assert engine.CONFIG["spend_policy"] == "greedy"
    assert engine.run(2, 2, seed=7, overrides={"spend_policy": "greedy"}) == engine.run(2, 2, seed=7)


def test_saver_spends_only_above_its_threshold():
    bought, left = _spend("saver", 8000, saver_threshold=10000)
    assert bought == [] and left == 8000                       # at or under the threshold: nothing
    bought, left = _spend("saver", 12500, saver_threshold=10000)
    assert bought == ["pack:gold_pack"] and left == 10500      # only the 2,500 above it is spent
    greedy, _ = _spend("greedy", 12500)
    assert "film_room:1" in greedy                             # greedy spends down into Facilities


def test_facilities_first_buys_the_facility_before_a_pack():
    greedy, _ = _spend("greedy", 8000)
    assert greedy == ["pack:gold_pack"]                        # 6,000 left, the 8,000 Film Room is out of reach
    first, left = _spend("facilities_first", 8000)
    assert first == ["film_room:1"] and left == 0


@pytest.mark.parametrize("overrides, message", [
    ({"spend_policy": "yolo"}, "unknown spend_policy"),
    ({"saver_threshold": -1}, "must be 0 or more"),
])
def test_bad_spend_settings_are_rejected(overrides, message):
    with pytest.raises(ValueError, match=message):
        engine.settings(overrides)


# ---------------------------------------------------------------- task 9: card identity in the lineup
def test_lineup_gives_card_ids_and_tiers_follow_from_them():
    owned = engine.starter_collection("Hellion", 2)
    cards = engine.lineup(owned)
    placed = [u for u in cards.values() if u]
    assert len(placed) == len(set(placed)) and all(owned[u] for u in placed)
    assert all(engine.CARDS[u]["position5"] == engine.SLOT_POS[s] for s, u in cards.items() if u)
    assert engine.lineup_tiers(cards) == {s: engine.CARDS[u]["cardTier"] if u else 0 for s, u in cards.items()}


def test_season_end_rows_carry_the_lineup_cards():
    games, seasons, journey = engine.run(2, 2, seed=7)
    assert validate_batch(games, seasons, journey, weeks_per_season=WEEKS) == []
    ends = [r for r in journey if r["week"] == WEEKS]
    assert ends and all(len(r["lineup_cards"].split()) == len(engine.OFFENCE_SLOTS + engine.DEFENCE_SLOTS) for r in ends)
    assert all("lineup_cards" not in r for r in journey if r["week"] != WEEKS)
