using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using SentinelCore.Ipc;
using SentinelCore.UI;

namespace SentinelGoals;

internal sealed partial class Feature
{
    private ICallGateProvider<string, bool>? hubCounters;
    private bool showCounterMenu;

    private void ConnectCounterControls(IDalamudPluginInterface pi)
    {
        try
        {
            hubCounters = pi.GetIpcProvider<string, bool>(Production.DrawHub("SentinelGoals"));
            hubCounters.RegisterFunc(section =>
            {
                if (section != "sync" || !ReadyForSync() || Book == null || achievements == null) return false;
                DrawHubCounterControls(Book, achievements);
                return true;
            });
        }
        catch { /* Standalone controls stay available. */ }
    }

    internal void DrawHubCounterControls(Journal book, AchievementWatch watch)
    {
        using var hostTheme = EmbeddedTheme.Inherit();
        DrawCounterControls(book, watch);
    }

    internal void DrawCounterControls(Journal book, AchievementWatch watch)
    {
        ImGui.PushID("GoalsAchievementControls");
        try
        {
            watch.Visit();
            bool automatic = settings.AutomaticCounters, background = settings.BackgroundCounters;
            if (ObsidianStyle.Checkbox("Automatic sync", ref automatic))
            {
                settings.AutomaticCounters = automatic;
                watch.Replan();
                Changed();
            }
            if (ObsidianStyle.Checkbox("Continue in the background", ref background))
            {
                settings.BackgroundCounters = background;
                watch.Replan();
                Changed();
            }
            ImGui.TextWrapped("With both options on, Goals checks every currently obtainable incomplete achievement at login, even with both windows closed. Saved counts stay visible during refresh.");
            if (watch.LoginSummary is { Length: > 0 } login) ImGui.TextWrapped(login);

            string last = book.LastCounterSync is { } stamp ? $"{stamp.LocalDateTime:g}" : "no verified readings";
            string flags = book.LastAchievementSync is { } t ? $"{t.LocalDateTime:g}" : "waiting for list";
            string wait = watch.CounterStatus(book.PauseCounters, automatic);
            if (wait.Length == 0) wait = watch.Syncing || watch.Scanning ? "Syncing unlocks" : "Idle";
            ImGui.TextWrapped($"Goals · {wait} · {watch.Verified:N0} verified this session · {watch.Remaining:N0} waiting · {watch.Failures:N0} unavailable{watch.Estimate}");
            ImGui.TextWrapped($"Last successful sync · Unlocks {flags} · Counters {last}");
            if (ImGui.Button(book.PauseCounters ? "Resume" : "Pause"))
            {
                book.PauseCounters = !book.PauseCounters;
                watch.Replan();
                Changed();
            }
            ImGui.SameLine();
            if (ImGui.Button("Full resync") && watch.StartSync(Environment.TickCount64)) Publish();
            if (watch.HasPage)
            {
                if (ImGui.Button("Refresh visible")) watch.RefreshPage();
            }
            else ImGui.TextWrapped("Open the Goals achievement list to select a page.");
            if (ImGui.Button("Refresh incomplete")) watch.RefreshIncomplete();
            ImGui.TextWrapped("Full resync checks every unlock and eligible unfinished counter. Close the native log to allow new checks. A timeout or unsupported counter stays unknown. Select a result for details.");
            if (ImGui.TreeNode("Native request details"))
            {
                try
                {
                    ImGui.TextWrapped(watch.NativeStatus);
                    ImGui.TextWrapped(watch.LastReply);
                    if (watch.LastProblem.Length > 0) ImGui.TextWrapped(watch.LastProblem);
                }
                finally { ImGui.TreePop(); }
            }
            if (watch.Failures > 0 && ImGui.TreeNode("Unavailable counters"))
            {
                try
                {
                    foreach (var (id, check) in watch.Checks)
                        if (!check.Valid && !watch.Waiting(id) && watch.Catalog.TryGetValue(id, out var entry))
                            ImGui.TextWrapped($"#{id} · {entry.Name} · {check.Reason}");
                }
                finally { ImGui.TreePop(); }
            }
        }
        finally { ImGui.PopID(); }
    }

    private string Prerequisite(AchievementWatch watch, Journal book, uint id)
    {
        if (!watch.Catalog.TryGetValue(id, out var row)) return $"#{id} · Unavailable in this catalog";
        bool? done = Completion(watch, book, id, null);
        string value = done != true && watch.Readings.TryGetValue(id, out var sample)
            ? $" · {sample.Current:N0} / {sample.Required:N0}" : "";
        return $"#{id} · {row.Name} · {watch.StateLabel(id, done)}{value}";
    }

    private bool FindVendor(uint id)
    {
        if (id == 0 || !ReadyForSync() || pluginInterface == null) return false;
        try
        {
            var gate = pluginInterface.GetIpcSubscriber<uint,bool>(Production.VendorSearch);
            return gate.HasFunction && gate.InvokeFunc(id);
        }
        catch { return false; }
    }
}
