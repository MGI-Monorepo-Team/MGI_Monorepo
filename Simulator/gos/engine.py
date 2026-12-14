"""Simulation engine (schema v0.2, model v0.4).

Simulates Monster Gridiron Deep Management seasons from our game data and
returns rows in the contract format (see gos/schema.py). Validation and
export live in gos/validate.py and gos/export.py.
"""
import copy
import math
import random
from collections import Counter, defaultdict
from types import SimpleNamespace

from gos import SCHEMA_VERSION
from gos.aggregate import aggregate
from gos.config_loader import load_repository_config
from gos.validate import TIERS, tier_for as tier_of

MODEL_VERSION = "0.4"
MODELS = ("0.4",)  # 0.2 and 0.3 retired in phase 2, their old output folders are kept as history


TEAMS = [("Hellion", "Fire"), ("Droid", "Radiation"), ("Elemental", "Fire"), ("Creature", "Poison"),
         ("Zombie", "Radiation"), ("Insectoid", "Acid"), ("Ogres", "Ice"), ("Ghost", "Corruption"),
         ("Alien", "Electrical"), ("SewerBeast", "Acid"), ("Vampire", "Corruption"), ("Demonoid", "Fire"),
         ("Undead", "Corruption"), ("Golem", "Electrical"), ("DarkElves", "Poison"), ("Monster", "Ice")]
# team.json roster slots
OFFENCE_SLOTS = ["qb", "rb", "ol1", "ol2", "ol3", "r1", "r2"]
DEFENCE_SLOTS = ["dl1", "dl2", "dl3", "db1", "db2", "s1", "s2"]
SLOT_POS = {"qb": "QB", "rb": "RB", "ol1": "OL", "ol2": "OL", "ol3": "OL", "r1": "R", "r2": "R",
            "dl1": "DL", "dl2": "DL", "dl3": "DL", "db1": "DB", "db2": "DB", "s1": "S", "s2": "S"}
# The 4 stats each coach role uses (CoachData.cs, CoachesService.cs)
ROLE_STATS = {
    "O": ("passing_efficiency", "rush", "red_zone_conversion", "play_variation"),
    "D": ("run_defence", "pressure_control", "coverage_discipline", "turnover"),
    "ST": ("field_goal_accuracy", "kickoff_instance", "return_speed", "return_coverage"),
}
COACH_TYPES = ("O", "D", "ST")


def coach_from_record(rec):
    """One catalog coach as the engine uses it. Python round() matches Mathf.RoundToInt (half to even)."""
    ctype = "ST" if rec["coach_type"] in ("ST", "S") else rec["coach_type"]
    rating = sum(rec[k] for k in ROLE_STATS[ctype]) / 4
    return {"id": rec["coach_id"], "name": rec["coach_name"], "type": ctype,
            "rating": rating, "bonus": round(rating * 5), "salary": rec.get("salary", 0)}


def hire_cost(coach):
    """CoachesService.TryHireCoach: RoundToInt(salary x 1,000,000 / 52)."""
    return round(coach["salary"] * 1_000_000 / 52)


def fire_refund(coach):
    """CoachesService.FireCoach: RoundToInt(hire cost x 0.5 x unserved share). games_served never
    increments in Unity today, so the share is 1. Starter coaches were never paid and have no
    contract, so they refund 0.
    shortcut: always 50%, scale by weeks served once Unity increments games_served."""
    return round(coach.get("paid", 0) * 0.5)


def coach_pool():
    return [coach_from_record(r) for r in load_repository_config().coaches]


def coach_by_name(name, pool=None):
    matches = [c for c in (pool or coach_pool()) if c["name"] == name]
    if len(matches) != 1:
        raise ValueError(f"expected one coach named {name!r} in the catalog, found {len(matches)}")
    return matches[0]


# facilities_config.json: upgrade cost and benefits per level, level 1 first
_FACILITY_CONFIG = load_repository_config().facilities
FACILITIES = {d["facility_type_id"]: [(lvl["upgrade_cost"], lvl["benefits"])
                                      for lvl in sorted(d["levels"], key=lambda lvl: lvl["level"])]
              for d in _FACILITY_CONFIG["facility_definitions"]}
