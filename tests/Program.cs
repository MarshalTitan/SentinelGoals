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
Check(collection.Target == 1 && collection.Observe(1, day + 1) == 100, "Single achievement uses binary progress");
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
SentinelGoals.SurfaceTests.Run();
Console.WriteLine($"{passed} Sentinel Goals checks passed");
