using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel;
using Lumina.Excel.Sheets;
using SentinelCore.Ipc;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    private readonly IDataManager? data;
    private readonly IUnlockState? unlocks;
    private readonly IDalamudPluginInterface? pluginInterface;
    private ICommandManager? commandManager;
    private ICallGateProvider<bool>? syncEndpoint;
    private ICallGateProvider<uint, string>? duoProgress, leveProgress;

    private void OnNativeUnlock(RowRef row)
    {
        // A confirmed event can arrive before a full list is available.
        // Cross-thread or transitioning clients reconcile via the next scan.
        if (!ReadyForSync() || !row.TryGetValue<Achievement>(out var achievement) ||
            achievement.RowId == 0 || string.IsNullOrWhiteSpace(achievement.Name.ToString())) return;
        if(Book!=null && Book.NativeDates.TryAdd(achievement.RowId,Goal.Day))Changed(false);
        OnUnlock(achievement.RowId);
        achievements?.Recheck();
    }

    internal void ConnectAchievements(IDalamudPluginInterface pi, ICommandManager commands)
    {
        commandManager = commands;
        ConnectCounterControls(pi);
        try
        {
            syncEndpoint = pi.GetIpcProvider<bool>("Sentinel.SentinelGoals.Sync.v1");
            syncEndpoint.RegisterFunc(() =>
            {
                if (!ReadyForSync() || achievements?.StartSync(Environment.TickCount64) != true) return false;
                Publish();
                return true;
            });
        }
        catch { /* The local sync button is independent of Hub. */ }
        try
        {
            duoProgress = pi.GetIpcProvider<uint, string>("Sentinel.SentinelGoals.DuoProgress.v1");
            duoProgress.RegisterFunc(id => ReadyForSync() ? CounterForDuo(id) : "");
        }
        catch { /* Duo is optional. */ }
        try
        {
            var endpoint = pi.GetIpcProvider<uint, string>("Sentinel.SentinelGoals.LeveProgress.v1");
            endpoint.RegisterFunc(id =>
            {
                try { return ReadyForSync() ? CounterForLeves(id, DateTimeOffset.UtcNow) : ""; }
                catch { return ""; }
            });
            leveProgress=endpoint;
        }
        catch { /* Leves is optional. */ }
    }

    private bool ReadyForSync() => !disposed && framework?.IsInFrameworkUpdateThread == true &&
        character != 0 && character == CurrentId() && !ChangingArea && Book != null;

    internal string CounterForDuo(uint id)
    {
        if (disposed || character == 0 || id == 0 || Book == null) return "";
        var goal = Book.Goals.FirstOrDefault(g => g.Achievement && g.Row == id && !g.Archived && g.ShareCounter);
        return goal is { HasValue: true, CountBehindUnlock: false } && verified.Contains(goal)
            ? FormattableString.Invariant($"{goal.Current}|{goal.Target}") : "";
    }

    // Local and read-only. No network requests, journal text, saved counters or
    // inferred zeros. Only a recent validated client reading can leave this watch.
    internal string CounterForLeves(uint id, DateTimeOffset now)
    {
        if (disposed || character==0 || id==0 || Book is not {} journal ||
            achievements is not { Built:true } watch || watch.Pending==id ||
            !watch.Catalog.TryGetValue(id,out var info) || !info.Leve ||
            AchievementPlan.Classify(info)!=Availability.Current ||
            !watch.Readings.TryGetValue(id,out var sample) || !sample.Valid || sample.Id!=id ||
            !watch.FreshCounter(id,now) || (info.SheetTarget is int expected && expected!=sample.Required) ||
            (sample.Current<sample.Required && (watch.Completed?.Contains(id)==true || journal.Earned.Contains(id)))) return "";
        return FormattableString.Invariant($"{sample.Current}|{sample.Required}");
    }

    internal void SyncComplete(int count, int total, bool changed)
    {
        if (Book == null) return;
        if (game != null) game.Totals[Counter.Achievements] = total;
        foreach (var g in Book.Goals)
        {
            if (g.Archived || g.Source != Counter.Achievements) continue;
            if (count < g.Current) { verified.Remove(g); continue; }
            verified.Add(g);
            Observe(g, count);
        }
        if (changed) Changed(false);
        else Publish();
    }

    private PlayerContext Context()
    {
        if (data == null || unlocks == null || player?.IsLoaded != true || client == null || ChangingArea)
            return default;
        try
        {
            ulong mask = 0;
            foreach (var job in data.GetExcelSheet<ClassJob>())
                if (job.RowId is > 0 and < 64 && job.ExpArrayIndex >= 0 && unlocks.IsClassJobUnlocked(job))
                    mask |= 1UL << (int)job.RowId;
            var place = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(client.TerritoryType)?.PlaceName
                .ValueNullable?.Name.ToString() ?? "";
            return new((int)player.ClassJob.RowId, mask, place);
        }
        catch { return default; }
    }

    private unsafe void OpenAchievements()
    {
        if (!ReadyForSync() || RequestsPaused) return;
        try
        {
            var agent = AgentAchievement.Instance();
            if (agent != null) agent->Show();
        }
        catch { /* Manual opening still works when the agent is unavailable. */ }
    }

    private void DrawSync(ObsidianCanvas c, Journal journal, AchievementWatch watch, bool compact, bool help)
    {
        var height = compact ? 203 : 164;
        if (help) height += 49;
        var box = c.At(0, 66, c.Width, height);
        var w = box.Width;
        box.Fill(0, 0, w, height, Panel, 13, passive: true);
        box.Edge(0, 0, w, height, Rule, 13);
        string left = $"Catalog · {totals.Earned:N0} / {totals.Total:N0} confirmed";
        string right = $"{totals.Obtainable:N0} obtainable  ·  {totals.Remaining:N0} remaining";
        box.Text(left, 16, 24, 21, compact ? w - 32 : w * .5f, Mint, bold: true);
        box.Text(right, compact ? 16 : w * .51f, compact ? 54 : 24, 19,
            compact ? w - 32 : w * .49f - 16, Ink, align: compact ? 0 : 1);
        float y = compact ? 85 : 55;
        box.Text($"{totals.Started:N0} in progress  ·  {totals.Legacy:N0} legacy  ·  {totals.Unknown:N0} unconfirmed", 16, y, 18, w - 32, Silver);
        var counters = watch.LoginSummary is { Length: > 0 } login
            ? $"{login}  ·  {unread:N0} unread"
            : $"{unread:N0} unread counters  ·  {watch.Remaining:N0} queued  ·  {watch.Failures:N0} unavailable{watch.Estimate}";
        box.Text(counters,
            16, y + 30, 18, w - 32, Silver);
        y += 36;
        bool running = watch.Syncing || watch.Scanning;
        string last = journal.LastAchievementSync is { } time ? $"Last sync {time.LocalDateTime:g}" : "No completed sync";
        if (watch.Retained > 0) last += $"  ·  {watch.Retained:N0} saved unlocks retained";
        box.Text(running ? $"Checking {watch.Scanned:N0} / {watch.Catalog.Count:N0}" : last,
            16, y + 30, 18, w - 32, Muted);
        var fraction = running ? watch.Scanned / (float)Math.Max(watch.Catalog.Count, 1) :
            totals.Earned / (float)Math.Max(totals.Total, 1);
        box.Meter(16, y + 53, w - 32, fraction, Mint);
        if (help && box.Button("openAchievements", "Open Achievements", 16, y + 66, 225, 38,
            color: RequestsPaused ? Muted : Mint, hint: "Open the native Achievements log while idle. Close it again for counter requests."))
            OpenAchievements();
    }

    private static string ExplainCounter(AchievementWatch watch, AchievementInfo info, Goal? goal, bool? complete)
    {
        var evidence = complete == true ? "Unlock confirmed independently of the counter." :
            complete == false ? "Loaded list shows no unlock." : "No complete list yet.";
        if (watch.Waiting(info.Id)) return evidence + " Counter request pending.";
        if (watch.Checks.TryGetValue(info.Id, out var result))
            return $"{evidence} {result.Reason} Checked {result.At.LocalDateTime:g}.";
        if (goal?.HasValue == true) return $"{evidence} Last measured {Stamp(goal.LastReadDay)} UTC.";
        return $"{evidence} The game has not supplied a number. Use Read while idle to retry.";
    }

    internal static bool OpenTool(string id, Func<string, bool> request, Func<string, bool> command)
    {
        // Do not treat game data, IPC, or saved text as executable commands.
        if (HubDirectory.Find(id) is not { } tool) return false;
        try { if (request(tool.OpenSettings)) return true; } catch { /* Try the registered command. */ }
        try { return command(tool.Command); } catch { return false; }
    }

    private bool OpenTool(string id)
    {
        if (pluginInterface == null || commandManager == null || !ReadyForSync()) return false;
        return OpenTool(id, channel =>
        {
            var sub = pluginInterface.GetIpcSubscriber<bool>(channel);
            return sub.HasFunction && sub.InvokeFunc();
        }, command => commandManager.Commands.ContainsKey(command.Split(' ')[0]) &&
            commandManager.ProcessCommand(command));
    }

    internal static bool PreviewLeve(AchievementInfo info, Func<uint,bool> preview, Func<string,bool> open)
    {
        if (!info.Leve || info.Id==0 || AchievementPlan.Classify(info)!=Availability.Current) return false;
        try { if(preview(info.Id)) return true; } catch { }
        return open("SentinelLeves");
    }

    private bool OpenLeve(AchievementInfo info)
    {
        if (pluginInterface==null || !ReadyForSync()) return false;
        return PreviewLeve(info, id =>
        {
            var gate=pluginInterface.GetIpcSubscriber<uint,bool>("Sentinel.SentinelLeves.Achievement.v1");
            return gate.HasFunction && gate.InvokeFunc(id);
        },OpenTool);
    }

    private float PluginOptions(ObsidianCanvas c, Journal journal, AchievementInfo info, Pursuit activity, float y)
    {
        var tools = AchievementPlan.RelatedTools(info, activity);
        if (tools.Length == 0 || AchievementPlan.Classify(info) != Availability.Current) return y;
        for (int i = 0; i < tools.Length; ++i)
        {
            var id = tools[i];
            var title = HubDirectory.Find(id)?.Name ?? id;
            c.Text(title, 15, y + 20, 20, c.Width - 277, Ink, bold: true);
            bool preview = info.Leve && id=="SentinelLeves";
            if (c.Button($"open{info.Id}-{id}", preview ? "Review in Leves" : "Open Relevant Plugin", c.Width - 252, y, 239, 40, color: Mint))
                openStatus = (preview ? OpenLeve(info) : OpenTool(id)) ? $"Opened {title}." : $"{title} is unavailable. Load the plugin and try again.";
            y += 49;
        }
        if (openStatus.Length != 0)
        {
            c.Text(openStatus, 15, y + 17, 18, c.Width - 30, Silver);
            y += 40;
        }
        if (configure != info.Id)
        {
            if (c.Button("plan" + info.Id, "Set up activity…", 15, y, 213, 40))
                configure = info.Id;
            return y + 53;
        }
        c.Text("Track this goal, set its activity and open the first plugin. No auto-start.", 15, y + 17, 18, c.Width - 30, Gold);
        if (c.Button("confirm" + info.Id, "Confirm setup", 15, y + 39, 199, 40, color: Mint))
        {
            configure = 0;
            if (OpenTool(tools[0]))
            {
                Track(info, journal);
                if (selected != null) selected.Activity = activity;
                Changed();
            }
            else openStatus = "Plugin unavailable. No changes made.";
        }
        if (c.Button("decline" + info.Id, "Cancel", 224, y + 39, 128, 40)) configure = 0;
        return y + 92;
    }
}
