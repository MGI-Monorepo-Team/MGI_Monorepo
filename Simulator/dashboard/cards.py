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


def _signed(v, fmt):
    return format(v, "+" + fmt).replace("-", "−")


def compare(res):
    """Six A / B cards with B minus A, three per row as in the Figma compare frame."""
    a, b, d = res["a"]["summary"], res["b"]["summary"], res["diff"]
    teams = res["a"]["info"]["teams"]
    ta, tb = a["tier_season"], b["tier_season"]
    tier_sub = (f"Both reached in season {ta}" if a["final_tier"] == b["final_tier"] and ta == tb
                else f"A: season {ta} · B: season {tb}")
    va, vb = res["a"]["validation"], res["b"]["validation"]
    ok = va["passed"] and vb["passed"]
    return '<div class="cards three">' + "".join([
        card("Win rate · A / B", f"{a['win_rate']:.1%} / {b['win_rate']:.1%}",
             f"B − A: {_signed(d['win_rate'] * 100, '.1f')} percentage points"),
        card("Final tier · A / B", f"{TIER_NAMES[a['final_tier']]} / {TIER_NAMES[b['final_tier']]}", tier_sub),
        card("Coins earned · A / B", f"{coins(a['coins_earned'])} / {coins(b['coins_earned'])}",
             f"B − A: {_signed(d['coins_earned'], ',.0f')} coins"),
        card("End strength · A / B", f"{a['strength_end']:.1f} / {b['strength_end']:.1f}",
             f"B − A: {_signed(d['strength_end'], '.1f')} strength"),
        card("Avg finish · A / B", f"{a['avg_finish']:.1f} / {b['avg_finish']:.1f}",
             f"B − A: {_signed(d['avg_finish'], '.1f')} places · lower is better · of {teams}"),
        card("Validation · A / B", f"{'Pass' if va['passed'] else 'Fail'} / {'Pass' if vb['passed'] else 'Fail'}",
             f"End wallet B − A: {_signed(d['end_wallet'], ',.0f')}", "pass" if ok else "fail"),
    ]) + "</div>"
