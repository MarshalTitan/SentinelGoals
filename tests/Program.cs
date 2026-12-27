using Newtonsoft.Json;
using SentinelCore.Diagnostics;
using SentinelGoals;

int passed = 0;
void Check(bool value, string label)
{
    if (!value) throw new InvalidOperationException(label);
    Console.WriteLine($"PASS {label}");
    passed++;
}

PinTests.Run(Check);
AzureTests.Run(Check);
OpportunityTests.Run(Check);
{
    var restoreSettings=new Settings();
    using var restoreTest=new Feature(restoreSettings,()=>{},null,null,null,null,null,null,null,null,null);
    var data="""{"OverlayRows":6,"ReserveMinutes":120}""";
    Check(restoreTest.RestoreRoadmap(data,false) && restoreSettings.OverlayRows==3,"Preferences preview is read-only");
    Check(restoreTest.RestoreRoadmap(data,true) && restoreSettings.OverlayRows==6 && restoreSettings.ReserveMinutes==120,"Restore maximum supported overlay");
    Check(!restoreTest.RestoreRoadmap("""{"OverlayRows":7,"ReserveMinutes":0}""",true) &&
        !restoreTest.RestoreRoadmap("""{"OverlayRows":3,"Other":0}""",true) && restoreSettings.OverlayRows==6,"Reject unsupported ranges and unknown fields without changes");
    var sample1=new Goal{Row=3,Source=Counter.Achievement,Daily=new(){{49,1},{50,20},{12,2}}};
    var sample2=new Goal{Row=4,Source=Counter.Achievement,Daily=new(){{49,2},{50,0},{51,1}}};
    Check(Roadmap.CoProgress([sample1,sample2,sample2],50)==(2,1,2),"Records count distinct advancing achievements in last 28 days");
}

{
    AchievementInfo Entry(uint id,string title,uint cat)=>new(id,title,"Condition",0,"Tests","Reward",0,Prize.None,0,(int)id,5,cat);
    var chains=Roadmap.Group([Entry(9,"Wins II",2),Entry(3,"Wins I",2),Entry(4,"Wins III",4)]);
    Check(chains.Length==2 && chains[0].First().Id==3,"Chains stay in the correct category and order");
    var current=new Goal{Source=Counter.Achievement,NumericAchievement=true,Row=22,Target=100};
    var journal=new Journal{Goals=[current]};
    var prefs=new GoalOptions{PerWeek=7,Item=50,Reserved=20};
    journal.Plans[22]=prefs;
    current.Observe(20,100);current.Observe(50,105);
    Check(Roadmap.Forecast(current,105,prefs)==155 && Roadmap.Forecast(current,105,null)==115,"Observed rates and weekly limits");
    Check(Roadmap.Needs(journal)[50]==20 && Roadmap.Shared(journal).Length==0,"Reservations remain local by default");
    prefs.Shared=true;
    Check(Roadmap.Shared(journal).SequenceEqual(new uint[]{22}),"Duo permission exposes selected row ID only");
    current.ConfirmUnlock(105);
    Check(Roadmap.Needs(journal).Count==0 && Roadmap.Calendar(journal,105).Sum()==0,"Scans do not fabricate earned dates or retain reservations");
    journal.NativeDates[22]=104;
    Check(Roadmap.Calendar(journal,105)[1]==1 && Roadmap.Forecast(current,105,prefs)==null,"Native calendar and completed goals");
}

