"""The only bridge between the dashboard and the simulator engine. The UI never imports gos.

run(settings)    -> {"info", "summary", "aggregates", "validation", "rows"} or {"error": "..."}
compare(a, b)    -> {"a", "b", "diff"} or {"error": "..."}
DEFAULTS         -> page settings, taken from the engine's CONFIG
OPTIONS          -> choices for dropdowns (teams, player types, modes) and tier thresholds

Results are cached by settings and shared by every browser tab: treat them as read-only.
"""
import json
import statistics
import sys
import tempfile
import time
from collections import Counter
from functools import lru_cache
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))  # Simulator/, so `gos` imports from any cwd

from gos import engine  # noqa: E402
from gos.aggregate import aggregate  # noqa: E402
from gos.cli import git_commit  # noqa: E402
from gos.export import write_csv  # noqa: E402
from gos.schema import columns  # noqa: E402
from gos.validate import TIERS, tier_for, validate_batch  # noqa: E402

ROWS_MAX = 50       # rows go back to the page only up to this many players
VALIDATE_MAX = 100  # up to this, rows are built and every player is validated; above it, the first 50 are

DEFAULTS = {
    "seasons": 15, "players": 100, "seed": 42, "mode": "results",
    "ai_growth_rate": engine.CONFIG["ai_growth_rate"],
    "spend_policy": engine.CONFIG["spend_policy"],
    "saver_threshold": engine.CONFIG["saver_threshold"],
    "coins_per_game": engine.CONFIG["coins_per_game"],
    "coins_per_win": engine.CONFIG["coins_per_win"],
    "coins_placement": dict(engine.CONFIG["coins_placement"]),
    "player_team": engine.CONFIG["player_team"],
    "player_start_roster_tier": engine.CONFIG["player_start_roster_tier"],
}

OPTIONS = {
    "teams": [name for name, _ in engine.TEAMS],
    "spend_policies": list(engine.SPEND_POLICIES),
    "modes": ["results", "lump"],
    "tiers": [{"name": name, "min_xp": xp} for name, xp in TIERS],
}

# CSV columns in the contract order, so downloads match the CLI's files. rows key -> (schema table, file name)
TABLES = {"games": ("game_outcomes", "game_outcomes.csv"), "seasons": ("season_summary", "season_summary.csv"),
          "journey": ("player_journey", "player_journey.csv")}
COLUMNS = {key: columns(table) for key, (table, _) in TABLES.items()}



def csv_text(result, key):
    """One rows table as CSV text, written by the CLI's own writer so the files match."""
    with tempfile.TemporaryDirectory() as tmp:
        return write_csv(result["rows"][key], Path(tmp) / "t.csv", TABLES[key][0]).read_text()


# Settings that go to the engine as overrides; the rest (seasons, players, seed, mode) are run arguments.
ENGINE_KEYS = ("ai_growth_rate", "spend_policy", "saver_threshold", "coins_per_game", "coins_per_win",
               "coins_placement", "player_team", "player_start_roster_tier")


def _check(s):
    """Page-level ranges. Types and engine rules are checked by engine.settings()."""
    def whole(key, lo, hi=None):
        v = s[key]
        if isinstance(v, bool) or not isinstance(v, int) or v < lo or (hi is not None and v > hi):
            raise ValueError(f"{key} must be a whole number from {lo}" + (f" to {hi}" if hi is not None else " up"))
    whole("seasons", 1, 50)
    whole("players", 1, 500)
    whole("seed", 0)
    whole("player_start_roster_tier", 1, 5)
    for key in ("coins_per_game", "coins_per_win", "saver_threshold"):
        whole(key, 0)
    if not all(isinstance(v, int) and not isinstance(v, bool) and v >= 0 for v in s["coins_placement"].values()):
        raise ValueError("placement coins must be whole numbers, 0 or more")
    rate = s["ai_growth_rate"]
    if isinstance(rate, bool) or not isinstance(rate, (int, float)) or not 0 <= rate <= 0.5:
        raise ValueError("ai_growth_rate must be from 0 to 0.5")
    if s["mode"] not in OPTIONS["modes"]:
        raise ValueError(f"mode must be one of {OPTIONS['modes']}")
    if s["player_team"] not in OPTIONS["teams"]:
        raise ValueError(f"player_team must be one of the {len(OPTIONS['teams'])} teams")


