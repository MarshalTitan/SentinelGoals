using Newtonsoft.Json;

namespace SentinelGoals;

internal static class CounterQueueTests
{
    internal static void Run(Action<bool,string> check)
    {
        var settings = new Settings();
        var journal = settings.Open(1);
        var watch = new AchievementWatch(null!, null!, null!);
        AchievementInfo Row(uint id, int? target = 1) =>
            new(id, $"Entry {id}", "Catch", 0, "Fisher", "", 0, Prize.None, 0, target, 5, 34);
        AchievementInfo[] page = [Row(2564), Row(2755), Row(2833,45),
            Row(2834,null) with { Prerequisites = [2245,2833] }, Row(42), Row(43)];
        foreach (var row in page) watch.Catalog[row.Id] = row;
        watch.Catalog[2245] = Row(2245,204);
        watch.Catalog[44] = Row(44) with { Kind = 13 };
        watch.Catalog[45] = Row(45) with { CategoryId = 38 };
        watch.BuiltIndex();
        watch.PublishCompletions([2245]);
        journal.Earned.Add(2245);
        watch.Focus(page,0,4,100);
        watch.Plan(100,journal,true,true);
        watch.Plan(101,journal,true,true);
        check(watch.Remaining==7 && !watch.Waiting(2245) && !watch.Waiting(44),
            "Default sync deduplicates eligible rows and excludes legacy and earned rows");
        check(watch.Pick(journal,100,true,true)==2564 && watch.Pick(journal,100,false,true)==0,
            "Visible entries first, automatic sync can be disabled");
        watch.Focus(page,4,4,101);
        check(watch.Pick(journal,101,true,true)==42, "New page immediately reprioritizes the list");
        watch.Focus([page[2],page[3]],0,4,102);
        check(watch.Pick(journal,102,true,true)==2833,"New filter reprioritizes visible results");
        watch.Focus(page,0,4,103);
        watch.Schedule(2564,103);
        check(watch.Pick(journal,9999,true,true)==0 &&
            !AchievementWatch.IsFresh(default,new(2755,0,1),2564,true),"One request in flight and unrelated answers ignored");
        watch.Pause(104);
        check(watch.Pick(journal,3602,true,true)==0,"Cooldown survives a transition");
        watch.Miss(2564,3603,"timeout");
        check(watch.Pick(journal,3604,true,true)==2755 && !watch.Readings.ContainsKey(2564),
            "A timeout cannot become zero or block later counters");
        check(watch.Record(journal,new(2755,0,1),Goal.Day) && watch.StateLabel(2755,false)=="Verified zero",
            "Only a verified reply creates zero progress");
        check(!watch.Record(journal,new(2833,2,70),Goal.Day) && watch.Record(journal,new(2833,12,45),Goal.Day),
            "Reject mismatched target and retain 12 of 45");
        check(watch.Pick(journal,33603,true,true)==2564, "Retry at 30 seconds");
        watch.Miss(2564,33603,"timeout");
        check(watch.StateLabel(2564,false)=="Unavailable" && watch.Failures==1 &&
            watch.Pick(journal,90000,true,true)==2834,"Retry ceiling allows the compound entry to proceed");
        check(watch.Catalog[2834].Prerequisites.Count(journal.Earned.Contains)==1 &&
            !journal.Earned.Contains(2834),"One verified prerequisite does not award an unlock");
        journal.Goals.Add(new Goal { Source=Counter.Achievement, Row=43, Pinned=true });
        check(watch.Pick(journal,90001,true,false)==43,"Pinned rows precede remaining filtered results");
        journal.PauseCounters=true;
        check(watch.Pick(journal,90002,true,true)==0,"Pause applies to both windows");
        journal.PauseCounters=false;
        watch.RefreshPage();
        watch.RefreshPage();
        check(watch.Pick(journal,90003,false,true)==2564 && watch.Remaining==7,
            "Repeated manual refresh schedules each row once");
        watch.Reset();
        var reload=JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(settings))!;
        watch.RestoreCounters(reload.Open(2),DateTimeOffset.UtcNow);
        check(watch.Remaining==0 && watch.Readings.Count==0,"No counters or work cross characters");
        watch.Reset();
        watch.RestoreCounters(reload.Open(1),DateTimeOffset.UtcNow);
        check(watch.Readings[2833].Current==12 && watch.Readings[2755].Current==0 &&
            !watch.FreshCounter(2833,DateTimeOffset.UtcNow) && !watch.Readings.ContainsKey(2564),
            "Restored readings display immediately but do not become live IPC measurements");
        watch.PublishCompletions([2245,2833]);
        check(watch.StateLabel(2833,true)=="Completed","Known unlock beats saved progress");
        check(settings.AutomaticCounters && settings.BackgroundCounters,"New and upgraded journals sync by default");
    }
}