var day = new DateOnly(2026, 2, 2).DayNumber; // Monday
var fish = new Goal { Source = Counter.BigFish, Name = "Fish", Target = 40, Activity = Pursuit.Fishing };
Check(fish.Observe(8, day - 4) == 0 && fish.Lifetime == 0 && fish.HasValue, "Game baseline gives no gains or milestone");
Check(fish.Observe(11, day - 2) == 25 && fish.Observe(11, day - 2) == 0, "A crossed milestone fires once");
Check(fish.Observe(-1, day - 2) == 0 && fish.Observe(3, day - 1) == 0 && fish.Current == 11, "Incomplete reads cannot lower unlock counts");
fish.Observe(14, day - 1);
fish.Observe(15, day);
Check(fish.Gains(day) == (1, 1, 4, 7), "UTC day, Monday, month and lifetime boundaries");
Check(fish.Remaining == 25 && fish.Percent == 37 && fish.Estimate(day) == day + 18, "Forecast uses observed gains, not the character baseline");
Check(fish.Estimate(day + 50) == null, "Stale progress produces no forecast");
Check(fish.Observe(45, day) == 100 && fish.Done && fish.Remaining == 0 && fish.Fraction == 1, "One notification for multiple milestones and overrun");
fish.Archived = true;
fish.Observe(46, day);
Check(fish.Current == 45, "Archive suspends game reads");
var manual = new Goal { Target = 12 };
manual.Observe(0, day);
Check(manual.Observe(4, day) == 25 && manual.Observe(0, day) == 0 && manual.Daily.Count == 0, "Manual corrections reverse daily gains");
Check(manual.Observe(3, day) == 0 && manual.Observe(7, day) == 50, "Recrossing an old milestone is silent");
manual.Notify = false;
Check(manual.Observe(13, day) == 0 && manual.Done, "Per-goal notifications can be disabled");
for (int i = 1; i <= 520; ++i) manual.Observe(i + 13, day + i);
Check(manual.Daily.Count <= 400 && manual.Lifetime == 533, "History remains bounded with lifetime gains intact");
Check(Feature.TryDay("2028-02-29", out _) && !Feature.TryDay("2026-02-29", out _) && Feature.TryDay("", out int none) && none == 0, "Optional dates and leap-year validation");
var a = new Goal { Target = 42, Name = "A", Activity = Pursuit.PvP };
var b = new Goal { Target = 12, Name = "B", Activity = Pursuit.PvP };
Check(Planner.Suggest([a, b], day, false, 46, 15).Title.Contains("PvP"), "Shared activities fit an available time slot");
Check(Planner.Suggest([a, b], day, false, 45, 15).Held, "Minute-rounding safety margin");
Check(Planner.Suggest([a, b], day, true, 99, 0).Held && Planner.Suggest([a, b], day, false, -2, 0).Held && Planner.Suggest([a, b], day, false, 0, 0).Held, "Busy providers, preparation and open windows suppress recommendations");
a.Archived = true;
Check(!Planner.Suggest([a, b], day, false, -1, 0).Title.Contains("PvP"), "Archived goals cannot influence suggestions");
Check(Credit.From(new(SignalSource.Leves, SignalKind.LeveCompleted, 0))?.Kind == Counter.Battleleves &&
    Credit.From(new(SignalSource.Train, SignalKind.ConfirmedA, 0))?.Kind == Counter.ARank &&
    Credit.From(new(SignalSource.Hub, SignalKind.MapAdded, 0))?.Kind == Counter.MapsAdded, "Allowlisted event providers");
Check(Credit.From(new(SignalSource.Train, SignalKind.ConfirmedS, 0)) == null &&
    Credit.From(new(SignalSource.SRank, SignalKind.ReportReceived, 0)) == null &&
    Credit.From(new(SignalSource.Hub, SignalKind.MapRemoved, 0)) == null, "Reject wrong provider, unconfirmed alerts and map removals");
var duty = new Goal { Source = Counter.SpecificDuty, Row = 14 };
Check(new Credit(Counter.SpecificDuty, 14).Matches(duty) && !new Credit(Counter.SpecificDuty, 13).Matches(duty), "Specific duty filter");
var settings = new Settings();
using var feature = new Feature(settings, () => { }, null, null, null, null, null, null, null, null, null);
feature.SelectCharacter(1);
var hunt = new Goal { Source = Counter.SRank, Target = 7, Name = "Personal label", Pinned = true };
feature.Book!.Goals.Add(hunt);
var signal = new SentinelSignal(SignalSource.SRank, SignalKind.ConfirmedS, 99);
feature.Receive(signal);
feature.Drain();
Check(hunt.Current == 1 && hunt.Lifetime == 1, "Exactly one local credit per event regardless of payload");
Check(!feature.Summary().Contains(hunt.Name) && feature.Summary().Contains("1/7") && feature.Summary().Length <= 160, "Pinned summary excludes custom labels");
feature.Receive(signal);
feature.SelectCharacter(2);
feature.Drain();
Check(hunt.Current == 1 && feature.Book!.Goals.Count == 0, "Pending messages never cross characters");
feature.SelectCharacter(0);
Check(!feature.Summary().Contains("1/7") && feature.Book == null, "Logout clears visible progress");
var loaded = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(settings))!;
Check(loaded.Open(1).Goals.Single().Current == 1 && loaded.Open(2).Goals.Count == 0, "Two character journals round-trip through configuration");
Check(loaded.Characters.Keys.All(k => k.Length == 64), "Character keys are digests");
Check(Sources.All.All(k => !string.IsNullOrWhiteSpace(k.Describe().Label)), "Every source has provenance");
var high = new Goal { Name = "High", Activity = Pursuit.Raids, Priority = 2 };
var low = new Goal { Name = "Low", Activity = Pursuit.Raids, Priority = 0, DueDay = day + 1 };
a.Archived = false;
Check(Planner.Suggest([a, b, high, low], day, false, 90, 15).Title.Contains("Raids"), "Deadlines and priority rank eligible activities");
Check(Planner.Suggest([a, b, high, low], day, false, 53, 15).Title.Contains("PvP"), "Shorter activity replaces an overlap that would miss the window");
var collection = new Goal { Source = Counter.Achievement, Target = 88, MilestonePercent = 0 };
collection.Normalize();
collection.Observe(0, day);
Check(!collection.HasValue && !collection.Done && collection.Figure == "Unavailable" && collection.Rate == "—",
    "Missing numerical evidence never displays zero");
