using System.Diagnostics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Roxyz0501.Dalamud.CommonUi;
using TargetLedger;

internal static unsafe class Program
{
    private static int checks;
    private static void Check(bool ok, string description)
    {
        checks++;
        if (!ok) throw new InvalidOperationException(description);
    }

    private static void Main()
    {
        Check(Loc.Resolve("Japanese", "de") == "ja", "game precedence");
        Check(Loc.Resolve("zh", "zh_mo") == "zh-Hant", "ambiguous Chinese");
        Check(Loc.Resolve("unknown", "zh-hans-TW") == "zh-Hans", "script precedence");
        Check(Loc.Resolve("zh-Hant-CN", "en") == "zh-Hant", "traditional script");
        Check(Loc.Resolve("zh-SG", "en") == "zh-Hans", "Singapore");
        Check(Loc.Resolve("unknown", "zh") == "en", "fallback");
        Check(Loc.Resolve(null, null) == "en", "missing languages");
        Check(Loc.Resolve("KO_kr", "en") == "ko", "Korean");
        Check(Loc.Resolve(null, "fr-FR") == "fr", "Dalamud fallback");
        Check(Loc.Resolve("German", "en") == "de", "German");
        Check(Loc.Get("??", "Help") == Loc.Get("en", "Help"), "English fallback");
        Check(Loc.Get("ja", "Unknown") == "Unknown", "unknown key");
        Check(Loc.Codes.SequenceEqual(StandardPluginTabs.Languages.Select(pair => pair.Code)), "language order");
        Check(Loc.Messages.ContainsKey("ChatEnabled") && Loc.Messages.ContainsKey("ChatStart"), "chat translations");
        foreach (var (key, row) in Loc.Messages)
        {
            Check(row.Length == 7, key);
            foreach (var value in row)
            {
                var parts = value.Split("{0}");
                Check(parts.Length == (key == "ChatStart" ? 2 : 1) && !string.IsNullOrWhiteSpace(value)
                    && parts.All(part => !part.Contains('{') && !part.Contains('}')), key);
                if (key == "ChatStart")
                    Check(string.Format(value, "Sample Player@World") == parts[0] + "Sample Player@World" + parts[1], "chat player and world");
            }
        }
        Check(string.Format(Loc.Get("ja", "ChatStart"), "Sample Player@World") == "Sample Player@World があなたをターゲットしました。", "Japanese chat notice");
        foreach (var reason in Enum.GetNames<EndReason>()) Check(Loc.Messages.ContainsKey(reason), reason);
        foreach (var status in Enum.GetNames<DiscordStatus>()) Check(Loc.Messages.ContainsKey("Discord" + status), status);
        var start = new DateTimeOffset(2026, 1, 1, 23, 59, 59, 750, TimeSpan.FromHours(9));
        var origin = new Location(42, 9, "Demo map", new Point(11.3f, 35.4f), new Point(20, 21.5f));
        var to = origin with { Other = null };
        var example = new TargetSession(Guid.NewGuid(), "Local Player@World", "Test Viewer@Example", start,
            start.AddMilliseconds(554), 554, origin, to, EndReason.Lost);
        var rowData = new LedgerRow(example, 0);
        Check(rowData.Start == "2026-01-01 23:59:59.750" && rowData.End == "2026-01-02 00:00:00.304", "midnight");
        Check(rowData.StartZone == "UTC+09:00" && rowData.Elapsed(0) == "00:00:00.554", "local time");
        Check(rowData.From.Other == "相手   X 20.0   Y 21.5" && rowData.To?.Other == "相手   —", "map positions");
        Check(rowData.Reason == "見失い" && !rowData.Confirmed, "end reason");
        var target = new ActiveTarget(example.Owner, example.Player, start, origin, 500);
        var live = new LedgerRow(target, 0);
        var duration = live.Elapsed(501);
        Check(ReferenceEquals(duration, live.Elapsed(1499)), "elapsed cache");
        Check(live.Elapsed(90_000_500) == "25:00:00", "elapsed over 24 h");
        var root = Path.Combine(AppContext.BaseDirectory, "fixtures", Guid.NewGuid().ToString("N"));
        ImGui.CreateContext();
        try { Render(root, target, example); }
        finally
        {
            ImGui.DestroyContext();
            foreach (var range in FontHost.Ranges) range.Free();
        }
        Console.WriteLine($"{checks} localization, glyph, native ImGui and cache checks passed.");
    }

