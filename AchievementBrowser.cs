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
    private long reconsider;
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
        reconsider = 0;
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

    internal static bool ShowResult(int mode, bool? complete, bool tracking, bool progressing) => mode switch
    {
        1 => complete == false,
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

    private void Browser(ObsidianCanvas c, Journal journal)
    {
        var w = c.Width;
        var watch = achievements;
        watch?.Visit();
        bool compact = w < 850;
        c.Text("Achievements", 5, 34, compact ? 25 : 34, w - 300, bold: true);
        bool refresh = c.Button("syncList", watch?.Syncing == true ? "Sync in progress" : "Sync All Achievements",
            w - 286, 11, 281, 45, ObsidianIcon.Pulse, watch?.Syncing == true ? Muted : Mint);
        if (refresh && watch?.StartSync(Environment.TickCount64) == true)
        {
            Publish();
            results = null;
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
        float top = 79 + (compact ? 167 : 128) + (help ? 49 : 0);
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
        if (order == 1 && Environment.TickCount64 >= reconsider) results = null;
        if (revision != watch.Revision || results == null)
        {
            revision = watch.Revision;
            var tracked = journal.Active.Where(g => g.Achievement).DistinctBy(g => g.Row).ToDictionary(g => g.Row);
            var search = filter.Trim();
            var candidates = new List<AchievementInfo>();
            totals = default;
            foreach (var info in watch.Catalog.Values)
            {
                var goal = tracked.GetValueOrDefault(info.Id);
                bool? complete = Completion(watch, journal, info.Id, goal);
                bool measured = watch.Readings.TryGetValue(info.Id, out var r);
                bool progressing = measured ? r.Current > 0 && r.Current < r.Required :
                    goal is { HasValue: true, Current: > 0, Done: false } && goal.Current < goal.Target;
                totals.Include(info, complete, progressing);
                if(directRow!=0 && directRow!=info.Id)continue;
                if (blue && !azure.Contains(info.Id)) continue;
                if (!info.Matches(search, group == 0 ? null : categories[group], blue ? 0 : job, PrizeTypes[reward])) continue;
                if (!AchievementPlan.InScope(info, scope, complete)) continue;
                if (state == 6 ? measured || goal?.HasValue == true || !watch.Checks.ContainsKey(info.Id)
                    : !ShowResult(state, complete, goal != null, progressing)) continue;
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
            results = order switch
            {
                1 => candidates.OrderByDescending(x => advice[x.Id].Score).ThenBy(x => x.Id).ToArray(),
                2 => candidates.OrderByDescending(x => advice[x.Id].Ratio).ThenBy(x => x.Id).ToArray(),
                3 => candidates.OrderByDescending(x => x.Prizes != Prize.None).ThenByDescending(x => x.Points).ThenBy(x => x.Id).ToArray(),
                _ => candidates.ToArray()
            };
            reconsider = Environment.TickCount64 + 15000;
        }
        DrawSync(c, journal, watch, compact, help);
        float y = filters + 67;
        string note = watch.Message.Length > 0 ? watch.Message : watch.Completed == null ? "Loading completion flags…"
            : state == 3 ? "Only measured counters are shown. Use Read or select an entry in game."
            : "Use Read to check a counter. Select a name for full requirements.";
        c.Text(note, 5, y, 19, w - 155, Silver);
        c.Text($"{results.Length:N0} results", w - 144, y, 20, 137, Mint, align: 1);
        y += 25;
        const int rows = 4;
        var entries = results;
        offset = Math.Clamp(offset, 0, Math.Max(0, entries.Length - 1) / rows * rows);
        for (int i = offset; i < Math.Min(offset + rows, entries.Length); ++i)
        {
            var info = entries[i];
            var goal = journal.Goals.FirstOrDefault(g => g.Achievement && !g.Archived && g.Row == info.Id);
            float h = compact ? 201 : 153;
            var card = c.At(0, y, w, h);
            card.Fill(0, 0, w, h, Panel, 13, passive: true);
            card.Edge(0, 0, w, h, goal?.Pinned == true ? Mint : Rule, 13);
            DrawGameIcon(card, info.Icon, 17, 47, 60, ObsidianIcon.Star);
            card.Text(info.Name, 93, 29, 24, w - 243, bold: true);
            var complete = Completion(watch, journal, info.Id, goal);
            var plan = advice[info.Id];
            card.Text(complete == true ? "Completed" : complete == null ? "Unconfirmed" :
                plan.Ratio >= 1 ? "At cap" : plan.Ratio > 0 ? "In progress" : "Incomplete",
                w - 153, 29, 18, 136, complete == true ? Mint : Silver, align: 1);
            card.Text(info.Category + $"   ·   #{info.Id}   ·   {AchievementPlan.Label(info)}", 93, 62, 18, w - 106, Muted);
            card.Text(info.Requirement, 19, 94, 20, w - 38, Silver);
            if (card.Hit("require" + i, 8, 5, w - 16, 105, "Requirements, recommendation, counter diagnostics and related plugins"))
            {
                expanded = expanded == info.Id ? 0 : info.Id;
                configure = 0;
                openStatus = "";
            }
            float bottom = h - 25;
            if (info.RewardIcon != 0) DrawGameIcon(card, info.RewardIcon, 16, 126, 32, ObsidianIcon.Bag);
            var labelX = info.RewardIcon == 0 ? 18 : 57;
            card.Text(info.Reward, labelX, 126, 19, w - labelX - (compact ? 22 : 505), Gold);
            string value = watch.Pending == info.Id ? "Checking…"
                : complete == true && (!watch.Readings.TryGetValue(info.Id, out var found) || found.Current < found.Required)
                && (goal == null || goal.CountBehindUnlock || !goal.HasValue) ? "Count unavailable"
                : watch.Readings.TryGetValue(info.Id, out var reading) ? $"{reading.Current:N0} / {reading.Required:N0}"
                : goal?.HasValue == true ? $"Saved · {goal.Figure}"
                : watch.Checks.ContainsKey(info.Id) ? "Counter unavailable"
                : info.SheetTarget is int count ? $"— / {count:N0}" : "Not checked";
            card.Text(value, compact ? 18 : w - 494, bottom, 19, compact ? w - 329 : 189, Silver, align: compact ? 0 : 1);
            if (card.Button("sample" + i, "Read", w - 286, bottom - 19, 89, 38)) watch.Inspect(info.Id);
            if (card.Button("track" + i, goal == null ? "Add to Goals" : "View goal", w - 188, bottom - 19, 171, 38,
                goal == null ? ObsidianIcon.Plus : ObsidianIcon.Right, Mint))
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
        if (achievements?.Readings.TryGetValue(goal.Row, out var sample) == true) OnReading(sample);
        if (!goal.Done) achievements?.Inspect(info.Id);
        selected = goal;
        SetPage(journal, goal);
        settings.Page = 0;
        results = null;
        Changed();
    }

    private void SetPage(Journal journal, Goal goal) => start = Math.Max(0, Array.IndexOf(journal.Active.ToArray(), goal)) / 6 * 6;
}