Check(collection.ConfirmUnlock(day) && collection.Done && !collection.HasValue && collection.Figure == "Complete",
    "Completion can be known without a numeric count");
var warrior = new Goal { Source = Counter.Achievement, Row = 1958, Name = "A local name" };
void Read(Goal goal, uint count, uint required, int d)
{
    if (goal.BeginReading(new(goal.Row, count, required), d)) goal.Observe((int)count, d);
}
Read(warrior, 100, 300, day);
Check(warrior.HasValue && warrior.Baseline == 100 && warrior.Remaining == 200 && warrior.Daily.Count == 0 && warrior.Gains(day) == (0,0,0,0),
    "Existing progress starts at the game reading with no gain");
Read(warrior, 112, 300, day);
Read(warrior, 112, 300, day);
Read(warrior, 110, 300, day);
Read(warrior, 117, 700, day);
Read(warrior, 117, 0, day);
Read(warrior, 310, 300, day);
Check(warrior.Current == 112 && warrior.Target == 300 && warrior.Gains(day) == (12,12,12,12),
    "Repeated, regressing, changed-target and malformed readings do not produce credits");
var restored = JsonConvert.DeserializeObject<Goal>(JsonConvert.SerializeObject(warrior))!;
restored.Normalize();
Read(restored, 112, 300, day+1);
Read(restored, 130, 300, day+1);
Check(restored.Gains(day+1) == (18,30,30,30) && restored.Target == 300 && restored.Estimate(day+1) == day+13,
    "Reload preserves the measured target, baseline, cumulative history and estimate");
Check(!new Credit(Counter.Duties).Matches(restored) && !new Credit(Counter.SRank).Matches(restored),
    "Local and integration events cannot credit native achievements twice");
Check(!restored.Accepts(new(1957, 230, 300), day+1) && !restored.Accepts(new(1958, 230, 300), day),
    "Wrong-row and out-of-order achievement replies are rejected");
Read(restored, 300, 300, day + 2);
Check(!restored.Done && restored.CompletionDay == 0 && restored.ConfirmUnlock(day + 2),
    "A capped counter requires a separate unlock");
Read(restored, 300, 300, day + 3);
Check(restored.Done && restored.CompletionDay == day + 2 && restored.Gains(day+3).Today == 0 && restored.Remaining == 0,
    "Completion date survives repeated final replies");
Read(restored, 300, 300, day + 5);
Check(restored.Measured(day + 3) && !restored.Measured(day + 4) && restored.Measured(day + 5),
    "An unobserved day is distinct from a verified unchanged count");
var legacy = new Goal { Source = Counter.Achievement, Row = 1958, Current = 0, Target = 1, FirstDay = day };
legacy.Normalize();
Check(!legacy.HasValue && !legacy.Done, "Legacy locked flag is not a numeric zero baseline");
Read(legacy, 100, 300, day+1);
Check(legacy.FirstDay == day+1 && legacy.Current == 100 && legacy.Lifetime == 0, "Upgrade preserves the actual initial reading");
var earned = new Goal { Source = Counter.Achievement, Row = 1958, FirstDay = day, Current = 1, Daily = new() { [day+1] = 1 } };
earned.Normalize();
Read(earned, 300, 300, day+4);
Check(earned.Done && earned.CompletionDay == day + 1 && earned.Gains(day+4).Lifetime == 0,
    "Existing unlock date is preserved on conversion to a real count");
