using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Native = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;
using State = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.AchievementState;

namespace SentinelGoals;

// The game has one progress request slot. Never overwrite the game's data or
// poll every achievement. Only ask about tracked goals or an explicit selection.
internal sealed class AchievementWatch(IDataManager data, IUnlockState unlocks, IGameGui gui)
{
    internal readonly Dictionary<uint, AchievementInfo> Catalog = [];
    internal readonly SortedDictionary<int, string> Jobs = [];
    internal readonly Dictionary<uint, ProgressReading> Readings = [];
    internal HashSet<uint>? Completed { get; private set; }
    internal int Revision { get; private set; }
    internal bool Built { get; private set; }
    internal string Message { get; private set; } = "";
    internal uint Pending { get; private set; }

    private readonly Dictionary<uint, long> due = [];
    private long nextPoll, nextRequest, nextList, nextScan, deadline, browsingUntil;
    private uint inspect;
    private bool warm, listRequested;
    private ProgressReading last;
    private IEnumerator<int>? builder, scan;
    private long allowAfter;
    private const string NeedList = "Open Achievements in game to load your completion list.";
    private const string NeedCount = "No number returned. Select this achievement in game, then try Refresh.";

    public void Visit() => browsingUntil = Environment.TickCount64 + 1500;

    public void Reset()
    {
        scan?.Dispose();
        scan = null;
        Completed = null;
        Readings.Clear();
        due.Clear();
        last = default;
        listRequested = warm = false;
        Pending = inspect = 0;
        nextPoll = nextScan = nextList = nextRequest = deadline = browsingUntil = 0;
        allowAfter = Environment.TickCount64 + 2000;
        Message = "";
        ++Revision;
    }

    internal void BuiltIndex()
    {
        Built = true;
        ++Revision;
    }

    internal void Inspect(uint id)
    {
        inspect = id;
        Message = "Waiting for a free slot in the achievement log…";
        nextScan = 0;
        if (!Catalog.ContainsKey(id) && Built) { inspect = 0; Message = "This achievement is no longer in the game catalog."; }
    }

    internal void Refresh(long when)
    {
        nextScan = when;
        due.Clear();
        if (when == 0) listRequested = false;
        nextList = Math.Max(nextList, when);
        if (when > 0) allowAfter = when;
    }

    public void Pause(long now)
    {
        allowAfter = now + 2000;
        warm = false;
        Pending = 0;
    }

    public void Backoff(long now)
    {
        scan?.Dispose();
        scan = null;
        builder?.Dispose();
        builder = null;
        Pending = 0;
        Message = "Achievement data unavailable. Open Achievements in game and try again.";
        allowAfter = now + 15000;
    }

    private IEnumerable<int> ReadCompletion(Journal journal, Action<uint> onUnlock)
    {
        var set = new HashSet<uint>();
        var active = journal.Goals.Where(g => g.Achievement && !g.Archived && !g.Unlocked).Select(g => g.Row).ToHashSet();
        foreach (var row in data.GetExcelSheet<Achievement>())
        {
            if (!unlocks.IsAchievementListLoaded) yield break;
            if (Catalog.ContainsKey(row.RowId) && unlocks.IsAchievementComplete(row))
            {
                set.Add(row.RowId);
                if (active.Contains(row.RowId)) onUnlock(row.RowId);
            }
            yield return 1;
        }
        if (!unlocks.IsAchievementListLoaded) yield break;
        PublishCompletions(set);
    }

    internal void PublishCompletions(HashSet<uint> set)
    {
        Completed = set;
        ++Revision;
    }

    internal static bool IsFresh(ProgressReading before, ProgressReading sample, uint requested, bool sawChange)
        => sample.Valid && (sawChange || sample != before)
            && (requested == 0 || sample.Id == requested);

    internal bool Record(Journal journal, ProgressReading sample, int day)
    {
        if (!sample.Valid || !Catalog.ContainsKey(sample.Id)) return false;
        if (Completed?.Contains(sample.Id) == true && sample.Current < sample.Required) return false;
        if (Readings.TryGetValue(sample.Id, out var prior) &&
            (sample.Required != prior.Required || sample.Current < prior.Current)) return false;
        foreach (var goal in journal.Goals)
            if (goal.Achievement && !goal.Archived && goal.Row == sample.Id && !goal.Accepts(sample, day)) return false;
        Readings[sample.Id] = sample;
        ++Revision;
        return true;
    }

