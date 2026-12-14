# Simulator fixes before phase two

Brief for Claude Code. Checked against the repo on Dec 3 2026. Every task here can be done inside this repo with no input from the professor, Economy, LoopLab or other teams. Anything that needs someone else's decision is listed at the bottom and is out of scope.

## Where things stand (checked Dec 3 2026)

- `main` is at PR #99 (career league rank). The simulator is not on main yet.
- `feature/game-outcome-simulator-merge` has PRs #96, #97, #98, #100 and #101. It is 12 commits behind main.
- `gos/engine.py` has not changed since v0.4 and the duplicate card fix (e492382). Tasks 1 to 9 below are still open.
- Shared scenario files already exist in `tests/scenarios/` for coaches (S1 to S8, incl. strength and win chance), hire and fire, roster v0.4 (R1 to R7), standings ties (T1 to T7) and cross system XP. Python tests load all five. The C# tests load only `coach_scenarios.json`.
- Main's `progression.json` has a new `league_ranks` section (placeholder values, display only). The simulator branch does not have it until main is merged in.

## Ground rules

- Work on `feature/simulator-phase2-fixes`, branched off `feature/game-outcome-simulator-merge`. Main is NOT merged in yet, on purpose. Do not merge main. Make one commit per task.
- Work only in `Simulator/` unless the task says otherwise. Do not touch Unity C# files.
- Run `cd Simulator && python3 -m pytest` after every task. All tests must pass.
- Same seed must still give the same output. If a task changes the default output on purpose, say so in the commit message and update the expected values in the tests.
- Keep the schema contract (`gos/schema.py`) and the validator passing. New fields are optional unless stated.
- Do not hardcode game rules in Python. Read them from the repo config the way `config_loader.py` already does.
- Keep it small. No new dependencies except where the task names one.

## Tasks, in order

### 1. Separate random streams
**Problem.** One `random.Random(seed)` drives match results, pack draws and AI rosters. Changing coin rewards changes which packs are bought, which shifts the stream and changes every later match. A/B comparisons mix noise with the real effect.
**Do.** Derive independent streams from the seed, for example `random.Random(f"{seed}:matches:{run}")`, one each for team setup, matches, packs and scores.
**Done when.** A test shows that changing `coins_per_win` leaves the match results of week 1 identical, and the same seed still gives identical output twice. Default output will change once, which is expected.

### 2. `run()` takes settings
**Problem.** `run()` reads the module level `CONFIG`. The dashboard and any sweep need to pass settings in.
**Do.** `run(runs, seasons, seed, mode, model, overrides=None)`. Merge `overrides` over a copy of `CONFIG` and pass that copy down. Never mutate the module `CONFIG`. Validate override keys and reject unknown ones with a clear error. Add `--set key=value` to the CLI.
**Done when.** Tests cover a valid override, an unknown key error, and that `CONFIG` is unchanged after a run.

### 3. Split `run()` into readable parts
**Problem.** `run()` is one 100 line nested loop with model branches inside it.
**Do.** Pull out `play_week`, `pay_player`, `close_season` (or similar). Behavior must not change.
**Done when.** All existing tests pass with no expected values changed.

### 4. Retire models 0.2 and 0.3
**Problem.** Old model branches make every change riskier.
**Do.** Remove 0.2 and 0.3 from `MODELS` and the code paths and legacy coach loading that only they use. Keep their old output folders and reports untouched as history. Note the removal in the README.
**Done when.** Tests for removed models are deleted or moved to 0.4 and the suite passes.

### 5. Run totals without holding every row
**Problem.** Big runs keep every game row in memory. 500 runs is over a million dicts.
**Do.** Add an aggregate path that keeps per season running totals (mean, p10, p90 for win rate, strength, XP, wallet, placement). Full rows are only built when `--rows` or the export is requested. Keep the current behavior as default for the CLI.
**Done when.** A 500 run, 15 season run finishes without the full row lists and the aggregates match the full-row results on a small run.

