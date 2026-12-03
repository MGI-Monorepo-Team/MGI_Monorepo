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

AI teams keep the roster they are dealt by default. `--set ai_growth=same_policy`
lets every AI team earn and spend under the same rules as the player (packs,
coaches, Facilities, season rewards), using its own random stream.
`ai_growth=catch_up` does the same, but an AI team more than `ai_catch_up_gap`
strength points behind the player earns `ai_catch_up_boost` times the coins.
`ai_growth_rate` (default 1.0) scales all AI coins in both modes.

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
