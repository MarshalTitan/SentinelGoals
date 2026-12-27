using System.Globalization;
using System.Security.Cryptography;
using SentinelCore.UI;

namespace SentinelGoals;

public sealed class Settings : SentinelPreferences
{
    public Dictionary<string, Journal> Characters { get; set; } = [];
    public bool AutomaticCounters { get; set; } = true;
    public bool BackgroundCounters { get; set; } = true;
    public bool HasAchievementPage { get; set; }
    public bool HasRoadmapPage {get;set;}
    public bool Overlay { get; set; }
    public bool OverlayMinimized { get; set; }
    public float? OverlayOpacity { get; set; }
    public bool LockOverlay { get; set; }
    public int OverlayRows { get; set; } = 3;
    public float OverlayX { get; set; } = 60;
    public float OverlayY { get; set; } = 120;
    public bool Notifications { get; set; } = true;
    public int ReserveMinutes { get; set; } = 15;

    internal static string Key(ulong id)
    {
        ArgumentOutOfRangeException.ThrowIfZero(id);
        return Convert.ToHexString(SHA256.HashData(BitConverter.GetBytes(id)));
    }

    internal Journal Open(ulong id)
    {
        Characters ??= [];
        string key = Key(id);
        if (!Characters.TryGetValue(key, out var journal) || journal is null)
            Characters[key] = journal = new();
        journal.Goals ??= [];
        journal.Earned ??= [];
        journal.Counters ??= [];
        journal.NativeDates ??= [];
        journal.Plans ??= [];
        journal.Earned.Remove(0);
        journal.Goals.RemoveAll(g => g == null);
        foreach (var g in journal.Goals)
        {
            g.Normalize();
            if (g.Achievement && g.Unlocked && g.Row != 0) journal.Earned.Add(g.Row);
        }
        foreach (var g in journal.Goals)
            if (g.Achievement && journal.Earned.Contains(g.Row)) g.ConfirmUnlock(Goal.Day);
        return journal;
    }
}

public enum Counter
{
    Manual, BigFish, Fish, Mounts, Minions, Achievements, Achievement, JobLevel,
    SRank, ARank, Battleleves, Duties, SpecificDuty, PvP, MapsAdded, Accessories, BlueSpells
}

public enum Pursuit
{
    Other, Fishing, Hunts, Battleleves, Dungeons, Trials, Raids, PvP,
    TreasureMaps, Crafting, Gathering, DeepDungeons, BlueMage, Sightseeing
}

internal enum Evidence { Manual, Local, Game }

internal readonly record struct Source(string Label, Evidence Kind, string Detail, Pursuit Activity = Pursuit.Other,
    string Unit = "left", bool Pick = false);

internal static class Sources
{
    public static readonly Counter[] All = Enum.GetValues<Counter>();
    public static Source Describe(this Counter c) => c switch
    {
        Counter.BigFish => new("Big Fish", Evidence.Game, "Distinct fishing log entries marked as Big Fish.", Pursuit.Fishing, "catches"),
        Counter.Fish => new("Fishing log", Evidence.Game, "Distinct rod catches in the fishing log, excluding spearfishing.", Pursuit.Fishing, "catches"),
        Counter.Mounts => new("Mount collection", Evidence.Game, "Unlocked mounts with a catalog entry."),
        Counter.Minions => new("Minion collection", Evidence.Game, "Unlocked minions with a catalog entry."),
        Counter.Accessories => new("Fashion accessories", Evidence.Game, "Unlocked fashion accessories in the game catalog."),
        Counter.BlueSpells => new("Blue mage spells", Evidence.Game, "Learned spells in the blue magic log.", Pursuit.BlueMage, "spells"),
        Counter.Achievements => new("Achievements earned", Evidence.Game, "All named achievements completed. The list loads automatically when available."),
        Counter.Achievement => new("One achievement", Evidence.Game, "Verified progress. Manage automatic reading in Achievements → Sync options.", Pick: true),
        Counter.JobLevel => new("Class or job level", Evidence.Game, "Actual level before level sync.", Unit: "levels", Pick: true),
        Counter.SRank => new("S rank hunts", Evidence.Local, "New confirmed credits reported by S Rank Sentinel.", Pursuit.Hunts, "kills"),
        Counter.ARank => new("A rank hunts", Evidence.Local, "New confirmed credits reported by Sentinel Train.", Pursuit.Hunts, "kills"),
        Counter.Battleleves => new("Battleleves", Evidence.Local, "New completed leves reported by Sentinel Leves.", Pursuit.Battleleves, "leves"),
        Counter.Duties => new("Duty clears", Evidence.Local, "Successful duty completion events observed by Dalamud.", Unit: "runs"),
        Counter.SpecificDuty => new("One duty", Evidence.Local, "Only clears matching the selected duty ID.", Unit: "runs", Pick: true),
        Counter.PvP => new("PvP duties", Evidence.Local, "Duty completions observed during PvP. Includes losses.", Pursuit.PvP, "matches"),
        Counter.MapsAdded => new("Maps queued", Evidence.Local, "Entries added to the Sentinel Hub map queue. Does not count clears.", Pursuit.TreasureMaps, "maps"),
        _ => new("Custom counter", Evidence.Manual, "Set a starting value and adjust it by hand.")
    };

