import json

import pytest

from gos import SCHEMA_VERSION
from gos.cli import main as run_sim
from gos.engine import MODEL_VERSION


def test_cli_records_seed_and_versions(tmp_path):
    out = tmp_path / "out"
    assert run_sim(["--runs", "1", "--seasons", "1", "--seed", "7", "--no-json", "--out", str(out)]) == 0
    info = json.loads((out / "run_info.json").read_text())
    assert info.pop("commit")  # short SHA, "-dirty" or "unknown"; checked in test_report
    assert info == {"schema_version": SCHEMA_VERSION, "model_version": MODEL_VERSION, "seed": 7,
                    "mode": "results", "runs": 1, "seasons": 1,
                    "settings": {"ai_growth": "same_policy", "ai_growth_rate": 0.1, "ai_tiers": [2], "spend_policy": "greedy"}}


def test_cli_set_overrides_a_setting_and_records_it(tmp_path):
    out = tmp_path / "out"
    assert run_sim(["--runs", "1", "--seasons", "1", "--no-json", "--out", str(out),
                    "--set", "coins_per_game=7000", "--set", "coins_per_win=0"]) == 0
    assert json.loads((out / "run_info.json").read_text())["overrides"] == {"coins_per_game": 7000, "coins_per_win": 0}


def test_cli_rejects_unknown_setting(tmp_path, capsys):
    with pytest.raises(SystemExit):
        run_sim(["--out", str(tmp_path), "--set", "nope=1"])
    assert "unknown setting 'nope'" in capsys.readouterr().err
