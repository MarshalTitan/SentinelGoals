using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.DutyState;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using SentinelCore.Diagnostics;
using SentinelCore.UI;

namespace SentinelGoals;

internal sealed partial class Feature : IDisposable
{
    private readonly Settings settings;
    private readonly Action save;
    private readonly IFramework? framework;
    private readonly IPlayerState? player;
    private readonly IClientState? client;
    private readonly IDutyState? duties;
    private readonly ICondition? conditions;
    private readonly INotificationManager? notices;
    private readonly GameLog? game;
    private readonly SentinelSignals? sender;
    private readonly IDisposable? listener;
    private readonly ICallGateProvider<string>? hud, duo;
    private string duoText = "";
    private readonly ICallGateSubscriber<int>? scheduler;
    private readonly ICallGateSubscriber<string>? azureProgress;
    private readonly List<ICallGateSubscriber<bool>> providerChecks = [];
    private bool providerBusy;
    private readonly Queue<SentinelSignal> pending = new();
    private readonly HashSet<SignalSource> busy = [];
    private readonly HashSet<Goal> verified = [];
    private IEnumerator<int>? scan, index;
    private ulong character;
    private bool accepting, disposed;
    private long nextScan, saveAt, nextWindow;
    private int day = Goal.Day;
    private string summary = "Waiting for character";
    private string hudText = "";
    private Goal[] pins = [];
    private const string SavingFailed = "Save failed. Retrying shortly.";
    private const string GameUnavailable = "A game log is unavailable. Previous progress kept.";
    private string status = "";
    internal Journal? Book { get; private set; }
    internal int Window { get; set; } = -1;

    public Feature(Settings settings, Action save, IDalamudPluginInterface? pi, IFramework? framework,
        IPlayerState? player, IClientState? client, IUnlockState? unlocks, IDataManager? data,
        IDutyState? duties, ICondition? conditions, INotificationManager? notices, ITextureProvider? textures = null, IGameGui? gui = null)
    {
        this.settings = settings;
        // The companion host automatically places Appearance after the feature pages.
        if (!settings.HasAchievementPage)
        {
            if (settings.Page == 5) settings.Page = 6;
            settings.HasAchievementPage = true;
        }
        if (!settings.HasRoadmapPage)
        {
            if (settings.Page == 6) settings.Page = 7;
            settings.HasRoadmapPage=true;
        }
        this.save = save;
        this.framework = framework;
        this.player = player;
        this.client = client;
        this.duties = duties;
        this.conditions = conditions;
        this.notices = notices;
        this.data = data;
        this.unlocks = unlocks;
        if (textures != null && data != null) icons = new(textures, data);
        if (data != null && unlocks != null && gui != null)
            achievements = new(data, unlocks, gui);
        settings.OverlayRows = Math.Clamp(settings.OverlayRows, 1, 6);
        settings.ReserveMinutes = Math.Clamp(settings.ReserveMinutes, 0, 120);
        if (data != null && unlocks != null && player != null)
            game = new(data, unlocks, player);
        if (pi != null)
        {
            pluginInterface = pi;
            RegisterPins(pi);
            sender = new(pi, SignalSource.Goals);
            listener = SentinelSignals.Listen(pi, Receive);
            foreach (var endpoint in new[] { "SentinelSRank.Workflow.IsBusy", "SentinelTrain.Workflow.IsBusy", "SentinelLeves.Workflow.IsBusy" })
            {
                try { providerChecks.Add(pi.GetIpcSubscriber<bool>(endpoint)); }
                catch { /* These plugins are optional. */ }
            }
            try { azureProgress = pi.GetIpcSubscriber<string>(AzureAchievements.Channel); }
            catch { azureProgress = null; }
            try { scheduler = pi.GetIpcSubscriber<int>("Sentinel.SentinelScheduler.Window.v1"); }
            catch { scheduler = null; }
            try
            {
                var endpoint = pi.GetIpcProvider<string>("Sentinel.SentinelGoals.Hud.v1");
                endpoint.RegisterFunc(() => Volatile.Read(ref hudText));
                hud = endpoint;
            }
            catch { hud = null; }
            try
            {
                var endpoint = pi.GetIpcProvider<string>("Sentinel.SentinelGoals.Duo.v1");
                endpoint.RegisterFunc(DuoSummary);
                duo = endpoint;
            }
            catch { duo = null; }
        }
        if (duties != null) duties.DutyCompleted += Cleared;
        if (client != null) client.Logout += LoggedOut;
        if (unlocks != null) unlocks.Unlock += OnNativeUnlock;
        if (framework != null) framework.Update += Update;
    }

