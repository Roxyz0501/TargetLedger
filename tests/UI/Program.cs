using System.Diagnostics;
using System.Reflection;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;
using Roxyz0501.Dalamud.CommonUi;
using TargetLedger;

internal static unsafe class Program
{
    private static string? copied;

    [System.Runtime.InteropServices.UnmanagedCallersOnly]
    private static void CaptureCopy(void* user, byte* text)
        => copied = System.Runtime.InteropServices.Marshal.PtrToStringUTF8((nint)text);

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
        foreach (string key in new[] { "ChatEnabled", "ChatStart", "ChatEnd", "NotifyStart", "NotifyEnd", "DiscordScope", "DiscordEnable" })
            Check(Loc.Messages.ContainsKey(key), key);
        foreach (string key in new[] { "ShotsEnabled", "ShotsPrivacy", "ShotsDiscord", "ShotsBusy", "ShotsPaused", "ShotsMissing" })
            Check(Loc.Messages.ContainsKey(key), key);
        foreach (string key in new[] { "PauseInCombatDuties", "DutyPauseHelp", "DutyPaused", "CombatDuty" })
            Check(Loc.Messages.ContainsKey(key), key);
        foreach (var (key, row) in Loc.Messages)
        {
            Check(row.Length == 7, key);
            foreach (var value in row)
            {
                int expected = key switch { "ChatStart" => 1, "ChatEnd" => 3, _ => 0 };
                string remaining = value;
                for (int index = 0; index < expected; index++)
                {
                    var placeholder = "{" + index + "}";
                    Check(remaining.Split(placeholder).Length == 2, $"exactly one {placeholder} in {key}");
                    remaining = remaining.Replace(placeholder, "");
                }
                Check(!string.IsNullOrWhiteSpace(remaining) && !remaining.Contains('{') && !remaining.Contains('}'), key);
                if (expected != 0)
                {
                    string text = string.Format(value, "Sample Player@World", "00:00:00.554", "EndReason");
                    Check(text.Contains("Sample Player@World") && (expected == 1 ||
                        text.Contains("00:00:00.554") && text.Contains("EndReason")), "localized chat notification");
                }
            }
        }
        Check(string.Format(Loc.Get("ja", "ChatStart"), "Sample Player@World") == "Sample Player@World があなたをターゲットしました。", "Japanese chat notice");
        Check(string.Format(Loc.Get("ja", "ChatEnd"), "Sample Player@World", "00:00:00.554", Loc.Get("ja", "Lost"))
            == "Sample Player@World からのターゲット終了　継続時間 00:00:00.554（見失い）", "Japanese end notice");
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
        var interrupted = new LedgerRow(example with { Reason = EndReason.CombatDuty }, 0);
        Check(interrupted.Reason == "戦闘コンテンツ" && !interrupted.Confirmed, "combat duty reason");
        var target = new ActiveTarget(example.Owner, example.Player, start, origin, 500, Guid.NewGuid());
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
            Check(history.TryAdd(session with { Id = Guid.NewGuid(), Player = $"Viewer {i}@Test", Reason = (EndReason)(i % 6),
                ScreenshotId = i % 2 == 0 ? Guid.NewGuid() : null }), "enqueue");
        history.Flush();
        Check(!history.Failed, history.WriteError ?? "save");
        var rev = history.Revision;
        var targets = new List<ActiveTarget> { active };
        var config = new Configuration { Language = "ja" };
        var pi = DispatchProxy.Create<IDalamudPluginInterface, FontHost>();
        var discord = new FakeDiscord();
        var screenshots = new FakeScreenshots();
        bool inDuty = false;
        using var ui = new LedgerWindow(pi, config, history, () => targets, () => false, () => { }, discord, screenshots,
            () => inDuty && config.PauseInCombatDuties);
        io.Fonts.Build();
        string glyphs = string.Concat(Loc.Messages.Values.SelectMany(row => row))
            + string.Concat(Loc.Codes.Select(ui.CommandsTab.GetFontText))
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
        Check(Bar().Tabs.Size == 6, "history, active, settings, commands, language and support");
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
            float tabY = Bar().BarRect.Min.Y;
            inDuty = true;
            Frame();
            Check(!config.PauseInCombatDuties && Bar().BarRect.Min.Y == tabY, "pause defaults off " + code);
            config.PauseInCombatDuties = true;
            Frame(); Frame();
            Check(Bar().BarRect.Min.Y > tabY, "paused banner visible " + code);
            Check((int)typeof(LedgerWindow).GetField("count", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui)! == 0,
                "paused UI hides any stale active count " + code);
            inDuty = false;
            Frame(); Frame();
            Check(Bar().BarRect.Min.Y == tabY && config.PauseInCombatDuties, "resume preserves preference " + code);
            config.PauseInCombatDuties = false;
            foreach (var status in Enum.GetValues<DiscordStatus>())
            {
                discord.Status = status;
                Frame();
                Check(ImGui.GetDrawData().TotalVtxCount > 0, $"Discord UI {code} {status}");
            }
            discord.Status = DiscordStatus.Off;
            Tab(3);
            var row = LedgerWindow.ToggleCommand;
            Check(row.Cells.Length == 1 && row.ClipboardText == "/targetledger", "copy root only");
            Check(row.Description.Get(code) == ui.Help && ui.CommandsTab.GetFontText(code).Contains(ui.Help), "command help " + code);
            var ctx = ImGui.GetCurrentContext();
            var table = ctx.Tables.Buf[ctx.Tables.Buf.Size - 1];
            Check(table.ColumnsCount == 3 && table.LastFrameActive == ctx.FrameCount, "command columns " + code);
            var previous = io.SetClipboardTextFn;
            try
            {
                copied = null;
                io.SetClipboardTextFn = (delegate* unmanaged<void*, byte*, void>)&CaptureCopy;
                io.AddMousePosEvent(table.Columns.Data[2].WorkMinX + 10, table.RowPosY1 + 10);
                Frame();
                io.AddMouseButtonEvent(0, true);
                Frame();
                io.AddMouseButtonEvent(0, false);
                Frame();
                Check(copied == "/targetledger" && ui.IsOpen && history.Revision == rev, "copy button " + code);
            }
            finally { io.SetClipboardTextFn = previous; }
            Tab(4);
            Tab(5);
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
        void CheckTexture(float ratio)
        {
            Frame();
            var draw = ImGui.GetDrawData();
            for (int i = 0; i < draw.CmdListsCount; i++)
            {
                var list = new ImDrawListPtr(draw.CmdLists[i]);
                for (int j = 0; j < list.CmdBuffer.Size; j++)
                {
                    var cmd = list.CmdBuffer[j];
                    if (cmd.TextureId.Handle != 77) continue;
                    int index = (int)cmd.IdxOffset;
                    var a = list.VtxBuffer[(int)cmd.VtxOffset + list.IdxBuffer[index]];
                    var b = list.VtxBuffer[(int)cmd.VtxOffset + list.IdxBuffer[index + 2]];
                    var extent = b.Pos - a.Pos;
                    Check(extent.X > 1 && extent.Y > 1 && Math.Abs(extent.X / extent.Y - ratio) < .002f, "aspect fit");
                    Check(a.Pos.X >= cmd.ClipRect.X - 1 && a.Pos.Y >= cmd.ClipRect.Y - 1 &&
                        b.Pos.X <= cmd.ClipRect.Z + 1 && b.Pos.Y <= cmd.ClipRect.W + 1, "preview is inside the canvas");
                    return;
                }
            }
            throw new InvalidOperationException("Missing texture");
        }
        Check(screenshots.Opens == 0 && screenshots.FolderRequests == 0, "no preview reads on history or tab changes");
        Click(25, 105);
        Check(screenshots.Opens == 1 && screenshots.Id == history.Page!.Rows[0].ScreenshotId
            && screenshots.Start == session.Start, "history opens matching shot and date");
        for (int n = 0; n < 50; ++n) Frame();
        Check(screenshots.Opens == 1 && screenshots.Loading, "no repeated reads while loading");
        screenshots.Loading = false;
        Frame(); Frame();
        Check(screenshots.Opens == 1, "missing image does not auto-retry");
        Click(227, 143);
        Check(screenshots.Opens == 2 && screenshots.Loading, "explicit preview retry");
        screenshots.Loading = false;
        var landscape = new FakeTexture(1920, 1080);
        screenshots.Image = landscape;
        CheckTexture(16f / 9);
        ImGui.NewFrame();
        ImGui.SetWindowSize(Loc.Get("ja", "TargetLedgerScreenshot") + "###TargetLedgerScreenshot", new(500, 310), ImGuiCond.Always);
        ui.Draw();
        ImGui.Render();
        CheckTexture(16f / 9);
        for (int n = 0; n < 120; n++) Frame();
        Check(screenshots.Opens == 2 && !landscape.Disposed, "preview texture reused");
        Click(227, 96);
        Check(landscape.Disposed && screenshots.Closes == 1, "preview close releases texture");
        Tab(1);
        Click(25, 78);
        Check(screenshots.Opens == 3 && screenshots.Id == active.ScreenshotId, "active row preview");
        screenshots.Loading = false;
        var portrait = new FakeTexture(1080, 1920);
        screenshots.Image = portrait;
        CheckTexture(9f / 16);
        targets.Add(active with { Player = "Second Player@World" });
        Frame(); Frame();
        Click(25, 141);
        var preview = (LedgerRow?)typeof(LedgerWindow).GetField("preview", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui);
        Check(preview?.Player == targets[1].Player && preview.Started == targets[1].Start, "shared frame uses clicked row metadata");
        Check(screenshots.Opens == 3 && !portrait.Disposed, "shared frame reuses loaded image");
        ui.Toggle();
        Check(!ui.IsOpen && portrait.Disposed && screenshots.Closes == 2, "window close releases preview");
        Frame();
        ui.OpenSettings();
        Frame(); Frame(); Frame();
        var baseY = Bar().BarRect.Min.Y;
        var initialVertices = ImGui.GetDrawData().TotalVtxCount;
        Click(246, 14);
        Check(config.PauseInCombatDuties && config.Enabled && config.ChatEnabled, "user opts in without muting chat");
        Check(Bar().BarRect.Min.Y == baseY, "not paused outside combat duties");
        Check(ImGui.GetDrawData().TotalVtxCount > initialVertices + 80, "duty tooltip on hover");
        io.AddMousePosEvent(5, 5);
        inDuty = true;
        Frame(); Frame();
        Check(Bar().BarRect.Min.Y > baseY, "active duty pause shown");
        Click(246, 14);
        Check(!config.PauseInCombatDuties && config.Enabled && config.ChatEnabled && Bar().BarRect.Min.Y == baseY,
            "explicit opt-out while in duty");
        inDuty = false;
        Check(!config.ScreenshotsEnabled, "capture defaults off");
        Click(12, 158);
        Check(config.ScreenshotsEnabled && !discord.Enabled && discord.Tests == 0, "capture opt-in independent of Discord");
        screenshots.Failed = true;
        Frame();
        Click(22, 229);
        Check(screenshots.Retries == 1 && !screenshots.Failed, "explicit capture retry");
        Click(12, 158);
        Check(!config.ScreenshotsEnabled && screenshots.FolderRequests == 0, "capture off and no folder reads");
        Check(config.ChatEnabled, "chat notices default on");
        Click(12, 42);
        Check(!config.ChatEnabled && config.Enabled && !discord.Enabled && discord.Tests == 0, "disable only chat");
        Click(12, 42);
        Check(config.ChatEnabled && config.Enabled && !discord.Enabled && discord.Tests == 0, "enable only chat");
        const int urlY = 285, deliveryY = 317, testY = 344;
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
        Click(130, 130);
        Check(screenshots.FolderRequests == 1, "folder path obtained only on explicit click");
        ui.Toggle();
        long idle = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5000; ++i) ui.Draw();
        Check(GC.GetAllocatedBytesForCurrentThread() == idle, "closed UI allocation");
    }
}
