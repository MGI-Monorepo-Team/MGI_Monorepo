"""Sidebar controls. Each setup (A, and B in compare mode) returns a settings dict for runner.run().

Widget values live in st.session_state under "<setup>_<name>" (e.g. "a_seasons"), filled from the
engine defaults, so Reset and "B starts as a copy of A" just write session state.
"""
import random

import streamlit as st

from runner import DEFAULTS, OPTIONS

POLICY_LABELS = {"greedy": "Greedy", "saver": "Saver", "facilities_first": "Facilities first"}
PLACES = (1, 2, 3)


def defaults():
    d = DEFAULTS
    return {"ai_growth": int(round(d["ai_growth_rate"] * 100)), "spend_policy": d["spend_policy"],
            "saver_threshold": d["saver_threshold"], "lump": d["mode"] == "lump", "seasons": d["seasons"],
            "players": d["players"], "seed": d["seed"], "player_team": d["player_team"],
            "tier": d["player_start_roster_tier"], "coins_per_game": d["coins_per_game"],
            "coins_per_win": d["coins_per_win"], **{f"place_{p}": d["coins_placement"].get(p, 0) for p in PLACES}}


def init(prefix):
    for name, value in defaults().items():
        st.session_state.setdefault(f"{prefix}_{name}", value)


def reset(*prefixes):
    for prefix in prefixes:
        for name, value in defaults().items():
            st.session_state[f"{prefix}_{name}"] = value


def copy_setup(src, dst):
    for name in defaults():
        st.session_state[f"{dst}_{name}"] = st.session_state[f"{src}_{name}"]


def _shuffle(prefix):
    st.session_state[f"{prefix}_seed"] = random.randint(1, 99999)


def setup_controls(prefix, disabled=False):
    """All inputs for one setup. Returns the settings dict for runner.run()."""
    init(prefix)
    k = lambda name: f"{prefix}_{name}"  # noqa: E731
    st.slider("AI growth", 0, 50, step=5, format="%d%%", key=k("ai_growth"), disabled=disabled,
              help="How fast computer-run teams grow, as a share of the player's income. "
                   "0% means they keep their starting roster.")
    st.selectbox("Player type", OPTIONS["spend_policies"], format_func=POLICY_LABELS.get, key=k("spend_policy"),
                 disabled=disabled, help="Greedy buys the best pack each week. Saver only spends coins above a "
                                         "threshold. Facilities first upgrades Facilities before packs.")
    if st.session_state[k("spend_policy")] == "saver":
        st.number_input("Saver keeps (coins)", 0, step=10000, key=k("saver_threshold"), disabled=disabled)
    st.toggle("Lump-sum mode", key=k("lump"), disabled=disabled,
              help="Start with 1,200,000 coins instead of earning coins from games.")
    st.slider("Seasons", 1, 50, key=k("seasons"), disabled=disabled)
    st.number_input("Players", 1, 500, key=k("players"), disabled=disabled,
                    help="How many simulated players. About 20 seconds per 100 players the first time.")
    st.number_input("Seed", 0, None, key=k("seed"), disabled=disabled, help="Same seed gives the same results every time.")
    st.button("Shuffle seed", key=k("shuffle"), on_click=_shuffle, args=(prefix,), disabled=disabled,
              use_container_width=True)
    st.selectbox("Player team", OPTIONS["teams"], key=k("player_team"), disabled=disabled)
    with st.expander("Economy"):
        st.number_input("Starting card tier", 1, 5, key=k("tier"), disabled=disabled)
        st.number_input("Coins per game (placeholder)", 0, step=1000, key=k("coins_per_game"), disabled=disabled)
        st.number_input("Coins per win (placeholder)", 0, step=1000, key=k("coins_per_win"), disabled=disabled)
        for p in PLACES:
            st.number_input(f"Coins for place {p} (placeholder)", 0, step=5000, key=k(f"place_{p}"), disabled=disabled)
    return settings(prefix)


def settings(prefix):
    """The settings dict for a setup, read from session state."""
    v = lambda name: st.session_state[f"{prefix}_{name}"]  # noqa: E731
    return {"ai_growth_rate": v("ai_growth") / 100, "spend_policy": v("spend_policy"),
            "saver_threshold": int(v("saver_threshold")), "mode": "lump" if v("lump") else "results",
            "seasons": int(v("seasons")), "players": int(v("players")), "seed": int(v("seed")),
            "player_team": v("player_team"), "player_start_roster_tier": int(v("tier")),
            "coins_per_game": int(v("coins_per_game")), "coins_per_win": int(v("coins_per_win")),
            "coins_placement": {p: int(v(f"place_{p}")) for p in PLACES}}
