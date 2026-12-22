using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    public ObsidianPage[] Pages { get; } =
    [
        new(0, "Dashboard", ObsidianIcon.Grid),
        new(1, "New goal", ObsidianIcon.Plus),
        new(2, "History", ObsidianIcon.History),
        new(3, "Archive", ObsidianIcon.Book),
        new(4, "Tracking", ObsidianIcon.Tune, true),
        new(5, "Achievements", ObsidianIcon.Star),
        new(6,"Roadmaps",ObsidianIcon.Layers)
    ];

    private Goal? selected;
    private int start, archiveStart;
    private bool monthly;

    public void Draw(int page, ObsidianCanvas c)
    {
        if (Book == null)
        {
            c.Text("My goals", 6, 40, 35, c.Width - 16, bold: true);
            Empty(c, "No character loaded", "Log in to see goals saved for this character.");
            return;
        }
        if (page != 0 && editing != null) LoadEditor(null);
        switch (page)
        {
            case 1: Editor(c, null); break;
            case 2: Overview(c, Book, true); break;
            case 3: Archive(c, Book); break;
            case 4: Options(c, Book); break;
            case 5: Browser(c, Book); break;
            case 6: Roadmaps(c,Book); break;
            default:
                if (editing != null) Editor(c, editing);
                else Overview(c, Book, false);
                break;
        }
    }

    private void Empty(ObsidianCanvas c, string title, string text)
    {
        var card = c.At(0, 82, c.Width, 182);
        card.Card(title, ObsidianIcon.Target);
        card.Text(text, 23, 98, 23, card.Width - 46, Silver);
        if (Book != null && card.Button("addFirst", "New goal", 22, 124, 172, 41, ObsidianIcon.Plus, Mint))
            NewGoal();
        if (Book != null && card.Button("watch", "Achievements", 205, 124, 189, 41, ObsidianIcon.Star))
            settings.Page = 5;
        c.At(0, 0, c.Width, 272).Finish();
    }

    private void Overview(ObsidianCanvas c, Journal journal, bool history)
    {
        var goals = journal.Active.ToArray();
        c.Text(history ? "Progress history" : "My goals", 6, 40, 35, c.Width - 205, bold: true);
        if (goals.Length == 0)
        {
            if (history) c.At(0, 0, c.Width, ActivityHistory(c, journal, null, 85)).Finish();
            else Empty(c, "Track your first goal", "Choose a game log, count new completions or start your own counter.");
            return;
        }
        if (selected == null || !goals.Contains(selected)) selected = goals[0];
        if (c.Button("new", "New goal", c.Width - 180, 16, 178, 48, ObsidianIcon.Plus, Mint)) NewGoal();
        if (c.Width > 710 && c.Button("browser", "Achievements", c.Width - 399, 16, 205, 48, ObsidianIcon.Star)) settings.Page = 5;
        float y = 82;
        if (!history)
        {
            var window = ReadWindow();
            var plan = Planner.Suggest(goals, day, Busy, window, settings.ReserveMinutes);
            var strip = c.At(0, y, c.Width, 114);
            uint accent = plan.Held ? Gold : Mint;
            strip.Fill(0, 0, strip.Width, 114, Panel, 13, passive: true);
            strip.Fade(plan.Held ? 0x564727u : SentinelCore.UI.Appearance.Resolve(settings.Theme) == Theme ? 0x135342u : 0x15345au, strip.Width * .87f, 114, .80f, false);
            strip.Edge(0, 0, strip.Width, 114, plan.Held ? 0x61513eu : SentinelCore.UI.Appearance.Resolve(settings.Theme) == Theme ? 0x397763u : 0x315783u, 13);
            strip.Circle(53, 57, 32, accent, 1.5f);
            strip.Icon(plan.Held ? ObsidianIcon.Clock : ObsidianIcon.Rocket, 53, 57, 33, accent);
            float reserve = c.Width > 650 ? 210 : 22;
            strip.Text(plan.Title, 106, 39, 28, c.Width - 106 - reserve, bold: true);
            strip.Text(plan.Body, 106, 77, 21, c.Width - 130, Silver);
            if (c.Width > 650) strip.Pill(plan.Context, c.Width - 192, 20, 170, 38, accent);
            y += 132;
        }
        if (selected.Achievement) y = AchievementSummary(c, selected, y);
        bool side = c.Width >= 950;
        float left = side ? MathF.Round((c.Width - 19) * .557f) : c.Width;
        float right = side ? c.Width - left - 19 : c.Width;
        const int rows = 6;
        bool paged = goals.Length > rows;
        start = Math.Clamp(start, 0, (goals.Length - 1) / rows * rows);
        float listHeight = 77 + 91 * (side ? rows : Math.Min(rows, goals.Length)) + (paged ? 56 : 0);
        var list = c.At(0, y, left, listHeight);
        list.Card("Tracked goals", ObsidianIcon.Target, reserve: 150);
        list.Text($"{goals.Count(g => g.Done)} of {goals.Length} done", 20, 31, 19, left - 43, Silver, align: 1);
        int first = start;
        for (int i = first; i < Math.Min(first + rows, goals.Length); ++i)
        {
            var goal = goals[i];
            var row = list.At(11, 67 + (i - first) * 91, left - 22, 90);
            if (i != first && goals[i - 1] != selected && goal != selected) row.Line(12, 0, row.Width - 12, 0, Rule, alpha: .6f);
            GoalRow(row, goal, i);
        }
        if (paged) Pager(list, goals.Length, ref start, rows);

        float x = side ? left + 19 : 0;
        float top = side ? y : y + listHeight + 18;
        var detail = c.At(x, top, right, 312);
        Details(detail, selected);
        var chart = c.At(x, top + 329, right, history ? 408 : 294);
        Chart(chart, selected);
        float bottom = Math.Max(y + listHeight, top + 329 + chart.Height);
        if (selected == null) return;
        bottom = GoalControls(c, journal, selected, goals, bottom + 17);
        if (history)
        {
            var source = selected.Source.Describe();
            c.Text(source.Detail, 8, bottom + 28, 20, c.Width - 16, Silver);
            c.Text("UTC days  ·  Week starts Monday  ·  Estimate uses up to 28 days of net gains", 8, bottom + 60, 19, c.Width - 16, Muted);
            bottom = ActivityHistory(c, journal, selected, bottom + 86);
        }
        if (status.Length > 0)
        {
            c.Text(status, 6, bottom + 28, 20, c.Width - 12, Gold);
            bottom += 55;
        }
        c.At(0, 0, c.Width, bottom + 6).Finish();
    }

    private static void Pager(ObsidianCanvas c, int count, ref int first, int rows, string id = "")
    {
        float y = c.Height - 54;
        if (first > 0 && c.Button(id + "prev", "Previous", 20, y, 118, 39)) first -= rows;
        if (first + rows < count && c.Button(id + "next", "Next", c.Width - 138, y, 118, 39)) first += rows;
        c.Text($"{first + 1} – {Math.Min(first + rows, count)}", 141, y + 20, 20, c.Width - 282, Silver, align: .5f);
    }

    private bool Stale(Goal g) => g.Source.Describe().Kind == Evidence.Game && game != null &&
        (!verified.Contains(g) || !game.Ready(g.Source));

    private void GoalRow(ObsidianCanvas c, Goal goal, int id)
    {
        var w = c.Width;
        if (goal == selected)
        {
            c.Fill(0, 1, w, 88, SentinelCore.UI.Appearance.Resolve(settings.Theme) == Theme ? 0x143a30u : 0x14305au, 10, .92f);
            c.Fill(0, 7, 4, 76, Mint, 2);
        }
        c.Icon(ObsidianIcon.Star, 32, 30, 25, goal.Pinned ? Gold : Muted);
        if (c.Hit($"pin{id}", 7, 6, 49, 50, goal.Pinned ? "Unpin" : "Pin to the top"))
        {
            goal.Pinned = !goal.Pinned;
            if (goal == selected && Book != null) SetPage(Book, goal);
            Changed();
        }
        var source = goal.Source.Describe();
        uint color = source.Kind == Evidence.Manual ? Gold : source.Kind == Evidence.Local ? Silver : Mint;
        var desc = Stale(goal) ? "Saved" : source.Kind.Label();
        var figure = goal.Figure;
        if (goal.Achievement) DrawGameIcon(c, achievements?.Catalog.GetValueOrDefault(goal.Row)?.Icon ?? 0, 58, 29, 37, ObsidianIcon.Star);
        c.Text(goal.Name, goal.Achievement ? 104 : 59, 29, 23, w - (goal.Achievement ? 293 : 245), bold: true);
        c.Text(figure, w - 184, 29, 20, 168, Ink, align: 1);
        c.Text(desc, 20, 63, 17, 78, color);
        if (goal.HasValue || goal.Done) c.Meter(104, 63, Math.Max(4, w - 195), goal.Done ? 1 : goal.Fraction, Mint);
        else c.Text("Waiting for measurement", 104, 63, 17, w - 195, Muted);
        c.Text(goal.Rate, w - 82, 63, 20, 65, Mint, true, 1);
        if (c.Hit($"row{id}", 56, 0, w - 56, 89, source.Detail)) { selected = goal; historyStart = 0; }
    }

    private void Details(ObsidianCanvas c, Goal g)
    {
        var w = c.Width;
        var source = g.Source.Describe();
        c.Card(g.Name, ObsidianIcon.Star, reserve: 103);
        if (c.Button("edit", "Edit", w - 104, 12, 84, 37))
        {
            settings.Page = 0;
            LoadEditor(g);
        }
        string left = source.Unit == "left" ? $"{g.Remaining:N0} left" : $"{g.Remaining:N0} {source.Unit} left";
        string state = g.Done ? "Complete" : g.Achievement && g.HasValue && g.Current == g.Target ? "At cap · checking unlock" : !g.HasValue ? "Waiting for data" : left;
        c.Text(state, 22, 94, 26, w - 164, g.Done ? Mint : Ink, true);
        c.Pill(Priorities[g.Priority], w - 131, 77, 110, 34, g.Priority == 2 ? Gold : Silver);
        var estimate = g.Estimate(day);
        var eta = estimate is { } d ? $"Est. {DateOnly.FromDayNumber(d):MMM d, yyyy}" : "No estimate";
        if (Stale(g) && !g.Done) eta = g.Source is Counter.Achievement or Counter.Achievements ? "Open Achievements" : "Awaiting log";
        c.Text(eta, 22, 136, 19, w / 2 - 26, Silver);
        c.Text(g.DueDay > 0 ? "Due " + g.Due : g.Due, w / 2, 136, 19, w / 2 - 22, g.DueDay > 0 && day > g.DueDay && !g.Done ? Gold : Silver, align: 1);
        c.Line(22, 162, w - 22, 162, Rule, alpha: .7f);
        var gains = g.Gains(day);
        var date = DateOnly.FromDayNumber(day);
        void Stat(int i, string title, int amount)
        {
            int since = i switch
            {
                0 => day, 1 => day - ((int)date.DayOfWeek + 6) % 7, 2 => day - date.Day + 1,
                _ => g.FirstDay
            };
            bool available = g.HasValue && (!g.Achievement || g.LastReadDay >= since);
            float step = (w - 20) / 4;
            c.Text(title, 10 + step * i, 190, 17, step, Muted, align: .5f);
            c.Text(available ? Goal.Signed(amount) : "—", 10 + step * i, 220, 24, step, amount > 0 ? Mint : amount == 0 ? Silver : Gold, true, .5f);
        }
        Stat(0, "Today", gains.Today);
        Stat(1, "Week", gains.Week);
        Stat(2, "Month", gains.Month);
        Stat(3, "Lifetime", gains.Lifetime);
        if (g.Source == Counter.Manual)
        {
            if (c.Button("minus", "-1", 20, 251, 76, 41)) Observe(g, g.Current - 1);
            if (c.Button("plus", "+1", 106, 251, 76, 41, color: Mint)) Observe(g, g.Current + 1);
        }
        else c.Text(source.Label, 22, 272, 19, w - 215, Muted);
        if (c.Button("archive", g.Achievement ? "Remove" : "Archive", w - 167, 251, 146, 41, ObsidianIcon.Book, hint: "Remove from active goals and keep history in Archive"))
        {
            g.Archived = true;
            g.ShareCounter = false;
            results = null;
            Changed();
        }
    }

    private void Chart(ObsidianCanvas c, Goal g)
    {
        c.Card("Daily gains", ObsidianIcon.Pulse, reserve: 127);
        int n = monthly ? 28 : 7;
        if (!g.HasValue)
        {
            c.Text("No numerical readings yet.", 20, 106, 22, c.Width - 40, Silver);
            return;
        }
        if (c.Button("range", monthly ? "28 days" : "7 days", c.Width - 144, 12, 123, 37, ObsidianIcon.Calendar,
            hint: "Switch between 7 and 28 days")) monthly = !monthly;
        if (g.Achievement && g.LastReadDay < day - n + 1)
        {
            c.Text("No readings in this range.", 20, 106, 22, c.Width - 40, Silver);
            return;
        }
        var bars = new ObsidianBar[n];
        for (int i = 0; i < n; ++i)
        {
            int stamp = day - n + 1 + i;
            var date = DateOnly.FromDayNumber(stamp);
            int gain = g.Daily.GetValueOrDefault(stamp);
            var label = monthly ? (i % 4 == 0 ? date.Day.ToString() : "") : date.ToString("ddd")[..1];
            var detail = stamp < g.FirstDay ? "Before tracking" : !g.Measured(stamp) ? "No reading" : Goal.Signed(gain);
            bars[i] = new(label, Math.Abs(gain), Math.Max(0, gain), $"{date:MMM d}   {detail}");
        }
        int total = g.Gain(day - n + 1, day);
        var subtitle = bars.Any(b => b.Total != b.Tagged) ? "   ·   Blue shows corrections" : "   ·   Net gain";
        c.At(0, 81, c.Width, c.Height - 81).Chart(bars, $"{Goal.Signed(total)} in {n} days" + subtitle);
    }

    private void Archive(ObsidianCanvas c, Journal journal)
    {
        c.Text("Archive", 6, 40, 35, c.Width - 12, bold: true);
        var goals = journal.Goals.Where(g => g.Archived).ToArray();
        if (goals.Length == 0)
        {
            Empty(c, "No archived goals", "Archive a goal from the dashboard to pause tracking and keep its history.");
            return;
        }
        const int rows = 8;
        archiveStart = Math.Clamp(archiveStart, 0, (goals.Length - 1) / rows * rows);
        var box = c.At(0, 81, c.Width, 143 + 70 * Math.Min(rows, goals.Length));
        box.Card("Paused goals", ObsidianIcon.Book);
        for (int i = archiveStart; i < Math.Min(archiveStart + rows, goals.Length); ++i)
        {
            var g = goals[i];
            var y = 98 + 70 * (i - archiveStart);
            box.Text(g.Name, 23, y - 12, 22, c.Width - 196, bold: true);
            box.Text($"{g.Source.Describe().Kind.Label()}   ·   {g.Figure}", 23, y + 15, 18, c.Width - 196, Muted);
            if (box.Button($"restore{i}", "Restore", c.Width - 156, y - 21, 132, 42, color: Mint))
            {
                g.Archived = false;
                if (g.Achievement && journal.Earned.Contains(g.Row)) OnUnlock(g.Row);
                results = null;
                selected = g;
                SetPage(journal, g);
                settings.Page = 0;
                Refresh();
                Changed();
            }
        }
        Pager(box, goals.Length, ref archiveStart, rows);
        box.Finish();
    }
}
