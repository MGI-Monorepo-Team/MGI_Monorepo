"""Overview charts (Plotly) built from runner aggregates: one line per setup, mean with a 10th to 90th
percentile band when there is more than one player."""
import math

import plotly.graph_objects as go

from style import AMBER, BLUE, GRID, INK, MUTED, TIER_LINE

TIER_LABELS = {"pro": "Pro", "all_star": "All Star", "legend": "Legend"}

# key: (title, metric, y-axis format, extra layout)
CHARTS = {
    "strength": ("Team strength", "strength", ".1f", {}),
    "win_rate": ("Win rate by season", "win_rate", ".0%", {"yaxis": {"range": [0, 1.02], "tickformat": ".0%"}}),
    "xp": ("XP and tier progression", "xp", ",.0f", {"yaxis": {"type": "log"}}),
    "wallet": ("Wallet after spending", "wallet", ",.0f", {}),
    "placement": ("Average placement", "placement", ".1f", {}),
}


def _rgba(hex_color, alpha):
    h = hex_color.lstrip("#")
    return f"rgba({int(h[0:2], 16)}, {int(h[2:4], 16)}, {int(h[4:6], 16)}, {alpha})"


def setups(result, compare):
    """[(name, run result, color, dash)] for one run or a compare result."""
    if compare:
        return [("A", result["a"], BLUE, "solid"), ("B", result["b"], AMBER, "dash")]
    return [("", result, BLUE, "solid")]


def subtitle(key, runs):
    """One short line under the chart title, as in the Figma frames."""
    first = runs[0][1]
    s = first["info"]["settings"]
    if len(runs) == 2:
        same = s["seed"] == runs[1][1]["info"]["settings"]["seed"]
        who = "Blue A · Amber B" + (" · same seed" if same else "")
    else:
        who = f"One run · {s['seasons']} seasons" if s["players"] == 1 else f"{s['players']} players · 10th to 90th pct band"
    if key == "xp":
        return "Log scale · tier lines at " + " / ".join(f"{t['min_xp']:g}" for t in first["info"]["tiers"]
                                                          if t["min_xp"] > 0) + " XP"
    return who + {"wallet": " · season end", "placement": " · 1 = best"}.get(key, "")


def figure(key, runs):
    _, metric, fmt, extra = CHARTS[key]
    fig = go.Figure()
    for name, r, color, dash in runs:
        agg = r["aggregates"]
        xs = [row["season"] for row in agg]
        many = r["summary"]["players"] > 1
        label = f"Setup {name}" if name else ("Mean" if many else "One run")
        if many:  # band first, so the line draws on top
            fig.add_trace(go.Scatter(x=xs + xs[::-1], y=[row[f"{metric}_p90"] for row in agg] +
                                     [row[f"{metric}_p10"] for row in agg][::-1],
                                     fill="toself", fillcolor=_rgba(color, 0.13), line={"width": 0},
                                     hoverinfo="skip", showlegend=False, name=f"{label} band"))
        fig.add_trace(go.Scatter(
            x=xs, y=[row[f"{metric}_mean"] for row in agg], mode="lines" if len(xs) > 1 else "markers", name=label,
            line={"color": color, "width": 2.2, "dash": dash},
            customdata=[[row[f"{metric}_p10"], row[f"{metric}_p90"]] for row in agg] if many else None,
            hovertemplate=(f"Season %{{x}}<br>{label}: %{{y:{fmt}}}"
                           + (f"<br>10th to 90th: %{{customdata[0]:{fmt}}} to %{{customdata[1]:{fmt}}}" if many else "")
                           + "<extra></extra>")))
    first = runs[0][1]
    if key == "xp":
        for t in first["info"]["tiers"]:
            if t["min_xp"] > 0:
                name = TIER_LABELS.get(t["name"], t["name"])
                fig.add_hline(y=t["min_xp"], line={"color": TIER_LINE, "width": 1}, opacity=0.7)
                # annotations on a log axis take log10 positions
                fig.add_annotation(x=0, xref="paper", y=math.log10(t["min_xp"]), yref="y", text=name, showarrow=False,
                                   xanchor="left", yanchor="bottom", font={"size": 9, "color": TIER_LINE})
    if key == "placement":
        teams = first["info"]["teams"]
        extra = {"yaxis": {"range": [teams + 0.5, 0.5], "tickvals": [1, 4, 8, 12, teams]}}  # 1 at the top
    seasons = first["info"]["settings"]["seasons"]
    fig.update_layout(
        height=230, margin={"l": 8, "r": 8, "t": 6, "b": 8}, paper_bgcolor="white", plot_bgcolor="white",
        font={"size": 11, "color": INK}, showlegend=len(runs) > 1, hovermode="x unified" if len(runs) > 1 else "closest",
        legend={"orientation": "h", "y": 1.02, "yanchor": "bottom", "x": 0, "font": {"size": 10}},
        xaxis={"title": {"text": "Season", "font": {"size": 10, "color": MUTED}}, "gridcolor": GRID, "zeroline": False,
               "range": [0.8, seasons + 0.2] if seasons > 1 else [0.5, 1.5], "dtick": max(1, round(seasons / 5))},
        yaxis={"gridcolor": GRID, "zeroline": False, "tickformat": fmt if fmt != ".1f" else None},
    )
    for axis, values in extra.items():
        fig.update_layout({axis: values})
    return fig