    public static string Label(this Evidence kind) => kind switch
    {
        Evidence.Game => "Game",
        Evidence.Local => "Local",
        _ => "Manual"
    };
}

public sealed class Journal
{
    public List<Goal> Goals { get; set; } = [];
    // Only affirmative native evidence survives a reload. A missing bit on
    // a later scan cannot invalidate a previously observed unlock.
    public Dictionary<uint,int> NativeDates {get;set;}=[];
    public Dictionary<uint,GoalOptions> Plans {get;set;}=[];
    public HashSet<uint> Earned { get; set; } = [];
    public Dictionary<uint, VerifiedCounter> Counters { get; set; } = [];
    public DateTimeOffset? LastCounterSync { get; set; }
    public bool PauseCounters { get; set; }
    public DateTimeOffset? LastAchievementSync { get; set; }
    public bool ShareHud { get; set; }
    public bool ShareHudLabels { get; set; }
    public bool ShareDuo { get; set; }
    public bool ShareRoster { get; set; }
    public bool CustomOrder { get; set; }
    internal string DuoTotals() => ShareDuo
        ? FormattableString.Invariant($"{Goals.Count(g => !g.Archived)}|{Goals.Count(g => !g.Archived && g.Done)}|{Goals.Count(g => !g.Archived && g.Pinned)}")
        : "";

    internal bool Move(Goal goal, int offset)
    {
        var order = Active.ToList();
        int from = order.IndexOf(goal), to = from + offset;
        if (from < 0 || to < 0 || to >= order.Count || goal.Pinned != order[to].Pinned) return false;
        (order[from], order[to]) = (order[to], order[from]);
        Goals = [.. order, .. Goals.Where(g => g.Archived)];
        CustomOrder = true;
        return true;
    }

    internal IEnumerable<Goal> Active => Goals.Where(g => !g.Archived)
        .OrderByDescending(g => g.Pinned).ThenByDescending(g => CustomOrder ? 0 : g.Priority).ThenBy(g => CustomOrder || g.DueDay == 0 ? int.MaxValue : g.DueDay);
    internal IEnumerable<Goal> Pinned => Active.Where(g => g.Pinned);

    internal string Summary(int day)
    {
        var lines = Pinned.Take(2).Select(g =>
        {
            var name = g.Source == Counter.Manual ? "Custom goal" : g.Source.Describe().Label;
            if (!g.HasValue || g.CountBehindUnlock) return $"{name}  {(g.Done ? "Complete" : "Waiting")}";
            var value = $"{g.Current:N0}/{g.Target:N0}";
            if (!g.Measured(day)) return $"{name}  {value}  (saved)";
            return $"{name}  {value}  {Goal.Signed(g.Gain(day, day))} today";
        });
        var result = string.Join("\n", lines);
        return result.Length == 0 ? "Pin a goal in Sentinel Goals" : result;
    }
}

public sealed class Goal
{
    internal const int Max = 999_999_999;
    public string Name { get; set; } = "";
    public Counter Source { get; set; }
    public uint Row { get; set; }
    public string RowName { get; set; } = "";
    public Pursuit Activity { get; set; }
    public int Priority { get; set; } = 1;
    public int DueDay { get; set; }
    public bool Pinned { get; set; }
    public bool Archived { get; set; }
    public bool Notify { get; set; } = true;
    public int MilestonePercent { get; set; } = 25;
    public int Target { get; set; } = 1;
    public int Current { get; set; }
    public int Baseline { get; set; }
    public int FirstDay { get; set; }
    public int High { get; set; }
    public Dictionary<int, int> Daily { get; set; } = [];

    // v1 stored a 0/1 completion flag for a single achievement. Retain it as unlock
    // evidence only. A numeric reading must establish its own independent baseline.
    public bool ShareCounter { get; set; }
    public bool NumericAchievement { get; set; }
    public bool Unlocked { get; set; }
    public int CompletionDay { get; set; }
    public int LastReadDay { get; set; }
    public HashSet<int> ReadDays { get; set; } = [];
    internal bool Achievement => Source == Counter.Achievement;
    internal bool HasValue => FirstDay > 0 && (!Achievement || NumericAchievement);
    internal bool CountBehindUnlock => Achievement && Unlocked && (!HasValue || Current < Target);
    internal bool Measured(int day) => HasValue && (!Achievement || day == FirstDay || day == LastReadDay ||
        ReadDays.Contains(day) || Daily.ContainsKey(day));
    internal string Figure => CountBehindUnlock ? "Complete" : HasValue ? $"{Current:N0} / {Target:N0}" : "Unavailable";
    internal string Rate => Done ? "Done" : Achievement && HasValue && Current == Target ? "At cap" : HasValue ? $"{Math.Min(99.9, (double)Current * 100 / Target):0.#}%" : "—";

    internal bool ConfirmUnlock(int day)
    {
        if (!Achievement || Archived || Unlocked || day <= 0) return false;
        Unlocked = true;
        if (CompletionDay == 0) CompletionDay = day;
        return true;
    }

