using System.Text;
using System.Text.Json;
using Dalamud.Plugin;
using Dalamud.Plugin.Ipc;

namespace SentinelGoals;

internal sealed partial class Feature
{
    private ICallGateProvider<string>? tracker;
    private ICallGateProvider<string,string>? pinSettings;
    private string pinData = "";

    private void RegisterPins(IDalamudPluginInterface pi)
    {
        try
        {
            var reader = pi.GetIpcProvider<string>("Sentinel.SentinelGoals.Hud.v2");
            reader.RegisterFunc(ReadPins);
            tracker = reader;
        }
        catch { /* Earlier HUD versions still use the independent v1 summary. */ }
        try
        {
            var controls = pi.GetIpcProvider<string,string>("SentinelGoals.Pins.v1");
            controls.RegisterFunc(PinSettings);
            pinSettings = controls;
        }
        catch { /* The local overlay and sharing controls remain available. */ }
    }

    private bool CurrentJournal => character != 0 && Book != null && (player == null || CurrentId() == character);
    internal string ReadPins() => disposed || framework is { IsInFrameworkUpdateThread: false } ||
        !CurrentJournal || Book?.ShareHud != true ? "" : Volatile.Read(ref pinData);

    // No user labels unless the character explicitly opts in. No game identifiers, journal keys,
    // free text notes, timestamps or account data in the compact tracker payload.
    internal static string EncodePins(Journal? book, int day)
    {
        if (book is not { ShareHud: true }) return "";
        static string Label(string? source)
        {
            if (string.IsNullOrWhiteSpace(source)) return "";
            var b = new StringBuilder(80);
            foreach (var ch in source.EnumerateRunes())
            {
                if (b.Length + ch.Utf16SequenceLength > 80) break;
                if (!Rune.IsControl(ch) && Rune.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.Format)
                    b.Append(ch.ToString());
            }
            return b.ToString().Trim();
        }
        var rows = book.Pinned.Take(10).Select(g =>
        {
            var title = book.ShareHudLabels ? Label(g.Name) : "";
            if (title.Length == 0 && g.Source.Describe().Pick) title = Label(g.RowName);
            if (title.Length == 0) title = g.Source.Describe().Label;
            bool measured = g.HasValue && !g.CountBehindUnlock;
            return new { Title = title, Current = measured ? (int?)g.Current : null,
                Target = measured ? (int?)g.Target : null,
                Today = measured && g.Measured(day) ? (int?)g.Gain(day, day) : null, Complete = g.Done };
        }).ToArray();
        return rows.Length == 0 ? "" : JsonSerializer.Serialize(rows);
    }

    // Backups contain the floating display preference only. Sharing permissions belong
    // to the current character and are never restored from a profile or sent to HUD.
    internal string PinSettings(string request)
    {
        if (disposed || framework is { IsInFrameworkUpdateThread: false } ||
            request is not { Length: > 0 and <= 512 }) return "";
        if (request == "capture") return JsonSerializer.Serialize(new { Enabled = settings.Overlay });
        if (request != "status")
        {
            if (!request.StartsWith("set:", StringComparison.Ordinal)) return "";
            bool? enabled = null, share = null, labels = null;
            try
            {
                using var doc = JsonDocument.Parse(request[4..], new() { MaxDepth=2, AllowDuplicateProperties=false });
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return "";
                foreach (var f in doc.RootElement.EnumerateObject())
                {
                    if (f.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return "";
                    switch (f.Name)
                    {
                        case "Enabled": enabled = f.Value.GetBoolean(); break;
                        case "ShareHud": share = f.Value.GetBoolean(); break;
                        case "ShareLabels": labels = f.Value.GetBoolean(); break;
                        default: return "";
                    }
                }
            }
            catch (JsonException) { return ""; }
            if (enabled == null && share == null && labels == null) return "";
            if ((share != null || labels != null) && !CurrentJournal) return "";
            if (enabled != null) settings.Overlay = enabled.Value;
            if (share != null) Book!.ShareHud = share.Value;
            if (labels != null) Book!.ShareHudLabels = labels.Value;
            Changed();
        }
        return JsonSerializer.Serialize(new { Enabled = settings.Overlay, CharacterAvailable = CurrentJournal,
            ShareHud = CurrentJournal && Book!.ShareHud, ShareLabels = CurrentJournal && Book!.ShareHudLabels });
    }
}
