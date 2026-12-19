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
        return feature;
    }
}
