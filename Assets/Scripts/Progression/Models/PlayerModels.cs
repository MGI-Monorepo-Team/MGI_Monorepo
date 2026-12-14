using System;
using System.Collections.Generic;
using UnityEngine;


[System.Serializable]
public class Player
{
    public string player_id;
    public string display_name;
    public string created_at;
    public Player(string id, string name)
    {
        player_id = id;
        display_name = name;
        created_at = DateTime.UtcNow.ToString("o");
    }
}

[System.Serializable]
public class XpHistoryEntry
{
    public string id;
    public string player_id;
    public string timestamp;
    public float xp_gained;
    public string source;

    public XpHistoryEntry() {}


    public XpHistoryEntry(string playerId, float xpGained, string source)
    {
        id = Guid.NewGuid().ToString();
        player_id = playerId;
        timestamp = DateTime.UtcNow.ToString("o");
        xp_gained = xpGained;
        this.source = source;
    }


}

/// <summary>
/// Base XP amounts, read from progression.json's xp_reward_rules (the single source
/// of truth - there are no XP constants in code).
/// </summary>
public class XpRewardRules
{
    public int match_played;
    public int win;
    public int loss;
    public int training_per_week;
    public int season_1st;
    public int season_2nd;
    public int season_3rd;

    public int MatchXp(bool won) => match_played + (won ? win : loss);

    /// <summary>Season-end XP for a final placement; 0 below 3rd.</summary>
    public int SeasonRewardForPlacement(int placement)
    {
        switch (placement)
        {
            case 1: return season_1st;
            case 2: return season_2nd;
            case 3: return season_3rd;
            default: return 0;
        }
    }
}

/// <summary>
/// League ranks, from progression.json's league_ranks: an ordered ladder (lowest first) plus
/// how a season's final placement moves a player along it.
/// </summary>
public class LeagueRankConfig
{
    public class Rank
    {
        public string key;
        public string display_name;
    }

    public List<Rank> ladder = new List<Rank>();

    /// <summary>Finishing at or above this placement (1 = first) promotes one rank.</summary>
    public int promote_top;

    /// <summary>Finishing in this many places from the bottom of the table relegates one rank.</summary>
    public int relegate_bottom;

    public string LowestKey => ladder.Count > 0 ? ladder[0].key : null;

    public int IndexOf(string key) => ladder.FindIndex(r => r.key == key);

    public string DisplayName(string key)
    {
        int index = IndexOf(key);
        return index >= 0 ? ladder[index].display_name : null;
    }

    /// <summary>
    /// Rank after a season finishing in <paramref name="placement"/> of <paramref name="teamCount"/>
    /// teams, never leaving the ladder. Promotion is checked first, so in a table too small for
    /// both zones a top finisher is promoted rather than relegated.
    /// </summary>
    public string AfterSeason(string currentKey, int placement, int teamCount)
    {
        int index = Math.Max(0, IndexOf(currentKey));
        if (placement <= promote_top)
            index++;
        else if (placement > teamCount - relegate_bottom)
            index--;

        return ladder[Math.Max(0, Math.Min(ladder.Count - 1, index))].key;
    }
}

/// <summary>One season's promotion or relegation result, kept so a season is only ever applied once.</summary>
[System.Serializable]
public class LeagueRankChange
{
    public string season_id;
    public int placement;
    public int team_count;
    public string from_rank;
    public string to_rank;
    public string timestamp;
}

[System.Serializable]
public class PlayerProgressionState
{
    public string player_id;
    public float current_xp;
    public string current_tier;

    // Career league rank (a key of league_ranks.ladder in progression.json). Empty until the
    // config is available to place a new player on the lowest rank; saves from before league
    // ranks existed load with it empty and are placed the same way.
    public string league_rank;
    public List<LeagueRankChange> league_rank_history;

    public List<XpHistoryEntry> xp_history;

    public PlayerProgressionState(string playerId)
    {
        player_id = playerId;
        current_xp = 0;
        current_tier = "rookie";
        league_rank = string.Empty;
        league_rank_history = new List<LeagueRankChange>();
        xp_history = new List<XpHistoryEntry>();
    }
}
