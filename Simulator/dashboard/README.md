# Simulator dashboard

A web page for the Game Outcome Simulator: change the settings, press Run, read the cards and charts.
It calls the Python engine in `Simulator/gos` directly. Runs locally on a Mac, no login, no hosting.

## Run it

You need Python 3 (tested with 3.13, check with `python3 --version`). From the repo root (`MGI_Monorepo`):

```bash
cd Simulator
pip install -r requirements-dashboard.txt
streamlit run dashboard/app.py
```

The install step is needed once. After that, only the last two lines (`cd Simulator`, then `streamlit run dashboard/app.py`).

The page opens at **http://localhost:8501**. Stop it with `Ctrl+C` in the terminal.

Good to know:

- **Run from `Simulator/`.** Running from `MGI_Monorepo` gives "No such file or directory".
- **First start ever:** Streamlit asks for an email. Press Enter to skip it.
- **Port 8502 instead of 8501?** Another copy is already running. Use the address the terminal prints,
  or stop the other copy.
- **The first page load takes about 20 to 35 seconds.** It runs the default setup (100 players,
  15 seasons) so the page is never empty. After that, any setup you already ran comes back instantly,
  until the server stops. For a demo, open the page once beforehand.
- **New runs take about 1 second per 5 players.** 500 players takes about 2 minutes.

## Use it

1. Change settings in the left panel. Coin values (under Economy) are placeholders.
2. Press **Run simulation**. "Settings changed, press Run" means the results on screen are from the old settings.
3. Read the summary cards, then the charts. With more than one player each line is the average,
   with a band from the 10th to the 90th percentile.
4. **Compare two setups** (top of the panel) runs Setup A and Setup B and shows B minus A on each card.
5. **Data table** shows season averages, plus every game, standing and journey row for 50 players or fewer.
   **Download** (top right) gives the same tables as CSV files, the same files `python3 -m gos` writes.

## Files

| File | What it does |
|---|---|
| `runner.py` | The only file that talks to the engine: `run(settings)`, `compare(a, b)`, defaults, cache |
| `app.py` | Page layout and the running, settings changed and error states |
| `inputs.py` | Sidebar controls for Setup A and B |
| `cards.py`, `charts.py`, `data.py` | Summary cards, charts, data table and downloads |
| `style.py`, `../.streamlit/config.toml` | Colors and CSS from the Figma file |

Tests for `runner.py` are in `Simulator/tests/test_dashboard_runner.py` (`cd Simulator && python3 -m pytest`).

## Not in this version

Coach tier input (no engine setting yet), the purchases chart, the Advanced tab, hosting and login.