    public bool Command(string args)
    {
        if (args.Trim().Equals("achievements", StringComparison.OrdinalIgnoreCase))
        {
            settings.Page = 5;
            return false; // SentinelHost opens the selected page.
        }
        if (args.Trim().Equals("overlay", StringComparison.OrdinalIgnoreCase))
        {
            settings.Overlay = !settings.Overlay;
            Changed();
            return true;
        }
        return false;
    }

    public string Summary() => Volatile.Read(ref summary);
    internal string DuoSummary() => disposed || character == 0 || Book is not { ShareDuo: true } ||
        (framework != null && !framework.IsInFrameworkUpdateThread) || (player != null && CurrentId() != character)
            ? "" : Volatile.Read(ref duoText);

    internal void Publish()
    {
        pins = Book?.Pinned.Take(settings.OverlayRows).ToArray() ?? [];
        var text = Book?.Summary(day) ?? "Waiting for character";
        if (Book != null && (achievements?.Syncing == true || Book.LastAchievementSync.HasValue))
        {
            var sync = achievements?.Syncing == true ? "Syncing achievements" : $"{Book.Earned.Count:N0} achievements confirmed";
            text = $"{sync}\n{text.Replace("\n", "  ·  ")}";
            if (text.Length > 160) text = text[..160];
        }
        Volatile.Write(ref summary, text);
        Volatile.Write(ref duoText, Book?.DuoTotals() ?? "");
        Volatile.Write(ref pinData, EncodePins(Book, day));
        Volatile.Write(ref hudText, Book is { ShareHud: true } && pins.Length != 0 ? Book.Summary(day) : "");
    }

    private void Changed(bool immediately = true)
    {
        offers.Clear();
        Publish();
        if (saveAt == 0 || saveAt > Environment.TickCount64 + 1500) saveAt = Environment.TickCount64 + 1500;
        if (immediately) Flush();
    }

    internal bool Automatic => settings.AutomaticCounters;
    internal bool Background => settings.BackgroundCounters;
    internal bool AutoRead(bool viewing) => Automatic && (Background || viewing);
    internal void CacheChanged()
    {
        // Coalesce cache writes. Normal goal changes can still bring a flush forward.
        if (saveAt == 0) saveAt = Environment.TickCount64 + 30000;
    }

    private void Flush()
    {
        if (saveAt == 0) return;
        try
        {
            save();
            if (status == SavingFailed) status = "";
            saveAt = 0;
        }
        catch
        {
            status = SavingFailed;
            saveAt = Environment.TickCount64 + 10000;
        }
    }

    internal void SelectCharacter(ulong id)
    {
        lock (pending)
        {
            accepting = false;
            pending.Clear();
        }
        Flush();
        scan?.Dispose();
        index?.Dispose();
        scan = index = null;
        verified.Clear();
        busy.Clear();
        status = "";
        ResetEditor();
        ResetBrowser();
        offers.Clear();
        roadsSearch="";inspect=0;roadsOffset=heatOffset=reserveItem=reserveQuantity=0;
        achievements?.Reset();
        day = Goal.Day;
        providerBusy = false;
        Window = -1;
        nextScan = Environment.TickCount64 + 2500;
        nextWindow = 0;
        character = id;
        Book = id == 0 ? null : settings.Open(id);
        showCounterMenu = false;
        if (Book != null) achievements?.RestoreCounters(Book, DateTimeOffset.UtcNow);
        Publish();
        lock (pending) accepting = id != 0 && !disposed;
    }

    private void LoggedOut(int type, int code) => SelectCharacter(0);

    private ulong CurrentId() => client?.IsLoggedIn == true && player?.IsLoaded == true ? player.ContentId : 0;

    internal void Receive(SentinelSignal message)
    {
        if (message.Source is not (SignalSource.Train or SignalSource.SRank or SignalSource.Leves or SignalSource.Hub)) return;
        if (Credit.From(message) == null && message.Kind is not (SignalKind.Busy or SignalKind.Idle or SignalKind.Stopped or SignalKind.Paused)) return;
        lock (pending)
        {
            if (accepting && pending.Count < 256) pending.Enqueue(message);
        }
    }