TIER_GATES = _FACILITY_CONFIG["tier_upgrade_gates"]  # highest facility level each XP tier allows
_XP_RULES = load_repository_config().progression["xp_reward_rules"]
XP = {"played": _XP_RULES["match_played"], "win": _XP_RULES["win"], "loss": _XP_RULES["loss"],
      # shortcut: training_per_week arrives with PR #94, 2 is its value until that merges
      "training": _XP_RULES.get("training_per_week", 2),
      "season": {1: _XP_RULES["season_rewards"]["1st"], 2: _XP_RULES["season_rewards"]["2nd"],
                 3: _XP_RULES["season_rewards"]["3rd"]}}

# CCAS packs, rarities and duplicate XP (phase2_config.json, the file DropConfigManager loads)
_CCAS = load_repository_config().ccas_drop_config
PACKS = {name: {"cost": p["cost"], "cards": p["guaranteed_cards"], "drops": p["drop_rates"]}
         for name, p in _CCAS["pack_types"].items()}
RARITY_TIER = {r: v["numeric_value"] for r, v in _CCAS["rarity_values"].items()}  # rarity = card tier
DUPLICATE_XP = {r: _CCAS["duplicate_xp"][f"{r}_duplicate_xp"] for r in RARITY_TIER}  # 1.0x, no bonuses
CARDS = {c["uid"]: c for c in load_repository_config().cards_catalog["cards"]}
CARDS_BY_TIER = defaultdict(list)
for _uid, _card in CARDS.items():
    CARDS_BY_TIER[_card["cardTier"]].append(_uid)

CONFIG = {
    "weeks_per_season": 10,      # LocalSeasonBackend.total_weeks
    "points_per_win": 2,         # team.stats.points = wins * 2
    "w_offence": 0.45, "w_defence": 0.40, "w_special_teams": 0.15,
    "tier_scale": 20,            # card tier 1-5 -> rating 20-100
    "k": 0.06,                   # logistic steepness per strength point
    "home_advantage": 2.0,
    "loser_score_mean": 20.0, "loser_score_sd": 6.0,
    "margin_base": 3.0, "margin_per_strength": 0.25, "margin_sd": 8.0,
    # Facilities do not affect match strength 
    "facility_strength_effects": [],
    # PLACEHOLDER coin rewards 
    "coins_per_game": 5000, "coins_per_win": 10000,
    "coins_placement": {1: 60000, 2: 40000, 3: 20000},
    "player_team": "Hellion",
    # Starter setup from Jashwant 
    "player_start_roster_tier": 2,    
    "player_start_coaches": {"O": "Aldo Donelli", "D": "Ed Khayat", "ST": "Aaron Kromer"},
    "ai_tiers": [2],  # AI rosters start at the player's starter tier; [1, 2, 3, 4, 5] was the phase 1 default
    # "none": AI rosters stay as dealt. "same_policy": AI teams earn and spend like the player.
    # "catch_up": same_policy, and an AI team more than ai_catch_up_gap strength points behind the
    # player earns ai_catch_up_boost times the coins. ai_growth_rate scales all AI coins (not XP)
    # under same_policy and catch_up.
    "ai_growth": "same_policy",  # chosen setup (Dec 2026); "none" was the phase 1 default
    "ai_growth_rate": 0.1,
    "ai_catch_up_gap": 10.0,
    "ai_catch_up_boost": 2.0,
    # The player's spending habit, see SPEND_POLICIES. saver_threshold is a placeholder: the coins
    # a "saver" always keeps (a pack costs up to 2,000, the cheapest coach about 19,000).
    "spend_policy": "greedy",
    "saver_threshold": 50000,
}
AI_GROWTH = ("none", "same_policy", "catch_up")