    private static void Render(string root, ActiveTarget active, TargetSession session)
    {
        var io = ImGui.GetIO();
        io.IniFilename = null;
        io.DisplaySize = new(1440, 900);
        io.DeltaTime = 1f / 60;
        io.ConfigInputTrickleEventQueue = false;
        using var history = new HistoryStore(root);
        for (int i = 0; i < 75; ++i)
            Check(history.TryAdd(session with { Id = Guid.NewGuid(), Player = $"Viewer {i}@Test", Reason = (EndReason)(i % 6) }), "enqueue");
        history.Flush();
        Check(!history.Failed, history.WriteError ?? "save");
        var rev = history.Revision;
        var targets = new List<ActiveTarget> { active };
        var config = new Configuration { Language = "ja" };
        var pi = DispatchProxy.Create<IDalamudPluginInterface, FontHost>();
        var discord = new FakeDiscord();
        using var ui = new LedgerWindow(pi, config, history, () => targets, () => false, () => { }, discord);
        io.Fonts.Build();
        string glyphs = string.Concat(Loc.Messages.Values.SelectMany(row => row))
            + string.Concat(StandardPluginTabs.Languages.Select(l => l.SelfName)) + "—";
        foreach (var font in FontHost.Fonts)
            foreach (char c in glyphs.Distinct().Where(c => !char.IsControl(c)))
                Check(font.FindGlyphNoFallback(c) != null, $"Missing U+{(int)c:X4}");
        for (int i = 0; i < io.Fonts.Textures.Size; ++i)
        {
            byte* data;
            int w = 0, h = 0, stride = 0;
            io.Fonts.GetTexDataAsRGBA32(i, &data, &w, &h, &stride);
            io.Fonts.SetTexID(i, new ImTextureID((ulong)i + 1));
        }

        void Frame() { ImGui.NewFrame(); ui.Draw(); ImGui.Render(); }
        ImGuiTabBar Bar() => ImGui.GetCurrentContext().TabBars.Buf[0];
        void Tab(int i)
        {
            var bar = Bar();
            var rect = bar.BarRect;
            var item = bar.Tabs[i];
            io.AddMousePosEvent(rect.Min.X + item.Offset + item.Width / 2, (rect.Min.Y + rect.Max.Y) / 2);
            Frame();
            io.AddMouseButtonEvent(0, true);
            Frame();
            io.AddMouseButtonEvent(0, false);
            Frame();
            Frame();
            Check(Bar().SelectedTabId == item.ID, $"tab {i}");
        }
        ui.Toggle();
        Frame(); Frame();
        Check(SpinWait.SpinUntil(() => !history.Loading, 3000) && history.Page?.Rows.Length == 50, "first page");
        Frame(); Frame();
        Check(Bar().Tabs.Size == 5, "history, active, settings, language and support");
        var snapshot = history.Page;
        var clock = Stopwatch.StartNew();
        for (int i = 0; i < 100; ++i) Frame();
        clock.Restart();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 600; ++i) Frame();
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        clock.Stop();
        Console.WriteLine($"History: {clock.Elapsed.TotalMicroseconds / 600:F2} us/frame, {bytes / 600.0:F1} managed B/frame.");
        Check(ReferenceEquals(snapshot, history.Page) && !history.Loading && rev == history.Revision, "cached unchanged view");
        foreach (var code in Loc.Codes)
        {
            config.Language = code;
            Frame(); Frame();
            Check(Bar().WidthAllTabsIdeal < Bar().BarRect.Max.X - Bar().BarRect.Min.X, "default tab width " + code);
            Check(ui.Help == Loc.Get(code, "Help"), "localized help " + code);
            Check(ImGui.GetDrawData().TotalVtxCount > 0, "render " + code);
            Tab(1);
            targets[0] = active with { Player = code + " Name@World" };
            Frame();
            var rows = (LedgerRow?[])typeof(LedgerWindow).GetField("current", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui)!;
            Check(rows[0]?.Player == targets[0].Player, "slot replacement");
            ui.OpenSettings();
            Frame(); Frame(); Frame();
            Check(Bar().SelectedTabId == Bar().Tabs[2].ID, "settings focus");
            foreach (var status in Enum.GetValues<DiscordStatus>())
            {
                discord.Status = status;
                Frame();
                Check(ImGui.GetDrawData().TotalVtxCount > 0, $"Discord UI {code} {status}");
            }
            discord.Status = DiscordStatus.Off;
            Tab(3);
            Tab(4);
            Tab(0);
        }
        Check(ReferenceEquals(snapshot, history.Page) && rev == history.Revision, "switching tabs does not reload or write");
        Check(!discord.Enabled && !discord.Configured && discord.Tests + discord.Applies + discord.Clears + discord.Resumes == 0,
            "no implicit Discord operations on any status, tab or language");
        config.Language = "ja";
        Frame(); Frame();
        var panel = Bar().BarRect;
        io.AddMousePosEvent(panel.Min.X + 255, panel.Max.Y + 14);
        Frame();
        io.AddMouseButtonEvent(0, true);
        Frame();
        io.AddMouseButtonEvent(0, false);
        Frame();
        foreach (char c in "Viewer 72") io.AddInputCharacter(c);
        Frame(); Frame();
        Check(ReferenceEquals(snapshot, history.Page) && !history.Loading, "typing does not fetch");
        io.AddKeyEvent(ImGuiKey.Enter, true);
        Frame();
        io.AddKeyEvent(ImGuiKey.Enter, false);
        Frame();
        Check(SpinWait.SpinUntil(() => !history.Loading, 3000) && history.Page?.Rows.Length == 1
            && history.Page.Rows[0].Player == "Viewer 72@Test", "native search on Enter");
        Frame();
        Tab(2);
        // Offsets from the tab bar in the Japanese 17 px UI fixture.
        void Click(float x, float y)
        {
            var bar = Bar().BarRect;
            io.AddMousePosEvent(bar.Min.X + x, bar.Max.Y + y);
            Frame();
            io.AddMouseButtonEvent(0, true);
            Frame();
            io.AddMouseButtonEvent(0, false);
            Frame(); Frame();
        }
        Check(config.ChatEnabled, "chat notices default on");
        Click(12, 42);
        Check(!config.ChatEnabled && config.Enabled && !discord.Enabled && discord.Tests == 0, "disable only chat");
        Click(12, 42);
        Check(config.ChatEnabled && config.Enabled && !discord.Enabled && discord.Tests == 0, "enable only chat");
        const int urlY = 177, deliveryY = 209, testY = 236;
        byte[] draft = (byte[])typeof(LedgerWindow).GetField("urlDraft", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui)!;
        void TypeUrl(string example)
        {
            Click(25, urlY);
            foreach (char c in example) io.AddInputCharacter(c);
            Frame(); Frame();
            Check(draft[0] != 0, "pending draft");
            // Verify the actual submitted glyphs rather than relying on a field flag.
            var star = FontHost.Fonts[0].FindGlyphNoFallback('*');
            var draw = ImGui.GetDrawData();
            int stars = 0;
            for (int i = 0; i < draw.CmdListsCount; ++i)
            {
                var vertices = new ImDrawListPtr(draw.CmdLists[i]).VtxBuffer;
                for (int n = 0; n < vertices.Size; ++n)
                    if (vertices[n].Uv.X == star->U0 && vertices[n].Uv.Y == star->V0) stars++;
            }
            Check(stars == example.Length, "one mask glyph drawn per input character");
        }
        Click(30, testY);
        Click(12, deliveryY);
        Check(!discord.Enabled && discord.Tests == 0, "unconfigured actions disabled");
        TypeUrl("sample");
        Check(discord.Applies == 0 && discord.Tests == 0, "paste is not apply or send");
        Click(400, urlY);
        Check(discord.Configured && !discord.Enabled && discord.Applies == 1 && discord.Tests == 0, "URL setup is opt-in");
        Check(draft.All(b => b == 0), "clear applied URL from buffer");
        Click(30, testY);
        Check(discord.Tests == 1 && !discord.Enabled, "test only on click while automatic delivery is off");
        Click(12, deliveryY);
        Check(discord.Enabled, "explicit enable");
        TypeUrl("bad");
        Click(400, urlY);
        Check(draft.All(b => b == 0) && discord.Status == DiscordStatus.Invalid && discord.Enabled,
            "invalid input is discarded, old setting retained");
        TypeUrl("replacement");
        discord.Status = DiscordStatus.Paused;
        Click(148, testY);
        Check(discord.Resumes == 0, "cannot resume previous endpoint with replacement pending");
        Click(400, urlY);
        Check(draft.All(b => b == 0) && discord.Configured && !discord.Enabled && discord.Applies == 3,
            "replace URL and discard draft");
        Click(12, deliveryY);
        discord.Status = DiscordStatus.Paused;
        Click(30, testY);
        Check(discord.Tests == 1, "paused test disabled");
        Click(148, testY);
        Check(discord.Resumes == 1 && discord.Status == DiscordStatus.Ready, "manual resume");
        Click(480, urlY);
        Check(!discord.Configured && !discord.Enabled && discord.Clears == 1, "clear URL");
        TypeUrl("unsaved");
        ui.Toggle();
        Check(draft.All(b => b == 0), "closing clears unfinished draft");
        Frame();
        ui.OpenSettings();
        Frame(); Frame();
        Check(draft.All(b => b == 0), "reopening does not repopulate the URL");
        ui.Toggle();
        long idle = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5000; ++i) ui.Draw();
        Check(GC.GetAllocatedBytesForCurrentThread() == idle, "closed UI allocation");
    }
}