    internal bool Accepts(ProgressReading reading, int day)
        => Achievement && !Archived && Row == reading.Id && reading.Valid && day > 0
        && (!Unlocked || reading.Current == reading.Required)
        && (!NumericAchievement || (Target == reading.Required && Current <= reading.Current && day >= LastReadDay));

    internal bool BeginReading(ProgressReading reading, int day)
    {
        if (!Accepts(reading, day)) return false;
        if (!NumericAchievement)
        {
            NumericAchievement = true;
            FirstDay = Current = Baseline = High = 0;
            Target = (int)reading.Required;
            Daily.Clear();
        }
        if (ReadDays.Add(day) && ReadDays.Count > 400) ReadDays.RemoveWhere(d => d <= day - 400);
        LastReadDay = day;
        return true;
    }

    internal int Remaining => Achievement && Unlocked ? 0 : Math.Max(0, Target - Current);
    internal bool Done => Achievement ? Unlocked : HasValue && Remaining == 0;
    internal float Fraction => Math.Min(1, (float)Current / Math.Max(1, Target));
    internal int Percent => (int)Math.Min(100L, Current * 100L / Math.Max(1, Target));
    internal int Lifetime => Current - Baseline;
    internal static int Day => DateOnly.FromDateTime(DateTime.UtcNow).DayNumber;
    internal static string Signed(int count) => count.ToString("+#,0;-#,0;0", CultureInfo.InvariantCulture);
    internal string Due => DueDay > 0 ? DateOnly.FromDayNumber(DueDay).ToString("MMM d, yyyy") : "No deadline";

    internal void Normalize()
    {
        Daily ??= [];
        ReadDays ??= [];
        Name = string.IsNullOrWhiteSpace(Name) ? Source.Describe().Label : Name.Trim();
        RowName ??= "";
        Priority = Math.Clamp(Priority, 0, 2);
        if (Achievement && !NumericAchievement && FirstDay > 0 && Current >= 1)
        {
            Unlocked = true;
            if (CompletionDay == 0)
                CompletionDay = Daily.Where(pair => pair.Value > 0).Select(pair => pair.Key).DefaultIfEmpty(FirstDay).Max();
        }
        Target = Achievement && !NumericAchievement ? 1 : Math.Clamp(Target, 1, Max);
        if (CompletionDay < 0 || CompletionDay > DateOnly.MaxValue.DayNumber) CompletionDay = 0;
        Current = Math.Clamp(Current, 0, Max);
        Baseline = Math.Clamp(Baseline, 0, Max);
        High = Math.Clamp(High, Current, Max);
        if (DueDay < 1 || DueDay > DateOnly.MaxValue.DayNumber) DueDay = 0;
        if (MilestonePercent is not (10 or 25 or 50 or 100)) MilestonePercent = 25;
        if (!Enum.IsDefined(Activity)) Activity = Pursuit.Other;
    }

    // A snapshot establishes a baseline. Failed reads, scans in progress and stale
    // lower unlock counts must never introduce a gain, loss or milestone.
    internal int Observe(int value, int day)
    {
        if (Archived || day <= 0 || value < 0 || value > Max || Achievement && !NumericAchievement) return 0;
        bool alreadyComplete = Achievement && Unlocked;
        if (!HasValue)
        {
            FirstDay = day;
            Baseline = Current = High = value;
            return 0;
        }
        if (day < FirstDay || value == Current || value < Current && Source != Counter.Manual) return 0;
        var delta = value - Current;
        var total = Daily.GetValueOrDefault(day) + delta;
        if (total == 0) Daily.Remove(day);
        else Daily[day] = total;
        if (Daily.Count > 400)
            foreach (var key in Daily.Keys.Where(key => key <= day - 400).ToArray()) Daily.Remove(key);
        var previous = Math.Min(100L, High * 100L / Target);
        Current = value;
        High = Math.Max(High, value);
        // A counter at its cap can still be waiting for a native unlock.
        return !(Achievement && value >= Target) && !alreadyComplete && Notify && Percent / MilestonePercent > previous / MilestonePercent
            ? Percent / MilestonePercent * MilestonePercent : 0;
    }

    internal int Gain(int start, int end)
    {
        long sum = 0;
        for (var d = start; d <= end; ++d) sum += Daily.GetValueOrDefault(d);
        return (int)Math.Clamp(sum, -Max, Max);
    }

    internal (int Today, int Week, int Month, int Lifetime) Gains(int day)
    {
        var date = DateOnly.FromDayNumber(day);
        return (Gain(day, day), Gain(day - ((int)date.DayOfWeek + 6) % 7, day),
            Gain(day - date.Day + 1, day), Lifetime);
    }

    internal int? Estimate(int day)
    {
        if (!HasValue || Done || day <= FirstDay) return null;
        var start = Math.Max(FirstDay, day - 27);
        var gain = Gain(start, day);
        if (gain <= 0) return null;
        var days = (long)Math.Ceiling(Remaining * (double)(day - start + 1) / gain);
        return days <= DateOnly.MaxValue.DayNumber - day ? day + (int)days : null;
    }
}