    internal void Drain()
    {
        for (int i = 0; i < 64; ++i)
        {
            SentinelSignal signal;
            lock (pending)
                if (!pending.TryDequeue(out signal)) break;
            if (Credit.From(signal) is { } credit) Apply(credit);
            else if (signal.Kind == SignalKind.Busy) busy.Add(signal.Source);
            else busy.Remove(signal.Source);
        }
    }

    private void Cleared(IDutyStateEventArgs args)
    {
        if (Book == null || character == 0 || CurrentId() != character) return;
        // Duty events may arrive before the framework update on a UTC boundary.
        RollDay();
        Apply(new(Counter.Duties));
        Apply(new(Counter.SpecificDuty, args.ContentFinderCondition.RowId));
        if (client?.IsPvPExcludingDen == true) Apply(new(Counter.PvP));
        sender?.Emit(SignalKind.DutyCompleted);
        achievements?.Refresh(Environment.TickCount64 + 3500);
    }

    private void Apply(Credit credit)
    {
        if (Book == null) return;
        achievements?.Activity(credit.Kind.Describe().Activity);
        foreach (var goal in Book.Goals)
            if (credit.Matches(goal))
            {
                if (!goal.HasValue) goal.Observe(0, day);
                Observe(goal, goal.Current + 1);
            }
    }

    private void Observe(Goal goal, int value)
    {
        var previous = goal.Current;
        var initialized = goal.HasValue;
        var milestone = goal.Observe(value, day);
        if (initialized == goal.HasValue && previous == goal.Current) return;
        Changed(false);
        if (milestone == 0) return;
        sender?.Emit(SignalKind.Milestone, milestone);
        if (settings.Notifications && notices != null)
        {
            try
            {
                notices.AddNotification(new Notification
                {
                    Title = milestone >= 100 ? "Goal complete" : $"Milestone reached  ·  {milestone}%",
                    Content = $"{goal.Name}   {goal.Current:N0} / {goal.Target:N0}",
                    Type = NotificationType.Success
                });
            }
            catch { /* A missing notification must not affect the ledger. */ }
        }
    }

    private bool ChangingArea => conditions?[ConditionFlag.BetweenAreas] == true || conditions?[ConditionFlag.BetweenAreas51] == true;

    private bool Busy => providerBusy || busy.Count != 0 || RequestsPaused;
    // Optional workflow checks are only sampled while the dashboard is open.
    // Their last state cannot decide whether the client can currently serve a reading.
    internal bool RequestsPaused => CounterBlock.Length != 0;
    internal string CounterBlock
    {
        get
        {
            if (ChangingArea) return "Changing areas";
            if (client?.IsPvPExcludingDen == true) return "In PvP";
            if (conditions?[ConditionFlag.InCombat] == true) return "In combat";
            if (duties?.IsDutyStarted == true || conditions != null &&
                (conditions[ConditionFlag.BoundByDuty] || conditions[ConditionFlag.BoundByDuty56] ||
                 conditions[ConditionFlag.BoundByDuty95])) return "In a duty";
            if (conditions == null) return "";
            if (conditions[ConditionFlag.Fishing]) return "Fishing";
            if (conditions[ConditionFlag.Gathering]) return "Gathering";
            if (conditions[ConditionFlag.Crafting]) return "Crafting";
            if (conditions[ConditionFlag.WatchingCutscene] || conditions[ConditionFlag.WatchingCutscene78] ||
                conditions[ConditionFlag.OccupiedInCutSceneEvent]) return "Watching a cutscene";
            return conditions[ConditionFlag.Occupied] ? "Game interaction in progress" : "";
        }
    }

    internal IEnumerable<Pursuit> CurrentActivities()
    {
        if (conditions?[ConditionFlag.Fishing] == true) yield return Pursuit.Fishing;
        if (conditions?[ConditionFlag.Crafting] == true) yield return Pursuit.Crafting;
        if (conditions?[ConditionFlag.Gathering] == true) yield return Pursuit.Gathering;
    }

    private int ReadWindow()
    {
        long now = Environment.TickCount64;
        if (now < nextWindow) return Window;
        nextWindow = now + 1000;
        providerBusy = false;
        foreach (var source in providerChecks)
        {
            try { providerBusy |= source.HasFunction && source.InvokeFunc(); }
            catch { providerBusy = true; }
        }
        if (scheduler == null) return Window;
        try { Window = scheduler.HasFunction ? scheduler.InvokeFunc() : -1; }
        catch { Window = -2; }
        return Window;
    }

