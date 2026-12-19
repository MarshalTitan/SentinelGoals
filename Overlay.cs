using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    public void ExtraDraw()
    {
        if (!settings.Overlay || Book == null) return;
        if (pins.Length == 0) return;
        var scale = Math.Clamp(ImGuiHelpers.GlobalScale * settings.Design.TextScale, .5f, 3f);
        float w = 380, h = 50 + 57 * pins.Length;
        var view = ImGui.GetMainViewport();
        var size = new Vector2(w, h) * scale;
        var offset = new Vector2(settings.OverlayX, settings.OverlayY);
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y)) offset = new(60, 120);
        offset = Vector2.Clamp(offset, Vector2.Zero, Vector2.Max(Vector2.Zero, view.Size - size));
        ImGui.SetNextWindowPos(view.Pos + offset, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav;
        if (settings.LockOverlay) flags |= ImGuiWindowFlags.NoInputs;
        var open = ImGui.Begin("##SentinelGoalsPins", flags);
        try
        {
            if (!open) return;
            var c = new ObsidianCanvas(ImGui.GetWindowPos(), scale, w, h);
            uint accent = settings.Theme == Theme ? Mint : Blue;
            c.Fill(0, 0, w, h, Panel, 11, Math.Clamp(settings.Opacity, .25f, 1));
            c.Edge(1, 1, w - 2, h - 2, Rule, 11);
            c.Icon(ObsidianIcon.Target, 25, 23, 23, accent);
            c.Text("Pinned goals", 46, 23, 20, w - 82, Ink, true);
            c.Line(15, 45, w - 15, 45);
            for (int i = 0; i < pins.Length; ++i)
            {
                var g = pins[i];
                int y = 65 + i * 57;
                c.Text(g.Name, 16, y, 18, w - 156);
                c.Text(g.HasValue ? $"{g.Current:N0} / {g.Target:N0}" : "Waiting", w - 139, y, 17, 122, Silver, align: 1);
                c.Meter(16, y + 23, w - 32, g.Fraction, accent);
            }
            if (settings.LockOverlay) return;
            c.Icon(ObsidianIcon.Close, w - 24, 23, 17, Silver);
            if (c.Hit("hide", w - 46, 1, 44, 43)) { settings.Overlay = false; Changed(); }
            c.Hit("move", 0, 0, w - 47, 45, "Drag to move");
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left))
            {
                var next = offset + ImGui.GetIO().MouseDelta;
                settings.OverlayX = next.X;
                settings.OverlayY = next.Y;
            }
            if (ImGui.IsItemDeactivated()) Changed();
        }
        finally { ImGui.End(); }
    }
}
