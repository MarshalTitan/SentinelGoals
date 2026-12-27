namespace SentinelGoals;

public readonly record struct VerifiedCounter(uint Current, uint Required, DateTimeOffset At);

// One queue per signed-in journal. The native slot remains single-owner in AchievementWatch.Update.
// Only ID + counts + observation time persist. A restored reading is never a live IPC measurement.
internal sealed partial class AchievementWatch
{
    private readonly HashSet<uint> queue = [], explicitReads = [], live = [];
    private readonly HashSet<Pursuit> affected = [];
    private uint[] page = [], filtered = [];
    private int pageOffset = -1;
    private AchievementInfo[]? source;
    private long nextPlan, nextFocus, lastSuccess;
    // A single sweep per signed-in journal. This is an ordering of the existing
    // queue, never a second source of native requests.
    private uint[]? loginOrder;
    private int paceSamples;
    private double seconds;
    private bool requestResync, wasBusy;
    internal string Hold { get; private set; } = "";
    internal int Verified => live.Count;
    internal int Remaining => queue.Count + (Pending != 0 && !queue.Contains(Pending) ? 1 : 0);
    internal int Failures => misses.Count(p => p.Value >= 2 && !Waiting(p.Key));
    internal bool HasPage => page.Length > 0;
    internal bool Waiting(uint id) => Pending == id || inspect == id || queue.Contains(id);
    internal (int Verified, int Total, int Unavailable) LoginProgress
    {
        get
        {
            int verified = 0, total = 0, unavailable = 0;
            if (loginOrder != null && Completed != null)
                foreach (var id in loginOrder)
                {
                    if (Completed.Contains(id)) continue;
                    total++;
                    if (live.Contains(id)) verified++;
                    else if (misses.GetValueOrDefault(id) >= 2 && !Waiting(id)) unavailable++;
                }
            return (verified, total, unavailable);
        }
    }

    internal string LoginSummary
    {
        get
        {
            var (verified, total, unavailable) = LoginProgress;
            if (loginOrder == null || Completed == null) return "";
            return $"Login · {verified:N0} / {total:N0} verified" +
                (unavailable == 0 ? "" : $" · {unavailable:N0} unavailable");
        }
    }

    private void StartLoginPass(Journal book)
    {
        if (loginOrder != null || Completed == null) return;
        // Match Incomplete + Currently obtainable, independently of any window or filters.
        // Recheck even a recent cache once per login. Keep the old number on screen.
        var ranks = new Dictionary<uint, int>();
        foreach (var goal in book.Goals)
            if (goal.Achievement && !goal.Archived && (goal.Pinned || !ranks.ContainsKey(goal.Row)))
                ranks[goal.Row] = goal.Pinned ? 0 : 1;
        loginOrder = Catalog.Values
            .Where(row => !Completed.Contains(row.Id) && AchievementPlan.Classify(row) == Availability.Current)
            .Select(row => row.Id)
            .OrderBy(id => ranks.GetValueOrDefault(id, 2))
            .ThenBy(id => Checks.TryGetValue(id, out var c) && c.Valid ? c.At : DateTimeOffset.MinValue)
            .ThenBy(id => id).ToArray();
        foreach (var id in loginOrder)
            if (id != Pending && !live.Contains(id) && !misses.ContainsKey(id)) queue.Add(id);
    }
    internal string CounterStatus(bool paused, bool automatic)
    {
        if (paused) return "Sync paused. Resume in Sync options.";
        if (Pending != 0) return Hold.Length == 0 ? $"Reading #{Pending}…" : $"#{Pending} · {Hold}";
        if (!automatic && explicitReads.Count == 0) return "Automatic sync is off. Enable it in Sync options.";
        if (Hold.Length != 0) return Hold;
        if (Message.Length != 0) return Message;
        if (Remaining == 0) return "";
        if (HasPage && page.Any(Waiting))
        {
            int ready = page.Count(id => Readings.ContainsKey(id) || Completed?.Contains(id) == true);
            return $"This page · {ready} / {page.Length} known · Checking progress…";
        }
        return "Checking other achievements…";
    }
    internal void Replan() => nextPlan = nextFocus = nextPoll = 0;
    internal void Activity(Pursuit pursuit)
    {
        if (pursuit != Pursuit.Other) affected.Add(pursuit);
    }