    private void RollDay()
    {
        int today = Goal.Day;
        if (today == day) return;
        day = today;
        Publish();
    }

    private void Update(IFramework _)
    {
        if(buildExpansions!=null)try{Step(ref buildExpansions,24);}catch{buildExpansions=null;}
        if (disposed) return;
        var now = Environment.TickCount64;
        if (saveAt > 0 && now >= saveAt) Flush();
        // During a zone change PlayerState can temporarily lose its content ID.
        // Keep the current journal paused until the client settles. Logout still
        // clears it immediately through LoggedOut and the normal sign-out path.
        if (ChangingArea && client?.IsLoggedIn == true)
        {
            achievements?.Pause(now);
            scan?.Dispose();
            scan = null;
            nextScan = now + 2000;
            return;
        }
        var id = CurrentId();
        if (id != character) SelectCharacter(id);
        if (Book == null) return;
        RollDay();
        Drain();
        if (achievements != null)
        {
            try { achievements.Update(now, Book, this); }
            catch (Exception ex) { achievements.Backoff(now, ex); }
        }
        if (game == null) return;
        if (index == null && scan == null && now < nextScan) return;
        try
        {
            if (index != null)
            {
                Step(ref index, 64);
                return;
            }
            if (scan == null) scan = ReadStats(Book).GetEnumerator();
            Step(ref scan, 48);
            if (scan == null)
            {
                if (status == GameUnavailable) status = "";
                nextScan = now + 30000;
            }
        }
        catch
        {
            index?.Dispose();
            scan?.Dispose();
            index = scan = null;
            verified.Clear();
            status = GameUnavailable;
            nextScan = now + 30000;
        }
    }

    private static void Step(ref IEnumerator<int>? task, int count)
    {
        while (count-- > 0 && task != null)
            if (!task.MoveNext())
            {
                task.Dispose();
                task = null;
            }
    }

    private IEnumerable<int> ReadStats(Journal journal)
    {
        if (game == null) yield break;
        var groups = journal.Active.Where(g => g.Source.Describe().Kind == Evidence.Game && !g.Achievement && (g.Source != Counter.Achievements || achievements == null)).GroupBy(g => (g.Source, g.Row)).ToArray();
        foreach (var group in groups)
        {
            var (source, row) = group.Key;
            foreach (var _ in game.Scan(source, row, value =>
            {
                foreach (var goal in group)
                {
                    if (goal.Archived || value < goal.Current)
                    {
                        verified.Remove(goal);
                        continue;
                    }
                    verified.Add(goal);
                    Observe(goal, value);
                }
            })) yield return 1;
            yield return 1;
        }
    }

    private void Refresh()
    {
        achievements?.Refresh(0);
        scan?.Dispose();
        scan = null;
        nextScan = 0;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (framework != null) framework.Update -= Update;
        if (unlocks != null) unlocks.Unlock -= OnNativeUnlock;
        if (client != null) client.Logout -= LoggedOut;
        if (duties != null) duties.DutyCompleted -= Cleared;
        SelectCharacter(0);
        achievements?.Replies.Dispose();
        planning?.Dispose();
        try {opportunityProvider?.UnregisterFunc();}catch{}
        try {achievementLink?.UnregisterFunc();}catch{}
        buildExpansions?.Dispose();
        try {sharedRoadmap?.UnregisterFunc();}catch{}
        try {itemNeeds?.UnregisterFunc();}catch{}
        listener?.Dispose();
        sender?.Dispose();
        try { tracker?.UnregisterFunc(); } catch { }
        try { pinSettings?.UnregisterFunc(); } catch { }
        try { hud?.UnregisterFunc(); } catch { }
        try { duo?.UnregisterFunc(); } catch { }
        try { leveProgress?.UnregisterFunc(); } catch { }
        try { duoProgress?.UnregisterFunc(); } catch { }
        try { syncEndpoint?.UnregisterFunc(); } catch { }
        try { hubCounters?.UnregisterFunc(); } catch { }
        try { roster?.UnregisterFunc(); } catch { }
        try { trackItem?.UnregisterFunc(); } catch { }
    }
}
