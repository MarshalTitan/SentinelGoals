using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using Native = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement;
using State = FFXIVClientStructs.FFXIV.Client.Game.UI.Achievement.AchievementState;

namespace SentinelGoals;

// The game has one progress request slot. Queue entries share this slot with manual Read.
internal sealed partial class AchievementWatch(IDataManager data, IUnlockState unlocks, IGameGui gui)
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
    private bool warm;
    internal bool Syncing { get; private set; }
    internal bool Scanning => scan != null;
    internal int Scanned { get; private set; }
    internal int Retained { get; private set; }
    private int listAttempts;
    private long requestedAt;
    private DateTimeOffset? lastSaved;
    internal void Recheck() => nextScan = 0;
    internal readonly Dictionary<uint, (DateTimeOffset At, string Reason, bool Valid)> Checks = [];
    private readonly Dictionary<uint, int> misses = [];
    private readonly Dictionary<uint, long> retry = [];
    internal bool StartSync(long now)
    {
        if (Syncing) return false;
        scan?.Dispose();
        scan = null;
        Syncing = true;
        Scanned = 0;
        listAttempts = 0;
        requestedAt = now;
        nextPoll = nextScan = 0;
        requestResync = true;
        // Respect the single outstanding request and its cooldown.
        Message = Built ? "Checking the completion list…" : "Building the achievement index…";
        ++Revision;
        return true;
    }

    internal bool NeedsNativeWindow(long now) =>
        Message == NeedList && (!Syncing || now - requestedAt >= 10000);

    internal bool CanRequestList(long now) => listAttempts < 2 && now >= nextList;
    internal void SentListRequest(long now)
    {
        listAttempts++;
        nextList = now + 60000;
    }

    internal bool FreshCounter(uint id, DateTimeOffset now)
        => live.Contains(id) && !misses.ContainsKey(id) && Checks.TryGetValue(id,out var check) && check.Valid &&
           now>=check.At && now-check.At<=TimeSpan.FromMinutes(5);

    internal void Miss(uint id, long now, string reason)
    {
        Checks[id] = (DateTimeOffset.UtcNow, reason, false);
        if (misses.GetValueOrDefault(id) == 0)
        {
            retry[id] = now + 30000;
            queue.Add(id);
        }
        else
        {
            retry.Remove(id);
            queue.Remove(id);
            explicitReads.Remove(id);
        }
        misses[id] = misses.GetValueOrDefault(id) + 1;
        ++Revision;
    }
    private ProgressReading last;
    private IEnumerator<int>? builder, scan;
    private long allowAfter;
    private const string NeedList = "Open Achievements in game to load your completion list.";
    private const string NeedCount = "No number returned. Select this achievement in game, then try Read.";

    internal void Remember(uint id)
    {
        queue.Remove(id);
        explicitReads.Remove(id);
        retry.Remove(id);
        if (Completed == null || Completed.Add(id)) ++Revision;
    }

    public void Visit() => browsingUntil = Environment.TickCount64 + 1500;

    public void Reset()
    {
        scan?.Dispose();
        scan = null;
        Completed = null;
        Readings.Clear();
        ClearQueue();
        due.Clear();
        last = default;
        warm = Syncing = false;
        lastSaved = null;
        listAttempts = Scanned = Retained = 0;
        Checks.Clear();
        retry.Clear();
        misses.Clear();
        Pending = inspect = 0;
        nextPoll = nextScan = nextList = deadline = browsingUntil = 0;
        allowAfter = Environment.TickCount64 + 2000;
        Message = "";
        ++Revision;
    }

    internal void BuiltIndex()
    {
        Built = true;
        ValidateCache();
        ++Revision;
    }

    internal void Inspect(uint id)
    {
        if (Pending == id || id == 0) return;
        inspect = id;
        explicitReads.Add(id);
        queue.Add(id);
        misses.Remove(id);
        retry.Remove(id);
        Message = "Waiting for a free slot in the achievement log…";
        if (!Catalog.ContainsKey(id) && Built)
        {
            inspect = 0;
            explicitReads.Remove(id);
            queue.Remove(id);
            Message = "This achievement is no longer in the game catalog.";
        }
    }

    internal void Refresh(long when)
    {
        nextScan = when;
        due.Clear();
        if (when == 0) listAttempts = 0;
        nextList = Math.Max(nextList, when);
        if (when > 0)
        {
            allowAfter = when;
            foreach (var pursuit in new[] { Pursuit.Dungeons, Pursuit.Trials, Pursuit.Raids, Pursuit.PvP,
                Pursuit.Fishing, Pursuit.DeepDungeons, Pursuit.BlueMage }) Activity(pursuit);
        }
        else Replan();
    }

    public void Pause(long now)
    {
        allowAfter = now + 2000;
        warm = false;
        if (Pending != 0)
        {
            due.Remove(Pending);
            if (inspect == 0 && explicitReads.Contains(Pending)) inspect = Pending;
            else if (Eligible(Pending)) queue.Add(Pending);
        }
        Pending = 0;
        scan?.Dispose();
        scan = null;
        Scanned = 0;
        nextScan = 0;
    }

    public void Backoff(long now)
    {
        scan?.Dispose();
        scan = null;
        builder?.Dispose();
        builder = null;
        if (Pending != 0) Miss(Pending, now, "Client interrupted the request.");
        Pending = 0;
        nextScan = 0;
        Message = "Achievement data unavailable. Open Achievements in game and try again.";
        allowAfter = now + 15000;
    }

    // A scan is published only if the same loaded list survived the whole pass.
    // Saved positive evidence always wins over a missing bit in a later list.
    private IEnumerable<int> ReadCompletion(Journal journal, Feature feature)
    {
        Scanned = 0;
        var set = new HashSet<uint>();
        var sheet = data.GetExcelSheet<Achievement>();
        foreach (var id in Catalog.Keys)
        {
            if (!unlocks.IsAchievementListLoaded || sheet.GetRowOrDefault(id) is not { } row)
            {
                nextScan = 0;
                yield break;
            }
            if (unlocks.IsAchievementComplete(row)) set.Add(id);
            ++Scanned;
            yield return 1;
        }
        if (!unlocks.IsAchievementListLoaded || Catalog.Count == 0)
        {
            nextScan = 0;
            yield break;
        }
        FinishScan(set, journal, feature, DateTimeOffset.UtcNow, Scanned);
    }

    internal void FinishScan(HashSet<uint> set, Journal journal, Feature feature, DateTimeOffset now, int scanned)
    {
        if (!ReferenceEquals(feature.Book, journal) || scanned != Catalog.Count || Catalog.Count == 0) return;
        Scanned = scanned;
        var initial = set.Count;
        foreach (var id in journal.Earned)
            if (Catalog.ContainsKey(id)) set.Add(id);
        Retained = set.Count - initial;
        bool changed = Syncing || lastSaved == null ||
            now - lastSaved >= TimeSpan.FromMinutes(5) || !journal.Earned.IsSupersetOf(set);
        if (changed) lastSaved = now;
        journal.Earned.UnionWith(set);
        journal.LastAchievementSync = now;
        if (Syncing || Message == NeedList)
            Message = $"Synced {Catalog.Count:N0} entries · {set.Count:N0} confirmed. Counters update separately.";
        Syncing = false;
        PublishCompletions(set);
        foreach (var goal in journal.Goals)
            if (goal.Achievement && !goal.Archived && !goal.Unlocked && set.Contains(goal.Row))
                feature.OnUnlock(goal.Row);
        feature.SyncComplete(set.Count, Catalog.Count, changed);
    }

    internal void PublishCompletions(HashSet<uint> set)
    {
        Completed = set;
        queue.RemoveWhere(id => !Eligible(id));
        explicitReads.IntersectWith(queue);
        foreach (var id in retry.Keys.Where(set.Contains).ToArray()) retry.Remove(id);
        ++Revision;
    }

    internal static bool IsFresh(ProgressReading before, ProgressReading sample, uint requested, bool sawChange)
        => sample.Valid && (sawChange || sample != before)
            && (requested == 0 || sample.Id == requested);

    internal bool Record(Journal journal, ProgressReading sample, int day)
    {
        if (!sample.Valid || !Catalog.TryGetValue(sample.Id, out var row) ||
            row.SheetTarget is int expected && sample.Required != expected) return false;
        if ((journal.Earned.Contains(sample.Id) || Completed?.Contains(sample.Id) == true) &&
            sample.Current < sample.Required) return false;
        if (Readings.TryGetValue(sample.Id, out var prior) &&
            (sample.Required != prior.Required || sample.Current < prior.Current)) return false;
        foreach (var goal in journal.Goals)
            if (goal.Achievement && !goal.Archived && goal.Row == sample.Id && !goal.Accepts(sample, day)) return false;
        Readings[sample.Id] = sample;
        var at = DateTimeOffset.UtcNow;
        Checks[sample.Id] = (at, "Valid client counter.", true);
        Success(journal, sample, at);
        misses.Remove(sample.Id);
        retry.Remove(sample.Id);
        if (sample.Current == sample.Required && Completed?.Contains(sample.Id) != true) nextScan = 0;
        ++Revision;
        return true;
    }

    internal uint Next(Journal journal, long now, bool includeRetries = true)
    {
        // Fair even when tracking more goals than fit in a single refresh interval.
        uint request = 0;
        long oldest = long.MaxValue;
        foreach (var g in journal.Goals)
        {
            if (g.Archived || !g.Achievement || g.Done && (!g.CountBehindUnlock || !g.HasValue) || !Catalog.ContainsKey(g.Row)) continue;
            if (misses.ContainsKey(g.Row) || Completed?.Contains(g.Row) == true ||
                AchievementPlan.Classify(Catalog[g.Row]) is Availability.Legacy or Availability.Removed) continue;
            long eligible = due.GetValueOrDefault(g.Row);
            if (eligible > now || eligible >= oldest) continue;
            oldest = eligible;
            request = g.Row;
        }
        if (request != 0 || !includeRetries) return request;
        foreach (var pair in retry)
            if (pair.Value <= now && Catalog.ContainsKey(pair.Key)) return pair.Key;
        return 0;
    }

    internal void Schedule(uint request, long now)
    {
        inspect = 0;
        retry.Remove(request);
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
        bool totals = journal.Goals.Exists(g => g.Source == Counter.Achievements && !g.Archived);
        bool viewing = now < browsingUntil;
        bool auto = feature.Automatic && (feature.Background || viewing);
        bool visiting = Syncing || requestResync || totals || viewing || inspect != 0 || auto || explicitReads.Count != 0;
        if (journal.PauseCounters && Pending == 0)
        {
            Hold = "Paused";
            nextPoll = now + 1000;
            return;
        }
        nextPoll = now + (Pending != 0 || inspect != 0 || viewing ? 150 : 500);
        if (!visiting && Pending == 0)
        {
            Hold = !feature.Automatic ? "Automatic sync off" : "Waiting for Achievements";
            return;
        }
        if (!Built)
        {
            builder = AchievementInfo.Build(data, a => Catalog[a.Id] = a, (id, name) => Jobs[id] = name).GetEnumerator();
            return;
        }
        var native = Native.Instance();
        if (native == null) { Message = NeedList; return; }
        bool occupied = feature.RequestsPaused;
        if (occupied)
            foreach (var kind in feature.CurrentActivities()) Activity(kind);
        if (wasBusy && !occupied)
        {
            foreach (var id in page) if (Eligible(id) && !misses.ContainsKey(id)) queue.Add(id);
            due.Clear();
        }
        wasBusy = occupied;
        bool nativeLog = gui.GetAddonByName("Achievement") is { IsNull: false, IsVisible: true };
        Hold = journal.PauseCounters ? "Paused" : occupied ? "Waiting for idle" :
            nativeLog ? "Waiting for native log to close" : "";
        if (!unlocks.IsAchievementListLoaded)
        {
            Message = NeedList;
            if (Completed != null) { Completed = null; ++Revision; }
            if (!journal.PauseCounters && !occupied && native->State == State.Invalid && CanRequestList(now) && !nativeLog)
            {
                SentListRequest(now);
                native->RequestCompletedAchievements();
            }
            return;
        }
        listAttempts = 0;
        if (Message == NeedList) Message = "";
        if ((now >= nextScan || Completed == null || Syncing) && scan == null && !journal.PauseCounters)
        {
            scan = ReadCompletion(journal, feature).GetEnumerator();
            nextScan = now + 300000;
        }
        Plan(now, journal, auto, viewing);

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
            if (Pending != 0 && IsFresh(last, sample, Pending, sawChange) && Catalog.ContainsKey(sample.Id))
            {
                bool recorded = Record(journal, sample, Goal.Day);
                if (recorded) { feature.CacheChanged(); feature.OnReading(sample); }
                else if (Pending == sample.Id) Miss(sample.Id, now, "Counter conflicts with saved progress.");
                if (Pending == sample.Id)
                {
                    Pending = 0;
                    Message = recorded ? "" : "Reading disagrees with saved progress. Open the achievement in game to verify.";
                }
            }
            last = sample;
            sawChange = false;
        }
        if (Pending != 0 && now >= deadline)
        {
            Miss(Pending, now, "Client returned no usable counter before timeout.");
            Pending = 0;
            Message = NeedCount;
        }
        if (Pending != 0 || now < nextRequest || scan != null || Completed == null) return;
        if (native->ProgressRequestState == State.Requested) { Hold = "Native request in flight"; return; }


        if (occupied || nativeLog)
        {
            if (inspect != 0) Message = "New requests wait until idle with the in-game achievement log closed.";
            return;
        }
        uint request = Pick(journal, now, auto, viewing);
        if (request == 0) return;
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