def normalize(settings):
    """Defaults filled in, checked, and the engine overrides built. Raises ValueError with a readable message."""
    unknown = set(settings) - set(DEFAULTS)
    if unknown:
        raise ValueError(f"unknown setting(s): {', '.join(sorted(unknown))}")
    s = {**DEFAULTS, **settings}
    s["coins_placement"] = {int(k): v for k, v in s["coins_placement"].items()}  # JSON keys arrive as text
    _check(s)
    overrides = {k: s[k] for k in ENGINE_KEYS}
    overrides["ai_growth"] = "same_policy"
    overrides["ai_growth_rate"] = float(s["ai_growth_rate"])
    engine.settings(overrides)  # engine-side checks (spend_policy, types)
    return s, overrides


def run(settings):
    """Run the engine for one setup. Bad settings come back as {"error": message}."""
    try:
        s, _ = normalize(settings)
    except (ValueError, TypeError, AttributeError) as err:
        return {"error": str(err)}
    return _run_cached(json.dumps(s, sort_keys=True))


def compare(a, b):
    """Both setups plus B minus A for each summary number."""
    ra, rb = run(a), run(b)
    for name, r in (("A", ra), ("B", rb)):
        if "error" in r:
            return {"error": f"Setup {name}: {r['error']}"}
    diff = {k: rb["summary"][k] - ra["summary"][k] for k, v in ra["summary"].items()
            if isinstance(v, (int, float)) and not isinstance(v, bool) and rb["summary"][k] is not None and v is not None}
    return {"a": ra, "b": rb, "diff": diff}


@lru_cache(maxsize=16)
def _run_cached(key):
    s, overrides = normalize(json.loads(key))
    started = time.perf_counter()
    players, seasons, seed, mode = s["players"], s["seasons"], s["seed"], s["mode"]
    sim = engine.simulate(players, seasons, seed, mode, engine.MODEL_VERSION, overrides, rows=players <= VALIDATE_MAX)
    if players <= VALIDATE_MAX:
        rows = {"games": sim.games, "seasons": sim.standings, "journey": sim.journey}
        checked = players
    else:  # the first 50 runs draw the same numbers whatever the run count, so they stand in for the batch
        games, standings, journey = engine.run(ROWS_MAX, seasons, seed, mode, overrides=overrides)
        rows = {"games": games, "seasons": standings, "journey": journey}
        checked = ROWS_MAX
    errors = validate_batch(rows["games"], rows["seasons"], rows["journey"],
                            weeks_per_season=sim.c["weeks_per_season"], points_per_win=sim.c["points_per_win"])
    start = engine.simulate(1, 0, seed, mode, engine.MODEL_VERSION, overrides, rows=False)  # before season 1
    return {
        "info": {"settings": s, "model": engine.MODEL_VERSION, "commit": git_commit(), "teams": len(engine.TEAMS),
                 "weeks_per_season": sim.c["weeks_per_season"], "tiers": OPTIONS["tiers"],
                 "seconds": round(time.perf_counter() - started, 1)},
        "summary": _summary(sim.player_seasons, engine.strength(start.me, start.c)),
        "aggregates": aggregate(sim.player_seasons),
        "validation": {"passed": not errors, "errors": errors[:20], "error_count": len(errors), "players_checked": checked},
        "rows": rows if players <= ROWS_MAX else None,
    }


def _summary(player_seasons, start_strength):
    by_run = {}
    for r in player_seasons:
        by_run.setdefault(r["run"], []).append(r)
    finals = [rows[-1] for rows in by_run.values()]
    final_tiers = Counter(tier_for(r["xp"]) for r in finals)
    tier = max(final_tiers, key=lambda t: (final_tiers[t], [n for n, _ in TIERS].index(t)))  # most common, ties to higher
    reached = [next(r["season"] for r in rows if tier_for(r["xp"]) == tier) for rows in by_run.values()
               if tier_for(rows[-1]["xp"]) == tier]
    mean = statistics.fmean
    return {
        "win_rate": mean(r["win_rate"] for r in player_seasons),
        "final_tier": tier,
        "final_tier_share": final_tiers[tier] / len(finals),
        "tier_season": statistics.median_low(reached),
        "coins_earned": mean(r["coins_earned"] for r in finals),
        "end_wallet": mean(r["wallet"] for r in finals),
        "strength_start": start_strength,
        "strength_end": mean(r["strength"] for r in finals),
        "avg_finish": mean(r["placement"] for r in player_seasons),
        "players": len(finals),
    }
