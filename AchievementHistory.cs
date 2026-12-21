using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    private float AchievementSummary(ObsidianCanvas c, Goal g, float y)
    {
        var info = achievements?.Catalog.GetValueOrDefault(g.Row);
        bool wide = c.Width >= 860;
        var card = c.At(0, y, c.Width, wide ? 150 : 205);
        card.Fill(0, 0, c.Width, card.Height, Panel, 13, passive: true);
        card.Edge(0, 0, c.Width, card.Height, Rule, 13);
        DrawGameIcon(card, info?.Icon ?? 0, 20, 51, 65, ObsidianIcon.Star);
        card.Text(info?.Name ?? g.RowName, 102, 33, 25, c.Width - (wide ? 288 : 120), bold: true);
        card.Text(info?.Requirement ?? "Reading your game catalog…", 102, 71, 19, c.Width - (wide ? 288 : 120), Silver);
        if (info?.RewardIcon > 0) DrawGameIcon(card, info.RewardIcon, 30, 118, 40, ObsidianIcon.Bag);
        card.Text(info?.Reward ?? "", 102, 118, 21, c.Width - 119, Gold);
        if (card.Button("checkGoal", "Read", wide ? c.Width - 167 : 19, wide ? 27 : 152, 146, 43, ObsidianIcon.Pulse, Mint))
            achievements?.Inspect(g.Row);
        string detail = achievements?.Message ?? "";
        if (detail.Length == 0) detail = !g.HasValue && !g.Done
            ? "Progress unavailable. Open Achievements in game and select this entry, or use Read while idle."
            : g.CountBehindUnlock ? "Completion confirmed. Final count unavailable. History shows earlier readings only."
            : $"Measured through {DateOnly.FromDayNumber(Math.Clamp(g.LastReadDay, 1, DateOnly.MaxValue.DayNumber)):MMM d, yyyy} UTC.";
        card.Text(detail, wide ? 6 : 182, wide ? card.Height + 22 : 174, 19,
            c.Width - (wide ? 12 : 202), g.HasValue ? Silver : Gold);
        y += card.Height + (wide ? 54 : 16);
        if (c.Button("shareDuoCounter", g.ShareCounter ? "Stop sharing counter" : "Share counter",
            6, y, 235, 40, color: g.ShareCounter ? Mint : Silver,
            hint: "Allow Duo to read this measured counter. Select recipients separately in Duo."))
        {
            g.ShareCounter = !g.ShareCounter;
            Changed();
        }
        c.Text("Duo · separate friend permission required", 254, y + 21, 18, c.Width - 264, Muted);
        y += 54;
        if (info != null && Book != null) y = PluginOptions(c, Book, info, AchievementPlan.Activity(info), y);
        return y;
    }

    private float GoalControls(ObsidianCanvas c, Journal journal, Goal goal, Goal[] goals, float y)
    {
        int pos = Array.IndexOf(goals, goal);
        float room = c.Width - 10;
        float width = Math.Min(145, (room - 24) / 4);
        void Move(int direction)
        {
            if (journal.Move(goal, direction))
            {
                SetPage(journal, goal);
                Changed();
            }
        }
        if (c.Button("earlier", "Move up", 5, y, width, 40,
            color: pos > 0 && goals[pos - 1].Pinned == goal.Pinned ? Ink : Muted,
            hint: "Move within pinned or unpinned goals")) Move(-1);
        if (c.Button("later", "Move down", 13 + width, y, width, 40,
            color: pos + 1 < goals.Length && goals[pos + 1].Pinned == goal.Pinned ? Ink : Muted,
            hint: "Move within pinned or unpinned goals")) Move(1);
        if (c.Button("order", "Priority sort", 21 + width * 2, y, width, 40,
            color: journal.CustomOrder ? Silver : Mint, hint: "Sort by priority and deadline within each group"))
        {
            journal.CustomOrder = false;
            SetPage(journal, goal);
            Changed();
        }
        if (c.Button("togglePin", goal.Pinned ? "Unpin" : "Pin", 29 + width * 3, y, width, 40, ObsidianIcon.Star))
        {
            goal.Pinned = !goal.Pinned;
            SetPage(journal, goal);
            Changed();
        }
        return y + 60;
    }

    private static string Stamp(int day) => day > 0 && day <= DateOnly.MaxValue.DayNumber
        ? DateOnly.FromDayNumber(day).ToString("MMM d, yyyy") : "Date unavailable";

    private float ActivityHistory(ObsidianCanvas c, Journal journal, Goal? goal, float y)
    {
        const int rows = 7;
        var complete = journal.Goals.Where(g => g.Achievement && g.Done)
            .OrderByDescending(g => g.CompletionDay).DistinctBy(g => g.Row).ToArray();
        if (goal is { HasValue: true })
        {
            int span = Math.Max(1, Math.Min(400, day - goal.FirstDay + 1));
            historyStart = Math.Clamp(historyStart, 0, (span - 1) / rows * rows);
            int count = Math.Min(rows, span - historyStart);
            var box = c.At(0, y, c.Width, 128 + count * 42 + (span > rows ? 52 : 0));
            box.Card("Daily history", ObsidianIcon.Calendar);
            box.Text("UTC day", 23, 89, 18, box.Width * .43f, Muted);
            box.Text("Change", box.Width * .44f, 89, 18, box.Width * .16f, Muted, align: 1);
            box.Text("Total", box.Width * .62f, 89, 18, box.Width * .38f - 24, Muted, align: 1);
            int amount = goal.Current - goal.Gain(day - historyStart + 1, day);
            for (int i = 0; i < count; ++i)
            {
                int date = day - historyStart - i;
                float mid = 129 + i * 42;
                int delta = goal.Daily.GetValueOrDefault(date);
                box.Text(Stamp(date), 23, mid, 20, box.Width * .43f - 23);
                bool measured = goal.Measured(date);
                box.Text(measured ? Goal.Signed(delta) : "—", box.Width * .44f, mid, 20, box.Width * .16f, delta > 0 ? Mint : Silver, align: 1);
                box.Text(measured ? $"{amount:N0} / {goal.Target:N0}" : "No reading", box.Width * .62f, mid, 20, box.Width * .38f - 24, Silver, align: 1);
                amount -= delta;
            }
            if (span > rows)
            {
                if (historyStart > 0 && box.Button("newer", "Newer", 18, box.Height - 55, 128, 40)) historyStart -= rows;
                if (historyStart + rows < span && box.Button("older", "Older", box.Width - 148, box.Height - 55, 128, 40)) historyStart += rows;
            }
            y += box.Height + 18;
        }
        const int limit = 8;
        completionStart = Math.Clamp(completionStart, 0, Math.Max(0, complete.Length - 1) / limit * limit);
        int showing = Math.Min(limit, complete.Length - completionStart);
        var panel = c.At(0, y, c.Width, 126 + showing * 52 + (complete.Length > limit ? 59 : 0));
        panel.Card("Completed achievements", ObsidianIcon.Star);
        var unit = complete.Length == 1 ? "unlock" : "unlocks";
        panel.Text($"{complete.Length:N0} tracked {unit}  ·  First confirmed date (UTC)", 22, 89, 19, c.Width - 44, Silver);
        for (int i = 0; i < showing; ++i)
        {
            var item = complete[completionStart + i];
            int mid = 132 + i * 52;
            DrawGameIcon(panel, achievements?.Catalog.GetValueOrDefault(item.Row)?.Icon ?? 0, 19, mid, 40, ObsidianIcon.Star);
            panel.Text(item.Name, 76, mid, 21, c.Width - 283, Mint, true);
            panel.Text(Stamp(item.CompletionDay), c.Width - 206, mid, 19, 183, Silver, align: 1);
        }
        if (complete.Length > limit) Pager(panel, complete.Length, ref completionStart, limit, "completed");
        return y + panel.Height + 6;
    }

    private int completionStart;
}