### 6. Averages and ranges in the report
**Problem.** The report reads one run as if it were evidence.
**Do.** When `runs > 1`, plot the mean line with a p10 to p90 band in `gos/report.py`. Print the run count on each panel. Stamp seed, model, and the git commit (`git rev-parse --short HEAD`, or "unknown") on the report and in `run_info.json`.
**Done when.** `report.png` shows bands for multi run output and `run_info.json` has a `commit` field.

### 7. AI teams can improve (DONE. Default changed on purpose in 6473700 to same_policy, rate 0.1, ai_tiers [2]. Do not revert. The phase 1 setup is ai_growth=none with ai_tiers [1,2,3,4,5])
**Problem.** AI rosters are random at the start and never change, so the player's win rate climbing is partly built in.
**Do.** Add `ai_growth` to settings with `"none"` (default, current behavior) and `"same_policy"` where AI teams earn and spend under the same rules as the player. Use the AI stream from task 1.
**Done when.** With `ai_growth="none"` output is unchanged. With `"same_policy"` a test shows average AI strength rises over seasons.

### 8. Player types (setting)
**Problem.** Only one spending habit is modeled.
**Do.** Add `spend_policy` with `"greedy"` (current `spend_v04`, default), `"saver"` (buys only when the wallet is above a threshold setting) and `"facilities_first"`. Each policy is a small function with the same signature.
**Done when.** Default output is unchanged and each policy has one test.

### 9. Card identity in the lineup
**Problem.** The lineup stores a tier per slot, not which card, so "one owned card per slot" cannot be checked.
**Do.** Have `lineup()` return card IDs per slot and derive tiers from them. Add an optional `lineup_cards` field to the journey on season end rows. Add a validator check that no card ID appears in two slots. Reuse the cards and expectations in `tests/scenarios/roster_v04_scenarios.json` and keep R1 to R7 passing.
**Done when.** The duplicate test still passes and the new validator check has a failing and a passing test.

### 10. Track league rank, matching main (SKIP until main is merged in)
**Problem.** PR #99 on main added a career league rank (Bronze to Platinum, top 2 promoted, bottom 2 relegated, one step per season). The simulator does not track it.
**Note.** On main the rank is display only and does not change who you play, and the values are placeholders. So this task only records the rank. It does not add separate leagues or change match results.
**Do.** After main is merged in, read `league_ranks` from `progression.json` through `config_loader.py`. Mirror `ProgressionService.ApplySeasonPlacement` exactly (one step, never past either end, applied before season XP). Add an optional `league_rank` field to season end journey rows. Do not invent rules. If the C# is unclear, list the question in the PR description.
**Done when.** Tests show promotion after a top 2 finish, relegation after a bottom 2 finish, and no move past the top or bottom of the ladder. Match results are unchanged.

### 11. Fill gaps in the shared scenarios (league rank part waits for task 10)
**Problem.** Scenarios already cover coaches, strength, win chance, hire and fire, rosters, ties and XP. New behavior from tasks 7, 9 and 10 has none.
**Do.** Add scenario JSON in the existing style for league rank moves (task 10) and card identity (task 9). Python tests must load them. Do not edit C# files.
**Done when.** Python tests pass on the new scenarios.

### 12. Fresh numbers
**Do.** After all tasks, run `python3 -m gos --runs 200 --seasons 15 --out out_phase2` and build the report. Commit nothing from `out*/` (it is gitignored). Write a five line summary of what changed in the numbers into the PR description.

## Out of scope (needs someone else)

- Real coin values (Economy and the professor).
- Checking results against real playtests.
- Whether players can field other teams' cards.
- Which spend order is the official one.
- Empty slot rule, Python uses tier 0 and C# rejects (decide with Adnan).
- The Unity exporter and team ID mapping (needs a decision on the real team list).
- Removing `coin_reward` and the old reader from Unity (Adnan's code).
- Playoffs and divisions (design decision).
- Having the C# tests load the roster, standings, hire and fire, XP and new scenario files (Adnan's code).
- Real league rank values (they are placeholders on main).
