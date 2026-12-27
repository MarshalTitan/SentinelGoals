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
    private int paceSamples;
    private double seconds;
    private bool requestResync, wasBusy;
    internal string Hold { get; private set; } = "";
    internal int Verified { get; private set; }
    internal int Remaining => queue.Count + (Pending != 0 && !queue.Contains(Pending) ? 1 : 0);
    internal int Failures => misses.Count(p => p.Value >= 2);
    internal bool HasPage => page.Length > 0;
    internal bool Waiting(uint id) => Pending == id || inspect == id || queue.Contains(id);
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
        page = filtered = [];
        source = null;
        pageOffset = -1;
        nextPlan = nextFocus = lastSuccess = 0;
        Verified = paceSamples = 0;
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
        Verified++;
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
        if (complete == null) return "Unconfirmed";
        if (id == Pending || inspect == id) return "Pending";
        if (Readings.TryGetValue(id, out var r))
            return Stale(id) ? "Stale" : r.Current == 0 ? "Verified zero" : r.Current == r.Required ? "At cap" : "In progress";
        if (queue.Contains(id)) return "Pending";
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
            if (misses.ContainsKey(id)) return;
            if (Checks.TryGetValue(id, out var c) && c.Valid && DateTimeOffset.UtcNow - c.At <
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
            foreach (uint id in Catalog.Keys) Enqueue(id, false);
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

    internal uint Pick(Journal book, long now, bool auto, bool viewing)
    {
        if (book.PauseCounters || Pending != 0 || now < nextRequest) return 0;
        if (inspect != 0) return inspect;
        bool Ready(uint id) => (auto || explicitReads.Contains(id)) && queue.Contains(id) &&
            Eligible(id) && retry.GetValueOrDefault(id) <= now;

        if (viewing)
            foreach (var id in page)
            {
                if (Ready(id)) return id;
                foreach (var child in Catalog[id].Prerequisites)
                    if (Ready(child)) return child;
            }
        if (auto)
        {
            foreach (var g in book.Goals)
                if (g.Pinned && g.Achievement && !g.Archived && Ready(g.Row)) return g.Row;
            uint tracked = Next(book, now, false);
            if (tracked != 0) return tracked;
        }
        foreach (var id in explicitReads) if (Ready(id)) return id;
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
