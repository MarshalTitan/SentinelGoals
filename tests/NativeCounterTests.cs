using Newtonsoft.Json;
using State = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.AchievementState;

namespace SentinelGoals;

internal static class NativeCounterTests
{
    internal static void Run(Action<bool,string> check)
    {
        var settings = new Settings();
        using var feature = new Feature(settings, () => {}, null, null, null, null, null, null, null, null, null);
        var watch = feature.achievements = new(null!, null!, null!);
        AchievementInfo Row(uint id) => new(id, $"Entry {id}", "Test", 0, "Battle", "", 0, Prize.None, 0, 20, 5, 6);
        uint[] ids = [1555, 1983, 1987, 2408];
        foreach (uint id in ids) watch.Catalog[id] = Row(id);
        watch.BuiltIndex();
        feature.SelectCharacter(1);
        watch.PublishCompletions([]);
        uint Tick(long time, State state = State.Loaded, ProgressReading value = default, string hold = "") =>
            watch.PollCounters(time, feature.Book!, feature, feature.AutoRead(false), false, hold, false, state, value);

        var prior = new ProgressReading(1555, 7, 20);
        check(Tick(100, State.Loaded, prior) == 1555 && Tick(300, State.Loaded, prior) == 0 &&
              watch.Readings.Count == 0, "An unchanged pre-login slot never authenticates itself");
        var first = watch.Replies.Active!;
        first.Receive(1983, 5, 20);
        check(Tick(500, State.Loaded, prior) == 0 && watch.Readings.Count == 0, "Ignore a foreign callback");
        first.Receive(1555, 7, 20);
        first.Receive(1555, 8, 20);
        check(Tick(800, State.Loaded, new(1983, 2, 20)) == 0 && watch.Readings[1555] == prior &&
            watch.LoginProgress == (1,4,0) && watch.LastReply.Contains("Receive callback"),
            "A matching callback survives slot reuse, even for a repeated value. Consume only once");
        check(Tick(3600) == 1983 && Tick(3700, State.Requested, default, "In combat") == 0 &&
              watch.CounterStatus(false,true).Contains("In combat"), "Pending and the current hold remain visible");
        watch.Replies.Active!.Receive(1983, 0, 0);
        check(Tick(3800) == 0 && !watch.Readings.ContainsKey(1983) && watch.LastProblem.Contains("Invalid counts") &&
            watch.LastProblem.Contains("#1983"), "A zero maximum is rejected with the matching row and reason");
        check(Tick(7100) == 1987, "A rejected response allows other counters to advance");
        watch.Replies.Active!.Receive(1987, 1, 50);
        check(Tick(7350) == 0 && watch.LastProblem.Contains("sheet target 20") && !watch.Readings.ContainsKey(1987),
            "A conflicting sheet maximum cannot populate the row");
        check(Tick(10600) == 2408, "Select the last remaining first attempt");
        var abandoned = watch.Replies.Active!;
        feature.OnUnlock(2408);
        abandoned.Receive(2408, 1, 20);
        check(Tick(20600, State.Requested) == 0 && watch.Pending == 0 && !watch.Waiting(2408) &&
              watch.LoginProgress == (1,3,0) && !watch.Readings.ContainsKey(2408),
              "An unlock removes outstanding work, ignores its reply and still respects the occupied slot");
        watch.Inspect(1987);
        watch.PublishCompletions([1987,2408]);
        check(Tick(21000) == 0 && watch.Remaining == 1 && !watch.Waiting(1987),
            "A rescan cancels an undelivered manual request when its row completes");
        check(Tick(33800) == 1983, "Retry uses the original cooldown");
        var stale = watch.Replies.Active!;
        feature.SelectCharacter(2);
        watch.PublishCompletions([1555,1987,2408]);
        check(Tick(38000, State.Invalid) == 1983, "A second journal can request the same ID");
        stale.Receive(1983, 8, 20);
        check(Tick(38150, State.Requested) == 0 && watch.Readings.Count == 0 &&
            watch.LastProblem == "", "No callback or diagnostic crosses characters");
        watch.Replies.Active!.Receive(1983, 0, 20);
        check(Tick(38300, State.Invalid) == 0 && watch.LoginProgress == (1,1,0) &&
              feature.Book!.Counters[1983].Current == 0, "Callback verifies a true zero after the slot clears");
        check(watch.StartSync(40000), "List refresh starts");
        watch.SentListRequest(40000);
        watch.SentListRequest(100000);
        check(watch.ListWait(160000,State.Requested).Contains("FFXIV") && watch.Syncing &&
            watch.ListWait(160001,State.Invalid).Contains("Full resync") && !watch.Syncing &&
            watch.StartSync(160002) && watch.CanRequestList(160002),
            "An exhausted list can be retried explicitly without disturbing an outstanding request");

        feature.SelectCharacter(3);
        for (uint id = 100; id < 190; id++)
        {
            watch.Catalog[id] = Row(id);
            feature.Book!.Goals.Add(new Goal { Source = Counter.Achievement, Row=id, Pinned=true });
        }
        watch.PublishCompletions([]);
        HashSet<uint> seen = [];
        bool all = true;
        for (int pass=0; pass<2; pass++)
        {
            seen.Clear();
            if (pass==1) watch.RefreshIncomplete();
            for (int i=0; i<94; ++i)
            {
                long t = 200000 + pass * 400000 + i * 3500L;
                uint id = Tick(t);
                if (id==0 || !seen.Add(id) || watch.Replies.Active is not { } request) { all=false; break; }
                request.Receive(id, 4, 20);
                all &= Tick(t+150, State.Invalid)==0 && watch.Readings.ContainsKey(id);
            }
            all &= seen.SetEquals(watch.Catalog.Keys);
        }
        check(all && watch.LoginProgress == (94,94,0),
            "Ninety tracked goals cannot starve the last four rows during manual refresh or login");
        settings.AutomaticCounters=false;
        settings.BackgroundCounters=false;
        feature.Book!.PauseCounters=true;
        var restored=JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(settings))!;
        check(!restored.AutomaticCounters && !restored.BackgroundCounters && restored.Open(3).PauseCounters &&
            !restored.Open(2).PauseCounters && restored.Open(2).Counters[1983].Current == 0 &&
            restored.Open(3).Counters[1983].Current == 4,
            "Preserve both opt-outs, per-character pause, verified zero and independent readings");
    }
}
