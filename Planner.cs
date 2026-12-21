using SentinelCore.Diagnostics;

namespace SentinelGoals;

internal readonly record struct Credit(Counter Kind, uint Row = 0)
{
    public bool Matches(Goal goal) => !goal.Archived && goal.Source == Kind && Kind.Describe().Kind == Evidence.Local
        && (Kind != Counter.SpecificDuty || Row > 0 && Row == goal.Row);

    // Never credit an unconfirmed alert, a removal or a message from the wrong provider.
    public static Credit? From(SentinelSignal value) => (value.Source, value.Kind) switch
    {
        (SignalSource.SRank, SignalKind.ConfirmedS) => new(Counter.SRank),
        (SignalSource.Train, SignalKind.ConfirmedA) => new(Counter.ARank),
        (SignalSource.Leves, SignalKind.LeveCompleted) => new(Counter.Battleleves),
        (SignalSource.Hub, SignalKind.MapAdded) => new(Counter.MapsAdded),
        _ => null
    };
}

internal readonly record struct Advice(string Title, string Body, string Context, bool Held = false);

internal static class Planner
{
    public static readonly string[] Activities =
    [
        "Unassigned", "Fishing", "Hunts", "Battleleves", "Dungeons", "Trials", "Raids",
        "PvP", "Treasure maps", "Crafting", "Gathering", "Deep dungeons", "Blue mage", "Sightseeing"
    ];

    internal static int Minutes(Pursuit p) => p switch
    {
        Pursuit.Battleleves or Pursuit.Fishing or Pursuit.Crafting or Pursuit.Gathering => 15,
        Pursuit.PvP or Pursuit.Trials or Pursuit.Sightseeing => 30,
        Pursuit.Hunts or Pursuit.Dungeons or Pursuit.Raids or Pursuit.BlueMage => 45,
        _ => 60
    };

    public static Advice Suggest(IEnumerable<Goal> goals, int today, bool busy, int window, int reserve)
    {
        if (busy || window == -2)
            return new("Activity in progress", "Suggestions resume after the current activity or reservation.", "On hold", true);
        if (window == 0)
            return new("Big Fish window open", "Scheduler reports an active window. Keeping other activities clear.", "Fishing", true);
        if (window > 0 && window <= reserve + 1)
            return new("Keep this time clear", $"Your next Big Fish window starts in {window} min.", "Reserved", true);
        string context = window > 0 ? $"Fish in {window} min" : "No forecast";
        var grouped = goals.Where(g => !g.Archived && !g.Done && g.Activity != Pursuit.Other)
            .GroupBy(g => g.Activity)
            .Select(group => new
            {
                Activity = group.Key, Duration = Minutes(group.Key),
                Goals = group.OrderByDescending(g => g.Priority).ThenBy(g => g.DueDay == 0 ? int.MaxValue : g.DueDay).ToArray(),
                Weight = group.Sum(g => 1 + g.Priority + (g.DueDay > 0 && g.DueDay <= today + 7 ? 2 : 0))
            })
            .Where(group => group.Goals.Length > 1)
            .OrderByDescending(group => group.Weight).ThenBy(group => group.Duration).ToArray();
        // Scheduler rounds up to the next minute. Reserve one extra minute at the boundary.
        var best = grouped.FirstOrDefault(group => window < 0 || group.Duration + reserve + 1 <= window);
        if (best is null)
            return grouped.Length > 0
                ? new("No overlap fits", "Keep the remaining time free for the next fishing window.", context, true)
                : new("Find a shared activity", "Assign the same activity to two open goals for a suggestion.", context);
        string label = Activities[(int)best.Activity];
        var names = string.Join("  ·  ", best.Goals.Take(3).Select(g => g.Name));
        return new($"{label} could advance {best.Goals.Length} goals", $"Allow ~{best.Duration} min   /   {names}", context);
    }
}
