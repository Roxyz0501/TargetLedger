using System.Globalization;
using System.Numerics;
using Dalamud;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.ManagedFontAtlas;
using Dalamud.Plugin;
using Roxyz0501.Dalamud.CommonUi;

namespace TargetLedger;

internal sealed partial class LedgerWindow : IDisposable
{
    private static readonly Vector4 Teal = new(.40f, .88f, .78f, 1);
    private static readonly Vector4 Muted = new(.75f, .79f, .85f, 1);
    private static readonly Vector4 Amber = new(1, .76f, .44f, 1);
    private readonly Configuration config;
    private readonly HistoryStore history;
    private readonly Func<IReadOnlyList<ActiveTarget>> active;
    private readonly Func<bool> failed;
    private readonly Func<bool>? dutyPaused;
    private readonly Action retry;
    private readonly IFontHandle[] fonts;
    internal const string Command = "/targetledger";
    internal static readonly PluginCommand ToggleCommand = new(Command, new InfoText(
        Loc.Get("en", "Help"), Loc.Get("ja", "Help"), Loc.Get("de", "Help"), Loc.Get("fr", "Help"),
        Loc.Get("ko", "Help"), Loc.Get("zh-Hans", "Help"), Loc.Get("zh-Hant", "Help")));
    internal readonly StandardPluginCommands CommandsTab = new(ToggleCommand);
    private readonly Action settingsPanel, commandsPanel, languagePanel, supportPanel;
    private readonly Dictionary<string, string> labels = [];
    private ImFontPtr gameFont;
    private bool open, showSettings;
    private int language = -1, count = -1, pageNumber;
    private string historyTitle = "", activeTitle = "", pageLabel = "1", dateLabel = "";
    private string query = "", search = "";
    private DateOnly? date;
    private bool changed = true, resetScroll;
    private long requestedRevision = -1;
    private HistoryPage? snapshot;
    private LedgerRow?[] saved = [], current = [];

    public LedgerWindow(IDalamudPluginInterface pi, Configuration config, HistoryStore history,
        Func<IReadOnlyList<ActiveTarget>> active, Func<bool> failed, Action retry, IDiscordControl discord,
        IScreenshots screenshots, Func<bool>? dutyPaused = null)
    {
        this.config = config;
        this.history = history;
        this.active = active;
        this.failed = failed;
        this.retry = retry;
        this.discord = discord;
        this.screenshots = screenshots;
        this.dutyPaused = dutyPaused;
        settingsPanel = DrawSettings;
        commandsPanel = () => CommandsTab.Draw(config.Language);
        languagePanel = DrawLanguage;
        supportPanel = DrawSupport;

        // Only UI glyphs are baked. Player and map text uses the game's existing font.
        var glyphs = (string.Concat(Loc.Messages.Values.SelectMany(row => row))
            + string.Concat(Loc.Codes.Select(CommandsTab.GetFontText))
            + string.Concat(StandardPluginTabs.Languages.Select(l => l.SelfName))
            + "—" + new string(Enumerable.Range(32, 95).Select(i => (char)i).ToArray())).ToGlyphRange();
        var atlas = pi.UiBuilder.FontAtlas;
        fonts = Enumerable.Range(0, 4).Select(face => atlas.NewDelegateFontHandle(step =>
            step.OnPreBuild(builder => builder.AddDalamudAssetFont(DalamudAsset.NotoSansCjkRegular,
                new SafeFontConfig { SizePx = 17, GlyphRanges = glyphs, FontNo = face })))).ToArray();
    }

    public bool IsOpen => open;
    public void Open() => open = true;
    public void Toggle()
    {
        open = !open;
        if (!open) CloseWindow();
    }
    public void OpenSettings() => open = showSettings = true;
    public string Help => Loc.Get(config.Language, "Help");
    public string Error => Loc.Get(config.Language, "Error");
    public string Restored => Loc.Get(config.Language, "Restored");
    private string T(string key) => Loc.Get(language, key);
    private string Control(string key) => labels.TryGetValue(key, out var label)
        ? label : labels[key] = T(key) + "###" + key;