# ---------------------------------------------------------------- model
def build_team(rng, name, element, tiers, pool):
    roster = {s: rng.choice(tiers) for s in OFFENCE_SLOTS + DEFENCE_SLOTS}
    roster["qb"] = 1  # only tier-1 QB exists per team in cards_catalog.json
    coaches = {t: rng.choice([c for c in pool if c["type"] == t]) for t in COACH_TYPES}
    return {"team_id": name.lower(), "team_name": name, "element": element, "roster": roster,
            "coaches": coaches, "facilities": {f: 0 for f in FACILITIES}}


def settings(overrides=None):
    """A copy of CONFIG with `overrides` merged in. The module CONFIG is never changed.
    Unknown keys and values of the wrong type are rejected."""
    cfg = copy.deepcopy(CONFIG)
    for key, value in (overrides or {}).items():
        if key not in CONFIG:
            raise ValueError(f"unknown setting {key!r}, expected one of: {', '.join(sorted(CONFIG))}")
        default = CONFIG[key]
        if isinstance(default, dict) and isinstance(value, dict) and all(isinstance(k, int) for k in default):
            value = {int(k): v for k, v in value.items()}  # JSON keys arrive as text, "1" -> 1
        same_type = isinstance(value, type(default)) or (type(default) is float and type(value) is int)
        if not same_type or isinstance(value, bool) != isinstance(default, bool):  # True is an int in Python
            raise ValueError(f"setting {key!r} must be {type(default).__name__}, got {value!r}")
        cfg[key] = value
    if cfg["ai_growth"] not in AI_GROWTH:
        raise ValueError(f"unknown ai_growth {cfg['ai_growth']!r}, expected one of {AI_GROWTH}")
    if cfg["spend_policy"] not in SPEND_POLICIES:
        raise ValueError(f"unknown spend_policy {cfg['spend_policy']!r}, expected one of {tuple(SPEND_POLICIES)}")
    for key in ("ai_growth_rate", "ai_catch_up_boost", "saver_threshold"):
        if cfg[key] < 0:
            raise ValueError(f"setting {key!r} must be 0 or more, got {cfg[key]!r}")
    return cfg


def unit(roster, slots, cfg=CONFIG):
    return sum(roster[s] for s in slots) / len(slots) * cfg["tier_scale"]


def facility_effects(levels):
    eff = Counter()
    for f, lvl in levels.items():
        if lvl:
            for k, v in FACILITIES[f][lvl - 1][1].items():
                eff[k] += v
    return eff


def strength(team, cfg=CONFIG):
    c, r, co = cfg, team["roster"], team["coaches"]
    bonus = {t: (co.get(t) or {}).get("bonus", 0) for t in COACH_TYPES}  # empty slot = 0
    off = unit(r, OFFENCE_SLOTS, c) * (1 + bonus["O"] / 100)
    de = unit(r, DEFENCE_SLOTS, c) * (1 + bonus["D"] / 100)
    st = unit(r, OFFENCE_SLOTS + DEFENCE_SLOTS, c) * (1 + bonus["ST"] / 100)
    base = c["w_offence"] * off + c["w_defence"] * de + c["w_special_teams"] * st
    eff = facility_effects(team["facilities"])
    return base * (1 + sum(eff[k] for k in c["facility_strength_effects"]))


def p_home(sh, sa, cfg=CONFIG):
    return 1 / (1 + math.exp(-cfg["k"] * (sh - sa + cfg["home_advantage"])))


