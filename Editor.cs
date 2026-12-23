using System.Globalization;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    private static readonly string[] Priorities = ["Low", "Normal", "High"];
    private static readonly string[] Thresholds = ["Every 10%", "Every 25%", "Every 50%", "On completion"];
    private static readonly int[] Steps = [10, 25, 50, 100];
    private static readonly string[] Names = Sources.All.Select(s => $"{s.Describe().Kind.Label()}   /   {s.Describe().Label}").ToArray();
    private Goal? editing;
    private int type, amount, target = 1, activity, importance = 1, interval = 1, pickerOffset;
    private string label = "", due = "", query = "", issue = "";
    private Entry entry;
    private Entry[]? matches;
    private bool notify = true, pin = true, targetChanged;
    private int? preview;


    private void ResetEditor()
    {
        LoadEditor(null);
        selected = null;
        archiveStart = start = 0;
        monthly = false;
    }

    private void NewGoal()
    {
        LoadEditor(null);
        settings.Page = 1;
    }

    private void LoadEditor(Goal? g)
    {
        preview = null;
        targetChanged = false;
        editing = g;
        type = (int)(g?.Source ?? Counter.Manual);
        amount = g?.Current ?? 0;
        target = g?.Target ?? 1;
        activity = (int)(g?.Activity ?? Pursuit.Other);
        importance = g?.Priority ?? 1;
        notify = g?.Notify ?? true;
        pin = g?.Pinned ?? true;
        interval = g == null ? 1 : Math.Max(0, Array.IndexOf(Steps, g.MilestonePercent));
        label = g?.Name ?? "";
        due = g is { DueDay: > 0 } ? DateOnly.FromDayNumber(g.DueDay).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "";
        entry = g == null ? default : new(g.Row, g.RowName);
        query = issue = "";
        matches = null;
        pickerOffset = 0;
    }

    private static void Field(ObsidianCanvas c, string name)
    {
        float y = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale;
        c.Text(name, 6, y + 20, 20, c.Width - 12, Silver);
        c.Cursor(6, y + 39);
        ImGui.SetNextItemWidth(-7 * c.Scale);
    }

    private void Editor(ObsidianCanvas c, Goal? current)
    {
        bool create = current == null;
        c.Text(create ? "New goal" : "Edit goal", 6, 40, 35, c.Width - 151, bold: true);
        if (c.Button("cancel", "Cancel", c.Width - 131, 19, 130, 43))
        {
            LoadEditor(null);
            settings.Page = 0;
            return;
        }
        c.Cursor(5, 78);
        if (create)
        {
            Field(c, "Progress source");
            if (ImGui.Combo("##counter", ref type, Names, Names.Length))
            {
                var chosen = Sources.All[type];
                var source = chosen.Describe();
                label = source.Pick || chosen == Counter.Manual ? "" : source.Label;
                target = 1;
                targetChanged = false;
                preview = null;
                amount = 0;
                activity = (int)source.Activity;
                entry = default;
                matches = null;
                pickerOffset = 0;
                query = issue = "";
                index?.Dispose();
                index = source.Pick ? game?.Index(chosen).GetEnumerator()
                    : source.Kind == Evidence.Game ? game?.Scan(chosen, 0, value =>
                    {
                        if (type != (int)chosen || editing != null) return;
                        preview = value;
                        if (!targetChanged && game.Totals.TryGetValue(chosen, out var count)) target = count;
                    }).GetEnumerator() : null;
            }
        }
        else
            ImGui.TextUnformatted(Names[type] + (entry.Id == 0 ? "" : $"   ·   {entry.Label} (#{entry.Id})"));
        var kind = Sources.All[type];
        var info = kind.Describe();
        ImGui.TextWrapped(info.Detail);
        if (create && info.Pick) Picker(c, kind);
        Field(c, "Goal name");
        ImGui.InputText("##goalName", ref label, 96);
        if (kind == Counter.Manual)
        {
            Field(c, create ? "Starting value" : "Current value");
            ImGui.InputInt("##initial", ref amount, 1, 10);
        }
        if (kind != Counter.Achievement)
        {
            Field(c, "Target");
            if (ImGui.InputInt("##target", ref target, 1, 10)) targetChanged = true;
            if (create && preview is { } n) ImGui.TextColored(Color(Mint), $"Currently unlocked   {n:N0}");
            if (game?.Totals.TryGetValue(kind, out var total) == true)
                if (ImGui.Button($"Use current log size ({total:N0})")) target = total;
        }
        Field(c, "Shared activity for suggestions");
        ImGui.Combo("##pursuit", ref activity, Planner.Activities, Planner.Activities.Length);
        Field(c, "Priority");
        ImGui.Combo("##priority", ref importance, Priorities, Priorities.Length);
        Field(c, "Optional target date  ·  YYYY-MM-DD");
        ImGui.InputText("##due", ref due, 11);
        ImGui.Spacing();
        ObsidianStyle.Checkbox("Pin to dashboard and overlay", ref pin);
        ObsidianStyle.Checkbox("Notify me about milestones", ref notify);
        if (notify)
        {
            ImGui.SetNextItemWidth(-1);
            ImGui.Combo("##interval", ref interval, Thresholds, Thresholds.Length);
        }
        ImGui.Spacing();
        float y = (ImGui.GetCursorScreenPos().Y - c.Origin.Y) / c.Scale + 6;
        if (c.Button("commit", create ? "Create goal" : "Save changes", 6, y, 195, 45, ObsidianIcon.Target, Mint))
            Commit(kind, current);
        if (issue.Length > 0) c.Text(issue, 6, y + 74, 20, c.Width - 12, Gold);
        c.At(0, 0, c.Width, y + (issue.Length > 0 ? 104 : 56)).Finish();
    }

    private void Picker(ObsidianCanvas c, Counter kind)
    {
        if (game?.Catalog(kind) is not { } options)
        {
            ImGui.TextDisabled(index != null ? "Loading game catalog…" : "Catalog unavailable. Try selecting the source again.");
            return;
        }
        Field(c, "Find by name or row ID");
        if (ImGui.InputText("##filter", ref query, 96))
        {
            matches = null;
            pickerOffset = 0;
        }
        matches ??= options.Where(e => e.Label.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            e.Id.ToString(CultureInfo.InvariantCulture) == query).ToArray();
        if (matches.Length == 0) ImGui.TextDisabled("No matches");
        const int size = 4;
        for (int i = pickerOffset; i < Math.Min(pickerOffset + size, matches.Length); i++)
        {
            var item = matches[i];
            if (ImGui.Selectable($"{item.Label.Replace('#', '＃')}  (ID {item.Id})##pick{i}", entry.Id == item.Id))
            {
                entry = item;
                label = item.Label;
            }
        }
        if (pickerOffset > 0)
        {
            if (ImGui.Button("Previous")) pickerOffset -= size;
            ImGui.SameLine();
        }
        if (pickerOffset + size < matches.Length)
        {
            if (ImGui.Button("Next")) pickerOffset += size;
            ImGui.SameLine();
        }
        ImGui.TextUnformatted(entry.Id > 0 ? $"Tracking {entry.Label}" : "Choose an entry");
    }

    internal static bool TryDay(string text, out int stamp)
    {
        stamp = 0;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!DateOnly.TryParseExact(text.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var date) || date.DayNumber == 0) return false;
        stamp = date.DayNumber;
        return true;
    }

    private void Commit(Counter kind, Goal? current)
    {
        if (Book == null) return;
        if (current == null && kind.Describe().Kind == Evidence.Game && !kind.Describe().Pick && index != null && !targetChanged)
        {
            issue = "Reading the current game log. Please try again in a moment.";
            return;
        }
        if (kind.Describe().Pick && entry.Id == 0) { issue = "Select an entry from the game catalog."; return; }
        if (string.IsNullOrWhiteSpace(label)) { issue = "Enter a name."; return; }
        if (amount is < 0 or > Goal.Max || target is < 1 or > Goal.Max) { issue = "Use a positive target and a nonnegative starting value up to 999,999,999."; return; }
        if (!TryDay(due, out var deadline)) { issue = "Use YYYY-MM-DD or leave the date blank."; return; }
        if (kind == Counter.Achievement && current == null && Book.Goals.Any(existing => existing.Achievement && existing.Row == entry.Id))
        {
            issue = "Already tracked. Open Achievements to view or restore this goal.";
            return;
        }
        var g = current ?? new Goal { Source = kind, Row = entry.Id, RowName = entry.Label ?? "" };
        g.Name = label.Trim();
        g.Priority = importance;
        g.DueDay = deadline;
        if (kind != Counter.Achievement) g.Target = target;
        g.Activity = (Pursuit)activity;
        g.Pinned = pin;
        g.Notify = notify;
        g.MilestonePercent = Steps[interval];
        if (current == null)
        {
            Book.Goals.Add(g);
            if (g.Achievement)
            {
                if (Book.Earned.Contains(g.Row)) OnUnlock(g.Row);
                else achievements?.Inspect(g.Row);
            }
            results = null;
        }
        if (kind == Counter.Manual) Observe(g, amount);
        else if (current == null && kind.Describe().Kind == Evidence.Local) g.Observe(0, day);
        selected = g;
        start = Math.Max(0, Array.IndexOf(Book.Active.ToArray(), g)) / 6 * 6;
        settings.Page = 0;
        LoadEditor(null);
        Refresh();
        Changed();
    }

    private void Options(ObsidianCanvas c, Journal journal)
    {
        c.Text("Tracking", 6, 40, 35, c.Width - 190, bold: true);
        if (c.Button("verify", "Refresh", c.Width - 169, 16, 168, 47, ObsidianIcon.Pulse)) Refresh();
        bool side = c.Width > 880;
        float width = side ? (c.Width - 18) / 2 : c.Width;
        var overlay = c.At(0, 82, width, 362);
        overlay.Card("Floating window", ObsidianIcon.Layers);
        if (Switch(overlay, 94, "Show pinned goals", settings.Overlay))
        {
            settings.Overlay = !settings.Overlay;
            Changed();
        }
        if (Switch(overlay, 151, "Lock and allow clicks through", settings.LockOverlay))
        {
            settings.LockOverlay = !settings.LockOverlay;
            Changed();
        }
        overlay.Text("Maximum rows", 23, 208, 21, width - 125);
        overlay.Text(settings.OverlayRows.ToString(), width - 95, 208, 22, 70, Mint, true, 1);
        int rows = settings.OverlayRows;
        overlay.Cursor(24, 234);
        ImGui.SetNextItemWidth((width - 48) * c.Scale);
        if (ImGui.SliderInt("##rows", ref rows, 1, 6, "", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.OverlayRows = rows;
            Changed(false);
        }
        if (overlay.Button("reset", "Reset position", 23, 291, 201, 45, ObsidianIcon.History))
        {
            settings.OverlayX = 60;
            settings.OverlayY = 120;
            Changed();
        }

        var plan = c.At(side ? width + 18 : 0, side ? 82 : 462, width, 362);
        plan.Card("Reminders", ObsidianIcon.Bell);
        if (Switch(plan, 94, "Milestone notifications", settings.Notifications))
        {
            settings.Notifications = !settings.Notifications;
            Changed();
        }
        if (Switch(plan, 151, "Share pins with Sentinel HUD", journal.ShareHud))
        {
            journal.ShareHud = !journal.ShareHud;
            Changed();
        }
        plan.Text("Reserve before Big Fish", 23, 208, 21, width - 145);
        plan.Text($"{settings.ReserveMinutes} min", width - 118, 208, 22, 94, Mint, true, 1);
        int reserve = settings.ReserveMinutes;
        plan.Cursor(24, 234);
        ImGui.SetNextItemWidth((width - 48) * c.Scale);
        if (ImGui.SliderInt("##reserve", ref reserve, 0, 120, "", ImGuiSliderFlags.AlwaysClamp))
        {
            settings.ReserveMinutes = reserve;
            Changed(false);
        }
        if (Switch(plan, 299, "Include custom labels in HUD", journal.ShareHudLabels))
        {
            journal.ShareHudLabels = !journal.ShareHudLabels;
            Changed();
        }
        plan.Text("Move the small tracker in HUD → General.", 23, 341, 17, width - 46, Silver);

        var privacy = c.At(0, side ? 462 : 842, c.Width, 290);
        privacy.Card("Companion sharing", ObsidianIcon.Shield);
        if (Switch(privacy, 94, "Share totals with Duo", journal.ShareDuo))
        {
            journal.ShareDuo = !journal.ShareDuo;
            Changed();
        }
        privacy.Text("Sends active, complete and pinned counts only. Select friends separately in Duo.", 22, 151, 19, c.Width - 44, Silver);
        if (Switch(privacy, 202, "Share unfinished progress with local Roster", journal.ShareRoster))
        {
            journal.ShareRoster = !journal.ShareRoster;
            Changed();
        }
        privacy.Text("Roster can retain progress offline. It never receives personal goal names.", 22, 254, 19, c.Width-44, Silver);
        var sources = c.At(0, side ? 770 : 1150, c.Width, 349);
        sources.Card("How tracking works", ObsidianIcon.Book);
        void Row(int i, string title, string text, uint color)
        {
            float y = 95 + i * 54;
            sources.Text(title, 22, y, 20, 114, color, true);
            sources.Text(text, 144, y, 20, c.Width - 166, Silver);
            if (i < 4) sources.Line(22, y + 27, c.Width - 22, y + 27, Rule, alpha: .55f);
        }
        Row(0, "Game", "Unlocks and levels. Open Achievements to load the list.", Mint);
        Row(1, "Local", "New events observed while tracking, starting at zero.", Silver);
        Row(2, "Manual", "Use +1, -1 or Edit to adjust the counter.", Gold);
        Row(3, "Saved", "Last reading retained until game data is available.", Muted);
        Row(4, "Timing", "UTC days. Estimated activity durations exclude queues.", Silver);
        if (status.Length > 0) sources.Text(status, 6, 379, 20, c.Width - 12, Gold);
        sources.At(0, 0, c.Width, status.Length > 0 ? 402 : 355).Finish();
    }

    private static bool Switch(ObsidianCanvas card, float mid, string name, bool value)
    {
        card.Text(name, 23, mid, 21, card.Width - 111);
        card.Toggle(card.Width - 72, mid, value);
        card.Line(22, mid + 28, card.Width - 22, mid + 28, Rule, alpha: .6f);
        return card.Hit(name, 14, mid - 25, card.Width - 28, 51);
    }
}