    internal uint Next(Journal journal, long now)
    {
        // Fair even when tracking more goals than fit in a single refresh interval.
        uint request = 0;
        long oldest = long.MaxValue;
        foreach (var g in journal.Goals)
        {
            if (g.Archived || !g.Achievement || g.Done && !g.CountBehindUnlock || !Catalog.ContainsKey(g.Row)) continue;
            long eligible = due.GetValueOrDefault(g.Row);
            if (eligible > now || eligible >= oldest) continue;
            oldest = eligible;
            request = g.Row;
        }
        return request;
    }

    internal void Schedule(uint request, long now)
    {
        inspect = 0;
        Pending = request;
        deadline = now + 8500;
        nextRequest = now + 3500;
        due[request] = now + (Completed?.Contains(request) == true ? 900000 : 180000);
    }

    private bool sawChange;
    private static bool Advance(ref IEnumerator<int>? task, int rows)
    {
        for (int i = 0; task != null && i < rows; ++i)
            if (!task.MoveNext())
            {
                task.Dispose();
                task = null;
            }
        return task == null;
    }

    public unsafe void Update(long now, Journal journal, Feature feature)
    {
        if (now < allowAfter) return;
        if (!Built && builder != null)
        {
            if (!Advance(ref builder, 16)) return;
            BuiltIndex();
        }
        if (scan != null && !Advance(ref scan, 64)) return;
        if (now < nextPoll) return;
        bool visiting = now < browsingUntil || inspect != 0;
        nextPoll = now + (visiting || Pending != 0 ? 150 : 1000);
        if (!visiting && Pending == 0 && !journal.Goals.Exists(g => g.Achievement && !g.Archived)) return;
        if (!Built)
        {
            builder = AchievementInfo.Build(data, a => Catalog[a.Id] = a, (id, name) => Jobs[id] = name).GetEnumerator();
            return;
        }
        var native = Native.Instance();
        if (native == null) { Message = NeedList; return; }
        bool occupied = feature.RequestsPaused;
        if (!unlocks.IsAchievementListLoaded)
        {
            Message = NeedList;
            if (Completed != null) { Completed = null; ++Revision; }
            if (!occupied && native->State == State.Invalid && now >= nextList && !listRequested
                && gui.GetAddonByName("Achievement") is not { IsNull: false, IsVisible: true })
            {
                listRequested = true;
                nextList = now + 60000;
                native->RequestCompletedAchievements();
            }
            return;
        }
        if (Message == NeedList) Message = "";
        if (now >= nextScan && scan == null)
        {
            if (visiting) scan = ReadCompletion(journal, feature.OnUnlock).GetEnumerator();
            else
            {
                // Background tracking requires only the chosen rows.
                var sheet = data.GetExcelSheet<Achievement>();
                foreach (var g in journal.Goals)
                    if (g.Achievement && !g.Archived && !g.Unlocked && Catalog.ContainsKey(g.Row)
                        && sheet.GetRowOrDefault(g.Row) is { } a && unlocks.IsAchievementComplete(a))
                        feature.OnUnlock(g.Row);
            }
            nextScan = now + 30000;
        }
        if (visiting && Completed == null && scan == null)
            scan = ReadCompletion(journal, feature.OnUnlock).GetEnumerator();

        var sample = new ProgressReading(native->ProgressAchievementId, native->ProgressCurrent, native->ProgressMax);
        if (!warm)
        {
            // Ignore the pre-existing slot on login, a character swap or an area transition.
            last = sample;
            sawChange = false;
            warm = true;
        }
        if (native->ProgressRequestState != State.Loaded) sawChange = true;
        else
        {
            if (IsFresh(last, sample, Pending, sawChange) && Catalog.ContainsKey(sample.Id))
            {
                bool recorded = Record(journal, sample, Goal.Day);
                if (recorded) feature.OnReading(sample);
                if (Pending == sample.Id)
                {
                    Pending = 0;
                    Message = recorded ? "" : "Reading disagrees with saved progress. Open the achievement in game to verify.";
                }
            }
            last = sample;
            sawChange = false;
        }
        if (Pending != 0 && now >= deadline) { Pending = 0; Message = NeedCount; }
        if (Pending != 0 || now < nextRequest || native->ProgressRequestState == State.Requested) return;

        uint request = inspect != 0 ? inspect : Next(journal, now);
        if (request == 0) return;
        if (occupied || gui.GetAddonByName("Achievement") is { IsNull: false, IsVisible: true })
        {
            if (inspect != 0) Message = "New requests wait until idle with the in-game achievement log closed.";
            return;
        }
        if (!Catalog.ContainsKey(request))
        {
            inspect = 0;
            Message = "This achievement is no longer in the game catalog.";
            return;
        }
        Schedule(request, now);
        native->RequestAchievementProgress(request);
        if (native->ProgressRequestState == State.Requested) sawChange = true;
    }
}
