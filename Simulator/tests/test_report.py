import json

import pytest

pytest.importorskip("matplotlib")

from gos.cli import main as run_sim  # noqa: E402
from gos.report import main as report  # noqa: E402


def test_report_builds_for_one_folder(tmp_path):
    out = tmp_path / "out"
    assert run_sim(["--runs", "2", "--seasons", "2", "--no-json", "--out", str(out)]) == 0
    assert report([str(out)]) == 0
    assert (out / "report.png").stat().st_size > 10_000


def test_report_compares_two_folders(tmp_path):
    a, b = tmp_path / "a", tmp_path / "b"
    run_sim(["--runs", "2", "--seasons", "2", "--no-json", "--out", str(a)])
    run_sim(["--runs", "2", "--seasons", "2", "--mode", "lump", "--no-json", "--out", str(b)])
    assert report([str(a), "--compare", str(b)]) == 0


def test_report_fails_on_a_broken_batch(tmp_path):
    out = tmp_path / "out"
    run_sim(["--runs", "1", "--seasons", "1", "--no-json", "--out", str(out)])
    p = out / "game_outcomes.csv"
    lines = p.read_text().splitlines()
    lines.pop()  # drop one row so a match has 1 row
    p.write_text("\n".join(lines) + "\n")
    assert report([str(out)]) == 1


def test_run_info_and_report_carry_the_commit(tmp_path):
    from gos.cli import git_commit
    from gos.report import load, run_line
    out = tmp_path / "out"
    run_sim(["--runs", "2", "--seasons", "1", "--no-json", "--out", str(out)])
    commit = json.loads((out / "run_info.json").read_text())["commit"]
    assert commit == git_commit() and commit
    assert f"commit {commit}" in run_line(load(out))


def test_journey_band_is_ordered_and_flat_for_one_run():
    from gos.report import journey_series
    many = [{"run": r, "season": 1, "week": w, "v": r * w} for r in range(1, 9) for w in (1, 2)]
    _, mean, lo, hi = journey_series(many, "v")
    assert all(a <= m <= b for a, m, b in zip(lo, mean, hi)) and lo != hi
    _, mean, lo, hi = journey_series([r for r in many if r["run"] == 3], "v")
    assert lo == mean == hi


def test_report_builds_for_a_single_run(tmp_path):
    out = tmp_path / "out"
    run_sim(["--runs", "1", "--seasons", "2", "--no-json", "--out", str(out)])
    assert report([str(out)]) == 0


def test_folders_are_labelled_by_their_settings(tmp_path):
    from gos.report import load
    a, b = tmp_path / "a", tmp_path / "b"
    run_sim(["--runs", "1", "--seasons", "1", "--no-json", "--out", str(a)])
    run_sim(["--runs", "1", "--seasons", "1", "--no-json", "--out", str(b), "--set", "ai_growth=none",
             "--set", "ai_tiers=[1,2,3,4,5]", "--set", "spend_policy=saver"])
    assert load(a)["label"] == "results v0.4, AI 10%, tier 2"
    assert load(b)["label"] == "results v0.4, AI none, tiers 1-5, saver"
    info = json.loads((a / "run_info.json").read_text())
    del info["settings"]  # a folder from before settings were recorded
    (a / "run_info.json").write_text(json.dumps(info))
    assert load(a)["label"] == "results v0.4"


def test_label_flag_names_each_folder(tmp_path, monkeypatch):
    import gos.report as rep
    a, b = tmp_path / "a", tmp_path / "b"
    run_sim(["--runs", "1", "--seasons", "1", "--no-json", "--out", str(a)])
    run_sim(["--runs", "1", "--seasons", "1", "--no-json", "--out", str(b)])
    seen = {}
    monkeypatch.setattr(rep, "build", lambda ds, path, show=False: seen.setdefault("labels", [d["label"] for d in ds]))
    assert report([str(a), "--compare", str(b), "--label", "new", "--label", "old"]) == 0
    assert seen["labels"] == ["new", "old"]
    with pytest.raises(SystemExit):
        report([str(a), "--label", "x", "--label", "y"])