    private void ClearQueue()
    {
        queue.Clear();
        explicitReads.Clear();
        affected.Clear();
        live.Clear();
        loginOrder = null;
        page = filtered = [];
        source = null;
        pageOffset = -1;
        nextPlan = nextFocus = lastSuccess = 0;
        paceSamples = 0;
        seconds = 0;
        requestResync = wasBusy = false;
        Hold = "";
    }

    internal void RestoreCounters(Journal journal, DateTimeOffset now)
    {
        foreach (var (id, saved) in journal.Counters)
        {
            var sample = new ProgressReading(id, saved.Current, saved.Required);
            if (!sample.Valid || saved.At == default || saved.At > now ||
                journal.Earned.Contains(id) && saved.Current < saved.Required) continue;
            Readings[id] = sample;
            Checks[id] = (saved.At, "Saved reading.", true);
        }
        if (Built) ValidateCache();
    }

    private void ValidateCache()
    {
        foreach (var (id, sample) in Readings.ToArray())
            if (!Catalog.TryGetValue(id, out var info) ||
                info.SheetTarget is int target && target != sample.Required)
            {
                Readings.Remove(id);
                Checks.Remove(id);
            }
    }

    private void Success(Journal journal, ProgressReading sample, DateTimeOffset at)
    {
        journal.LastCounterSync = at;
        journal.Counters[sample.Id] = new(sample.Current, sample.Required, at);
        live.Add(sample.Id);
        queue.Remove(sample.Id);
        explicitReads.Remove(sample.Id);
        if (inspect == sample.Id) inspect = 0;
        long now = Environment.TickCount64;
        var elapsed = (now - lastSuccess) / 1000d;
        if (lastSuccess != 0 && elapsed is >= 3.5 and <= 10)
        {
            ++paceSamples;
            seconds += (elapsed - seconds) / Math.Min(10, paceSamples);
        }
        else paceSamples = 0;
        lastSuccess = now;
    }

    internal string Estimate => Remaining > 0 && Hold.Length == 0 && paceSamples >= 4 &&
        Environment.TickCount64 - lastSuccess < 11000 && retry.Count == 0
        ? $"  ·  about {Math.Ceiling(seconds * Remaining / 60):N0} min while idle" : "";

    internal bool Stale(uint id) => !Checks.TryGetValue(id, out var c) || !c.Valid ||
        DateTimeOffset.UtcNow - c.At > TimeSpan.FromMinutes(5);

    internal string StateLabel(uint id, bool? complete)
    {
        if (complete == true) return "Completed";
        if (complete == null) return Readings.ContainsKey(id) ? "Last verified" : "Unconfirmed";
        if (id == Pending) return Readings.ContainsKey(id) ? "Refreshing" : "Reading";
        if (retry.ContainsKey(id)) return "Retry scheduled";
        if (Readings.TryGetValue(id, out var r))
            return Stale(id) || !live.Contains(id) ? "Last verified" :
                r.Current == 0 ? "Verified zero" : r.Current == r.Required ? "At cap" : "In progress";
        if (Waiting(id)) return "Queued";
        if (misses.ContainsKey(id)) return "Unavailable";
        return "Unread";
    }

    internal void Focus(AchievementInfo[] results, int offset, int count, long now)
    {
        if (source == results && pageOffset == offset) return;
        if (source != results) filtered = results.Select(x => x.Id).ToArray();
        source = results;
        pageOffset = offset;
        page = filtered.Skip(offset).Take(count).ToArray();
        nextFocus = nextPoll = 0;
        browsingUntil = now + 1500;
    }

    private bool Eligible(uint id) => Catalog.TryGetValue(id, out var row) && Completed?.Contains(id) == false &&
        AchievementPlan.Classify(row) is not (Availability.Legacy or Availability.Removed);

