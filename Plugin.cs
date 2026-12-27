using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;

namespace SentinelGoals;

public sealed class Plugin : IDalamudPlugin
{
    private readonly Feature feature;
    private readonly SentinelHost host;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands,
        IFramework framework,
        IPlayerState playerState,
        IClientState clientState,
        IUnlockState unlockState,
        IDataManager dataManager,
        IDutyState dutyState,
        ICondition condition,
        INotificationManager notificationManager, ITextureProvider textures, IGameGui gui, IGameInteropProvider interop)
    {
        var settings = pi.GetPluginConfig() as Settings ?? new Settings();
        void Save() => pi.SavePluginConfig(settings);
        feature = new Feature(settings, Save, pi, framework, playerState, clientState, unlockState, dataManager, dutyState, condition, notificationManager, textures, gui);
        try
        {
            host = new SentinelHost(pi, commands, "SentinelGoals", "Sentinel Goals", "/sgoals",
                settings, Save, feature.Pages, feature.Draw, feature.ExtraDraw, feature.Command,
                feature.Summary);
            feature.Fonts = host.Fonts;
            feature.ConnectItems(pi, dataManager, host.Reveal);
            feature.ConnectPlanning(pi,dataManager,host.Reveal);
            feature.ConnectAchievements(pi, commands);
            feature.achievements?.Replies.Connect(interop);
        }
        catch { feature.Dispose(); throw; }
    }

    public void Dispose()
    {
        try { host.Dispose(); }
        finally { feature.Dispose(); }
    }
}
