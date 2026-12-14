"""Summary cards and the validation badge, as HTML in the Figma card style."""
import html

TIER_NAMES = {"rookie": "Rookie", "pro": "Pro", "all_star": "All Star", "legend": "Legend"}


def coins(v):
    """2.70M, 470K, 9,500."""
    a = abs(v)
    return f"{v / 1e6:.2f}M" if a >= 1e6 else f"{v / 1e3:.0f}K" if a >= 1e5 else f"{v:,.0f}"


def card(label, value, sub="", cls=""):
    return (f'<div class="card {cls}"><div class="label">{html.escape(label)}</div>'
            f'<div class="value">{html.escape(value)}</div><div class="sub">{html.escape(sub)}</div></div>')


def validation_card(v, label="Validation"):
    if v["passed"]:
        sub = "All checks passed" if v["players_checked"] else ""
        return card(label, "Pass", sub, "pass")
    return card(label, "Fail", f"{v['error_count']} problem{'s' if v['error_count'] != 1 else ''}, see below", "fail")


def checked_note(r):
    v, n = r["validation"], r["summary"]["players"]
    return "" if v["players_checked"] == n else f" · first {v['players_checked']} of {n} players checked"


def single(r):
    """Six cards for one run."""
    s, info = r["summary"], r["info"]
    n = s["players"]
    games = info["settings"]["seasons"] * info["weeks_per_season"]
    win_sub = f"{round(s['win_rate'] * games)} / {games} games" if n == 1 else f"Mean of {n} players"
    tier_sub = f"First reached: S{s['tier_season']}" + ("" if n == 1 else f" · {s['final_tier_share']:.0%} of players")
    v = validation_card(r["validation"])
    if r["validation"]["passed"] and checked_note(r):
        v = card("Validation", "Pass", "Checks passed" + checked_note(r), "pass")
    return '<div class="cards">' + "".join([
        card("Win rate", f"{s['win_rate']:.1%}", win_sub),
        card("Final tier", TIER_NAMES[s["final_tier"]], tier_sub),
        card("Coins earned", coins(s["coins_earned"]), f"Wallet {s['end_wallet']:,.0f}"),
        card("Team strength", f"{s['strength_start']:.1f} → {s['strength_end']:.1f}", "Starting → final strength"),
        card("Average finish", f"{s['avg_finish']:.1f} / {info['teams']}", f"1 = best · {info['teams']} = worst"),
        v,
    ]) + "</div>"


def problems(r):
    """Validation problems as plain text lines, empty when the run passed."""
    v = r["validation"]
    more = v["error_count"] - len(v["errors"])
    return v["errors"] + ([f"... and {more} more"] if more > 0 else [])
