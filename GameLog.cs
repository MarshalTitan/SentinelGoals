using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using PlayerState = FFXIVClientStructs.FFXIV.Client.Game.UI.PlayerState;

namespace SentinelGoals;

internal readonly record struct Entry(uint Id, string Label);

// Keep all access on the framework thread. Each iterator yields after a single
// row. Counts become visible only when a full, uninterrupted scan completes.
internal sealed class GameLog(IDataManager data, IUnlockState unlocks, IPlayerState player)
{
    private readonly Dictionary<Counter, List<Entry>> indexes = [];
    public readonly Dictionary<Counter, int> Totals = [];

    public List<Entry>? Catalog(Counter kind) => indexes.GetValueOrDefault(kind);

    public IEnumerable<int> Index(Counter kind)
    {
        if (indexes.ContainsKey(kind)) yield break;
        var entries = new List<Entry>();
        void Include(uint id, string text)
        {
            if (id > 0 && !string.IsNullOrWhiteSpace(text)) entries.Add(new(id, text));
        }
        switch (kind)
        {
            case Counter.JobLevel:
                foreach (var job in data.GetExcelSheet<ClassJob>())
                {
                    if (job.ExpArrayIndex >= 0) Include(job.RowId, job.Name.ToString());
                    yield return 1;
                }
                break;
            case Counter.Achievement:
                foreach (var achievement in data.GetExcelSheet<Achievement>())
                {
                    Include(achievement.RowId, achievement.Name.ToString());
                    yield return 1;
                }
                break;
            case Counter.SpecificDuty:
                foreach (var duty in data.GetExcelSheet<ContentFinderCondition>())
                {
                    if (duty.TerritoryType.RowId > 0) Include(duty.RowId, duty.Name.ToString());
                    yield return 1;
                }
                break;
        }
        indexes[kind] = entries;
    }

    public bool Ready(Counter source) =>
        source is not (Counter.Achievement or Counter.Achievements) || unlocks.IsAchievementListLoaded;

    public IEnumerable<int> Scan(Counter kind, uint id, Action<int> record)
    {
        if (!Ready(kind)) yield break;
        int total = 0, owned = 0;
        switch (kind)
        {
            case Counter.JobLevel:
                if (data.GetExcelSheet<ClassJob>().GetRowOrDefault(id) is { ExpArrayIndex: >= 0 } job)
                    record(player.GetClassJobLevel(job));
                yield break;
            case Counter.Achievement:
                if (data.GetExcelSheet<Achievement>().GetRowOrDefault(id) is { } a)
                    record(unlocks.IsAchievementComplete(a) ? 1 : 0);
                yield break;
            case Counter.Achievements:
                foreach (var _ in Index(Counter.Achievement)) yield return 1;
                var sheet = data.GetExcelSheet<Achievement>();
                foreach (var entry in indexes[Counter.Achievement])
                {
                    if (!Ready(kind)) yield break;
                    total++;
                    if (unlocks.IsAchievementComplete(sheet.GetRow(entry.Id))) owned++;
                    yield return 1;
                }
                break;
            case Counter.BlueSpells:
                foreach (var row in data.GetExcelSheet<AozAction>())
                {
                    if (row.RowId > 0 && row.Action.RowId > 0 && row.Action.IsValid)
                    {
                        total++;
                        if (unlocks.IsAozActionUnlocked(row)) owned++;
                    }
                    yield return 1;
                }
                break;
            case Counter.Accessories:
                foreach (var row in data.GetExcelSheet<Ornament>())
                {
                    if (row.RowId > 0 && row.Icon > 0 && row.Order >= 0 && row.Model > 0)
                    {
                        total++;
                        if (unlocks.IsOrnamentUnlocked(row)) owned++;
                    }
                    yield return 1;
                }
                break;
            case Counter.Mounts:
                foreach (var row in data.GetExcelSheet<Mount>())
                {
                    if (row.RowId > 0 && row.Icon != 0 && row.ModelChara.RowId != 0 && row.Order >= 0
                        && !string.IsNullOrWhiteSpace(row.Singular.ToString()))
                    {
                        total++;
                        if (unlocks.IsMountUnlocked(row)) owned++;
                    }
                    yield return 1;
                }
                break;
            case Counter.Minions:
                foreach (var row in data.GetExcelSheet<Companion>())
                {
                    if (row.RowId > 0 && row.Icon != 0 && row.Model.RowId != 0 && row.Order != ushort.MaxValue
                        && !string.IsNullOrWhiteSpace(row.Singular.ToString()))
                    {
                        total++;
                        if (unlocks.IsCompanionUnlocked(row)) owned++;
                    }
                    yield return 1;
                }
                break;
            case Counter.Fish:
            case Counter.BigFish:
                foreach (var row in data.GetExcelSheet<FishParameter>())
                {
                    // The game's fish guide uses AchievementCredit for the Big Fish mark.
                    if (row.IsInLog && row.Item.RowId > 0 && (kind != Counter.BigFish || row.AchievementCredit != 0))
                    {
                        if (!TryCatch(row.RowId, out var unlocked)) yield break;
                        total++;
                        if (unlocked) owned++;
                    }
                    yield return 1;
                }
                break;
        }
        if (total > 0 && Ready(kind))
        {
            Totals[kind] = total;
            record(owned);
        }
    }

    private static unsafe bool TryCatch(uint fishParameterId, out bool caught)
    {
        var state = PlayerState.Instance();
        caught = false;
        if (state == null || !state->IsLoaded) return false;
        caught = state->IsFishCaught(fishParameterId);
        return true;
    }
}
