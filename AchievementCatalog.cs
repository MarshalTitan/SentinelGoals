using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace SentinelGoals;

[Flags]
internal enum Prize { None = 0, Mount = 1, Minion = 2, Title = 4, Item = 8 }

internal sealed record AchievementInfo(uint Id, string Name, string Requirement, uint Icon, string Category,
    string Reward, uint RewardIcon, Prize Prizes, ulong Jobs, int? SheetTarget, int Points, uint CategoryId = 0, uint Kind = 0, uint CounterKey = 0)
{
    internal uint RewardItem { get; init; }
    internal uint[] Prerequisites { get; init; } = [];

    public bool Matches(string search, string? category, int job, Prize prize)
        => (category == null || Category == category)
           && (job == 0 || job is > 0 and < 64 && (Jobs & (1UL << job)) != 0)
           && (prize == Prize.None || Prizes.HasFlag(prize))
           && (search.Length == 0 || Name.Contains(search, StringComparison.OrdinalIgnoreCase)
               || Requirement.Contains(search, StringComparison.OrdinalIgnoreCase)
               || Reward.Contains(search, StringComparison.OrdinalIgnoreCase)
               || uint.TryParse(search, out var number) && Id == number);

    public static Prize ItemKind(uint action) => action switch
    {
        1322 => Prize.Mount, 853 => Prize.Minion, _ => Prize.Item
    };

    // AchievementTarget holds ClassJobCategory IDs, not ClassJob IDs.
    // Resolve the typed flags once per category. Type 3 denotes Triple Triad.
    private static ulong JobMask(ClassJobCategory c)
    {
        ReadOnlySpan<bool> allowed =
        [
            false, c.GLA, c.PGL, c.MRD, c.LNC, c.ARC, c.CNJ, c.THM, c.CRP, c.BSM, c.ARM, c.GSM,
            c.LTW, c.WVR, c.ALC, c.CUL, c.MIN, c.BTN, c.FSH, c.PLD, c.MNK, c.WAR, c.DRG,
            c.BRD, c.WHM, c.BLM, c.ACN, c.SMN, c.SCH, c.ROG, c.NIN, c.MCH, c.DRK, c.AST,
            c.SAM, c.RDM, c.BLU, c.GNB, c.DNC, c.RPR, c.SGE, c.VPR, c.PCT
        ];
        ulong mask = 0;
        for (int i = 1; i < allowed.Length; ++i) if (allowed[i]) mask |= 1UL << i;
        return mask;
    }

    // Match Sentinel Leves' key and category pairs. Only a simple (Type 1)
    // positive counter has a SheetTarget. A title or translated hint is insufficient.
    internal bool Leve => SheetTarget > 0 && (CategoryId,CounterKey) switch
    {
        (20,13) => true,
        (36,18 or 19 or >=179 and <=191) => true,
        (>=51 and <=53,_) => CounterKey == CategoryId+90 || CounterKey == CategoryId+187,
        _ => false
    };

    public static IEnumerable<int> Build(IDataManager data, Action<AchievementInfo> add, Action<int, string> job)
    {
        foreach (var j in data.GetExcelSheet<ClassJob>())
        {
            if (j.RowId is > 0 and < 43 && j.ExpArrayIndex >= 0)
                job((int)j.RowId, $"{j.Abbreviation} · {j.Name}");
            yield return 1;
        }
        var groups = new Dictionary<uint, ulong>();
        var sheet = data.GetExcelSheet<ClassJobCategory>();
        foreach (var t in data.GetExcelSheet<AchievementTarget>())
        {
            if (t.Type is 1 or 2 or 4 && sheet.GetRowOrDefault(t.Value) is { } group)
                groups[t.RowId] = JobMask(group);
            yield return 1;
        }
        var categories = new Dictionary<uint, string>();
        var kinds = new Dictionary<uint, uint>();
        foreach (var cat in data.GetExcelSheet<AchievementCategory>())
        {
            kinds[cat.RowId] = cat.AchievementKind.RowId;
            var group = cat.AchievementKind.ValueNullable?.Name.ToString() ?? "";
            var name = cat.Name.ToString();
            if (name.Length > 0) categories[cat.RowId] = group.Length > 0 ? $"{group} · {name}" : name;
            yield return 1;
        }
        foreach (var a in data.GetExcelSheet<Achievement>())
        {
            if (a.RowId == 0 || string.IsNullOrWhiteSpace(a.Name.ToString()))
            {
                yield return 1;
                continue;
            }
            uint icon = 0;
            var prize = Prize.None;
            var reward = "";
            if (a.Item.RowId != 0 && a.Item.ValueNullable is { } item)
            {
                icon = item.Icon;
                prize = ItemKind(item.ItemAction.ValueNullable?.Action.RowId ?? 0);
                reward = $"{prize} · {item.Name}";
            }
            if (a.Title.RowId != 0 && a.Title.ValueNullable is { } title)
            {
                string m = title.Masculine.ToString(), f = title.Feminine.ToString();
                prize |= Prize.Title;
                if (reward.Length != 0) reward += "   /   ";
                reward += "Title · " + (m == f || f.Length == 0 ? m : m.Length == 0 ? f : $"{m} / {f}");
            }
            if (reward.Length == 0) reward = $"{a.Points} achievement points";
            // A simple counter can show its sheet threshold while waiting. Never
            // interpret the operands of compound achievements as a numeric target.
            uint threshold = a.Type == 1 ? a.Data[0].RowId : 0;
            // Type 2 carries achievement references in Key and up to eight Data entries.
            // Other row types can store unrelated keys in the same columns.
            var prerequisites = new List<uint>();
            if (a.Type == 2)
            {
                prerequisites.Add(a.Key.RowId);
                for (int i = 0; i < 8; ++i) prerequisites.Add(a.Data[i].RowId);
            }
            add(new(a.RowId, a.Name.ToString(), a.Description.ToString().ReplaceLineEndings(" "),
                a.Icon, categories.GetValueOrDefault(a.AchievementCategory.RowId, "Other"),
                reward, icon, prize, groups.GetValueOrDefault(a.AchievementTarget.RowId),
                threshold is > 0 and <= Goal.Max ? (int)threshold : null, a.Points,
                a.AchievementCategory.RowId, kinds.GetValueOrDefault(a.AchievementCategory.RowId),
                a.Key.RowId)
            {
                RewardItem = a.Item.RowId,
                Prerequisites = prerequisites.Where(id => id != 0 && id != a.RowId).Distinct().ToArray()
            });
            yield return 1;
        }
    }
}

internal readonly record struct ProgressReading(uint Id, uint Current, uint Required)
{
    public bool Valid => Id != 0 && Required is > 0 and <= Goal.Max && Current <= Required;
}