    public void Draw()
    {
        if (!open) return;
        var index = Array.IndexOf(Loc.Codes, config.Language);
        if (index < 0) index = 1;
        if (language != index)
        {
            language = index;
            count = -1;
            labels.Clear();
            historyTitle = Control("History");
            snapshot = null;
            current = [];
        }
        gameFont = ImGui.GetFont();
        using var font = fonts[config.Language switch { "zh-Hant" => 1, "zh-Hans" => 2, "ko" => 3, _ => 0 }].Push();
        var size = ImGui.GetFontSize();
        ImGui.SetNextWindowSizeConstraints(new Vector2(33 * size, 16 * size), new Vector2(float.MaxValue));
        ImGui.SetNextWindowSize(new Vector2(63 * size, 31 * size), ImGuiCond.FirstUseEver);
        bool expanded = ImGui.Begin("Target Ledger###TargetLedger", ref open);
        try
        {
            if (!expanded) return;
            bool pausedForDuty = dutyPaused?.Invoke() == true;
            if (pausedForDuty)
            {
                ImGui.PushStyleColor(ImGuiCol.Text, Amber);
                ImGui.TextWrapped(T("DutyPaused"));
                ImGui.PopStyleColor();
            }
            if (failed() || history.Failed)
            {
                ImGui.TextWrapped(Error);
                if (ImGui.Button(Control("Retry"))) retry();
            }
            if (!ImGui.BeginTabBar("TargetLedgerTabs", ImGuiTabBarFlags.FittingPolicyScroll)) return;
            try
            {
                var targets = pausedForDuty ? Array.Empty<ActiveTarget>() : active();
                if (targets.Count != count)
                {
                    count = targets.Count;
                    activeTitle = $"{T("Active")} ({count})###Active";
                    current = new LedgerRow?[count];
                }
                if (ImGui.BeginTabItem(historyTitle))
                {
                    try { if (!showSettings) DrawHistory(); } finally { ImGui.EndTabItem(); }
                }
                if (ImGui.BeginTabItem(activeTitle))
                {
                    try { if (!pausedForDuty) DrawActive(targets); } finally { ImGui.EndTabItem(); }
                }
                StandardPluginTabs.DrawStandardTrailingTabs(T("Settings"), "Settings", settingsPanel,
                    T("Language"), languagePanel, T("Support"), supportPanel,
                    commandsLabel: StandardPluginCommands.Title(config.Language), drawCommands: commandsPanel);
                if (showSettings)
                {
                    // The canonical helper owns the Settings tab and its stable ID.
                    ImGui.GetCurrentContext().CurrentTabBar.NextSelectedTabId = ImGui.GetID("###Settings");
                    showSettings = false;
                }
            }
            finally { ImGui.EndTabBar(); }
        }
        finally
        {
            ImGui.End();
            if (!open) CloseWindow();
        }
        if (preview != null) DrawPreview();
    }

    private void DrawLanguage()
    {
        var chosen = StandardPluginTabs.DrawLanguageSelector(T("Language"), T("LanguageHelp"), config.Language);
        if (chosen != null && chosen != config.Language) config.Language = chosen;
    }

    private void DrawSupport() => StandardPluginTabs.DrawSupportContent(T("Support"), T("SupportBody"),
        T("Recipient"), T("SupportButton"));

    private void DrawSettings()
    {
        var enabled = config.Enabled;
        if (ImGui.Checkbox(Control("Enabled"), ref enabled)) config.Enabled = enabled;
        if (ImGui.GetContentRegionAvail().X > 53 * ImGui.GetFontSize()) ImGui.SameLine(0, ImGui.GetFontSize());
        bool pause = config.PauseInCombatDuties;
        if (ImGui.Checkbox(Control("PauseInCombatDuties"), ref pause)) config.PauseInCombatDuties = pause;
        if (ImGui.IsItemHovered())
        {
            ImGui.BeginTooltip();
            ImGui.PushTextWrapPos(30 * ImGui.GetFontSize());
            ImGui.TextUnformatted(T("DutyPauseHelp"));
            ImGui.PopTextWrapPos();
            ImGui.EndTooltip();
        }
        var chatEnabled = config.ChatEnabled;
        if (ImGui.Checkbox(Control("ChatEnabled"), ref chatEnabled)) config.ChatEnabled = chatEnabled;
        ImGui.Spacing();
        ImGui.TextWrapped(T("Privacy"));
        ImGui.Spacing();
        ImGui.TextWrapped(T("Coverage"));
        DrawShotSettings();
        DrawDiscord();
    }