    private void Enqueue(uint id, bool force, bool priority = false)
    {
        if (!Eligible(id) || Pending == id) return;
        if (force)
        {
            if (!explicitReads.Add(id)) return;
            retry.Remove(id);
            misses.Remove(id);
        }
        else
        {
            // A background timeout shouldn't force a manual Read for the rest of the login.
            // Give a visible row one extra chance after two minutes. A third miss is final.
            if (misses.TryGetValue(id, out var attempts) &&
                (!priority || attempts != 2 || !Checks.TryGetValue(id, out var failed) ||
                 DateTimeOffset.UtcNow - failed.At < TimeSpan.FromMinutes(2))) return;
            // A restored value is useful immediately. Verify it once on first view this session.
            if ((!priority || live.Contains(id)) && Checks.TryGetValue(id, out var c) && c.Valid && DateTimeOffset.UtcNow - c.At <
                (priority ? TimeSpan.FromMinutes(5) : TimeSpan.FromHours(12))) return;
        }
        queue.Add(id);
    }

    internal void RefreshPage()
    {
        foreach (var id in page) Enqueue(id, true);
        nextPoll = 0;
    }

    internal void RefreshIncomplete()
    {
        if (Completed == null) requestResync = true;
        else foreach (uint id in Catalog.Keys) Enqueue(id, true);
        nextPoll = 0;
    }

    internal void Plan(long now, Journal book, bool auto, bool viewing)
    {
        if (Completed == null) return;
        if (requestResync)
        {
            requestResync = false;
            RefreshIncomplete();
        }
        if (!auto) return;
        if (now >= nextPlan)
        {
            nextPlan = now + 600000;
            // The unattended pass should end at the advertised total. Limited
            // and unclassified rows remain available when viewed or tracked.
            foreach (var row in Catalog.Values)
                if (loginOrder == null || AchievementPlan.Classify(row) == Availability.Current)
                    Enqueue(row.Id, false);
        }
        if (viewing && now >= nextFocus)
        {
            nextFocus = now + 30000;
            foreach (uint id in page) Enqueue(id, false, true);
        }
        if (affected.Count == 0 || wasBusy) return;
        foreach (var row in Catalog.Values)
            if (Eligible(row.Id) && !misses.ContainsKey(row.Id) && affected.Contains(AchievementPlan.Activity(row)))
                queue.Add(row.Id);
        foreach (var g in book.Goals)
            if (g.Achievement && !g.Archived && affected.Contains(g.Activity)) due.Remove(g.Row);
        affected.Clear();
    }

    internal uint Pick(Journal book, long now, bool auto, bool viewing, bool background = false)
    {
        if (book.PauseCounters || Pending != 0 || now < nextRequest) return 0;
        if (inspect != 0) return inspect;
        bool Ready(uint id) => (auto || explicitReads.Contains(id)) && queue.Contains(id) &&
            Eligible(id) && retry.GetValueOrDefault(id) <= now;

        if (viewing)
        {
            foreach (var id in page) if (Ready(id)) return id;
            foreach (var id in page)
                foreach (var child in Catalog[id].Prerequisites)
                    if (Ready(child)) return child;
        }
        // Finish unchecked rows before routine three-minute repolls can take
        // every slot on a character with a long list of tracked achievements.
        if (auto && background && queue.Count != 0 && loginOrder != null)
            foreach (var id in loginOrder)
                if (!live.Contains(id) && Ready(id)) return id;
        // A full refresh must finish even if more than 51 tracked entries
        // are already due for their next three-minute refresh.
        foreach (var id in explicitReads) if (Ready(id)) return id;
        if (auto)
        {
            foreach (var g in book.Goals)
                if (g.Pinned && g.Achievement && !g.Archived && Ready(g.Row)) return g.Row;
            uint tracked = Next(book, now, false);
            if (tracked != 0) return tracked;
        }
        if (!auto) return 0;
        if (queue.Count == 0) return 0;
        if (viewing) foreach (var id in filtered) if (Ready(id)) return id;
        uint alternate = 0;
        foreach (var id in queue)
        {
            if (!Ready(id)) continue;
            if (AchievementPlan.Classify(Catalog[id]) == Availability.Current) return id;
            if (alternate == 0) alternate = id;
        }
        return alternate;
    }
}
