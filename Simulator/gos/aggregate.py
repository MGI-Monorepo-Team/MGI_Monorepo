"""Per-season mean, p10 and p90 of the player's results across runs.

Built from one small summary per player season (engine.simulate records them), so a
500 run, 15 season batch never needs its ~1.2 million game rows in memory.
"""
import csv
import statistics
from collections import defaultdict
from pathlib import Path

METRICS = ("win_rate", "strength", "xp", "wallet", "placement")


def band(values):
    """mean, p10, p90. With one run the band is just that value."""
    if len(values) == 1:
        return values[0], values[0], values[0]
    deciles = statistics.quantiles(values, n=10, method="inclusive")
    return statistics.fmean(values), deciles[0], deciles[-1]


def aggregate(player_seasons):
    """One row per season: runs, then <metric>_mean, <metric>_p10, <metric>_p90 for each metric."""
    by_season = defaultdict(list)
    for row in player_seasons:
        by_season[row["season"]].append(row)
    out = []
    for season in sorted(by_season):
        rows = by_season[season]
        row = {"season": season, "runs": len(rows)}
        for m in METRICS:
            row[f"{m}_mean"], row[f"{m}_p10"], row[f"{m}_p90"] = band([r[m] for r in rows])
        out.append(row)
    return out


def player_seasons_from_rows(games, journey):
    """The same per-season summaries, rebuilt from full output rows (game and journey tables).
    XP and strength are the rounded values the rows hold."""
    played = defaultdict(lambda: [0, 0])  # season_id -> [wins, games]
    for g in games:
        if g["is_player_team"]:
            played[g["season_id"]][0] += g["result"] == "W"
            played[g["season_id"]][1] += 1
    out = []
    for r in journey:
        if r.get("placement") is not None:  # the season-end row (CSV rows hold None on other weeks)
            wins, n = played[r["season_id"]]
            out.append({"run": r["run"], "season": r["season"], "win_rate": wins / n,
                        "strength": r["team_strength"], "xp": r["total_xp"], "wallet": r["wallet"],
                        "placement": r["placement"]})
    return out


def write_aggregates_csv(rows, path):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    with path.open("w", newline="") as f:
        writer = csv.DictWriter(f, fieldnames=list(rows[0]) if rows else ["season", "runs"])
        writer.writeheader()
        writer.writerows({k: round(v, 4) if isinstance(v, float) else v for k, v in r.items()} for r in rows)
    return path
