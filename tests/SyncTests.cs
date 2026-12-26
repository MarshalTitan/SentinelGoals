using Newtonsoft.Json;

namespace SentinelGoals;

internal static class SyncTests
{
    internal static void Run(Action<bool, string> check)
    {
        var row = new AchievementInfo(1958, "Example", "Visit The Ruby Sea", 0, "Localized", "Item", 0,
            Prize.Item, 1UL << 21, 300, 10, 2, 1);
        foreach (var id in new uint[] { 16, 17, 18, 120 })
        {
            var legacy = row with { Id = id, CategoryId = id == 120 ? 55u : 54u, Kind = 13 };
            check(AchievementPlan.Classify(legacy) == Availability.Legacy && !AchievementPlan.InScope(legacy, 0, false)
                && AchievementPlan.InScope(legacy, 2, false) && AchievementPlan.InScope(legacy, 5, true)
                && !AchievementPlan.InScope(legacy, 5, false), $"Keep Legacy #{id} outside normal incomplete browsing");
        }
        check(AchievementPlan.InScope(row with { Id = 2010 }, 3, false)
            && AchievementPlan.InScope(row with { CategoryId = 38 }, 4, null)
            && AchievementPlan.InScope(row with { Id = 843, CategoryId = 9 }, 0, false)
            && AchievementPlan.InScope(row with { CategoryId = 0 }, 6, null), "Removed, event, shared Crystalline Conflict and unknown categories");
        CheckLeves(check);
        var prefs = new Settings();
        using var feature = new Feature(prefs, () => {}, null, null, null, null, null, null, null, null, null);
        feature.SelectCharacter(101);
        var journal = feature.Book!;
        var watch = feature.achievements = new(null!, null!, null!);
        watch.Catalog[row.Id] = row;
        watch.Catalog[16] = row with { Id = 16, Kind = 13 };
        watch.BuiltIndex();
        var goal = new Goal { Source = Counter.Achievement, Row = row.Id, Name = "Private", Pinned = true };
        var total = new Goal { Source = Counter.Achievements, Target = 2 };
        journal.Goals.AddRange([goal, total]);
        check(watch.StartSync(100) && !watch.StartSync(101), "Coalesce simultaneous local and Hub requests");
        watch.SentListRequest(100);
        check(!watch.CanRequestList(60099) && watch.CanRequestList(60100), "List request cooldown");
        watch.SentListRequest(60100);
        check(!watch.CanRequestList(200000), "Bounded list retries");
        watch.Pause(600);
        watch.FinishScan([row.Id], journal, feature, DateTimeOffset.UtcNow, 1);
        check(watch.Syncing && journal.Earned.Count == 0 && !goal.Done &&
            Feature.Completion(watch, journal, row.Id, goal) == null, "Interrupted scans never publish partial results");
        watch.FinishScan([16], journal, feature, DateTimeOffset.UtcNow, 2);
        check(!watch.Syncing && journal.LastAchievementSync != null && total.Current == 1 &&
            Feature.Completion(watch, journal, row.Id, goal) == false && Feature.Completion(watch, journal, 16, null) == true,
            "Loaded completion flags work for tracked and untracked achievements without counters");
        feature.OnReading(new(row.Id, 100, 300));
        check(feature.CounterForDuo(row.Id) == "", "Duo counters require explicit permission per goal");
        goal.ShareCounter = true;
        check(feature.CounterForDuo(row.Id) == "100|300" && feature.CounterForDuo(16) == "",
            "Only opted-in verified progress is exposed, independently from aggregate sharing");
        watch.Readings[row.Id] = new(row.Id, 300, 300);
        check(Feature.Completion(watch, journal, row.Id, goal) == false, "Browser never promotes progress to an unlock");
        watch.FinishScan([row.Id], journal, feature, DateTimeOffset.UtcNow, 2);
        check(watch.Retained == 1 && journal.Earned.SetEquals([16, row.Id]) && goal.Done && total.Current == 2
            && goal.Figure == "Complete" && feature.CounterForDuo(row.Id) == "", "Previous evidence retained, stale counts suppressed");
        check(feature.Summary().Contains("confirmed") && feature.Summary().Contains("Complete")
            && !feature.Summary().Contains("Private") && feature.Summary().Length <= 160, "Hub sync and pin summary without personal labels");
        check(!watch.Record(journal, new(16, 1, 2), Goal.Day), "Saved untracked unlocks also suppress stale counts");
        var reload = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(prefs))!;
        var loaded = reload.Open(101);
        check(loaded.Earned.Count == 2 && loaded.LastAchievementSync != null && reload.Open(102).Earned.Count == 0,
            "Per-character completion and sync evidence persists");
        feature.SelectCharacter(102);
        watch.FinishScan([row.Id], journal, feature, DateTimeOffset.UtcNow, 2);
        check(feature.Book!.Earned.Count == 0 && watch.Completed == null && feature.CounterForDuo(row.Id) == ""
            && !watch.Syncing, "Character switches reject late scans and disable counter sharing");
        watch.Miss(row.Id, 100, "test");
        check(watch.Next(feature.Book, 30099) == 0 && watch.Next(feature.Book, 30100) == row.Id,
            "Counter timeout schedules one delayed retry");
        watch.Schedule(row.Id, 30100);
        watch.Miss(row.Id, 40000, "test");
        check(watch.Next(feature.Book, 1000000) == 0, "Explicit counter retries are bounded");
        var stats = new SyncTotals();
        stats.Include(row, null, false);
        stats.Include(row, false, true);
        stats.Include(row with { Kind = 13 }, true, false);
        check(stats is { Total: 3, Earned: 1, Started: 1, Legacy: 1, Obtainable: 2, Remaining: 1, Unknown: 1 },
            "Unknown entries are never counted as remaining");
        var best = AchievementPlan.Rank(row, Pursuit.Dungeons, new(21, 1UL << 21, "The Ruby Sea"), null,
            new(row.Id, 290, 300), 4);
        var other = AchievementPlan.Rank(row, Pursuit.Dungeons, new(22, 1UL << 22, "Kugane"), null,
            new(row.Id, 30, 300), 1);
        check(best.Score > other.Score && best.Here && best.OnJob && best.Reason.Contains("4 matches") &&
            other.JobUnlocked == false, "Recommendations reflect measurements, job, location, unlocks and shared activity");
        check(AchievementPlan.Tools(Pursuit.Hunts, 3531)[0] == "SentinelTrain" &&
            AchievementPlan.Tools(Pursuit.Hunts, 3535)[0] == "SRankSentinel" &&
            AchievementPlan.Activity(row with { Id = 2205 }) == Pursuit.BlueMage &&
            AchievementPlan.Activity(row with { CategoryId = 36 }) == Pursuit.Battleleves,
            "Hunt, Carnivale and levequest mapping");
        int invoked = 0;
        check(!Feature.OpenTool("/invented", _ => ++invoked > 0, _ => ++invoked > 0) && invoked == 0 &&
            Feature.OpenTool("SentinelAzure", x => x == "Sentinel.SentinelAzure.OpenSettings.v1", _ => ++invoked > 0)
            && invoked == 0 && Feature.OpenTool("SentinelLeves", _ => false, cmd => cmd == "/sentinelleves"),
            "Reviewed IPC or fixed command only, with a safe fallback independent of Hub");
    }

    private static void CheckLeves(Action<bool,string> check)
    {
        var row=new AchievementInfo(998,"Test","Complete tradecraft levequests.",0,"Tradecraft","",0,
            Prize.None,0,50,10,36,1,19);
        check(row.Leve && !(row with { CategoryId=57 }).Leve && !(row with { SheetTarget=null }).Leve &&
            !(row with { CounterKey=192 }).Leve && !(row with { CategoryId=51, CounterKey=142 }).Leve &&
            (row with { CategoryId=20, CounterKey=13 }).Leve, "Use exact category, key and threshold for level-independent achievement routing");
        check(Enumerable.Range(179,13).All(i=>(row with {CounterKey=(uint)i}).Leve) &&
            Enumerable.Range(51,3).All(i=>(row with { CategoryId=(uint)i,CounterKey=(uint)i+90 }).Leve &&
                (row with { CategoryId=(uint)i,CounterKey=(uint)i+187 }).Leve),
            "Include all individual job and matching Grand Company counter families across languages");
        using var feature=new Feature(new Settings(),()=>{},null,null,null,null,null,null,null,null,null);
        feature.SelectCharacter(42);
        var watch=feature.achievements=new(null!,null!,null!);
        watch.Catalog[row.Id]=row;
        watch.BuiltIndex();
        var book=feature.Book!;
        string Read()=>feature.CounterForLeves(row.Id,DateTimeOffset.UtcNow);
        check(Read()=="" && feature.CounterForLeves(0,DateTimeOffset.UtcNow)=="","Unread counters stay unknown");
        check(watch.Record(book,new(row.Id,0,50),Goal.Day) && Read()=="0|50","Measured zero remains distinct");
        check(watch.Record(book,new(row.Id,17,50),Goal.Day) && Read()=="17|50" && feature.CounterForDuo(row.Id)=="",
            "Local Leves progress contains counts only and does not opt into Duo");
        check(feature.CounterForLeves(row.Id,DateTimeOffset.UtcNow.AddMinutes(6))=="","Do not export stale progress");
        watch.Catalog[row.Id]=row with { CounterKey=0 };
        check(Read()=="","Unrelated counters stay private");
        watch.Catalog[row.Id]=row with { CategoryId=55 };
        check(Read()=="","Reject retired leve achievements");
        watch.Catalog[row.Id]=row with { SheetTarget=40 };
        check(Read()=="","Reject conflicting thresholds");
        watch.Catalog[row.Id]=row;
        watch.Miss(row.Id,100,"timeout");
        watch.Inspect(row.Id);
        check(Read()=="","Old value remains hidden during a retry");
        check(watch.Record(book,new(row.Id,19,50),Goal.Day) && Read()=="19|50","A successful counter recovers the reading");
        feature.OnUnlock(row.Id);
        check(Read()=="","An unlock suppresses stale contradictory counters");
        check(watch.Record(book,new(row.Id,50,50),Goal.Day) && Read()=="50|50","Completed matching counter");
        check(AchievementPlan.RelatedTools(row,Pursuit.Crafting).SequenceEqual(new[]{"SentinelLeves","SentinelWorkshop"}) &&
            AchievementPlan.RelatedTools(row,Pursuit.Battleleves).Length==1,"Preview and production shortcuts without duplicate buttons");
        int opens=0;
        check(Feature.PreviewLeve(row,id=>id==row.Id,_=>{opens++;return false;}) && opens==0 &&
            Feature.PreviewLeve(row,_=>throw new Exception(),id=>id=="SentinelLeves") &&
            !Feature.PreviewLeve(row with {CounterKey=0},_=>true,_=>true),"Preview by row ID and safe fallback to Leves");
        feature.SelectCharacter(43);
        check(Read()=="","Changing character clears local progress");
    }
}
