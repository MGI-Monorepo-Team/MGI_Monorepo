"""Season aggregates (task 5): built without rows, and equal to what the full rows say."""
import csv

import pytest

from gos import engine
from gos.aggregate import METRICS, aggregate, player_seasons_from_rows
from gos.cli import main as run_sim


def test_aggregates_match_the_full_rows():
    games, _, journey = engine.run(6, 3, seed=9)
    from_rows = aggregate(player_seasons_from_rows(games, journey))
    no_rows = engine.run_aggregates(6, 3, seed=9)
    assert [r["season"] for r in no_rows] == [1, 2, 3] and all(r["runs"] == 6 for r in no_rows)
    for a, b in zip(no_rows, from_rows):
        for key, value in a.items():
            # rows hold strength rounded to 2 and XP cut to 2 decimals
            assert value == pytest.approx(b[key], abs=0.01), key


def test_no_rows_builds_no_rows_but_the_same_seasons():
    sim = engine.simulate(2, 2, 9, "results", engine.MODEL_VERSION, None, rows=False)
    assert sim.games == sim.standings == sim.journey == []
    full = engine.simulate(2, 2, 9, "results", engine.MODEL_VERSION, None, rows=True)
    assert sim.player_seasons == full.player_seasons


def test_band_is_ordered_and_single_run_is_flat():
    for row in engine.run_aggregates(8, 2, seed=4):
        for m in METRICS:
            assert row[f"{m}_p10"] <= row[f"{m}_mean"] <= row[f"{m}_p90"]
    one = engine.run_aggregates(1, 1, seed=4)[0]
    assert one["xp_p10"] == one["xp_mean"] == one["xp_p90"]


def test_cli_no_rows_writes_only_aggregates(tmp_path):
    out = tmp_path / "out"
    assert run_sim(["--runs", "3", "--seasons", "2", "--no-rows", "--out", str(out)]) == 0
    assert sorted(p.name for p in out.iterdir()) == ["run_info.json", "season_aggregates.csv"]
    rows = list(csv.DictReader((out / "season_aggregates.csv").open()))
    assert [r["season"] for r in rows] == ["1", "2"] and rows[0]["runs"] == "3"


def test_aggregates_from_rows_read_back_from_csv(tmp_path):
    from gos.export import read_csv, write_csv
    games, _, journey = engine.run(4, 2, seed=9)
    g = read_csv(write_csv(games, tmp_path / "g.csv", "game_outcomes"), "game_outcomes")
    j = read_csv(write_csv(journey, tmp_path / "j.csv", "player_journey"), "player_journey")
    assert len(player_seasons_from_rows(g, j)) == 4 * 2
    assert aggregate(player_seasons_from_rows(g, j)) == aggregate(player_seasons_from_rows(games, journey))
