namespace SentinelGoals;

internal enum Availability { Current, Legacy, Removed, Limited, Unknown }

internal struct SyncTotals
{
    internal int Total, Earned, Obtainable, Remaining, Started, Legacy, Unknown;
    internal void Include(AchievementInfo row, bool? complete, bool progressing)
    {
        Total++;
        if (complete == true) Earned++;
        if (complete == null) Unknown++;
        if (progressing && complete != true) Started++;
        switch (AchievementPlan.Classify(row))
        {
            case Availability.Legacy: Legacy++; break;
            case Availability.Current:
                Obtainable++;
                if (complete == false) Remaining++;
                break;
        }
    }
}

internal readonly record struct PlayerContext(int Job, ulong Unlocked, string Place);
internal readonly record struct Recommendation(Pursuit Activity, int Score, double Ratio, bool Here, bool OnJob,
    bool? JobUnlocked, int Related, int? Days, bool Reward)
{
    internal string Reason
    {
        get
        {
            var reasons = new List<string>();
            if (Ratio >= 0) reasons.Add(Ratio >= 1 ? "counter at cap" : $"{Ratio:P1} measured");
            if (Here) reasons.Add("mentions this area");
            if (OnJob) reasons.Add("current job");
            else if (JobUnlocked.HasValue) reasons.Add(JobUnlocked.Value ? "matching job unlocked" : "check job requirements");
            if (Reward) reasons.Add("reward");
            if (Days.HasValue) reasons.Add($"about {Days} days at your pace");
            if (Activity != Pursuit.Other)
            {
                reasons.Add($"allow ~{Planner.Minutes(Activity)} min per session");
                if (Related > 1) reasons.Add($"{Related} matches in {Planner.Activities[(int)Activity]}");
            }
            return reasons.Count == 0 ? "No activity estimate available." : string.Join("  ·  ", reasons);
        }
    }
}

internal static class AchievementPlan
{
    internal static readonly string[] AvailabilityOptions =
        ["Currently obtainable", "All eras", "Legacy", "Removed", "Seasonal / limited", "Earned legacy / removed", "Availability unknown"];
    internal static readonly string[] Order = ["Catalog order", "Recommended", "Closest to completion", "Rewards first"];

    // Localized descriptions and hide conditions are not evidence of retirement.
    // These are sheet IDs. In particular, generic Feast / Fold rows shared with
    // Crystalline Conflict are still current. Season/ranking windows vary.
    internal static Availability Classify(AchievementInfo row)
    {
        if (row.Kind == 13 || row.CategoryId is >= 54 and <= 61)
            return Availability.Legacy;
        if (row.Id is 1166 or >= 1419 and <= 1432 or >= 1734 and <= 1737 or >= 1743 and <= 1746
            or >= 2007 and <= 2012 or >= 2110 and <= 2114 or 2487 or 2488 or 2712 or 2713 or 2785 or 2786)
            return Availability.Removed;
        if (row.CategoryId is 8 or 38 || row.Id is >= 3276 and <= 3280 or >= 3837 and <= 3841 or 3900 or >= 4075 and <= 4077)
            return Availability.Limited;
        return row.CategoryId == 0 ? Availability.Unknown : Availability.Current;
    }

    internal static string Label(AchievementInfo row) => Classify(row) switch
    {
        Availability.Removed => "Unobtainable",
        Availability.Limited => "Seasonal / limited",
        Availability.Unknown => "Availability unknown",
        Availability.Legacy => "Legacy",
        _ => "Current"
    };

    internal static bool InScope(AchievementInfo row, int scope, bool? done)
    {
        var era = Classify(row);
        return scope switch
        {
            0 => era == Availability.Current,
            1 => true,
            2 => era == Availability.Legacy,
            3 => era == Availability.Removed,
            4 => era == Availability.Limited,
            5 => done == true && era is Availability.Legacy or Availability.Removed,
            6 => era == Availability.Unknown,
            _ => false
        };
    }