def round_robin(n, weeks):
    idx, rounds = list(range(n)), []
    for r in range(n - 1):
        rounds.append([(idx[i], idx[n - 1 - i]) if (r + i) % 2 == 0 else (idx[n - 1 - i], idx[i]) for i in range(n // 2)])
        idx = [idx[0]] + [idx[-1]] + idx[1:-1]
    return rounds[:weeks]


def floor_xp(xp):
    """Total XP for the CSV, cut (not rounded) to 2 decimals so 149.996 never shows as 150.0
    next to its real tier."""
    return math.floor(xp * 100 + 1e-9) / 100  # 0.29 * 100 is 28.999..., the margin keeps it 29


def match_xp_multiplier(levels):  # FacilitiesService.CalculateMatchXpMultiplier
    eff = facility_effects(levels)
    return 1 + eff["PlayerIntelligenceBoost"] + eff["GamePlanEffectiveness"]


def training_xp_multiplier(levels):  # FacilitiesService.CalculateTrainingXpMultiplier
    eff = facility_effects(levels)
    return 1 + eff["PlayerStrengthBoost"] + eff["PlayerConditioningBoost"] + eff["FatigueResistance"]


def shared_placement(rec, i):
    """SeasonStandings.PlacementOf (PR #94): one more than the teams strictly ahead on points,
    then wins. Points are wins x 2, so teams level on wins share the better place (1, 2, 2, 4)."""
    return 1 + sum(1 for j in rec if rec[j]["w"] > rec[i]["w"])


def coach_win_bonus(co):
    """coaches_bonus_config.json, win only. 0.03 + rating x 0.0004 per hired O and D coach,
    +0.02 synergy when both are hired. Special Teams has no XP rule."""
    hired = [t for t in ("O", "D") if co.get(t)]
    b = sum(0.03 + 0.0004 * co[t]["rating"] for t in hired)
    return b + (0.02 if len(hired) == 2 else 0.0)


def apply_xp_bonuses(base_xp, facility_multiplier, coach_bonus=0.0):
    """ProgressionService.ApplyXpBonuses. Facility first, then coach, each max(1, xp), no floor."""
    xp = base_xp if math.isclose(facility_multiplier, 1.0) else max(1.0, base_xp * facility_multiplier)
    if coach_bonus > 0:
        xp = max(1.0, xp * (1 + coach_bonus))
    return xp


def buy_upgrades(state, team):
    """Policy: buy the cheapest next level allowed by the tier gate while affordable."""
    bought = []
    while True:
        gate = TIER_GATES[tier_of(state["xp"])]
        opts = [(FACILITIES[f][lvl][0], f) for f, lvl in team["facilities"].items() if lvl < min(len(FACILITIES[f]), gate)]
        opts = [o for o in opts if o[0] <= state["coins"]]
        if not opts: return bought
        cost, f = min(opts)
        state["coins"] -= cost
        team["facilities"][f] += 1
        bought.append(f"{f}:{team['facilities'][f]}")


# ---------------------------------------------------------------- v0.4 team growth
def starter_collection(team_name, tier):
    """The starter roster as real catalog cards: tier `tier` in every slot, tier 1 QB."""
    owned = Counter()
    for pos, n in Counter(SLOT_POS.values()).items():
        t = 1 if pos == "QB" else tier
        picks = [u for u, c in CARDS.items() if c["team"] == team_name and c["position5"] == pos and c["cardTier"] == t][:n]
        assert len(picks) == n, f"catalog has no {n} {team_name} {pos} tier {t} cards"
        owned.update(picks)
    return owned


def lineup(owned):
    """Active roster as card IDs: each slot gets the best owned card for its position, a card
    fills one slot, equal tiers go by card ID. An empty slot is None."""
    by_pos = defaultdict(list)
    for uid, n in owned.items():
        if n:  # a duplicate pays XP, it is not a second copy for the lineup
            by_pos[CARDS[uid]["position5"]].append(uid)
    for uids in by_pos.values():
        uids.sort(key=lambda u: (-CARDS[u]["cardTier"], u))
    return {s: (by_pos[SLOT_POS[s]].pop(0) if by_pos[SLOT_POS[s]] else None) for s in OFFENCE_SLOTS + DEFENCE_SLOTS}


def lineup_tiers(cards):
    """Tier per slot from a lineup of card IDs. An empty slot is tier 0."""
    return {s: CARDS[uid]["cardTier"] if uid else 0 for s, uid in cards.items()}


def set_lineup(team, owned):
    """Pick the lineup from the owned cards: card IDs in team["lineup"], tiers in team["roster"]."""
    team["lineup"] = lineup(owned)
    team["roster"] = lineup_tiers(team["lineup"])


def lineup_text(cards):
    """Lineup for the journey CSV, e.g. "qb:HE1QB0040 rb:HE2RB0014 ... s2:" (empty slot: nothing after the colon)."""
    return " ".join(f"{s}:{uid or ''}" for s, uid in cards.items())


def open_pack(rng, owned, pack):
    """Draw the pack's cards from the whole catalog (any team). Returns duplicate XP earned."""
    p, dup_xp = PACKS[pack], 0
    for _ in range(p["cards"]):
        rarity = rng.choices(list(p["drops"]), weights=list(p["drops"].values()))[0]
        uid = rng.choice(CARDS_BY_TIER[RARITY_TIER[rarity]])
        if owned[uid]:
            dup_xp += DUPLICATE_XP[rarity]
        owned[uid] += 1
    return dup_xp


def spend_v04(rng, state, me, pool):
    """Default spending policy (write-up, Nov 2026). 1) one pack a week, the best one affordable.
    2) hire the best affordable coach that beats the current one, per role, refunding the one
    replaced. Facilities get what is left (buy_upgrades runs after this). Returns (bought, dup_xp)."""
    bought, dup_xp = [], 0
    affordable = [n for n, p in PACKS.items() if p["cost"] <= state["coins"]]
    if affordable:
        pack = max(affordable, key=lambda n: PACKS[n]["cost"])
        state["coins"] -= PACKS[pack]["cost"]
        dup_xp = open_pack(rng, state["owned"], pack)
        set_lineup(me, state["owned"])
        bought.append(f"pack:{pack}")
    for t in COACH_TYPES:
        cur = me["coaches"][t]["bonus"]
        ok = [c for c in pool if c["type"] == t and c["bonus"] > cur and hire_cost(c) <= state["coins"]]
        if ok:
            c = max(ok, key=lambda c: (c["bonus"], -hire_cost(c)))
            state["coins"] -= hire_cost(c)
            state["coins"] += fire_refund(me["coaches"][t])
            me["coaches"][t] = dict(c, paid=hire_cost(c))
            bought.append(f"hire:{t}:{c['name']}")
    return bought, dup_xp


def roster_collection(team_name, roster):
    """Real catalog cards from `team_name` matching a roster's tier per slot, so packs can
    improve an AI lineup the same way they improve the player's."""
    owned, used = Counter(), set()
    for slot, tier in roster.items():
        pos = SLOT_POS[slot]
        uid = next(u for u, c in CARDS.items() if u not in used and c["team"] == team_name
                   and c["position5"] == pos and c["cardTier"] == tier)
        used.add(uid); owned[uid] += 1
    return owned


def match_reward(c, mode, team, state, won, coin_scale=1):
    """Match XP (played + win or loss), weekly training XP and match coins, added to `state`.
    coin_scale multiplies the coins only (AI growth settings, see ai_coin_scale)."""
    base = XP["played"] + (XP["win"] if won else XP["loss"])
    xp_gain = apply_xp_bonuses(base, match_xp_multiplier(team["facilities"]),
                               coach_win_bonus(team["coaches"]) if won else 0.0)
    # weekly training grant (PR #94): Weight Room multiplier, no coach bonus
    xp_gain += apply_xp_bonuses(XP["training"], training_xp_multiplier(team["facilities"]))
    coins = c["coins_per_game"] + (c["coins_per_win"] if won else 0) if mode == "results" else 0
    if coin_scale != 1:
        coins = round(coins * coin_scale)
    state["xp"] += xp_gain; state["coins"] += coins
    state["earned"] = state.get("earned", 0) + coins  # coins earned so far, for the dashboard summary
    return xp_gain, coins


# Weekly spending policies (player types). Same signature: (rng, state, team, pool, c) ->
# (bought, dup_xp). Duplicate XP is added to state before Facilities, whose tier gate reads XP.
def spend_greedy(rng, state, team, pool, c):
    """Default: packs and coaches (spend_v04), duplicate XP, then Facilities with what is left."""
    bought, dup_xp = spend_v04(rng, state, team, pool)
    state["xp"] += dup_xp
    return bought + buy_upgrades(state, team), dup_xp


def spend_saver(rng, state, team, pool, c):
    """Greedy, but only with the coins above saver_threshold: the wallet never drops below it,
    and at or under it nothing is bought."""
    keep = min(state["coins"], c["saver_threshold"])
    state["coins"] -= keep
    try:
        return spend_greedy(rng, state, team, pool, c)
    finally:
        state["coins"] += keep


def spend_facilities_first(rng, state, team, pool, c):
    """Facilities first, then packs and coaches with what is left."""
    bought = buy_upgrades(state, team)
    more, dup_xp = spend_v04(rng, state, team, pool)
    state["xp"] += dup_xp
    return bought + more, dup_xp


SPEND_POLICIES = {"greedy": spend_greedy, "saver": spend_saver, "facilities_first": spend_facilities_first}


def season_reward(c, mode, team, state, place, coin_scale=1):
    """Season-end XP and coins for a placement (shared tie rule), added to `state`."""
    season_base = XP["season"].get(place, 0)  # coach bonus does not apply to season XP
    sxp = apply_xp_bonuses(season_base, match_xp_multiplier(team["facilities"])) if season_base else 0
    scoins = c["coins_placement"].get(place, 0) if mode == "results" else 0
    if coin_scale != 1:
        scoins = round(scoins * coin_scale)
    state["xp"] += sxp; state["coins"] += scoins
    state["earned"] = state.get("earned", 0) + scoins
    return sxp, scoins


def ai_coin_scale(c, me, team):
    """How much an AI team's coins are scaled: ai_growth_rate, times ai_catch_up_boost under
    catch_up when the team is more than ai_catch_up_gap strength points behind the player."""
    scale = c["ai_growth_rate"]
    if c["ai_growth"] == "catch_up" and strength(me, c) - strength(team, c) > c["ai_catch_up_gap"]:
        scale *= c["ai_catch_up_boost"]
    return scale


def start_run(sim, setup_rng):
    """Teams for one simulated player, plus the player's starting roster, coaches and wallet."""
    c = sim.c
    sim.teams = [build_team(setup_rng, n, e, c["ai_tiers"], sim.pool) for n, e in TEAMS]
    me = sim.me = next(t for t in sim.teams if t["team_name"] == c["player_team"])
    me["roster"] = {s: c["player_start_roster_tier"] for s in OFFENCE_SLOTS + DEFENCE_SLOTS}
    me["roster"]["qb"] = 1
    me["coaches"] = {t: coach_by_name(n, sim.pool) for t, n in sim.start_coaches.items()}
    sim.state = {"coins": 1200000 if sim.mode == "lump" else 0, "xp": 0.0}
    sim.state["owned"] = starter_collection(me["team_name"], c["player_start_roster_tier"])
    set_lineup(me, sim.state["owned"])
    if sim.ai_grows:
        for t in sim.teams:
            if t is not me:  # same start as the player: same wallet, the cards of its dealt roster
                t["state"] = {"coins": sim.state["coins"], "xp": 0.0, "owned": roster_collection(t["team_name"], t["roster"])}
                set_lineup(t, t["state"]["owned"])


def play_week(sim, season_id, s, week, pairs, rec):
    """Play every match of one week: a game row per side, and pay the player after their game."""
    c, teams, me = sim.c, sim.teams, sim.me
    for g, (h, a) in enumerate(pairs, 1):
        th, ta = teams[h], teams[a]
        sh, sa = strength(th, c), strength(ta, c)
        ph = p_home(sh, sa, c)
        home_won = sim.match_rng.random() < ph
        loser = max(0, round(sim.score_rng.gauss(c["loser_score_mean"], c["loser_score_sd"])))
        margin = max(1, round(abs(sim.score_rng.gauss(c["margin_base"] + c["margin_per_strength"] * abs(sh - sa), c["margin_sd"]))))
        match_id = f"{season_id}-W{week:02d}-G{g:02d}"
        for side, i, o, si, so, p in (("home", h, a, sh, sa, ph), ("away", a, h, sa, sh, 1 - ph)):
            won = (side == "home") == home_won
            pf, pa = (loser + margin, loser) if won else (loser, loser + margin)
            r = rec[i]; r["w" if won else "l"] += 1; r["pf"] += pf; r["pa"] += pa
            r["streak"] = (max(r["streak"], 0) + 1) if won else (min(r["streak"], 0) - 1)
            t, op = teams[i], teams[o]
            if sim.rows: sim.games.append({
                "schema_version": SCHEMA_VERSION, "source": "simulator", "mode": sim.mode, "seed": sim.seed,
                "season_id": season_id, "week": week, "match_id": match_id,
                "event_id": f"{match_id}:{t['team_id']}", "league": "MGI", "game_type": "regular",
                "team_id": t["team_id"], "team_name": t["team_name"], "element": t["element"],
                "is_player_team": t is me, "opponent_id": op["team_id"], "home_away": side,
                "result": "W" if won else "L", "points_for": pf, "points_against": pa, "margin": pf - pa,
                "wins_to_date": r["w"], "losses_to_date": r["l"], "current_streak": r["streak"],
                "standing_points_to_date": r["w"] * c["points_per_win"],
                "offence_coach": t["coaches"]["O"]["name"], "defence_coach": t["coaches"]["D"]["name"],
                "special_teams_coach": t["coaches"]["ST"]["name"],
                "coach_bonus_applied_percent": float(sum(t["coaches"][k]["bonus"] for k in COACH_TYPES)),
                "team_strength": round(si, 2), "opponent_strength": round(so, 2), "win_probability": round(p, 4),
            })
            if t is me:
                pay_player(sim, season_id, s, week, won)
            elif sim.ai_grows:
                # shortcut: coaches are not exclusive, two teams can hire the same one (AI setup already
                # allows it); add a hired-coach set if the C# port or design makes coaches unique
                match_reward(c, sim.mode, t, t["state"], won, ai_coin_scale(c, me, t))
                spend_greedy(sim.ai_rng, t["state"], t, sim.pool, c)  # AI keeps one habit, see spend_policy


def pay_player(sim, season_id, s, week, won):
    """After the player's game: match and training XP, coins, spending, and the journey row."""
    c, me, state = sim.c, sim.me, sim.state
    xp_gain, coins = match_reward(c, sim.mode, me, state, won)
    bought, dup_xp = SPEND_POLICIES[c["spend_policy"]](sim.pack_rng, state, me, sim.pool, c)
    xp_gain += dup_xp
    if sim.rows: sim.journey.append({"mode": sim.mode, "run": sim.run_i, "season": s, "week": week, "season_id": season_id,
                        "result": "W" if won else "L", "xp_gained": round(xp_gain, 2),
                        "total_xp": floor_xp(state["xp"]), "tier": tier_of(state["xp"]),
                        "coins_earned": coins, "wallet": state["coins"],
                        "weight_room": me["facilities"]["weight_room"], "film_room": me["facilities"]["film_room"],
                        "rehab_center": me["facilities"]["rehab_center"], "upgrades_bought": " ".join(bought),
                        "team_strength": round(strength(me, c), 2)})


def close_season(sim, season_id, s, rec):
    """Season table rows, then the player's season-end XP and coins on their last journey row.
    Always records one small summary of the player's season in sim.player_seasons."""
    c, teams, me, state, journey = sim.c, sim.teams, sim.me, sim.state, sim.journey
    order = sorted(rec, key=lambda i: (-rec[i]["w"], -(rec[i]["pf"] - rec[i]["pa"]), -rec[i]["pf"], teams[i]["team_id"]))
    for place, i in enumerate(order, 1):
        r, t = rec[i], teams[i]
        if sim.rows: sim.standings.append({"schema_version": SCHEMA_VERSION, "source": "simulator", "mode": sim.mode, "season_id": season_id,
                              "team_id": t["team_id"], "team_name": t["team_name"], "is_player_team": t is me,
                              "games_played": r["w"] + r["l"], "wins": r["w"], "losses": r["l"],
                              "standing_points": r["w"] * c["points_per_win"], "points_for": r["pf"], "points_against": r["pa"],
                              "point_diff": r["pf"] - r["pa"], "placement": place, "team_strength": round(strength(t, c), 2)})
        if t is me:
            place = shared_placement(rec, i)  # the reward uses the tie rule, the table keeps a full order
            sxp, scoins = season_reward(c, sim.mode, me, state, place)
            sim.player_seasons.append({"run": sim.run_i, "season": s,
                                       "win_rate": r["w"] / (r["w"] + r["l"]), "strength": strength(me, c),
                                       "xp": state["xp"], "wallet": state["coins"], "placement": place,
                                       "coins_earned": state["earned"]})
            if journey:
                journey[-1]["season_bonus_xp"] = round(sxp, 2); journey[-1]["season_bonus_coins"] = scoins
                journey[-1]["placement"] = place; journey[-1]["wallet"] = state["coins"]
                journey[-1]["total_xp"] = floor_xp(state["xp"]); journey[-1]["tier"] = tier_of(state["xp"])
                for f in FACILITIES: journey[-1][f] = me["facilities"][f]
                journey[-1]["team_strength"] = round(strength(me, c), 2)
                journey[-1]["lineup_cards"] = lineup_text(me["lineup"])
        elif sim.ai_grows:
            season_reward(c, sim.mode, t, t["state"], shared_placement(rec, i), ai_coin_scale(c, me, t))


def run(runs, seasons, seed, mode="results", model=MODEL_VERSION, overrides=None):
    """mode results = coins from game results. mode lump = 1,200,000 at start (today).
    overrides = {setting: value} merged over a copy of CONFIG, see settings().
    model 0.4 = coach model plus team growth (cards into the roster, coach hiring).
    Returns the full rows: (games, season table, player journey)."""
    sim = simulate(runs, seasons, seed, mode, model, overrides, rows=True)
    return sim.games, sim.standings, sim.journey


def run_aggregates(runs, seasons, seed, mode="results", model=MODEL_VERSION, overrides=None):
    """Same simulation as run(), but builds no rows: returns per-season mean, p10 and p90
    of the player's win rate, strength, XP, wallet and placement (see gos/aggregate.py)."""
    return aggregate(simulate(runs, seasons, seed, mode, model, overrides, rows=False).player_seasons)


def simulate(runs, seasons, seed, mode, model, overrides, rows):
    """The simulation loop. rows=False skips every game, table and journey row; the random
    draws and the player's season summaries are identical either way."""
    if model not in MODELS:
        raise ValueError(f"unknown model {model!r}, expected one of {MODELS}")
    c = settings(overrides)
    sim = SimpleNamespace(c=c, mode=mode, seed=seed, rows=rows, pool=coach_pool(), ai_grows=c["ai_growth"] != "none",
                          start_coaches=c["player_start_coaches"], games=[], standings=[], journey=[],
                          player_seasons=[])
    for run_i in range(1, runs + 1):
        # One stream per job, so a change in one (say, packs bought) cannot shift the others.
        setup_rng, sim.match_rng, sim.score_rng, sim.pack_rng, sim.ai_rng = (
            random.Random(f"{seed}:{job}:{run_i}") for job in ("setup", "matches", "scores", "packs", "ai"))
        sim.run_i = run_i
        start_run(sim, setup_rng)
        for s in range(1, seasons + 1):
            season_id = f"R{run_i:03d}-S{s:02d}"
            rec = {i: {"w": 0, "l": 0, "pf": 0, "pa": 0, "streak": 0} for i in range(len(sim.teams))}
            for week, pairs in enumerate(round_robin(len(sim.teams), c["weeks_per_season"]), 1):
                play_week(sim, season_id, s, week, pairs, rec)
            close_season(sim, season_id, s, rec)
    return sim
