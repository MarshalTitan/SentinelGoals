using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Plugin.Services;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    internal AchievementWatch? achievements;
    private readonly ITextureProvider? textures;
    private readonly Dictionary<uint, ISharedImmediateTexture?> achievementIcons = [];
    private static readonly string[] States = ["All achievements", "Incomplete", "Completed", "In progress", "Tracked goals"];
    private static readonly string[] Prizes = ["All rewards", "Mounts", "Minions", "Titles", "Other items"];
    private static readonly Prize[] PrizeTypes = [Prize.None, Prize.Mount, Prize.Minion, Prize.Title, Prize.Item];
    private readonly AzureAchievements azure = new();
    private string filter = "";
    private string[] categories = [], jobNames = [];
    private int[] jobIds = [];
    private int group, jobIndex, reward, state, offset, revision = -1, historyStart;
    private AchievementInfo[]? results;
    private uint expanded;

    private void ResetBrowser()
    {
        azure.Reset();
        filter = "";
        group = jobIndex = reward = state = offset = historyStart = completionStart = 0;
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
        if (Book == null) return;
        foreach (var g in Book.Goals)
        {
            if (!g.Achievement || g.Archived || g.Row != id) continue;
            if (g.HasValue && g.Current < g.Target) verified.Remove(g);
            else verified.Add(g);
            if (!g.ConfirmUnlock(day)) continue;
            Changed(false);
            if (g.HasValue && g.Notify && settings.Notifications && notices != null)
            {
                try { notices.AddNotification(new() { Title = "Achievement unlocked", Content = g.Name }); }
                catch { /* The unlock is recorded even if notifications are unavailable. */ }
            }
        }
    }

    private void DrawGameIcon(ObsidianCanvas c, uint icon, float left, float mid, float size, ObsidianIcon fallback)
    {
        if (icon != 0 && textures != null)
        {
            try
            {
                if (!achievementIcons.TryGetValue(icon, out var source))
                {
                    if (achievementIcons.Count >= 96) achievementIcons.Clear();
                    textures.TryGetFromGameIcon(icon, out source);
                    achievementIcons[icon] = source;
                }
                if (source != null && source.TryGetWrap(out var wrap, out _) && wrap != null)
                {
                    c.Draw.AddImageRounded(wrap.Handle, c.Point(left, mid - size / 2), c.Point(left + size, mid + size / 2),
                        Vector2.Zero, Vector2.One, uint.MaxValue, 6 * c.Scale);
                    return;
                }
            }
            catch { /* Keep missing icons local to the item. */ }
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
        _ => true
    };

    private static bool? Completion(AchievementWatch watch, uint id, Goal? tracked)
    {
        if (tracked?.Done == true || watch.Readings.TryGetValue(id, out var r) && r.Current == r.Required) return true;
        return watch.Completed?.Contains(id);
    }

    private void Browser(ObsidianCanvas c, Journal journal)
    {
        var w = c.Width;
        var watch = achievements;
        watch?.Visit();
        c.Text("Achievements", 5, 38, 35, w - 190, bold: true);
        bool refresh = c.Button("reload", "Refresh", w - 166, 16, 165, 45, ObsidianIcon.Pulse);
        if (refresh)
        {
            watch?.Refresh(0);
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
        bool compact = w < 850;
        float half = (w - 18) / 2;
        float field = compact ? half : (w - 38) / 4;
        float stride = field + 10;
        c.Cursor(4, 76);
        ImGui.SetNextItemWidth((w - 8) * c.Scale);
        bool edited = ImGui.InputTextWithHint("##searchAchievements", "Search names, requirements, rewards or ID", ref filter, 128);
        edited |= Choose(c, 4, 128, field, "status", ref state, States);
        edited |= Choose(c, 4 + stride, 128, field, "category", ref group, categories);
        edited |= Choose(c, compact ? 4 : 4 + 2 * stride, compact ? 180 : 128, field, "job", ref jobIndex, jobNames);
        edited |= Choose(c, compact ? 4 + stride : 4 + 3 * stride, compact ? 180 : 128, field, "reward", ref reward, Prizes);
        int job = jobIds[jobIndex];
        bool blue = job == AzureAchievements.JobFilter;
        if (blue)
        {
            ulong id = !ChangingArea && CurrentId() == character ? character : 0;
            edited |= azure.Refresh(id, DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                () => azureProgress?.HasFunction == true ? azureProgress.InvokeFunc() : null, refresh);
        }
        else azure.Reset();
        if (edited) { results = null; offset = 0; expanded = 0; }
        if (revision != watch.Revision || results == null)
        {
            revision = watch.Revision;
            var tracked = journal.Active.Where(g => g.Achievement).DistinctBy(g => g.Row).ToDictionary(g => g.Row);
            var search = filter.Trim();
            results = watch.Catalog.Values.Where(info =>
            {
                if (blue && !azure.Contains(info.Id)) return false;
                if (!info.Matches(search, group == 0 ? null : categories[group], blue ? 0 : job, PrizeTypes[reward])) return false;
                var goal = tracked.GetValueOrDefault(info.Id);
                bool progressing = watch.Readings.TryGetValue(info.Id, out var r) ? r.Current > 0 && r.Current < r.Required :
                    goal is { HasValue: true, Current: > 0, Done: false };
                return ShowResult(state, Completion(watch, info.Id, goal), goal != null, progressing);
            }).ToArray();
        }
        float y = compact ? 250 : 198;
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
            var complete = Completion(watch, info.Id, goal);
            card.Text(complete == true ? "Complete" : complete == false ? "Incomplete" : "Unconfirmed",
                w - 153, 29, 18, 136, complete == true ? Mint : Silver, align: 1);
            card.Text(info.Category + $"   ·   #{info.Id}", 93, 62, 18, w - 106, Muted);
            card.Text(info.Requirement, 19, 94, 20, w - 38, Silver);
            if (card.Hit("require" + i, 8, 5, w - 16, 105)) expanded = expanded == info.Id ? 0 : info.Id;
            float bottom = h - 25;
            if (info.RewardIcon != 0) DrawGameIcon(card, info.RewardIcon, 16, 126, 32, ObsidianIcon.Bag);
            var labelX = info.RewardIcon == 0 ? 18 : 57;
            card.Text(info.Reward, labelX, 126, 19, w - labelX - (compact ? 22 : 505), Gold);
            string value = watch.Pending == info.Id ? "Checking…"
                : complete == true && (!watch.Readings.TryGetValue(info.Id, out var found) || found.Current < found.Required)
                && (goal == null || goal.CountBehindUnlock || !goal.HasValue) ? "Count unavailable"
                : watch.Readings.TryGetValue(info.Id, out var reading) ? $"{reading.Current:N0} / {reading.Required:N0}"
                : goal?.HasValue == true ? $"Saved · {goal.Figure}"
                : info.SheetTarget is int count ? $"— / {count:N0}" : "No reading";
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
                }
                finally { ImGui.PopTextWrapPos(); }
                y = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale + 14;
            }
        }
        if (entries.Length == 0)
        {
            c.Text(blue && !azure.Available ? "Waiting for Sentinel Azure. Load it or select All jobs." :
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
        if (achievements?.Completed?.Contains(goal.Row) == true) OnUnlock(goal.Row);
        if (achievements?.Readings.TryGetValue(goal.Row, out var sample) == true) OnReading(sample);
        achievements?.Inspect(info.Id);
        selected = goal;
        SetPage(journal, goal);
        settings.Page = 0;
        results = null;
        Changed();
    }

    private void SetPage(Journal journal, Goal goal) => start = Math.Max(0, Array.IndexOf(journal.Active.ToArray(), goal)) / 6 * 6;
}
