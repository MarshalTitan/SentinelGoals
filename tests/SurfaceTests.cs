using System.Numerics;
using Dalamud.Bindings.ImGui;
using SentinelCore.UI;

namespace SentinelGoals;

internal static class SurfaceTests
{
    public static unsafe void Run()
    {
        var ctx = ImGui.CreateContext();
        var count = 0;
        try
        {
            var io = ImGui.GetIO();
            io.IniFilename = null;
            io.LogFilename = null;
            io.DeltaTime = 1 / 60f;
            io.Fonts.AddFontDefault();
            if (!io.Fonts.Build()) throw new InvalidOperationException("Font build");
            var options = new Settings();
            using var feature = Demo.Create(options);
            var watch=feature.achievements!;
            watch.Catalog[998]=new(998,"Tradecraft sample","Complete 20 tradecraft levequests.",0,
                "Crafting","Title",0,Prize.Title,1UL<<8,20,10,36,1,19);
            using var panel = new SentinelPanel(options, "Sentinel Goals", feature.Pages, () => { }, feature.Draw) { Open = true };
            foreach (var (width, height, scale) in new[] { (1920, 1080, 1f), (2560, 1440, 1.25f), (3840, 2160, 2f) })
            foreach (var theme in Enumerable.Range(0,ThemeSpec.BuiltIns.Count+1))
            foreach (var size in new[] { .85f, 1f, 1.35f })
            {
                io.DisplaySize = new Vector2(width, height);
                io.FontGlobalScale = scale;
                panel.Open = false;
                options.Width = size == 1f ? 1506 : 720;
                options.Height = size == 1f ? 974 : 520;
                options.Design.TextScale = size;
                options.Theme = Math.Min(2,theme);
                using var preview = Appearance.Preview(theme==ThemeSpec.BuiltIns.Count ? ThemeSpec.BuiltIns[2] with {Accent=0xffbb88}:ThemeSpec.BuiltIns[theme]);
                panel.Open = true;
                for (int page = 0; page <= feature.Pages.Length + 1; page++)
                {
                    if(page==5 && !feature.FocusAchievement(998,()=>{})) throw new Exception("Leve preview unavailable");
                    options.Page = Math.Min(page, feature.Pages.Length);
                    options.Minimized = page > feature.Pages.Length;
                    for (int pass = 0; pass < 2; pass++)
                    {
                        ImGui.NewFrame();
                        var stacks = (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size);
                        panel.Draw();
                        if (stacks != (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size))
                            throw new Exception($"Unbalanced page {page}");
                        ImGui.Render();
                        if (ImGui.GetDrawData().TotalVtxCount < 10) throw new Exception($"Empty window on {page}");
                    }
                    count++;
                }
                ImGui.NewFrame();
                ImGui.Begin("Goals controls");
                feature.DrawCounterControls(feature.Book!,watch);
                ImGui.End();
                ImGui.Render();
                count++;
                foreach (bool locked in new[] { false, true })
                foreach (bool mini in new[] { false, true })
                {
                    options.LockOverlay = locked;
                    options.OverlayMinimized = mini;
                    options.OverlayOpacity = .42f;
                    options.Overlay = true;
                    ImGui.NewFrame();
                    var stacks = (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size);
                    feature.ExtraDraw();
                    if (stacks != (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size))
                        throw new Exception("Unbalanced overlay stacks");
                    ImGui.Render();
                    if (ImGui.GetDrawData().TotalVtxCount < 10 || options.Opacity != 1f || options.OverlayOpacity != .42f)
                        throw new Exception("Invalid pin window or linked opacity");
                    count++;
                }
            }
        }
        finally { ImGui.DestroyContext(ctx); }
        Console.WriteLine($"PASS {count} native page, minimize, resolution, text and theme combinations.");
    }
}
