using Newtonsoft.Json;
using State = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.AchievementState;

namespace SentinelGoals;

internal static class CounterQueueTests
{
    internal static void Run(Action<bool,string> check)
    {
        RunLoginPass(check);
        RunVisiblePage(check);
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

    private static void RunLoginPass(Action<bool, string> check)
    {
        var settings = new Settings();
        using var feature = new Feature(settings, () => {}, null, null, null, null, null, null, null, null, null);
        var watch = feature.achievements = new(null!, null!, null!);
        AchievementInfo Row(uint id) => new(id, $"Entry {id}", "Test", 0, "Battle", "", 0,
            Prize.None, 0, 20, 5, 34);
        uint[] ids = [.. Enumerable.Range(300, 120).Select(i => (uint)i), 1555, 1983, 1987, 2408];
        foreach (uint id in ids) watch.Catalog[id] = Row(id);
        watch.Catalog[430] = Row(430); // Already earned.
        watch.Catalog[431] = Row(431) with { Kind = 13 };
        watch.Catalog[1166] = Row(1166); // Removed.
        watch.BuiltIndex();
        feature.SelectCharacter(11);
        uint Poll(long time, State slot = State.Invalid, ProgressReading value = default,
            bool viewing = false, string hold = "", bool nativeLog = false) =>
            watch.PollCounters(time, feature.Book!, feature, feature.AutoRead(viewing), viewing, hold, nativeLog, slot, value);
        void FinishList() => watch.FinishScan([430], feature.Book!, feature, DateTimeOffset.UtcNow, watch.Catalog.Count);

        check(feature.AutoRead(false) && Poll(2000) == 0 && watch.LoginProgress.Total == 0,
            "Login starts without opening any window and waits for a complete unlock list");
        FinishList();
        check(Poll(2500, hold: "In combat") == 0 && watch.LoginProgress == (0, 124, 0) &&
            watch.Remaining == 124 && !watch.HasPage, "Idle gate queues exactly the 124 current incomplete IDs");
        var requested = new HashSet<uint>();
        bool valid = true;
        for (int i = 0; i < ids.Length; i++)
        {
            long t = 3000 + i * 3500L;
            if (i == 86) FinishList(); // The five-minute refresh must not start another login pass.
            uint id = Poll(t);
            var reply = new ProgressReading(id, id % 20, 20);
            valid &= id != 0 && requested.Add(id) && Poll(t + 150, State.Requested) == 0 &&
                Poll(t + 300, State.Loaded, reply) == 0 && Poll(t + 3499, State.Loaded, reply) == 0 &&
                watch.LoginProgress == (i + 1, 124, 0);
        }
        check(valid && !watch.HasPage && requested.SetEquals(ids) && watch.Remaining == 0 &&
            feature.Book!.Counters.Count == 124, "Closed windows, 124 distinct automatic replies, no cooldown violations");
        check(watch.Readings[1555].Current == 15 && watch.Readings[2408].Current == 8 &&
            Poll(660000) == 0 && watch.LoginProgress == (124,124,0),
            "All pages populated. A periodic replan does not repeat the login pass");

        feature.SelectCharacter(0);
        feature.SelectCharacter(11);
        var saved = watch.Readings[300];
        check(watch.Completed == null && saved.Current == 0 && Feature.ShowResult(1, null, false, false, saved) &&
            !Feature.ShowResult(1, null, false, false, new(300,20,20)) &&
            watch.StateLabel(300, null) == "Last verified" && !watch.FreshCounter(300, DateTimeOffset.UtcNow),
            "Before list loading, a cached zero is visible but never becomes a live reading or unlock");
        FinishList();
        settings.BackgroundCounters = false;
        check(Poll(700000) == 0 && watch.LoginProgress.Total == 0, "Background opt-out is respected");
        settings.BackgroundCounters = true;
        settings.AutomaticCounters = false;
        check(Poll(700001) == 0 && watch.LoginProgress.Total == 0, "Automatic sync opt-out is respected");
        settings.AutomaticCounters = true;
        feature.Book!.PauseCounters = true;
        check(Poll(700002) == 0 && watch.LoginProgress.Total == 0, "A paused character does not start reading");
        feature.Book.PauseCounters = false;
        check(Poll(700003, nativeLog: true) == 0 && watch.Remaining == 124 &&
            watch.Readings.Count == 124 && watch.LoginProgress == (0,124,0),
            "Recent saved counters display immediately and all 124 requeue once for a new login");
        uint first = Poll(701000);
        uint focus = ids.First(id => id != first && id >= 1555);
        watch.Focus([watch.Catalog[focus]], 0, 1, 701200);
        check(first != 0 && Poll(701300, State.Loaded, new(first, 19, 20), true) == 0 &&
            Poll(704500, viewing: true) == focus && watch.LoginProgress == (1,124,0),
            "Opening Goals during background reading prioritizes the newly visible page without a duplicate");
        watch.Pause(704600);
        check(Poll(707999) == 0 && Poll(708000) != 0 && watch.LoginProgress == (1,124,0),
            "Changing areas resumes unfinished work without losing verified IDs");
        feature.SelectCharacter(0);
        feature.SelectCharacter(11);
        foreach (var id in ids.Take(90))
            feature.Book!.Goals.Add(new Goal { Source = Counter.Achievement, Pinned = true, Row = id });
        FinishList();
        requested.Clear();
        valid = true;
        for (int i = 0; i < ids.Length; ++i)
        {
            long t = 800000 + i * 3500L;
            uint id = Poll(t);
            valid &= id != 0 && requested.Add(id) && Poll(t + 150, State.Requested) == 0 &&
                Poll(t + 300, State.Loaded, new(id,19,20)) == 0;
        }
        check(valid && requested.SetEquals(ids) && watch.LoginProgress == (124,124,0) &&
            watch.Readings.Values.All(r => r.Current == 19),
            "All 124 cached rows refresh even with 90 pinned counters due to repeat during the pass");
        feature.SelectCharacter(12);
        watch.Catalog[432] = Row(432) with { CategoryId = 38 }; // Outside Currently obtainable.
        watch.PublishCompletions([.. ids.Skip(3)]);
        check(Poll(1300000, hold: "In a duty") == 0 && watch.Readings.Count == 0 &&
            watch.LoginProgress == (0,4,0) && watch.Remaining == 4 && !watch.Waiting(432), "A different character has its own dynamic incomplete count and empty cache");
        watch.Remember(300);
        check(!watch.Waiting(300) && watch.LoginProgress == (0,3,0),
            "An achievement unlocked mid-pass leaves both the queue and the incomplete total");
        watch.Miss(301, 1300100, "timeout");
        watch.Miss(301, 1330100, "timeout");
        check(watch.LoginProgress == (0,3,1) && !watch.Readings.ContainsKey(301),
            "Unavailable rows show separately from verified progress and never invent zero");
    }

    private static void RunVisiblePage(Action<bool, string> check)
    {
        var settings = new Settings();
        using var feature = new Feature(settings, () => {}, null, null, null, null, null, null, null, null, null);
        feature.SelectCharacter(7);
        var journal = feature.Book!;
        var watch = feature.achievements = new(null!, null!, null!);
        AchievementInfo Row(uint id) => new(id, $"Treasure {id}", "Raid", 0,
            "Treasure Hunt", "", 0, Prize.None, 0, 20, 5, 34);
        AchievementInfo[] page = [Row(1555), Row(1983), Row(1987), Row(2408)];
        var entries = Enumerable.Range(100, 28).Select(id => Row((uint)id)).Concat(page).ToArray();
        foreach (var row in entries) watch.Catalog[row.Id] = row;
        watch.BuiltIndex();
        watch.PublishCompletions([]);
        watch.Focus(entries, 28, 4, 100);
        uint Poll(long time, State state = State.Invalid, ProgressReading reading = default,
            string hold = "", bool log = false) =>
            watch.PollCounters(time, journal, feature, feature.Automatic, true, hold, log, state, reading);

        check(Poll(100, State.Loaded, new(1555, 19, 20), "In a duty") == 0 &&
            watch.Hold.Contains("duty") && watch.Readings.Count == 0 &&
            Feature.CounterValue(page[0], default, false, journal) == "— / 20",
            "No stale login value, false zero or ambiguous hold while a page is blocked");
        check(Poll(200) == 1555 && watch.Hold == "" && watch.StateLabel(1555, false) == "Reading" &&
            watch.StateLabel(1983, false) == "Queued", "Visible page resumes automatically without a click");
        check(Poll(250, State.Loaded, new(1983, 1, 20)) == 0 && watch.Readings.Count == 0,
            "Another achievement cannot fill the current row");
        uint[] samples = [7, 0, 13, 19]; // Synthetic replies, never user data.
        for (int i = 0; i < page.Length; i++)
        {
            var id = page[i].Id;
            long t = 200 + i * 3500;
            if (i > 0) check(Poll(t) == id, $"Next visible ID {id} precedes background work");
            var reply = new ProgressReading(id, samples[i], 20);
            check(Poll(t + 150, State.Requested) == 0 && Poll(t + 300, State.Loaded, reply) == 0 &&
                watch.Readings[id] == reply && journal.Counters[id].Current == samples[i] &&
                Feature.CounterValue(page[i], reply, false, journal).StartsWith($"{samples[i]} / 20") &&
                Poll(t + 3499, State.Loaded, reply) == 0, $"Automatic current / total for #{id}, with cooldown");
        }
        var ranked = entries.Reverse().ToArray();
        check(Feature.StableOrder(entries, ranked)[28].Id == 1555 &&
            Feature.StableOrder(null, ranked)[0].Id == 2408 &&
            Feature.StableOrder(entries, [.. entries.Skip(1)])[0].Id == 101,
            "Receiving a counter keeps the active page still. New filters and visits rerank");

        watch.Reset();
        watch.RestoreCounters(journal, DateTimeOffset.UtcNow);
        watch.PublishCompletions([]);
        watch.Focus(entries, 28, 4, 20000);
        check(Poll(20000, log: true) == 0 && watch.Hold.Contains("FFXIV Achievements") &&
            watch.StateLabel(1555, false) == "Last verified" && Poll(20100) == 1555 &&
            watch.StateLabel(1555, false) == "Refreshing" &&
            Feature.CounterValue(page[0], watch.Readings[1555], false, journal).StartsWith("7 / 20"),
            "An open native log yields the slot, then rechecks saved counts without blanking them");
        check(Poll(28700, State.Requested) == 0 && watch.StateLabel(1555, false) == "Retry scheduled" &&
            watch.Readings[1555].Current == 7, "A timeout keeps the last verified count");
        check(Poll(28900, State.Loaded, new(1555, 8, 20)) == 1983 &&
            watch.Readings[1555].Current == 8 && !watch.Waiting(1555),
            "A matching late reply fills its own row and the queue continues");

        watch.Reset();
        watch.PublishCompletions([]);
        watch.Focus(page, 0, 4, 50000);
        watch.Miss(1555, 48000, "timeout");
        watch.Miss(1555, 49000, "timeout");
        watch.Plan(50000, journal, true, true);
        check(!watch.Waiting(1555) && watch.Failures == 1, "No immediate retry after two failed checks");
        watch.Checks[1555] = (DateTimeOffset.UtcNow.AddMinutes(-3), "timeout", false);
        check(Poll(240000, State.Requested) == 0 && watch.Hold.Contains("current progress request") &&
            Poll(241000) == 1555 && watch.Failures == 0,
            "A failed background row gets one automatic visible retry after the slot is free");
        check(Poll(250000) == 1983 && !watch.Waiting(1555) && watch.Failures == 1,
            "Third miss lets the next visible counter proceed");
        watch.Checks[1555] = (DateTimeOffset.UtcNow.AddMinutes(-5), "timeout", false);
        watch.Plan(550000, journal, true, true);
        check(!watch.Waiting(1555), "A permanently unavailable counter does not loop");
    }
}