    internal static Pursuit Activity(AchievementInfo row, bool azure = false)
    {
        if (azure || row.Id is >= 2194 and <= 2211 or 2244 or >= 2446 and <= 2473
            or >= 2725 and <= 2738 or >= 3316 and <= 3329 || row.Jobs == (1UL << 36))
            return Pursuit.BlueMage;
        if(row.Leve) return row.CounterKey switch
        {
            19 or >=181 and <=188 => Pursuit.Crafting,
            179 or 189 or 190 => Pursuit.Gathering,
            191 => Pursuit.Fishing,
            _ => Pursuit.Battleleves
        };
        return row.CategoryId switch
        {
            2 or 49 => Pursuit.Dungeons,
            3 => Pursuit.Trials,
            4 => Pursuit.Raids,
            5 => Pursuit.Hunts,
            6 => Pursuit.TreasureMaps,
            >= 7 and <= 11 => Pursuit.PvP,
            15 or >= 24 and <= 31 => Pursuit.Crafting,
            16 or 32 or 33 => Pursuit.Gathering,
            34 => Pursuit.Fishing,
            36 => Pursuit.Battleleves,
            39 => Pursuit.Sightseeing,
            _ => Pursuit.Other
        };
    }

    private static readonly string[] NoTools = [], Ranks = ["SRankSentinel", "SentinelTrain"],
        Trains = ["SentinelTrain", "SRankSentinel"], Maps = ["SentinelSpoils"], Duties = ["SentinelFarms"],
        Leves = ["SentinelLeves"], Workshop = ["SentinelWorkshop"], Azure = ["SentinelAzure"],
        PvP = ["PvPSentinel"], Fish = ["SentinelScheduler"];
    internal static string[] RelatedTools(AchievementInfo info,Pursuit p)
    {
        var tools=Tools(p,info.Id);
        return info.Leve && !tools.Contains("SentinelLeves") ? ["SentinelLeves", ..tools] : tools;
    }

    internal static string[] Tools(Pursuit p, uint id) => p switch
    {
        Pursuit.Hunts => id is >= 969 and <= 972 or >= 983 and <= 986 or 1261 or 1262 or 1911 or 1914 or
            >= 1916 and <= 1918 or >= 2350 and <= 2352 or >= 2994 and <= 2996 or >= 3531 and <= 3533 ? Trains : Ranks,
        Pursuit.TreasureMaps => Maps,
        Pursuit.Dungeons or Pursuit.Trials or Pursuit.Raids => Duties,
        Pursuit.Battleleves => Leves,
        Pursuit.Crafting or Pursuit.Gathering => Workshop,
        Pursuit.Fishing => Fish,
        Pursuit.BlueMage => Azure,
        Pursuit.PvP => PvP,
        _ => NoTools
    };

    internal static Recommendation Rank(AchievementInfo row, Pursuit activity, PlayerContext context,
        Goal? goal, ProgressReading reading, int related)
    {
        bool here = !string.IsNullOrWhiteSpace(context.Place) && context.Place.Length >= 3 &&
            (row.Name.Contains(context.Place, StringComparison.OrdinalIgnoreCase)
            || row.Requirement.Contains(context.Place, StringComparison.OrdinalIgnoreCase));
        bool currentJob = context.Job is > 0 and < 64 && (row.Jobs & (1UL << context.Job)) != 0;
        bool? unlocked = row.Jobs == 0 || context.Unlocked == 0 ? null : (row.Jobs & context.Unlocked) != 0;
        double ratio = reading.Valid ? (double)reading.Current / reading.Required :
            goal?.HasValue == true ? goal.Fraction : -1;
        int? days = goal?.Estimate(Goal.Day) - Goal.Day;
        int score = (int)(Math.Max(0, ratio) * 100) + (currentJob ? 24 : 0) + (here ? 30 : 0)
            + (unlocked == true ? 7 : unlocked == false ? -100 : 0) + (row.Prizes != Prize.None ? 9 : 0)
            + (days is > 0 and <= 7 ? 20 : 0) + (goal?.Pinned == true ? 12 : 0);
        if (activity != Pursuit.Other)
            score += Math.Min(8, Math.Max(0, related - 1)) + (60 - Planner.Minutes(activity)) / 5;
        if (Tools(activity, row.Id).Length > 0) score += 6;
        return new(activity, score, ratio, here, currentJob, unlocked, related, days, row.Prizes != Prize.None);
    }
}
