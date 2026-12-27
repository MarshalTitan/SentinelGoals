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
    internal readonly CounterReplies Replies = new();
    private State observedSlot, observedList;
    private uint observedId, dispatched;
    private bool listAvailable;
    internal string NativeStatus =>
        $"List {observedList} · {(listAvailable ? "ready" : "waiting")} · {listAttempts} / 2 attempts" +
        $"\nProgress slot {observedSlot} · Row #{observedId} · Last request #{dispatched}" +
        $"\n{(Replies.Listening ? "Receive callback and slot polling" : "Slot polling")}";
    internal string LastReply { get; private set; } = "No counter reply this session.";
    internal string LastProblem { get; private set; } = "";
    private string rejected = "";
    private string stage = "reading the achievement list";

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
        Message == NeedList && listAttempts >= 2 && now >= nextList && (!Syncing || now - requestedAt >= 10000);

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
        if (Completed?.Contains(id) == true) { DropWork(id); return; }
        LastProblem = $"Last failure · #{id} · {reason}";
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
    private const string NeedList = "Waiting for the FFXIV achievement list…";

    private void DropWork(uint id)
    {
        queue.Remove(id);
        explicitReads.Remove(id);
        retry.Remove(id);
        misses.Remove(id);
        due.Remove(id);
        if (inspect == id) inspect = 0;
        if (Pending == id)
        {
            // Ignore the in-flight reply, but never clear the game's slot or shorten its cooldown.
            Pending = 0;
            Replies.Clear();
        }
    }

    internal void Remember(uint id)
    {
        DropWork(id);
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
        Replies.Clear();
        dispatched = observedId = 0;
        observedSlot = observedList = State.Invalid;
        listAvailable = false;
        LastProblem = rejected = "";
        LastReply = "No counter reply this session.";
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
        Message = "";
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
        if (listAttempts >= 2 && !listAvailable) listAttempts = 0;
        Replies.Clear();
        Hold = "Changing areas";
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

    public void Backoff(long now, Exception ex)
    {
        var error = $"{ex.GetType().Name} while {stage}.";
        LastProblem = error;
        scan?.Dispose();
        scan = null;
        builder?.Dispose();
        builder = null;
        if (Pending != 0) Miss(Pending, now, error);
        Replies.Clear();
        Pending = 0;
        nextScan = 0;
        Hold = "Achievement data unavailable. Retrying shortly.";
        Message = "";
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
        Message = "";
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
        if (Pending != 0 && set.Contains(Pending)) DropWork(Pending);
        if (inspect != 0 && set.Contains(inspect)) DropWork(inspect);
        foreach (var id in misses.Keys.Where(set.Contains).ToArray()) DropWork(id);
        ++Revision;
    }

    internal static bool IsFresh(ProgressReading before, ProgressReading sample, uint requested, bool sawChange)
        => sample.Valid && (sawChange || sample != before)
            && (requested == 0 || sample.Id == requested);

    private string Rejection(Journal journal, ProgressReading sample, int day)
    {
        if (!sample.Valid) return $"Invalid counts {sample.Current} / {sample.Required}.";
        if (!Catalog.TryGetValue(sample.Id, out var row)) return "Unknown achievement.";
        if (row.SheetTarget is int expected && sample.Required != expected)
            return $"Returned target {sample.Required} differs from sheet target {expected}.";
        if ((journal.Earned.Contains(sample.Id) || Completed?.Contains(sample.Id) == true) &&
            sample.Current < sample.Required) return "Partial count after a confirmed unlock.";
        if (Readings.TryGetValue(sample.Id, out var prior))
        {
            if (sample.Required != prior.Required) return "Target differs from the last verified count.";
            if (sample.Current < prior.Current) return "Counter regressed from the last verified count.";
        }
        foreach (var goal in journal.Goals)
            if (goal.Achievement && !goal.Archived && goal.Row == sample.Id && !goal.Accepts(sample, day))
                return "Counter conflicts with a tracked goal or its last reading date.";
        return "";
    }

    internal bool Record(Journal journal, ProgressReading sample, int day)
    {
        rejected = Rejection(journal, sample, day);
        if (rejected.Length != 0) return false;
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
        Pending = dispatched = request;
        Replies.Arm(request);
        rejected = "";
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
        stage = "building the local index";
        if (!Built && builder != null)
        {
            if (!Advance(ref builder, 16)) return;
            BuiltIndex();
        }
        stage = "reading the completion list";
        if (scan != null && !Advance(ref scan, 64)) return;
        if (now < nextPoll) return;
        bool totals = journal.Goals.Exists(g => g.Source == Counter.Achievements && !g.Archived);
        bool viewing = now < browsingUntil;
        bool auto = feature.AutoRead(viewing);
        bool visiting = Syncing || requestResync || totals || viewing || inspect != 0 || auto || explicitReads.Count != 0;
        if (!Built && (visiting || Readings.Count != 0))
        {
            // The sheet index is local. A paused character can browse saved counts.
            stage = "building the local index";
            builder = AchievementInfo.Build(data, a => Catalog[a.Id] = a, (id, name) => Jobs[id] = name).GetEnumerator();
            return;
        }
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
        stage = "locating the native achievement manager";
        var native = Native.Instance();
        if (native == null) { Hold = "Waiting for the achievement manager."; Message = NeedList; return; }
        observedList = native->State;
        observedSlot = native->ProgressRequestState;
        observedId = native->ProgressAchievementId;
        stage = "checking game activity";
        string block = feature.CounterBlock;
        bool occupied = block.Length != 0;
        if (occupied)
            foreach (var kind in feature.CurrentActivities()) Activity(kind);
        if (wasBusy && !occupied)
        {
            foreach (var id in page) if (Eligible(id) && !misses.ContainsKey(id)) queue.Add(id);
            due.Clear();
        }
        wasBusy = occupied;
        bool nativeLog = gui.GetAddonByName("Achievement") is { IsNull: false, IsVisible: true };
        stage = "checking the completion list";
        listAvailable = unlocks.IsAchievementListLoaded;
        if (!listAvailable)
        {
            Hold = PauseReason(block, nativeLog);
            Message = NeedList;
            if (Completed != null) { Completed = null; ++Revision; }
            if (observedList == State.Invalid && !journal.PauseCounters && !occupied && CanRequestList(now) && !nativeLog)
            {
                stage = "requesting the completion list";
                SentListRequest(now);
                native->RequestCompletedAchievements();
                observedList = native->State;
            }
            if (Hold.Length == 0) Hold = ListWait(now, observedList);
            return;
        }
        listAttempts = 0;
        if (Message == NeedList) Message = "";
        if ((now >= nextScan || Completed == null || Syncing) && scan == null && !journal.PauseCounters)
        {
            scan = ReadCompletion(journal, feature).GetEnumerator();
            nextScan = now + 300000;
        }
        stage = "processing achievement progress";
        var sample = new ProgressReading(native->ProgressAchievementId, native->ProgressCurrent, native->ProgressMax);
        uint request = PollCounters(now, journal, feature, auto, viewing, block, nativeLog,
            native->ProgressRequestState, sample);
        if (request == 0) return;
        stage = "requesting achievement progress";
        native->RequestAchievementProgress(request);
        observedSlot = native->ProgressRequestState;
        if (observedSlot != State.Loaded) sawChange = true;
    }

    internal string ListWait(long now, State state)
    {
        if (state == State.Requested) return "Waiting for FFXIV to return the completion list.";
        if (state != State.Invalid) return "Waiting for Dalamud to confirm the completion list.";
        if (listAttempts >= 2 && now >= nextList)
        {
            Syncing = false; // Allow Full resync to start a new bounded attempt.
            return "Completion list unavailable after two attempts. Use Full resync to retry.";
        }
        return now < nextList ? $"Waiting for the completion list · {Math.Ceiling((nextList-now)/1000d):N0}s cooldown" : NeedList;
    }

    private static string PauseReason(string block, bool nativeLog) =>
        nativeLog ? "FFXIV Achievements is open. Reading resumes when it closes." :
        block.Length != 0 ? $"{block}. Reading will resume automatically." : "";

    // Exercise the same scheduling and reply handling in tests without invoking the game.
    internal uint PollCounters(long now, Journal journal, Feature feature, bool auto, bool viewing,
        string block, bool nativeLog, State slot, ProgressReading sample)
    {
        Hold = journal.PauseCounters ? "Paused" : PauseReason(block, nativeLog);
        if (journal.PauseCounters && Pending == 0) return 0;
        if (auto && feature.Background && !journal.PauseCounters) StartLoginPass(journal);
        Plan(now, journal, auto, viewing);
        if (!warm)
        {
            // Ignore the pre-existing slot on login, a character swap or an area transition.
            last = sample;
            sawChange = false;
            warm = true;
        }
        observedSlot = slot;
        observedId = sample.Id;
        bool changed = sawChange || sample != last;
        var captured = Replies.Take();
        // A captured reply is itself evidence of freshness, even if the slot
        // already belongs to another UI or the value was identical to last time.
        var result = captured ?? sample;
        bool late = Pending == 0 && retry.ContainsKey(result.Id);
        if ((Pending != 0 || late) && (captured.HasValue || slot == State.Loaded && changed))
        {
            if (Pending != 0 && result.Id != Pending)
            {
                rejected = $"Reply for #{result.Id} while waiting for #{Pending}.";
                LastProblem = rejected;
            }
            else if (Record(journal, result, Goal.Day))
            {
                LastReply = $"Verified #{result.Id} · {result.Current:N0} / {result.Required:N0} · " +
                    (captured.HasValue ? "Receive callback" : "Slot polling");
                if (Pending == result.Id) Pending = 0;
                Replies.Clear();
                feature.CacheChanged();
                feature.OnReading(result);
            }
            else if (Pending == result.Id)
            {
                Miss(result.Id, now, rejected);
                Replies.Clear();
                Pending = 0;
            }
            else LastProblem = $"Late reply #{result.Id} · {rejected}";
        }
        if (slot == State.Loaded) last = sample;
        sawChange = slot != State.Loaded;
        if (Pending != 0 && now >= deadline)
        {
            string detail = rejected.Length > 0 ? rejected :
                slot == State.Loaded && sample.Id == Pending ? "No fresh reply." : $"Slot {slot} · Row #{sample.Id}.";
            Miss(Pending, now, $"Timeout. {detail}");
            // A late reply remains admissible only while this ticket is waiting to retry.
            if (!retry.ContainsKey(Pending)) Replies.Clear();
            Pending = 0;
        }
        if (Pending != 0 || Hold.Length > 0 || scan != null || Completed == null) return 0;
        if (slot is not (State.Invalid or State.Loaded))
        {
            Hold = slot == State.Requested ? "Waiting for FFXIV’s current progress request to finish." :
                $"Unrecognized native progress state {(int)slot}. Waiting for the slot.";
            return 0;
        }
        if (now < nextRequest)
        {
            // Wake on the existing cooldown boundary instead of adding an idle poll to every row.
            if (nextPoll > nextRequest) nextPoll = nextRequest;
            return 0;
        }
        uint request = Pick(journal, now, auto, viewing, feature.Background);
        if (request == 0) return 0;
        if (!Catalog.ContainsKey(request))
        {
            inspect = 0;
            Message = "This achievement is no longer in the game catalog.";
            return 0;
        }
        Message = "";
        Schedule(request, now);
        return request;
    }
}
