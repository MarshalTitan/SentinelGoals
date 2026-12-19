using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.Services;
using Item = Lumina.Excel.Sheets.Item;

namespace SentinelGoals;

internal sealed partial class Feature
{
    private ICallGateProvider<uint,bool>? trackItem;
    private ICallGateProvider<string>? roster;

    internal void ConnectItems(IDalamudPluginInterface pi, IDataManager data, Action reveal)
    {
        bool Ready() => framework?.IsInFrameworkUpdateThread == true && !disposed && !ChangingArea &&
            character != 0 && CurrentId() == character && Book != null;
        try
        {
            var provider = pi.GetIpcProvider<uint,bool>("Sentinel.SentinelGoals.TrackItem.v1");
            provider.RegisterFunc(id => Ready() && id is > 0 and < 500000 &&
                data.GetExcelSheet<Item>().GetRowOrDefault(id) is { } item &&
                PrepareItem(item.Name.ExtractText(), reveal));
            trackItem = provider;
        }
        catch { /* The editor also works without IPC. */ }
        try
        {
            var provider = pi.GetIpcProvider<string>("Sentinel.SentinelGoals.Roster.v1");
            provider.RegisterFunc(() => Ready() ? RosterSummary() : "");
            roster = provider;
        }
        catch { /* Roster is optional. */ }
    }

    // The generic summary remains unchanged. This opt-in channel omits user
    // labels entirely, including names on custom counters and notes.
    internal string RosterSummary()
    {
        if (disposed || character == 0 || Book is not { ShareRoster: true } journal) return "";
        return JsonSerializer.Serialize(journal.Active.Where(g => !g.Done).Take(32).Select(g =>
        {
            string name = g.Source.Describe().Label;
            if (g.Source.Describe().Pick && g.Row != 0) name += $" #{g.Row}";
            return name + "   ·   " + g.Figure;
        }).ToArray());
    }
    internal bool PrepareItem(string name, Action reveal)
    {
        if (disposed || character == 0 || Book == null || string.IsNullOrWhiteSpace(name) ||
            editing != null || label.Length > 0 || type != (int)Counter.Manual || amount != 0 || target != 1 ||
            targetChanged || due.Length > 0 || activity != (int)Pursuit.Other || !notify || !pin ||
            interval != 1 || importance != 1 || entry.Id != 0 || query.Length > 0 || index != null) return false;
        // Never commit on behalf of another plugin. The player checks the proposed
        // name, target, priority and notification preferences before creation.
        string title = "Obtain " + string.Concat(name.Where(c => !char.IsControl(c)));
        while (System.Text.Encoding.UTF8.GetByteCount(title) > 94)
            title = title[..(char.IsLowSurrogate(title[^1]) ? ^2 : ^1)];
        NewGoal();
        label = title;
        reveal();
        return true;
    }
    internal string DraftName => label;
}
