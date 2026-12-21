using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;
using static SentinelCore.UI.Obsidian;

namespace SentinelGoals;

internal sealed partial class Feature
{
    internal ObsidianFonts? Fonts { get; set; }

    public void ExtraDraw()
    {
        if (!settings.Overlay || Book == null || pins.Length == 0) return;
        using var style = ObsidianStyle.Push(settings.Design, Fonts);
        var scale = Math.Clamp(ObsidianStyle.Scale, .5f, 4f);
        var view = ImGui.GetMainViewport();
        var extent = view.Size;
        if (extent.X < 1 || extent.Y < 1) extent = ImGui.GetIO().DisplaySize;
        if (extent.X < 1 || extent.Y < 1) return;
        bool mini = settings.OverlayMinimized;
        var size = Vector2.Min(extent, new Vector2(400, SentinelFloating.HeaderHeight + (mini ? 0 : 57 * pins.Length + 6)) * scale);
        // Positions from the original overlay are physical offsets from the viewport.
        var offset = new Vector2(settings.OverlayX, settings.OverlayY);
        if (!float.IsFinite(offset.X) || !float.IsFinite(offset.Y)) offset = new(60, 120);
        offset = Vector2.Clamp(offset, Vector2.Zero, extent - size);
        ImGui.SetNextWindowPos(view.Pos + offset, ImGuiCond.Always);
        ImGui.SetNextWindowSize(size, ImGuiCond.Always);
        var flags = ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoScrollWithMouse;
        if (settings.LockOverlay) flags |= ImGuiWindowFlags.NoInputs;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowMinSize, Vector2.One);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0f);
        try
        {
            var open = ImGui.Begin("##SentinelGoalsPins", flags);
            try
            {
                if (!open) return;
                SentinelFloating.Draw("Pinned goals", ObsidianIcon.Target, scale,
                    new(SentinelWindowOpacity.Normalize(settings.OverlayOpacity ?? settings.Opacity),
                        value => settings.OverlayOpacity = value, () => Changed(false)), mini,
                    () => { settings.OverlayMinimized = !mini; Changed(); },
                    () => { settings.Overlay = false; Changed(); },
                    DrawPins, SentinelCore.UI.Appearance.Resolve(settings.Theme) == Theme, settings.LockOverlay);
                var next = Vector2.Clamp(ImGui.GetWindowPos() - view.Pos, Vector2.Zero, extent - size);
                if (next != offset)
                {
                    settings.OverlayX = next.X;
                    settings.OverlayY = next.Y;
                    if (saveAt == 0) saveAt = Environment.TickCount64 + 1500;
                }
            }
            finally { ImGui.End(); }
        }
        finally { ImGui.PopStyleVar(3); }
    }

    private void DrawPins(ObsidianCanvas c)
    {
        for (int i = 0; i < pins.Length; ++i)
        {
            var g = pins[i];
            int y = 21 + i * 57;
            c.Text(g.Name, 16, y, 18, c.Width - 170, Ink, true);
            c.Text(g.Figure, c.Width - 152, y, 17, 136, Silver, align: 1);
            if (g.HasValue || g.Done) c.Meter(16, y + 23, c.Width - 32, g.Done ? 1 : g.Fraction, Mint);
        }
        c.Cursor(0, 0);
        ImGui.Dummy(new(1, 57 * pins.Length * c.Scale));
    }
}