ProgressReading staleSlot = new(1958,100,300);
Check(!AchievementWatch.IsFresh(staleSlot, staleSlot, 0, false) && AchievementWatch.IsFresh(staleSlot, staleSlot, 1958, true)
    && !AchievementWatch.IsFresh(default, staleSlot, 1957, true) && !AchievementWatch.IsFresh(default, new(1958,2,0), 1958, true),
    "Reject previous character slot, unrelated IDs and invalid maxima");
var battle = new AchievementInfo(1958, "Example", "Complete objectives", 0, "Battle", "Mount", 0, Prize.Mount, 1UL << 21, 300, 20);
var watch = new AchievementWatch(null!, null!, null!);
var queue = new Journal();
for (uint id = 1; id <= 85; ++id)
{
    watch.Catalog[id] = battle with { Id = id };
    queue.Goals.Add(new Goal { Source = Counter.Achievement, Row = id });
}
var sent = new HashSet<uint>();
for (int i = 0; i < 85; i++)
{
    long now = 100 + i * 3500;
    uint request = watch.Next(queue, now);
    sent.Add(request);
    watch.Schedule(request, now);
}
Check(sent.Count == 85 && !sent.Contains(0) && watch.Next(queue, 300000) == 1, "Each goal gets a turn under a large watchlist");
watch.Reset();
watch.Catalog[battle.Id] = battle;
var saved = new Journal { Goals = [warrior] };
Check(!watch.Record(saved, new(1958, 100, 300), day + 1) && !watch.Record(saved, new(1958, 200, 700), day + 1)
    && watch.Record(saved, new(1958, 113, 300), day + 1) && !watch.Record(saved, new(1958, 112, 300), day + 1),
    "Browser rejects stale and divergent counts after a reload");
watch.PublishCompletions([1958]);
Check(!watch.Record(saved, new(1958, 114, 300), day + 1) && watch.Record(saved, new(1958, 300, 300), day + 1),
    "An unlock and a partial count cannot describe the same achievement");
watch.Reset();
Check(watch.Pending == 0 && watch.Completed == null && watch.Readings.Count == 0, "Swapping characters drops private watch data");
Check(battle.Matches("OBJECTIVES", "Battle", 21, Prize.Mount) && battle.Matches("1958", null, 0, Prize.None)
    && !battle.Matches("", null, 20, Prize.Mount) && !battle.Matches("", "Crafting", 0, Prize.None)
    && !battle.Matches("", null, 0, Prize.Title), "Filter by localized description, ID, category, job and reward");
Check(AchievementInfo.ItemKind(853) == Prize.Minion && AchievementInfo.ItemKind(1322) == Prize.Mount
    && AchievementInfo.ItemKind(0) == Prize.Item, "Use unlock actions for mount and minion item rewards");
Check(!Feature.ShowResult(1, null, false, false) && !Feature.ShowResult(2, null, false, false)
    && Feature.ShowResult(3, false, true, true) && !Feature.ShowResult(3, true, true, true)
    && Feature.ShowResult(4, null, true, false), "Unknown is separate from incomplete, complete and in-progress filters");
feature.SelectCharacter(77);
var board = feature.Book!;
feature.Track(battle, board);
feature.Track(battle, board);
Check(board.Goals.Count == 1 && board.Goals[0].Pinned && board.Goals[0].Row == 1958, "Track an achievement exactly once");
feature.OnReading(staleSlot);
feature.OnReading(new(1958,112,300));
feature.OnReading(new(1958,112,300));
Check(board.Goals[0].Gains(Goal.Day) == (12,12,12,12), "Duplicate observed updates do not double-count on the dashboard");
board.Goals[0].Archived = true;
feature.OnReading(new(1958,120,300));
Check(board.Goals[0].Current == 112 && !board.Active.Any(), "Remove preserves history and pauses observations");
feature.Track(battle, board);
Check(board.Active.Single().Current == 112, "Re-adding restores the same goal and baseline");
board.Goals.Add(new() { Name = "Private", Priority = 2, Pinned = true });
Check(board.Move(board.Goals[0],-1) && board.Active.First().Row == 1958 && board.CustomOrder, "Reorder within pins without losing priority");
Check(board.DuoTotals() == "", "Duo totals default off");
board.ShareDuo = true;
feature.OnUnlock(1958);
Check(feature.DuoSummary() == "2|1|2" && !feature.DuoSummary().Contains("Private"), "Duo gets only opted-in counts");
Check(board.Goals[0].CountBehindUnlock && board.Goals[0].Figure == "Complete" && !board.Summary(Goal.Day).Contains("112"),
    "A known unlock does not present a prior partial reading as current");
