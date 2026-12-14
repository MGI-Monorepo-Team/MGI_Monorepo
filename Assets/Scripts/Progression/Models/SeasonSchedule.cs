using System;
using System.Globalization;
using System.IO;
using UnityEngine;

/// <summary>
/// Which season a player is in and when they last played, saved per player as
/// progression/season_state.json so a season carries over from one launch to the next.
///
/// Days are the device's local calendar days, so the daily match comes back at midnight. A
/// saved date later than today (the clock was set back) still counts as played.
/// </summary>
[Serializable]
public class SeasonSchedule
{
    private const string FileName = "season_state.json";
    private const string DayFormat = "yyyy-MM-dd";

    public string current_season_id;
    public string last_match_date;
    public int matches_on_last_date;

    public static SeasonSchedule Load(string playerId)
    {
        try
        {
            string path = FilePathResolver.GetProgressionPath(playerId, FileName);
            if (File.Exists(path))
                return JsonUtility.FromJson<SeasonSchedule>(File.ReadAllText(path)) ?? new SeasonSchedule();
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SeasonSchedule] Could not read the season schedule for {playerId}: {ex.Message}");
        }

        return new SeasonSchedule();
    }

    public void Save(string playerId)
    {
        try
        {
            File.WriteAllText(FilePathResolver.GetProgressionPath(playerId, FileName), JsonUtility.ToJson(this, true));
        }
        catch (Exception ex)
        {
            Debug.LogError($"[SeasonSchedule] Could not save the season schedule for {playerId}: {ex.Message}");
        }
    }

    /// <summary>Matches already used up on <paramref name="now"/>'s calendar day.</summary>
    public int MatchesPlayedOn(DateTime now)
    {
        if (string.IsNullOrEmpty(last_match_date)) return 0;

        return string.CompareOrdinal(last_match_date, Day(now)) >= 0 ? matches_on_last_date : 0;
    }

    public void RecordMatch(DateTime now)
    {
        int already = MatchesPlayedOn(now);
        // A later saved date is kept, so setting the clock back does not reopen earlier days.
        if (string.IsNullOrEmpty(last_match_date) || string.CompareOrdinal(last_match_date, Day(now)) < 0)
            last_match_date = Day(now);
        matches_on_last_date = already + 1;
    }

    private static string Day(DateTime time) => time.ToString(DayFormat, CultureInfo.InvariantCulture);
}
