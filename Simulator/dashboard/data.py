"""Data table tab and the Download menu: season averages always, full rows for 50 players or fewer."""
import json

import pandas as pd
import streamlit as st

from runner import COLUMNS, ROWS_MAX, TABLES, csv_text

TABLE_LABELS = {"aggregates": "Season averages (mean, 10th and 90th pct)", "journey": "Player journey (weekly)",
                "seasons": "Season standings", "games": "Games"}


def frame(result, key):
    if key == "aggregates":
        return pd.DataFrame(result["aggregates"]).round(3)
    return pd.DataFrame(result["rows"][key], columns=COLUMNS[key])


def available(result):
    return ["aggregates"] + (list(TABLES) if result["rows"] else [])


def table_tab(named):
    """named: [(setup name, result)]."""
    names = [n for n, _ in named]
    pick = st.radio("Setup", names, horizontal=True, label_visibility="collapsed") if len(named) > 1 else names[0]
    result = dict(named)[pick]
    key = st.selectbox("Table", available(result), format_func=TABLE_LABELS.get, key="table_pick")
    df = frame(result, key)
    st.dataframe(df, use_container_width=True, height=420, hide_index=True)
    st.caption(f"{len(df):,} rows." + ("" if result["rows"] else
               f" Full rows (games, standings, journey) are kept only for {ROWS_MAX} players or fewer."))


def download_menu(named):
    with st.popover("Download", use_container_width=True):
        for name, result in named:
            tag = f"{name.lower().replace(' ', '_')}_" if name else ""
            if name:
                st.markdown(f"**{name}**")
            st.download_button("Season averages CSV", frame(result, "aggregates").to_csv(index=False),
                               f"{tag}season_aggregates.csv", "text/csv", key=f"dl-{tag}agg")
            for key, (_, filename) in TABLES.items():
                if result["rows"]:
                    st.download_button(f"{TABLE_LABELS[key].split(' (')[0]} CSV", csv_text(result, key),
                                       f"{tag}{filename}", "text/csv", key=f"dl-{tag}{key}")
            summary = {k: result[k] for k in ("info", "summary", "validation")}
            st.download_button("Summary JSON", json.dumps(summary, indent=2, default=str), f"{tag}summary.json",
                               "application/json", key=f"dl-{tag}json")
        if not all(r["rows"] for _, r in named):
            st.caption(f"Game, standings and journey files need {ROWS_MAX} players or fewer.")