    private void DrawActive(IReadOnlyList<ActiveTarget> targets)
    {
        if (!config.Enabled) ImGui.TextWrapped(T("Paused"));
        else if (targets.Count == 0) ImGui.TextWrapped(T("NoActive"));
        if (targets.Count > 0) DrawTable(targets, null);
    }

    private void SelectPage(int number)
    {
        pageNumber = number;
        pageLabel = (number + 1).ToString(CultureInfo.InvariantCulture);
        changed = true;
        resetScroll = true;
    }

    private void ChooseDate(DateOnly? selected)
    {
        date = selected;
        dateLabel = selected?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        SelectPage(0);
    }

    private void DateSelector()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted(T("Date"));
        ImGui.SameLine();
        ImGui.SetNextItemWidth(8.5f * ImGui.GetFontSize());
        if (!ImGui.BeginCombo("###Date", date == null ? T("All") : dateLabel)) return;
        try
        {
            if (ImGui.Selectable(Control("All"), date == null)) ChooseDate(null);
            var dates = history.Page?.Dates;
            if (dates == null || dates.Length == 0) return;
            var clipper = ImGui.ImGuiListClipper();
            try
            {
                clipper.Begin(dates.Length);
                while (clipper.Step())
                    for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                        if (ImGui.Selectable(dates[i].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), date == dates[i]))
                            ChooseDate(dates[i]);
            }
            finally { clipper.Destroy(); }
        }
        finally { ImGui.EndCombo(); }
    }

    private void DrawHistory()
    {
        if (!config.Enabled) ImGui.TextWrapped(T("Paused"));
        DateSelector();
        float unit = ImGui.GetFontSize();
        if (ImGui.GetContentRegionAvail().X > 42 * unit) ImGui.SameLine();
        ImGui.SetNextItemWidth(14 * unit);
        bool entered;
        bool pushed = query.Length != 0;
        if (pushed) ImGui.PushFont(gameFont);
        try { entered = ImGui.InputTextWithHint("###Filter", T("Hint"), ref query, 128, ImGuiInputTextFlags.EnterReturnsTrue); }
        finally { if (pushed) ImGui.PopFont(); }
        ImGui.SameLine();
        if (ImGui.Button(Control("Find")) || entered)
        {
            search = query.Trim();
            SelectPage(0);
        }
        ImGui.SameLine();
        if (ImGui.Button(Control("Clear")))
        {
            search = query = "";
            ChooseDate(null);
        }

        var previous = history.Page;
        if (ImGui.GetContentRegionAvail().X > 60 * unit) ImGui.SameLine();
        bool waiting = changed || history.Loading;
        ImGui.BeginDisabled(waiting);
        if (ImGui.Button(Control("Refresh"))) history.Refresh();
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(waiting || pageNumber <= 0);
        if (ImGui.Button(Control("Previous"))) SelectPage(pageNumber - 1);
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.TextUnformatted(pageLabel);
        ImGui.SameLine();
        ImGui.BeginDisabled(waiting || previous?.HasNext != true);
        if (ImGui.Button(Control("Next"))) SelectPage(pageNumber + 1);
        ImGui.EndDisabled();

        var revision = history.Revision;
        if (changed || revision != requestedRevision)
        {
            history.Request(date, search, pageNumber);
            requestedRevision = revision;
            changed = false;
        }
        if (history.ReadFailed)
        {
            ImGui.TextWrapped(T("ReadFailed"));
            if (ImGui.Button(T("Retry") + "###ReadRetry")) history.Refresh();
            return;
        }
        var page = history.Page;
        if (page == null || page.Date != date || page.Search != search || page.Number != pageNumber)
        {
            ImGui.TextDisabled(T("Loading"));
            return;
        }
        if (!ReferenceEquals(snapshot, page))
        {
            snapshot = page;
            saved = new LedgerRow?[page.Rows.Length];
        }
        if (page.Rows.Length == 0)
            ImGui.TextWrapped(T(date == null && search.Length == 0 && pageNumber == 0 ? "Empty" : "NoMatch"));
        else DrawTable(null, page.Rows);
    }

    private void DrawTable(IReadOnlyList<ActiveTarget>? targets, TargetSession[]? sessions)
    {
        bool live = targets != null;
        var cache = live ? current : saved;
        float unit = ImGui.GetFontSize();
        const ImGuiTableFlags flags = ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerV
            | ImGuiTableFlags.Resizable | ImGuiTableFlags.ScrollY | ImGuiTableFlags.ScrollX;
        if (!ImGui.BeginTable(live ? "Observing" : "Recorded", live ? 4 : 5, flags,
            new Vector2(0, Math.Max(4 * unit, ImGui.GetContentRegionAvail().Y)), Math.Max(ImGui.GetContentRegionAvail().X - 20, (live ? 47 : 59) * unit))) return;
        try
        {
            if (!live && resetScroll) { ImGui.SetScrollY(0); resetScroll = false; }
            ImGui.TableSetupColumn(T("Names"), ImGuiTableColumnFlags.WidthStretch, 13);
            ImGui.TableSetupColumn(T(live ? "Start" : "Time"), ImGuiTableColumnFlags.WidthStretch, 12.7f);
            ImGui.TableSetupColumn(T(live ? "Elapsed" : "Duration"), ImGuiTableColumnFlags.WidthStretch, 10);
            ImGui.TableSetupColumn(T("From"), ImGuiTableColumnFlags.WidthStretch, 11.5f);
            if (!live) ImGui.TableSetupColumn(T("To"), ImGuiTableColumnFlags.WidthStretch, 11.5f);
            ImGui.TableSetupScrollFreeze(0, 1);
            ImGui.TableHeadersRow();
            long now = Environment.TickCount64;
            var clipper = ImGui.ImGuiListClipper();
            try
            {
                clipper.Begin(cache.Length);
                while (clipper.Step())
                    for (int i = clipper.DisplayStart; i < clipper.DisplayEnd; i++)
                    {
                        if (targets != null && !ReferenceEquals(cache[i]?.Source, targets[i]))
                            cache[i] = new LedgerRow(targets[i], language);
                        else if (sessions != null)
                            cache[i] ??= new LedgerRow(sessions[i], language);
                        DrawRow(cache[i]!, now, i);
                    }
            }
            finally { clipper.Destroy(); }
        }
        finally { ImGui.EndTable(); }
    }

    private void DrawRow(LedgerRow row, long now, int index)
    {
        ImGui.TableNextRow();
        if (ImGui.TableNextColumn())
        {
            ImGui.PushFont(gameFont);
            try { Line(row.Player, Teal); Line(row.Owner, Muted); }
            finally { ImGui.PopFont(); }
            DrawShotButton(row, index);
        }
        if (ImGui.TableNextColumn())
        {
            Line(row.Start, null, row.StartZone);
            if (row.To.HasValue) Line(row.End, Muted, row.EndZone);
        }
        if (ImGui.TableNextColumn())
        {
            Line(row.Elapsed(now), Teal);
            if (row.To.HasValue) Line(row.Reason, row.Confirmed ? Muted : Amber);
        }
        if (ImGui.TableNextColumn()) DrawSpot(row.From);
        if (row.To is { } to && ImGui.TableNextColumn()) DrawSpot(to);
    }

    private void DrawSpot(LedgerRow.Spot spot)
    {
        ImGui.PushFont(gameFont);
        try { Line(spot.Map, null, spot.Id); }
        finally { ImGui.PopFont(); }
        Line(spot.Other, Teal);
        Line(spot.Self, Muted);
    }

    private static void Line(string value, Vector4? color = null, string? details = null)
    {
        if (color is { } tint) ImGui.PushStyleColor(ImGuiCol.Text, tint);
        ImGui.TextUnformatted(value);
        if (color != null) ImGui.PopStyleColor();
        if (!ImGui.IsItemHovered()) return;
        ImGui.BeginTooltip();
        ImGui.TextUnformatted(value);
        if (details != null) ImGui.TextUnformatted(details);
        ImGui.EndTooltip();
    }

    public void Dispose()
    {
        CloseWindow();
        foreach (var font in fonts) font.Dispose();
    }
}
