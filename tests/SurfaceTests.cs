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
            LoginControls();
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

    // Exercise the same controls Hub embeds. Use the actual ImGui widgets and the
    // same journal as the standalone browser, without a plugin host or game client.
    private static unsafe void LoginControls()
    {
        var io = ImGui.GetIO();
        io.DisplaySize = new Vector2(1920, 1080);
        var settings = new Settings { Width = 1320, Height = 930 };
        using var feature = new Feature(settings, () => { }, null, null, null, null, null, null, null, null, null);
        var watch = feature.achievements = new(null!, null!, null!);
        foreach (uint id in new uint[] { 1555, 1983, 1987, 2408 })
            watch.Catalog[id] = new(id, $"Treasure {id}", "Raid", 0, "Treasure Hunt", "", 0, Prize.None, 0, 20, 5, 34);
        watch.BuiltIndex();
        feature.SelectCharacter(8);
        var book = feature.Book!;
        book.Counters[1555] = new(7, 20, DateTimeOffset.UtcNow.AddDays(-1));
        watch.RestoreCounters(book, DateTimeOffset.UtcNow);
        watch.PublishCompletions([]);
        watch.PollCounters(100, book, feature, feature.AutoRead(false), false, "In a duty", false, default, default);
        watch.Record(book, new(1983, 0, 20), Goal.Day);
        watch.Record(book, new(1987, 13, 20), Goal.Day);
        watch.Miss(2408, 200, "timeout");
        watch.Miss(2408, 30200, "timeout");
        if (watch.LoginProgress != (2, 4, 1) || watch.HasPage || watch.Remaining != 1)
            throw new Exception("Unexpected closed-window fixture");

        var frames = 0;
        const uint marker = 0xe34de3;
        void Draw(string? activate = null, bool? expectSwitch = null)
        {
            ImGui.NewFrame();
            ImGui.SetNextWindowPos(new Vector2(20, 20), ImGuiCond.Always);
            ImGui.SetNextWindowSize(new Vector2(560, 900), ImGuiCond.Always);
            ImGui.Begin("Hub sync fixture");
            ImGui.BeginChild("##ProductionSentinelGoals", Vector2.Zero, false, ImGuiWindowFlags.HorizontalScrollbar);
            var ctx = ImGui.GetCurrentContext();
            if (activate != null)
            {
                ImGui.PushID("GoalsAchievementControls");
                ctx.NavNextActivateId = ImGui.GetID(activate);
                ImGui.PopID();
            }
            var before = (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size);
            var owner = Appearance.Current;
            var list = ImGui.GetWindowDrawList();
            var start = list.VtxBuffer.Size;
            feature.DrawHubCounterControls(book, watch);
            if (expectSwitch is bool expected)
            {
                bool painted = false;
                for (int i = start; i < list.VtxBuffer.Size; i++)
                    painted |= (list.VtxBuffer[i].Col & 0xffffff) == marker;
                if (painted != expected || Appearance.Current != owner || ObsidianStyle.Active)
                    throw new Exception("Hub switch theme or standalone restoration mismatch");
            }
            if (before != (ctx.StyleVarStack.Size, ctx.ColorStack.Size, ctx.FontStack.Size, ctx.CurrentWindowStack.Size))
                throw new Exception($"Unbalanced embedded controls for {activate}");
            ImGui.EndChild();
            ImGui.End();
            ImGui.Render();
            frames++;
        }
        void Activate(string label, Func<bool> applied)
        {
            Draw(label);
            Draw();
            if (!applied()) throw new Exception($"No effect from embedded {label}");
        }

        // Hub opens first. A different local preview must not determine the switches.
        foreach (int host in new[] { Obsidian.Theme, 1, Obsidian.Theme })
        {
            using var preview = Appearance.Preview(ThemeSpec.BuiltIns[host] with { Toggle = marker });
            using var publication = EmbeddedTheme.Publish(host, true);
            using var owner = Appearance.Preview(ThemeSpec.BuiltIns[host == 1 ? Obsidian.Theme : 1]);
            Draw(expectSwitch: host == Obsidian.Theme);
        }
        Draw();
        Activate("Automatic sync", () => !settings.AutomaticCounters && !feature.AutoRead(true));
        Activate("Automatic sync", () => settings.AutomaticCounters);
        Activate("Continue in the background", () => !feature.AutoRead(false) && feature.AutoRead(true));
        Activate("Continue in the background", () => feature.AutoRead(false));
        Activate("Pause", () => book.PauseCounters);
        Activate("Resume", () => !book.PauseCounters);
        Draw("Native request details");
        Draw();
        Draw("Unavailable counters");
        Draw();

        feature.Command("achievements");
        using var panel = new SentinelPanel(settings, "Goals login fixture", feature.Pages, () => { }, feature.Draw);
        foreach (var theme in ThemeSpec.BuiltIns)
        foreach (var (width, height, text) in new[] { (960, 720, .85f), (1320, 930, 1f) })
        {
            using var preview = Appearance.Preview(theme);
            settings.Width = width;
            settings.Height = height;
            settings.Design.TextScale = text;
            panel.Open = true;
            for (int pass = 0; pass < 2; pass++)
            {
                ImGui.NewFrame();
                panel.Draw();
                ImGui.Render();
            }
            if (!watch.HasPage || ImGui.GetDrawData().TotalVtxCount < 10 || watch.LoginProgress != (2, 4, 1))
                throw new Exception("Achievement page lost the login readings");
            panel.Open = false;
        }
        watch.Focus([watch.Catalog[1983]], 0, 1, Environment.TickCount64);
        Draw();
        Activate("Refresh visible", () => watch.Waiting(1983) && watch.Remaining == 2);
        Activate("Refresh incomplete", () => watch.Remaining == 4 && watch.Waiting(2408));
        Activate("Full resync", () => watch.Syncing && watch.Remaining == 4);
        if (watch.Pending != 0 || book.Counters.Count != 3 || watch.Readings[1555].Current != 7)
            throw new Exception("Rendering started a request or overwrote a saved counter");
        Console.WriteLine($"PASS {frames} embedded sync frames and four treasure counter states across {ThemeSpec.BuiltIns.Count} themes.");
    }
}
