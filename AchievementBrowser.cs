using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    internal AchievementWatch? achievements;
    private readonly GameIcons? icons;
    private static readonly string[] States = ["All achievements", "Incomplete", "Completed", "In progress", "Tracked goals", "Unconfirmed", "Counter unavailable"];
    private static readonly string[] Prizes = ["All rewards", "Mounts", "Minions", "Titles", "Other items"];
    private static readonly Prize[] PrizeTypes = [Prize.None, Prize.Mount, Prize.Minion, Prize.Title, Prize.Item];
    private readonly AzureAchievements azure = new();
    private string filter = "";
    private string[] categories = [], jobNames = [];
    private int[] jobIds = [];
    private int group, jobIndex, reward, state, offset, revision = -1, historyStart;
    private AchievementInfo[]? results;
    private int scope, order = 1;
    private readonly Dictionary<uint, Recommendation> advice = [];
    private SyncTotals totals;
    private int unread;
    private long lastBrowse;
    private string vendorStatus = "";
    private string openStatus = "";
    private uint configure;
    private uint expanded;

    private void ResetBrowser()
    {
        azure.Reset();directRow=0;
        filter = "";
        group = jobIndex = reward = scope = offset = historyStart = completionStart = 0;
        state = order = 1;
        totals = default;
        advice.Clear();
        lastBrowse = 0;
        openStatus = "";
        configure = 0;
        expanded = 0;
        results = null;
    }

    internal void OnReading(ProgressReading reading)
    {
        if (Book == null) return;
        foreach (var g in Book.Goals)
        {
            int previous = g.LastReadDay;
            if (!g.BeginReading(reading, day)) continue;
            verified.Add(g);
            Observe(g, (int)reading.Current);
            if (previous != day) Changed(false);
        }
    }

    internal void OnUnlock(uint id)
    {
        if (Book == null || id == 0) return;
        if (Book.Earned.Add(id)) Changed(false);
        achievements?.Remember(id);
        foreach (var g in Book.Goals)
        {
            if (!g.Achievement || g.Archived || g.Row != id) continue;
            if (g.HasValue && g.Current < g.Target) verified.Remove(g);
            else verified.Add(g);
            if (!g.ConfirmUnlock(day)) continue;
            Changed(false);
            if (g.HasValue && g.Notify && settings.Notifications && notices != null && achievements?.Syncing != true)
            {
                try { notices.AddNotification(new() { Title = "Achievement unlocked", Content = g.Name }); }
                catch { /* The unlock is recorded even if notifications are unavailable. */ }
            }
        }
    }

    private void DrawGameIcon(ObsidianCanvas c, uint icon, float left, float mid, float size, ObsidianIcon fallback)
    {
        if (icon != 0 && icons != null)
        {
            c.Cursor(left, mid - size / 2);
            icons.Draw(GameIconKind.Raw, icon, new Vector2(size * c.Scale));
            return;
        }
        c.Fill(left, mid - size / 2, size, size, Panel, 7);
        c.Edge(left, mid - size / 2, size, size, Rule, 7);
        c.Icon(fallback, left + size / 2, mid, size * .60f, Gold);
    }

    private static bool Choose(ObsidianCanvas c, float x, float y, float width, string id, ref int current, string[] choices)
    {
        c.Cursor(x, y);
        ImGui.SetNextItemWidth(width * c.Scale);
        return ImGui.Combo("##" + id, ref current, choices, choices.Length);
    }

    internal static bool ShowResult(int mode, bool? complete, bool tracking, bool progressing,
        ProgressReading saved = default) => mode switch
    {
        // Let returning players browse last verified counters while the new list
        // loads. Never turn a cached number into a live unlock or a confirmed flag.
        1 => complete == false || complete == null && saved.Valid && saved.Current < saved.Required,
        2 => complete == true,
        3 => complete != true && progressing,
        4 => tracking,
        5 => complete is null,
        _ => true
    };

    internal static bool? Completion(AchievementWatch watch, Journal journal, uint id, Goal? tracked)
    {
        if (tracked?.Unlocked == true || journal.Earned.Contains(id)) return true;
        return watch.Completed?.Contains(id);
    }

    internal static string CounterValue(AchievementInfo info, ProgressReading reading, bool? complete, Journal book)
    {
        if (reading.Valid && reading.Id == info.Id && (complete != true || reading.Current == reading.Required))
            return $"{reading.Current:N0} / {reading.Required:N0} · {reading.Current * 100d / reading.Required:N0}%";
        if (complete == true) return "Unlocked";
        if (info.Prerequisites.Length > 0)
            return $"{info.Prerequisites.Count(book.Earned.Contains)} / {info.Prerequisites.Length} confirmed";
        return info.SheetTarget is int target ? $"— / {target:N0}" : "No reading";
    }

    // A counter changes the recommendation score. Don't move the result off screen
    // just as its number arrives. A new visit, sort or filter gets fresh rankings.
    internal static AchievementInfo[] StableOrder(AchievementInfo[]? previous, AchievementInfo[] ranked)
    {
        if (previous == null || ranked.Length != previous.Length) return ranked;
        var current = ranked.Select(row => row.Id).ToHashSet();
        return previous.All(row => current.Contains(row.Id)) ? previous : ranked;
    }

    private void Browser(ObsidianCanvas c, Journal journal)
    {
        var w = c.Width;
        var watch = achievements;
        watch?.Visit();
        bool compact = w < 850;
        c.Text("Achievements", 5, 34, compact ? 25 : 34, w - 300, bold: true);
        bool refresh = c.Button("syncList", showCounterMenu ? "Hide sync" : "Sync options",
            w - 258, 11, 253, 45, ObsidianIcon.Pulse, Mint);
        if (refresh) showCounterMenu = !showCounterMenu;
        if (showCounterMenu && watch != null)
        {
            c.Cursor(8, 75);
            DrawCounterControls(journal, watch);
            float end = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale + 25;
            c.At(0, 0, w, end).Finish();
            return;
        }
        if (watch is not { Built: true })
        {
            c.Text(watch == null ? "Achievement log unavailable." : watch.Message.Length > 0 ? watch.Message :
                $"Indexing the game log…   {watch.Catalog.Count:N0} entries", 7, 100, 24, w - 14, Silver);
            c.At(0, 0, w, 150).Finish();
            return;
        }
        if (categories.Length == 0)
        {
            categories = ["All categories", .. watch.Catalog.Values.Select(x => x.Category).Distinct().Order()];
            jobIds = [0, AzureAchievements.JobFilter, .. watch.Jobs.Keys];
            jobNames = ["All jobs", "Blue Mage · Azure", .. watch.Jobs.Values];
        }
        bool help = watch.NeedsNativeWindow(Environment.TickCount64);
        float top = 79 + (compact ? 203 : 164) + (help ? 49 : 0);
        float half = (w - 18) / 2;
        float field = compact ? half : (w - 38) / 4;
        float stride = field + 10;
        c.Cursor(4, top);
        ImGui.SetNextItemWidth((w - 8) * c.Scale);
        bool edited = ImGui.InputTextWithHint("##searchAchievements", "Search names, requirements, rewards or ID", ref filter, 128);
        edited |= Choose(c, 4, top + 52, field, "status", ref state, States);
        edited |= Choose(c, 4 + stride, top + 52, field, "category", ref group, categories);
        edited |= Choose(c, compact ? 4 : 4 + 2 * stride, compact ? top + 104 : top + 52, field, "job", ref jobIndex, jobNames);
        edited |= Choose(c, compact ? 4 + stride : 4 + 3 * stride, compact ? top + 104 : top + 52, field, "reward", ref reward, Prizes);
        float filters = compact ? top + 156 : top + 104;
        edited |= Choose(c, 4, filters, half, "availability", ref scope, AchievementPlan.AvailabilityOptions);
        edited |= Choose(c, 14 + half, filters, half, "rank", ref order, AchievementPlan.Order);
        int job = jobIds[jobIndex];
        bool blue = job == AzureAchievements.JobFilter;
        if (blue)
        {
            ulong id = !ChangingArea && CurrentId() == character ? character : 0;
            edited |= azure.Refresh(id, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                () => azureProgress?.HasFunction == true ? azureProgress.InvokeFunc() : null, refresh);
        }
        else azure.Reset();
        if (scope == 5 && state != 2) { state = 2; edited = true; }
        if (edited) { directRow=0;results = null; offset = 0; expanded = configure = 0; openStatus = ""; }
        long now = Environment.TickCount64;
        if (now - lastBrowse > 1500) results = null;
        lastBrowse = now;
        if (revision != watch.Revision || results == null)
        {
            revision = watch.Revision;
            var tracked = journal.Active.Where(g => g.Achievement).DistinctBy(g => g.Row).ToDictionary(g => g.Row);
            var search = filter.Trim();
            var candidates = new List<AchievementInfo>();
            totals = default;
            unread = 0;
            foreach (var info in watch.Catalog.Values)
            {
                var goal = tracked.GetValueOrDefault(info.Id);
                bool? complete = Completion(watch, journal, info.Id, goal);
                bool measured = watch.Readings.TryGetValue(info.Id, out var r);
                bool progressing = measured ? r.Current > 0 && r.Current < r.Required :
                    goal is { HasValue: true, Current: > 0, Done: false } && goal.Current < goal.Target;
                totals.Include(info, complete, progressing);
                if (complete == false && !measured && goal?.HasValue != true &&
                    AchievementPlan.Classify(info) == Availability.Current) unread++;
                if(directRow!=0 && directRow!=info.Id)continue;
                if (blue && !azure.Contains(info.Id)) continue;
                if (!info.Matches(search, group == 0 ? null : categories[group], blue ? 0 : job, PrizeTypes[reward])) continue;
                if (!AchievementPlan.InScope(info, scope, complete)) continue;
                if (state == 6 ? measured || goal?.HasValue == true || !watch.Checks.ContainsKey(info.Id)
                    : !ShowResult(state, complete, goal != null, progressing, r)) continue;
                candidates.Add(info);
            }
            var context = Context();
            advice.Clear();
            var overlaps = candidates.GroupBy(row => AchievementPlan.Activity(row, blue))
                .ToDictionary(g => g.Key, g => g.Count());
            foreach (var row in candidates)
            {
                var activity = AchievementPlan.Activity(row, blue);
                advice[row.Id] = AchievementPlan.Rank(row, activity, context, tracked.GetValueOrDefault(row.Id),
                    watch.Readings.GetValueOrDefault(row.Id), overlaps[activity]);
            }
            var ranked = order switch
            {
                1 => candidates.OrderByDescending(x => advice[x.Id].Score).ThenBy(x => x.Id).ToArray(),
                2 => candidates.OrderByDescending(x => advice[x.Id].Ratio).ThenBy(x => x.Id).ToArray(),
                3 => candidates.OrderByDescending(x => x.Prizes != Prize.None).ThenByDescending(x => x.Points).ThenBy(x => x.Id).ToArray(),
                _ => candidates.ToArray()
            };
            results = order is 1 or 2 ? StableOrder(results, ranked) : ranked;
        }
        DrawSync(c, journal, watch, compact, help);
        float y = filters + 67;
        string note = watch.CounterStatus(journal.PauseCounters, Automatic);
        if (watch.Completed == null && state == 1 && results.Length > 0 && note.Length == 0)
            note = "Last verified counts · Waiting for the new completion list…";
        if (note.Length == 0) note = watch.Completed == null ? "Loading completion flags…"
            : state == 3 ? "Only measured partial counters appear below."
            : "Filtered results · Select a name for requirements and progress details.";
        c.Text(note, 5, y, 19, w - 155, Silver);
        c.Text($"{results.Length:N0} results", w - 144, y, 20, 137, Mint, align: 1);
        y += 25;
        const int rows = 4;
        var entries = results;
        offset = Math.Clamp(offset, 0, Math.Max(0, entries.Length - 1) / rows * rows);
        watch.Focus(entries, offset, rows, Environment.TickCount64);
        for (int i = offset; i < Math.Min(offset + rows, entries.Length); ++i)
        {
            var info = entries[i];
            var goal = journal.Goals.FirstOrDefault(g => g.Achievement && !g.Archived && g.Row == info.Id);
            float h = compact ? 215 : 169;
            var card = c.At(0, y, w, h);
            card.Fill(0, 0, w, h, Panel, 13, passive: true);
            card.Edge(0, 0, w, h, goal?.Pinned == true ? Mint : Rule, 13);
            DrawGameIcon(card, info.Icon, 17, 47, 60, ObsidianIcon.Star);
            card.Text(info.Name, 93, 29, 24, w - 275, bold: true);
            var complete = Completion(watch, journal, info.Id, goal);
            var plan = advice[info.Id];
            card.Text(watch.StateLabel(info.Id, complete), w - 182, 29, 18, 165, complete == true ? Mint : Silver, align: 1);
            card.Text(info.Category + $"   ·   #{info.Id}   ·   {AchievementPlan.Label(info)}", 93, 62, 18, w - 106, Muted);
            card.Text(info.Requirement, 19, 94, 20, w - 38, Silver);
            if (card.Hit("require" + i, 8, 5, w - 16, 105))
            {
                expanded = expanded == info.Id ? 0 : info.Id;
                configure = 0;
                openStatus = vendorStatus = "";
            }
            float bottom = h - 37;
            if (info.RewardIcon != 0) DrawGameIcon(card, info.RewardIcon, 16, 126, 32, ObsidianIcon.Bag);
            var labelX = info.RewardIcon == 0 ? 18 : 57;
            card.Text(info.Reward, labelX, 126, 19, w - labelX - (compact ? 22 : 575), Gold);
            var reading = watch.Readings.GetValueOrDefault(info.Id);
            if (!reading.Valid && goal is { HasValue: true, CountBehindUnlock: false, Target: > 0 })
                reading = new(info.Id, (uint)goal.Current, (uint)goal.Target);
            if (complete == true && reading.Current < reading.Required) reading = default;
            string value = CounterValue(info, reading, complete, journal);
            card.Text(value, compact ? 18 : w - 565, bottom, 19, compact ? w - 343 : 234, Silver, align: compact ? 0 : 1);
            if (reading.Valid || complete == true)
                card.Meter(17, h - 9, w - 34, complete == true ? 1 : reading.Current / (float)reading.Required, Mint);
            if (card.Button("sample" + i, "Read", w - 318, bottom - 19, 102, 38)) watch.Inspect(info.Id);
            if (card.Button("track" + i, goal == null ? "Add goal" : "View goal", w - 207, bottom - 19, 190, 38,
                color: Mint))
            {
                Track(info, journal);
                return;
            }
            y += h + 10;
            if (expanded == info.Id)
            {
                c.Cursor(17, y);
                ImGui.PushTextWrapPos(ImGui.GetCursorPosX() + (w - 34) * c.Scale);
                try
                {
                    ImGui.TextUnformatted(info.Name);
                    ImGui.TextUnformatted(info.Requirement);
                    ImGui.TextUnformatted(info.Reward);
                    ImGui.TextUnformatted(ExplainCounter(watch, info, goal, complete));
                    foreach (var id in info.Prerequisites) ImGui.TextUnformatted(Prerequisite(watch, journal, id));
                    if (complete != true && info.RewardItem != 0)
                    {
                        if (ImGui.Button("Find reward vendors"))
                            vendorStatus = FindVendor(info.RewardItem) ? "Opened Exchange." : "Load or update Sentinel Exchange.";
                        if (vendorStatus.Length > 0) ImGui.TextUnformatted(vendorStatus);
                    }
                    ImGui.TextUnformatted(plan.Reason);
                }
                finally { ImGui.PopTextWrapPos(); }
                y = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale + 14;
                y = PluginOptions(c, journal, info, plan.Activity, y);
            }
        }
        if (entries.Length == 0)
        {
            c.Text(watch.Completed == null && state == 1 ? "Waiting for the completion list…" :
                blue && !azure.Available ? "Waiting for Sentinel Azure. Load it or select All jobs." :
                "No matching achievements", 6, y + 30, 21, w - 12, Muted);
            y += 70;
        }
        if (entries.Length > rows)
        {
            Pager(c.At(0, y, w, 58), entries.Length, ref offset, rows);
            y += 60;
        }
        c.At(0, 0, w, y).Finish();
    }

    internal void Track(AchievementInfo info, Journal journal)
    {
        var goal = journal.Goals.FirstOrDefault(g => g.Achievement && g.Row == info.Id && !g.Archived)
                   ?? journal.Goals.FirstOrDefault(g => g.Achievement && g.Row == info.Id);
        if (goal == null)
        {
            goal = new() { Name = info.Name, RowName = info.Name, Source = Counter.Achievement, Row = info.Id, Pinned = true };
            journal.Goals.Add(goal);
        }
        goal.Archived = false;
        if (journal.Earned.Contains(goal.Row) || achievements?.Completed?.Contains(goal.Row) == true) OnUnlock(goal.Row);
        if (achievements?.Readings.TryGetValue(goal.Row, out var sample) == true &&
            achievements.FreshCounter(goal.Row, DateTimeOffset.UtcNow)) OnReading(sample);
        if (!goal.Done) achievements?.Inspect(info.Id);
        selected = goal;
        SetPage(journal, goal);
        settings.Page = 0;
        results = null;
        Changed();
    }

    private void SetPage(Journal journal, Goal goal) => start = Math.Max(0, Array.IndexOf(journal.Active.ToArray(), goal)) / 6 * 6;
}
