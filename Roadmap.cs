using System.Text.RegularExpressions;

namespace SentinelGoals;

public sealed class GoalOptions
{
    public bool Shared {get;set;}
    public int PerDay {get;set;}
    public int PerWeek {get;set;}
    public uint Item {get;set;}
    public int Reserved {get;set;}
}

internal static partial class Roadmap
{
    [GeneratedRegex(@"\s+(?:[0-9]+|X{0,3}(?:IX|IV|V?I{1,3}|V|X))$",RegexOptions.CultureInvariant)]
    private static partial Regex Sequence();
    internal static string Key(AchievementInfo row)
    {
        var root=Sequence().Replace(row.Name.Trim(),"");
        // Similar titles in different categories or jobs must not be merged.
        return $"{row.CategoryId}|{row.Jobs}|{root}";
    }
    internal static AchievementInfo[][] Group(IEnumerable<AchievementInfo> source) =>
        source.GroupBy(Key).Select(g=>g.OrderBy(x=>x.SheetTarget??int.MaxValue).ThenBy(x=>x.Id).ToArray())
        .OrderByDescending(g=>g.Length).ThenBy(g=>g[0].Name).ToArray();
    internal static int? Forecast(Goal goal, int day, GoalOptions? limits, double multiplier=1)
    {
        if(goal.Done || goal.Remaining<=0 || goal.Estimate(day) is not int || multiplier<=0)return null;
        int from=Math.Max(goal.FirstDay,day-27);
        double rate=goal.Gain(from,day)*multiplier/(day-from+1);
        if(limits?.PerDay>0)rate=Math.Min(rate,limits.PerDay);
        if(limits?.PerWeek>0)rate=Math.Min(rate,limits.PerWeek/7d);
        double span=Math.Ceiling(goal.Remaining/rate);
        return span>0 && span<=DateOnly.MaxValue.DayNumber-day?day+(int)span:null;
    }

    internal static (int Active,int Together,int Record) CoProgress(IEnumerable<Goal> tracked,int day)
    {
        var counts=new int[28];
        foreach(var goal in tracked.Where(g=>g.Achievement).DistinctBy(g=>g.Row))
            foreach(var pair in goal.Daily)
                if(pair.Key>day-counts.Length && pair.Key<=day && pair.Value>0)counts[day-pair.Key]++;
        return (counts.Count(x=>x>0),counts.Count(x=>x>1),counts.Max());
    }

    internal static uint[] Shared(Journal journal)=>journal.Active.Where(g=>g.Achievement && g.Row>0 &&
        journal.Plans.GetValueOrDefault(g.Row)?.Shared==true).Select(g=>g.Row).Distinct().Take(12).ToArray();
    internal static Dictionary<uint,int> Needs(Journal journal)
    {
        var result=new Dictionary<uint,int>();
        foreach(var g in journal.Active.Where(g=>g.Achievement && !g.Done && !journal.Earned.Contains(g.Row)).DistinctBy(g=>g.Row))
            if(journal.Plans.GetValueOrDefault(g.Row) is {Item:>0,Reserved:>0} p)
                result[p.Item]=(int)Math.Min(Goal.Max,(long)result.GetValueOrDefault(p.Item)+p.Reserved);
        return result;
    }
    // A discovery timestamp cannot establish a historical unlock date. Keep exact
    // native events separate from scans, including the very first catalog scan.
    internal static int[] Calendar(Journal journal,int end)
    {
        var counts=new int[84];
        foreach(var d in journal.NativeDates.Values)
            if(d<=end && d>end-counts.Length)counts[end-d]++;
        return counts;
    }
}