board.ShareDuo = false;
feature.Publish();
Check(feature.DuoSummary() == "", "Revocation removes the summary immediately");
board.ShareDuo = true;
feature.Publish();
feature.SelectCharacter(78);
Check(feature.DuoSummary() == "" && feature.Book!.Goals.Count == 0, "No achievement or sharing crossover on character switch");
var longGoal = new Goal { Target = Goal.Max };
longGoal.Observe(0, day - 10);
longGoal.Observe(1, day);
Check(longGoal.Estimate(day) == null, "Out-of-range forecast is omitted");
longGoal.Observe(Goal.Max, day + 1);
Check(longGoal.Percent == 100 && longGoal.Done, "Large counters avoid arithmetic overflow");
var names = new Journal();
for (int i = 0; i < 3; i++)
{
    var pin = new Goal { Source = Counter.Achievements, Target = Goal.Max, Pinned = true, Name = "Never share this" };
    pin.Observe(0, day);
    pin.Observe(Goal.Max, day);
    names.Goals.Add(pin);
}
var summary = names.Summary(day);
Check(summary.Length <= 160 && summary.Split('\n').Length == 2 && !summary.Contains("Never"), "Hub payload stays bounded with large totals and three pinned goals");
var archived = names.Goals[0];
archived.Archived = true;
Check(!names.Pinned.Contains(archived), "Archived goals remain hidden from both pinned views");
Check(feature.Command("overlay") && settings.Overlay && !feature.Command("dashboard"), "Overlay command is independent of main window");
var preferences = new Settings { Page = 5, OverlayOpacity = .47f, OverlayMinimized = true, LockOverlay = true };
using (var previous = new Feature(preferences, () => {}, null, null, null, null, null, null, null, null, null))
{
    Check(preferences.Page == 7 && !previous.Command("achievements") && preferences.Page == 5, "Appearance page migrates and the command selects Achievements");
}
var persisted = JsonConvert.DeserializeObject<Settings>(JsonConvert.SerializeObject(preferences))!;
using (var updated = new Feature(persisted, () => {}, null, null, null, null, null, null, null, null, null))
{
    Check(persisted.Page == 5 && persisted.LockOverlay && persisted.OverlayOpacity == .47f && persisted.OverlayMinimized,
        "Page, overlay opacity, lock and minimize state survive configuration reload");
}
using (var item = new Feature(new(), () => {}, null, null, null, null, null, null, null, null, null))
{
    int opens = 0;
    Check(!item.PrepareItem("Iron Ore", () => opens++), "Logged out item links rejected");
    item.SelectCharacter(888);
    Check(item.RosterSummary()=="" && item.Book!.ShareRoster==false, "Local Roster sharing defaults off");
    Check(item.PrepareItem("Iron Ore", () => opens++) && opens==1 &&
        item.DraftName=="Obtain Iron Ore" && item.Book!.Goals.Count==0, "Item shortcut opens an uncommitted manual goal");
    Check(!item.PrepareItem("Copper Ore", () => opens++) && opens==1 && item.DraftName=="Obtain Iron Ore",
        "Item shortcut cannot overwrite an in-progress draft");
    var j = item.Book!;
    j.ShareRoster=true;
    j.Goals.Add(new Goal { Name="Private",Source=Counter.Achievement,Row=101,RowName="Do not share",Target=800 });
    j.Goals.Add(new Goal { Name="Archived",Archived=true,Source=Counter.JobLevel });
    var closed=new Goal { Name="Done",Source=Counter.Mounts,Target=1 };
    closed.Observe(1,Goal.Day); j.Goals.Add(closed);
    var rows=JsonConvert.DeserializeObject<string[]>(item.RosterSummary())!;
    Check(rows.Length==1 && rows[0].Contains("#101") && !rows[0].Contains("Private") && !rows[0].Contains("Do not share"),
        "Only open goals and game source labels enter local progress");
    item.SelectCharacter(777);
    Check(item.DraftName=="" && item.RosterSummary()=="", "Switching character clears pending draft and Roster access");
}
SyncTests.Run(Check);
CounterQueueTests.Run(Check);
NativeCounterTests.Run(Check);
SentinelGoals.SurfaceTests.Run();
Console.WriteLine($"{passed} Sentinel Goals checks passed");
