# MGI Game Outcome Simulator (Kanboard #2300)

Standalone Python tool that simulates Deep Management seasons and outputs game
results in the agreed contract (schema v0.2). It reads the same StreamingAssets
JSON as Unity and lives outside `Assets/`, so Unity does not import it.

| Module | What it does | Owner |
| --- | --- | --- |
| `gos/schema.py` | The data contract, 3 tables | Daniel |
| `gos/validate.py` | Batch checks every output must pass | Daniel |
| `gos/export.py` | CSV for LoopLab, JSON for DM systems | Daniel |
| `gos/config_loader.py` | Reads StreamingAssets inputs | Adnan (A1), merged |
| `gos/engine.py` | Strength, win chance, seasons, player journey | shared |
| `gos/cli.py`, `gos/report.py` | Runner and visual test report | Daniel |

## Run

From this folder:

```bash
pip install pytest matplotlib
python3 -m pytest -v
python3 -m gos --runs 100 --seasons 15 --no-json --out out_results
python3 -m gos --runs 100 --seasons 15 --mode lump --no-json --out out_lump
python3 -m gos.report out_results --compare out_lump
```

The model is v0.4: each week the player buys the best pack they can afford
(cards from `CCAS/phase2_config.json` go into the roster, duplicates pay XP),
hires a better coach when affordable (salary x 1,000,000 / 52, half refunded for
the coach it replaces), and spends what is left on Facilities. XP follows the
PR #94 rules: 2 training XP a week, tied teams share the better placement for
season rewards, and XP amounts come from `progression.json`.

Models 0.2 (legacy `coach.json` salary-linked bonus) and 0.3 (coach model
without team growth) were retired in phase 2. Their old output folders and
reports are kept as history, but they can no longer be rerun from this code.

AI teams grow by default. Every AI team starts at tier 2 like the player
(`ai_tiers=[2]`) and earns and spends under the same rules as the player (packs,
coaches, Facilities, season rewards) at a tenth of the coins
(`ai_growth=same_policy`, `ai_growth_rate=0.1`), using its own random stream.
Over 20 runs the player's win rate holds between about 60% and 75% across 15
seasons, instead of climbing to 98% against static AI.

Other AI settings, all through `--set`:

- `ai_growth=none` keeps AI rosters as dealt. With `ai_tiers=[1,2,3,4,5]` this is
  the phase 1 default (random tiers 1 to 5, static AI), and a test pins it.
- `ai_growth=catch_up` is `same_policy`, but an AI team more than
  `ai_catch_up_gap` (10) strength points behind the player earns
  `ai_catch_up_boost` (2) times the coins.
- `ai_growth_rate` scales all AI coins under `same_policy` and `catch_up`.

```bash
python3 -m gos --runs 100 --seasons 15 --no-json --out out_default
python3 -m gos --runs 100 --seasons 15 --no-json --set ai_growth=none --set "ai_tiers=[1,2,3,4,5]" --out out_phase1_ai
python3 -m gos.report out_default --compare out_phase1_ai
```

The report names each folder by the settings in its `run_info.json`, e.g.
"results v0.4, AI 10%, tier 2" against "results v0.4, AI none, tiers 1-5". Folders
written before the settings were recorded show only the mode and model. To name
them yourself, pass `--label` once per folder, in order:
`python3 -m gos.report out_default --compare out_phase1_ai --label new --label "phase 1"`.

The player's spending habit is `spend_policy` (AI teams always spend greedily):

- `greedy` (default): best affordable pack, better coaches, then Facilities.
- `saver`: the same, but only with coins above `saver_threshold` (50,000, a
  placeholder). The wallet never drops below it.
- `facilities_first`: Facilities first, then packs and coaches.

```bash
python3 -m gos --runs 100 --seasons 15 --no-json --set spend_policy=saver --out out_saver
python3 -m gos.report out_default --compare out_saver
```

For big batches, `--no-rows` skips the game, season and journey rows and writes
only `season_aggregates.csv` (mean, p10 and p90 per season of the player's win
rate, strength, XP, wallet and placement). 500 runs x 15 seasons takes about
8 seconds and under 30 MB:

```bash
python3 -m gos --runs 500 --seasons 15 --no-rows --out out_big
```

Same seed and config always give the same output. Each output folder gets a
`run_info.json` with the seed, model version and schema version, and the report
prints them at the top.

## Run the dashboard

```bash
cd Simulator
pip install -r requirements-dashboard.txt
streamlit run dashboard/app.py
```

Full steps and tips: [dashboard/README.md](dashboard/README.md). Opens at http://localhost:8501. The default setup (100 players, 15 seasons) runs on first
load and takes about 20 seconds; after that, any setup already run is instant (cached in the
server process until it stops). New runs take about 1 second per 5 players.

| File | What it does | Owner |
|---|---|---|
| `dashboard/runner.py` | The only module that imports `gos`: `run(settings)`, `compare(a, b)`, defaults, cache | Daniel |
| `dashboard/app.py` | Page layout, run / loading / error states | Chinmay |
| `dashboard/inputs.py` | Sidebar controls, Setup A and B | Chinmay |
| `dashboard/cards.py`, `charts.py`, `data.py` | Summary cards, Plotly charts, data table and downloads | Chinmay |
| `dashboard/style.py`, `.streamlit/config.toml` | Colors and CSS from the Figma file | Chinmay |

`runner.run()` returns `info`, `summary`, `aggregates` (mean, 10th and 90th pct per season),
`validation` and, for 50 players or fewer, the full `rows`. Bad settings come back as
`{"error": message}`. Up to 100 players every player is validated; above that, the first 50.
Coin values are placeholders. Not in this version: coach tier input, hosting, login.

## How it connects to the game

The simulator is plain Python. It reads the game's data files but does not run
or call any Unity code.

| System | What the simulator uses | Status |
| --- | --- | --- |
| Coaches | `Coaches/coaches_schema_data.json` (499 coaches) for coach ratings and strength bonus, `CoachData.cs` and `CoachesService.cs` rules | Read live through `gos/config_loader.py` |
| CCAS | `CCAS/cards_catalog.json` cards and `CCAS/phase2_config.json` packs, drop rates, duplicate XP | Read live (v0.4) |
| Progression | `Progression/progression.json` XP rewards and tiers, XP order from `ProgressionService.ApplyXpBonuses` | Read live |
| Facilities | `Facilities/facilities_config.json` costs, XP effects and tier gates | Read live |

All files are under `Assets/StreamingAssets/`, so a change in the game's JSON
shows up in the simulator on the next run.

**Back into Unity (not connected yet).** Progression's `LocalSeasonBackend` can
already read simulator results week by week through `GameOutcomeReader`
(`StreamingAssets/Coaches/Database/game.json`) and pays coin rewards once per
`event_id`. If the file is empty it simulates the week itself, which is what
happens today. Two things are still open:

- The simulator does not write that file. Unity expects `{"schema_version": "1.0", "outcomes": [...]}`
  with one record per match (home, away, winner, scores, coin reward). The simulator
  exports schema v0.2, with two mirrored rows per match plus season and journey tables.
- Team IDs must match Unity's. Unity uses the UUIDs from `Coaches/Database/team.json`,
  while the simulator uses lowercase team names such as `hellion`. 
