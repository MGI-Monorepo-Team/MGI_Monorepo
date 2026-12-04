
import argparse
import json
import subprocess
import sys
from pathlib import Path

from gos import SCHEMA_VERSION, engine
from gos.aggregate import write_aggregates_csv
from gos.config_loader import REPO_ROOT
from gos.export import ValidationError, export_batch


def main(argv=None):
    ap = argparse.ArgumentParser(prog="gos", description="Game Outcome Simulator")
    ap.add_argument("--runs", type=int, default=1, help="number of simulated players")
    ap.add_argument("--seasons", type=int, default=15, help="seasons per player")
    ap.add_argument("--seed", type=int, default=42, help="same seed gives the same output")
    ap.add_argument("--mode", choices=["results", "lump"], default="results",
                    help="results = coins from game results, lump = 1,200,000 at start")
    ap.add_argument("--model", choices=engine.MODELS, default=engine.MODEL_VERSION,
                    help="0.4 = team growth (packs, coach hiring); 0.2 and 0.3 were retired in phase 2")
    ap.add_argument("--out", default="out", help="output folder")
    ap.add_argument("--no-json", action="store_true", help="skip the JSON file (it gets large for big runs)")
    ap.add_argument("--no-rows", action="store_true",
                    help="skip game, season and journey rows (and their export); write only "
                         "season_aggregates.csv with mean, p10 and p90 per season. For big batches.")
    ap.add_argument("--set", action="append", default=[], metavar="KEY=VALUE",
                    help="override a setting, value as JSON, e.g. --set coins_per_win=20000 (repeatable)")
    args = ap.parse_args(argv)

    overrides = {}
    for item in args.set:
        key, sep, raw = item.partition("=")
        if not sep:
            ap.error(f"--set expects KEY=VALUE, got {item!r}")
        try:
            overrides[key.strip()] = json.loads(raw)
        except json.JSONDecodeError:
            overrides[key.strip()] = raw  # plain text, e.g. --set player_team=Droid
    try:
        cfg = engine.settings(overrides)
    except ValueError as err:
        ap.error(str(err))

    if args.no_rows:
        aggs = engine.run_aggregates(args.runs, args.seasons, args.seed, args.mode, args.model, overrides)
        files = [write_aggregates_csv(aggs, Path(args.out) / "season_aggregates.csv")]
        summary = f"OK:{len(aggs)} season aggregate rows over {args.runs} runs (no full rows built)"
    else:
        files, summary = _export_rows(args, overrides, cfg)
        if files is None:
            return 1
    # Run settings for the report, kept out of the CSVs so the v0.2 contract is unchanged
    info = {"schema_version": SCHEMA_VERSION, "model_version": args.model, "seed": args.seed,
            "mode": args.mode, "runs": args.runs, "seasons": args.seasons, "commit": git_commit(),
            "settings": {k: cfg[k] for k in LABEL_SETTINGS}}  # what the report labels the folder by
    if overrides:
        info["overrides"] = overrides
    info_path = Path(args.out) / "run_info.json"
    info_path.write_text(json.dumps(info, indent=2) + "\n")
    files.append(info_path)
    print(summary)
    for f in files:
        print(f"  wrote {f}")
    return 0


def git_commit():
    """Short commit of the code that made this output, "-dirty" if tracked files were changed,
    "unknown" outside git."""
    def git(*cmd):
        return subprocess.run(["git", *cmd], cwd=REPO_ROOT, capture_output=True, text=True,
                              timeout=10, check=True).stdout.strip()
    try:
        sha = git("rev-parse", "--short", "HEAD")
        return sha + ("-dirty" if git("status", "--porcelain", "--untracked-files=no") else "")
    except (OSError, subprocess.SubprocessError):
        return "unknown"


LABEL_SETTINGS = ("ai_growth", "ai_growth_rate", "ai_tiers", "spend_policy")


def _export_rows(args, overrides, cfg):
    """Full rows: simulate, validate, write CSV (and JSON). Returns (files, summary), or
    (None, None) when validation fails and nothing was written."""
    games, seasons, journey = engine.run(args.runs, args.seasons, args.seed, args.mode, args.model, overrides)
    try:
        files = export_batch(args.out, games, seasons, journey,
                             weeks_per_season=cfg["weeks_per_season"],
                             points_per_win=cfg["points_per_win"],
                             write_json=not args.no_json)
    except ValidationError as err:
        print(f"Validation failed, nothing written ({len(err.errors)} problems):", file=sys.stderr)
        for e in err.errors[:20]:
            print(f"  - {e}", file=sys.stderr)
        return None, None
    return files, f"OK:{len(games)} game rows, {len(seasons)} season rows, {len(journey)} journey rows"


if __name__ == "__main__":
    sys.exit(main())
