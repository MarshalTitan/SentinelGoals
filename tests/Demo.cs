namespace SentinelGoals;

// Render-only character. Excluded from the shipping assembly.
internal static class Demo
{
    public static Feature Create(Settings settings)
    {
        var feature = new Feature(settings, () => { }, null, null, null, null, null, null, null, null, null);
        feature.SelectCharacter(1);
        feature.Window = 78;
        var journal = feature.Book!;
        journal.Goals.Clear();
        void Add(Counter kind, string name, int current, int target, int priority, bool pin, Pursuit pursuit, int[] changes)
        {
            var g = new Goal
            {
                Name = name, Source = kind, Target = target, Priority = priority, Pinned = pin, Activity = pursuit,
                DueDay = Goal.Day + 41
            };
            g.Observe(current - changes.Sum(), Goal.Day - 8);
            for (int i = 0; i < changes.Length; i++) g.Observe(g.Current + changes[i], Goal.Day - changes.Length + 1 + i);
            journal.Goals.Add(g);
        }
        Add(Counter.BigFish, "Big Fish", 261, 290, 2, true, Pursuit.Fishing, [1, 3, 2, 4, 1, 5, 3]);
        Add(Counter.SRank, "S rank hunts", 173, 250, 1, true, Pursuit.Hunts, [3, 8, 5, 1, 12, 6, 4]);
        Add(Counter.Mounts, "Mount collection", 219, 300, 1, true, Pursuit.Trials, [0, 1, 0, 0, 2, 1, 0]);
        Add(Counter.Fish, "Fishing log", 912, 1200, 1, false, Pursuit.Fishing, [3, 5, 9, 4, 11, 7, 4]);
        Add(Counter.Battleleves, "Battleleves", 58, 150, 1, false, Pursuit.Battleleves, [2, 1, 7, 8, 1, 0, 0]);
        Add(Counter.Manual, "PvP series", 16, 25, 0, false, Pursuit.PvP, [0, 1, 0, 0, 1, 2, 0]);
        // Test-only samples exercise both measured and unavailable states without live client calls.
        var catalog = feature.achievements = new AchievementWatch(null!, null!, null!);
        catalog.Jobs.Add(21, "WAR · Warrior");
        foreach (var (id, name, required, item, progress) in new (uint, string, int, string, uint?)[]
        {
            (1958, "Tank You, Warrior III", 300, "Mount · Battle Bear Horn", 130),
            (2991, "Tank You, Warrior V", 700, "Title", 130),
            (3528, "Tank You, Warrior VI", 900, "Title", null),
            (1957, "Tank You, Warrior II", 100, "Achievement points", 100)
        })
        {
            var info = new AchievementInfo(id, name, $"Complete {required} qualifying duties as a warrior.", 0,
                "Battle · General", item, 0, id == 1958 ? Prize.Mount : id == 1957 ? Prize.None : Prize.Title, 1UL << 21, required, 10, 1, 1);
            catalog.Catalog.Add(id, info);
            if (progress.HasValue) catalog.Readings.Add(id, new(id, progress.Value, (uint)required));
        }
        catalog.BuiltIndex();
        catalog.PublishCompletions([1957]);
        foreach (uint id in new uint[] { 1958, 2991, 1957 })
        {
            var info = catalog.Catalog[id];
            var g = new Goal
            {
                Name = info.Name, RowName = info.Name, Row = id, Source = Counter.Achievement,
                Target = info.SheetTarget!.Value, NumericAchievement = true, Pinned = id != 1957,
                Priority = id == 1958 ? 2 : 1, DueDay = Goal.Day + 30, LastReadDay = Goal.Day
            };
            g.Observe(100, Goal.Day - 2);
            if (id != 1957) { g.Observe(112, Goal.Day - 1); g.Observe(130, Goal.Day); }
            if (id == 1957) g.ConfirmUnlock(Goal.Day);
            journal.Goals.Insert(id == 1958 ? 0 : 1, g);
        }
        feature.Publish();
        return feature;
    }
}
