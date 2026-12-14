"""dashboard/runner.py: same numbers as the CLI, rows only for small runs, readable errors, compare."""
import pytest

from dashboard import runner
from gos import engine
from gos.cli import main as run_sim
from gos.export import read_csv

SMALL = {"players": 3, "seasons": 2, "seed": 7}


def _plain(rows):
    return [{k: v for k, v in r.items() if v is not None} for r in rows]


def test_same_seed_gives_the_cli_numbers(tmp_path):
    out = tmp_path / "out"
    assert run_sim(["--runs", "3", "--seasons", "2", "--seed", "7", "--no-json", "--out", str(out)]) == 0
    r = runner.run(SMALL)
    assert r["rows"]["games"] == read_csv(out / "game_outcomes.csv", "game_outcomes")
    assert r["rows"]["seasons"] == read_csv(out / "season_summary.csv", "season_summary")
    assert _plain(r["rows"]["journey"]) == _plain(read_csv(out / "player_journey.csv", "player_journey"))
    assert r["aggregates"] == engine.run_aggregates(3, 2, seed=7)
    assert r["validation"] == {"passed": True, "errors": [], "error_count": 0, "players_checked": 3}


def test_summary_adds_up_from_the_rows():
    r = runner.run({"players": 1, "seasons": 3, "seed": 7})
    journey, s = r["rows"]["journey"], r["summary"]
    assert s["coins_earned"] == sum(j["coins_earned"] + (j.get("season_bonus_coins") or 0) for j in journey)
    assert s["end_wallet"] == journey[-1]["wallet"]
    assert s["final_tier"] == journey[-1]["tier"]
    assert s["strength_end"] == pytest.approx(journey[-1]["team_strength"], abs=0.01)
    assert s["strength_start"] < s["strength_end"]
    mine = [g for g in r["rows"]["games"] if g["is_player_team"]]
    assert s["win_rate"] == pytest.approx(sum(g["result"] == "W" for g in mine) / len(mine))


def test_no_rows_above_50_players():
    r = runner.run({"players": 51, "seasons": 1})
    assert r["rows"] is None and r["aggregates"][0]["runs"] == 51
    assert r["validation"]["players_checked"] == 51 and r["validation"]["passed"]
    assert runner.run({"players": 50, "seasons": 1})["rows"] is not None


def test_big_runs_validate_the_first_50_players():
    r = runner.run({"players": 101, "seasons": 1})
    assert r["rows"] is None and r["validation"]["players_checked"] == 50 and r["validation"]["passed"]


@pytest.mark.parametrize("bad, message", [
    ({"players": 0}, "players must be"),
    ({"seasons": 51}, "seasons must be"),
    ({"ai_growth_rate": 0.9}, "ai_growth_rate must be"),
    ({"coins_per_win": -1}, "coins_per_win must be"),
    ({"player_team": "Nope"}, "player_team must be"),
    ({"spend_policy": "yolo"}, "unknown spend_policy"),
    ({"mode": "fast"}, "mode must be"),
    ({"seed": "abc"}, "seed must be"),
    ({"coach_tier": 3}, "unknown setting"),
])
def test_bad_settings_come_back_as_errors(bad, message):
    r = runner.run(bad)
    assert set(r) == {"error"} and message in r["error"]


def test_compare_gives_b_minus_a():
    a, b = dict(SMALL), {**SMALL, "coins_per_win": 20000}
    c = runner.compare(a, b)
    assert c["a"] == runner.run(a) and c["b"] == runner.run(b)
    assert c["diff"]["coins_earned"] == c["b"]["summary"]["coins_earned"] - c["a"]["summary"]["coins_earned"] > 0
    assert "final_tier" not in c["diff"]
    assert runner.compare(a, {"players": 0}) == {"error": "Setup B: players must be a whole number from 1 to 500"}


def test_defaults_follow_the_engine_config():
    assert runner.DEFAULTS["coins_per_win"] == engine.CONFIG["coins_per_win"]
    assert runner.DEFAULTS["ai_growth_rate"] == engine.CONFIG["ai_growth_rate"]
    assert set(runner.OPTIONS["teams"]) == {name for name, _ in engine.TEAMS}


def test_csv_downloads_match_the_cli_files(tmp_path):
    out = tmp_path / "out"
    run_sim(["--runs", "3", "--seasons", "2", "--seed", "7", "--no-json", "--out", str(out)])
    r = runner.run(SMALL)
    for key, (_, filename) in runner.TABLES.items():
        assert runner.csv_text(r, key) == (out / filename).read_text(), key
