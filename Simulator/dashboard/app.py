"""Game Outcome Simulator dashboard. Layout only; the engine is reached through runner.py.

Run from Simulator/:  streamlit run dashboard/app.py
"""
import streamlit as st

import cards
import charts
import data
import inputs
import runner
from style import CSS

st.set_page_config(page_title="Game Outcome Simulator", layout="wide", initial_sidebar_state="expanded")
st.markdown(CSS, unsafe_allow_html=True)

# Shared by every tab and kept across code reloads; results are read-only.
run = st.cache_resource(max_entries=16, show_spinner=False)(runner.run)
compare = st.cache_resource(max_entries=8, show_spinner=False)(runner.compare)

ss = st.session_state
ss.setdefault("running", False)

# ---------------------------------------------------------------- sidebar
with st.sidebar:
    st.markdown('<div class="brand">MGI / SIMULATION LAB</div><div class="brand-sub">Deep Management balance tools</div>',
                unsafe_allow_html=True)
    compare_on = st.toggle("Compare two setups", key="compare", disabled=ss.running,
                           on_change=lambda: inputs.copy_setup("a", "b") if ss.compare else None)
    if compare_on:
        st.markdown('<style>[data-testid="stSidebar"] { min-width: 540px; max-width: 540px; }</style>',
                    unsafe_allow_html=True)
        col_a, col_b = st.columns(2)
        with col_a:
            st.markdown('<span class="setup-tag">SETUP A</span>', unsafe_allow_html=True)
            setup_a = inputs.setup_controls("a", ss.running)
        with col_b:
            st.markdown('<span class="setup-tag setup-b">SETUP B</span>', unsafe_allow_html=True)
            setup_b = inputs.setup_controls("b", ss.running)
    else:
        setup_a, setup_b = inputs.setup_controls("a", ss.running), None
    st.caption("Coin rewards are placeholders.")
    with st.container(key="run-bar"):  # sticky at the bottom of the sidebar (see style.py)
        if "ran" in ss and not ss.running and {"a": setup_a, **({"b": setup_b} if compare_on else {})} != ss.ran:
            st.markdown('<div class="stale-dot">Settings changed</div>', unsafe_allow_html=True)
        run_clicked = st.button("Run comparison" if compare_on else "Run simulation", type="primary",
                                use_container_width=True, disabled=ss.running)
        st.button("Reset to defaults", use_container_width=True, disabled=ss.running,
                  on_click=inputs.reset, args=("a", "b") if compare_on else ("a",))

wanted = {"a": setup_a, "b": setup_b} if compare_on else {"a": setup_a}

if "result" not in ss:  # first load: the default setup, so the page is never empty
    with st.spinner("Running the default setup (100 players, 15 seasons). About 20 seconds the first time."):
        ss.result, ss.ran = run(runner.DEFAULTS), {"a": runner.DEFAULTS}
    ss.error = None

# Run: lock the settings first (rerun with running=True), then compute, then unlock.
if run_clicked:
    ss.running, ss.pending = True, wanted
    st.rerun()
if ss.running:
    big = max(s["players"] for s in ss.pending.values())
    with st.spinner(f"Running the simulation. About {max(1, round(big / 5))} seconds per setup the first time."):
        p = ss.pending
        try:
            result = compare(p["a"], p["b"]) if "b" in p else run(p["a"])
        except Exception as err:  # an engine bug should not take the page down; old results stay
            result = {"error": f"unexpected {type(err).__name__}: {err}"}
    if "error" in result:
        ss.error = result["error"]  # keep the old results on screen
    else:
        ss.result, ss.ran, ss.error = result, p, None
    ss.running = False
    st.rerun()

# ---------------------------------------------------------------- main area
res, ran = ss.result, ss.ran
is_compare = "b" in ran
first = res["a"] if is_compare else res
s = first["info"]["settings"]

named = [("Setup A", res["a"]), ("Setup B", res["b"])] if is_compare else [("", res)]
title, download = st.columns([5, 1], vertical_alignment="center")
title.markdown('<h1 class="page-title">Game Outcome Simulator</h1>', unsafe_allow_html=True)
with download:
    data.download_menu(named)
players = s["players"]
chip = "Compare A / B" if is_compare else ("Sample · one run" if players == 1 else f"{players} players")
mode = "From results" if s["mode"] == "results" else "Lump sum"
st.markdown(f'<div class="run-line"><span class="chip">{chip}</span> Model {first["info"]["model"]} · {mode} · '
            f'Seed {s["seed"]} · {players} player{"s" if players != 1 else ""} · {s["seasons"]} seasons</div>',
            unsafe_allow_html=True)

if wanted != ran:
    st.markdown('<div class="stale">Settings changed, press Run to update the results.</div>', unsafe_allow_html=True)
if ss.error:
    st.error(f"Could not run: {ss.error}. The results below are from the last run.")

st.markdown(cards.compare(res) if is_compare else cards.single(res), unsafe_allow_html=True)
for name, r in named:
    if cards.problems(r):
        with st.expander(f"Validation problems {name}".strip(), expanded=True):
            st.code("\n".join(cards.problems(r)), language=None)

overview, data_tab = st.tabs(["Overview", "Data table"])
with overview:
    runs = charts.setups(res, is_compare)
    keys = list(charts.CHARTS)
    for row in range(0, len(keys), 3):
        for col, key in zip(st.columns(3), keys[row:row + 3]):
            with col, st.container(border=True, key=f"chartcard-{key}"):
                st.markdown(f'<div class="chart-title">{charts.CHARTS[key][0]}</div>'
                            f'<div class="chart-sub">{charts.subtitle(key, runs)}</div>', unsafe_allow_html=True)
                st.plotly_chart(charts.figure(key, runs), use_container_width=True, config={"displayModeBar": False},
                                key=f"chart-{key}")
with data_tab:
    data.table_tab(named)

st.markdown(f'<div class="footer">Engine {first["info"]["model"]} · {first["info"]["commit"]} · shared Unity '
            f'configuration · coin rewards are placeholders</div>', unsafe_allow_html=True)
