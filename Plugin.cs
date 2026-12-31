using System.Numerics;
using Dalamud.Game.ClientState;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace TargetLedger;

public sealed class Plugin : IDalamudPlugin
{
    private const string Command = LedgerWindow.Command;
    private readonly IDalamudPluginInterface pi;
    private readonly IClientState client;
    private readonly IDutyState duty;
    private readonly IObjectTable objects;
    private readonly IFramework framework;
    private readonly ICommandManager commands;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly ConfigurationStore settings;
    private readonly HistoryStore history;
    private readonly DiscordSender discord;
    private readonly ScreenshotStore screenshots;
    private readonly SessionBook book;
    private readonly LedgerWindow window;
    private readonly GameLocation location;
    private readonly TargetFeed feed;
    private readonly CommandInfo command;
    private readonly CancellationTokenRegistration shutdown;
    private readonly object gate = new();
    private readonly Func<Actor, bool> present;
    private readonly Func<Location?> here;
    private long nextBind, nextCheck, nextAttempt, nextDraw;
    private int failures, drawFailures, chatFailures;
    private bool reported, recoveryNotice, saturated, registered;
    private volatile bool stopped;
    private volatile bool dutyPaused;
    private bool checkDuty;

    public Plugin(IDalamudPluginInterface pi, IClientState client, IObjectTable objects,
        IFramework framework, IGameLifecycle lifecycle, IGameInteropProvider interop,
        IDataManager data, ICommandManager commands, IChatGui chat, IPluginLog log,
        ITextureProvider textures, ITextureReadbackProvider readback, IDutyState duty)
    {
        this.pi = pi;
        this.client = client;
        this.duty = duty;
        this.objects = objects;
        this.framework = framework;
        this.commands = commands;
        this.chat = chat;
        this.log = log;
        settings = new(pi.ConfigFile.FullName, () => Loc.Resolve(client.ClientLanguage.ToString(), pi.UiLanguage),
            ex => log.Error(ex, "Could not persist Target Ledger settings."));
        recoveryNotice = settings.Recovered;
        checkDuty = settings.Value.PauseInCombatDuties;
        location = new(data, log);
        var directory = pi.GetPluginConfigDirectory();
        screenshots = new(Path.Combine(directory, "screenshots"), new ViewportCapture(textures, readback).WriteAsync,
            (source, token) => textures.CreateFromImageAsync(source, true, "Target Ledger preview", token),
            type => log.Warning("Target Ledger screenshot failed ({ErrorType}).", type));
        discord = new(settings.Value, readScreenshot: screenshots.ReadForDiscord);
        history = new(Path.Combine(directory, "history"), discord.OnCommitted, discord.Pause);
        book = new((row, started) =>
        {
            if (!history.TryAdd(row, discord.RouteFor(started))) saturated = true;
            NotifyChat(row.Player, row.To, row);
        });
        feed = new(interop, framework, objects, settings.Value);
        present = IsPresent;
        here = () => CaptureEnd(null);
        window = new(pi, settings.Value, history, () => book.Active, Failed, Retry, discord, screenshots,
            () => dutyPaused && settings.Value.Enabled);
        command = new((_, _) => { if (drawFailures >= 3) RecoverDraw(); else window.Toggle(); }) { HelpMessage = window.Help };
        try
        {
            registered = commands.AddHandler(Command, command);
            if (!registered) throw new InvalidOperationException("Command /targetledger already registered.");
            pi.UiBuilder.Draw += Draw;
            pi.UiBuilder.OpenMainUi += Open;
            pi.UiBuilder.OpenConfigUi += OpenSettings;
            client.Logout += Logout;
            client.Login += Login;
            client.ZoneInit += Zone;
            client.MapIdChanged += MapChanged;
            framework.Update += Update;
            shutdown = lifecycle.GameShuttingDownToken.Register(ShutDown);
        }
        catch { Dispose(); throw; }
    }

    private bool Failed() => failures >= 3 || feed.Failed || saturated || settings.Failed || history.Failed;

    private void Retry()
    {
        failures = 0;
        nextAttempt = nextBind = 0;
        reported = saturated = false;
        feed.Retry();
        history.Retry();
        settings.Retry();
    }

    private void RecoverDraw() { nextDraw = drawFailures = 0; window.Open(); }
    private void Open() => RecoverDraw();
    private void OpenSettings() { RecoverDraw(); window.OpenSettings(); }

    private void Draw()
    {
        if (stopped || !window.IsOpen || drawFailures >= 3 || Environment.TickCount64 < nextDraw) return;
        try
        {
            var config = settings.Value;
            var language = config.Language;
            var enabled = config.Enabled;
            var notify = config.ChatEnabled;
            var capture = config.ScreenshotsEnabled;
            var pause = config.PauseInCombatDuties;
            window.Draw();
            if (pause != config.PauseInCombatDuties) DutySettingChanged();
            if (capture && !config.ScreenshotsEnabled) screenshots.CancelPending();
            if (notify != config.ChatEnabled) chatFailures = 0;
            if (language != config.Language) command.HelpMessage = window.Help;
            if (enabled != config.Enabled)
            {
                if (!config.Enabled) End(EndReason.Disabled);
                nextBind = 0;
            }
            drawFailures = 0;
        }
        catch (Exception ex)
        {
            nextDraw = Environment.TickCount64 + 2000;
            if (++drawFailures == 3)
            {
                log.Error(ex, "Drawing paused. Use /targetledger to retry.");
                chat.PrintError(window.Error);
            }
        }
    }

    private void Update(IFramework _)
    {
        if (stopped) return;
        var now = Environment.TickCount64;
        settings.Tick(now);
        if (screenshots.TakeNotice() is { } notice)
            chat.PrintError("Target Ledger · " + Loc.Get(settings.Value.Language, notice));
        if (discord.TakePauseNotice()) chat.PrintError(Loc.Get(settings.Value.Language, "DiscordNotice"));
        if (discord.TakeOverflowNotice()) chat.PrintError("Target Ledger · Discord  " + Loc.Get(settings.Value.Language, "DiscordFull"));
        if (recoveryNotice)
        {
            recoveryNotice = false;
            chat.Print(settings.Reset ? Loc.Get(settings.Value.Language, "Reset") : window.Restored);
        }
        if (Failed() && !reported)
        {
            reported = true;
            log.Error("Target Ledger error. Hook={Hook} queue={Queue} settings={Settings} history={History}",
                feed.Error?.GetType().Name ?? (feed.Failed ? "overflow" : "ok"), saturated,
                settings.Failed, history.WriteError ?? "ok");
            chat.PrintError(window.Error);
        }
        if (failures >= 3 || feed.Failed || saturated || history.Failed)
        {
            if (feed.Current != null) End(EndReason.Interrupted);
            return;
        }
        if (!settings.Value.Enabled || now < nextAttempt || (dutyPaused && !checkDuty)) return;
        // Idle path: no object reads, allocations, name resolution or storage work.
        if (feed.Current != null && !feed.HasPending && (book.Active.Count == 0 || now < nextCheck)) return;
        if (feed.Current == null && now < nextBind) return;
        lock (gate)
        {
            if (stopped) return;
            try
            {
                if (feed.Current == null)
                {
                    nextBind = now + 500;
                    if (!client.IsLoggedIn) return;
                    if (checkDuty)
                    {
                        if (client.TerritoryType == 0) return;
                        CheckCurrentDuty();
                        if (dutyPaused) return;
                    }
                    if (objects.LocalPlayer is not { } me || !Actor.Valid(me.EntityId) ||
                        !Actor.Valid((uint)me.GameObjectId) || string.IsNullOrWhiteSpace(me.Name.TextValue)) return;
                    feed.Install();
                    feed.Bind(new(me.GameObjectId, location.Identity(me.Name.TextValue, (ushort)me.HomeWorld.RowId),
                        new(client.TerritoryType, client.MapId)));
                }
                Drain(true);
                if (book.Active.Count != 0 && now >= nextCheck)
                {
                    nextCheck = now + 1000;
                    book.CheckMissing(present, here, Stamp.Now);
                }
                failures = 0;
            }
            catch (Exception ex)
            {
                nextAttempt = now + 2000;
                if (++failures is 1 or 3) log.Error(ex, "Target observation failed.");
            }
        }
    }

    private void NotifyChat(string player, Location place, TargetSession? ended = null)
    {
        if (stopped || dutyPaused || !settings.Value.ChatEnabled || chatFailures >= 3) return;
        try
        {
            var language = settings.Value.Language;
            var message = ended == null
                ? ChatNotice.Build(language, player, place, place.OtherWorld, place.SelfWorld)
                : ChatNotice.End(language, ended);
            chat.Print(message, "Target Ledger");
            chatFailures = 0;
        }
        catch (Exception)
        {
            if (++chatFailures == 3)
                log.Warning("Local chat output paused. Toggle chat notifications in Settings to resume.");
        }
    }

    private void Drain(bool allowCapture = false)
    {
        DateOnly? capturedDay = null;
        (Guid Id, Task<byte[]?> Digest)? frame = null;
        while (feed.TryRead(out var edge))
        {
            var actor = edge.Actor;
            if (edge.StartName != null)
            {
                if (book.Contains(actor) || string.IsNullOrWhiteSpace(edge.StartName)) continue;
                var player = location.Identity(edge.StartName, edge.World);
                var start = location.Read(edge.Observer.Area, edge.Self, edge.Other);
                (Guid Id, Task<byte[]?> Digest)? screenshot = null;
                if (allowCapture && edge.Screenshot && settings.Value.ScreenshotsEnabled)
                {
                    // Simultaneous starts share the same game frame and one disk write.
                    var day = DateOnly.FromDateTime(edge.At.Wall.DateTime);
                    if (capturedDay != day)
                    {
                        capturedDay = day;
                        frame = screenshots.TryCapture(edge.At.Wall, Environment.TickCount64, discord.RouteFor(edge.At.Tick) != 0);
                    }
                    screenshot = frame;
                }
                if (book.Begin(actor, edge.Observer.Name, player, edge.At, start, screenshot?.Id))
                {
                    discord.OnStarted(book.Active[^1], screenshot?.Digest);
                    NotifyChat(player, start);
                }
            }
            else if (book.Contains(actor))
                book.Finish(actor, edge.At, EndReason.Released, location.Read(edge.Observer.Area, edge.Self, edge.Other));
        }
    }

    // Only open sessions are checked, by slot, for despawns. No polling of targets or positions.
    private unsafe bool IsPresent(Actor actor)
    {
        if (actor.Slot >= objects.Length) return false;
        var pc = (Character*)objects.GetObjectAddress(actor.Slot);
        return pc != null && pc->ObjectKind == ObjectKind.Pc && pc->EntityId == actor.Entity;
    }

    private Location? CaptureEnd(Actor? actor)
    {
        if (!framework.IsInFrameworkUpdateThread || objects.LocalPlayer is not { } me) return null;
        Vector2? other = null;
        if (actor is { } a && IsPresent(a) && objects[a.Slot] is { } pc)
            other = new(pc.Position.X, pc.Position.Z);
        return location.Read(new(client.TerritoryType, client.MapId), new(me.Position.X, me.Position.Z), other);
    }

    private void MapChanged(uint id)
    {
        lock (gate)
            if (!stopped && feed.Current is { } me)
                feed.Bind(me with { Area = new(client.TerritoryType, id) });
    }

    // Keep this state independent of Enabled. A wipe, a boss dying or a floor
    // change must not resume observation while still inside a combat duty.
    private void SetDutyPaused(bool pause)
    {
        checkDuty = false;
        if (dutyPaused == pause) return;
        dutyPaused = pause;
        discord.SetDutyPaused(pause);
        nextBind = 0;
    }

    private void CheckCurrentDuty()
    {
        var territory = location.Territory(client.TerritoryType);
        SetDutyPaused(CombatDuty.Contains(territory, duty.ContentFinderCondition.ValueNullable));
    }

    private void DutySettingChanged()
    {
        lock (gate)
        {
            if (stopped) return;
            if (!settings.Value.PauseInCombatDuties)
            {
                SetDutyPaused(false);
                return;
            }
            // On enable resolve immediately, even if the user joined mid-duty.
            if (!client.IsLoggedIn || client.TerritoryType == 0)
            {
                if (feed.Current != null)
                {
                    SetDutyPaused(true);
                    End(EndReason.CombatDuty);
                }
                checkDuty = true;
                return;
            }
            try { CheckCurrentDuty(); }
            catch (Exception ex) { DeferDutyCheck(ex); }
            if (dutyPaused) End(EndReason.CombatDuty);
        }
    }

    private void DeferDutyCheck(Exception ex)
    {
        // Fail closed until the regular bounded bind/retry path resolves the zone.
        SetDutyPaused(true);
        checkDuty = true;
        log.Warning(ex, "Unable to resolve the current duty. Observation suspended until recheck.");
    }

    private void Zone(ZoneInitEventArgs zone)
    {
        lock (gate)
        {
            if (stopped) return;
            // ZoneInit is raised before ClientState switches to the new territory.
            if (settings.Value.PauseInCombatDuties)
            {
                try { SetDutyPaused(CombatDuty.Contains(zone.TerritoryType.ValueNullable, zone.ContentFinderCondition.ValueNullable)); }
                catch (Exception ex) { DeferDutyCheck(ex); }
            }
            End(dutyPaused ? EndReason.CombatDuty : EndReason.Zone);
        }
    }

    private void Login() => End(EndReason.Logout);
    private void Logout(int type, int code)
    {
        lock (gate)
        {
            End(EndReason.Logout);
            SetDutyPaused(false);
            checkDuty = settings.Value.PauseInCombatDuties;
        }
        Flush();
    }
    private void Flush() { history.Flush(); settings.Flush(); }

    private void End(EndReason reason)
    {
        lock (gate)
        {
            var area = feed.Current?.Area;
            feed.Bind(null);
            screenshots.CancelPending();
            nextBind = 0;
            // Preserve edges already observed before unbinding, including releases.
            // The duty gate suppresses chat and webhook output, and Drain never
            // requests an image on this path.
            Drain();
            if (book.Active.Count == 0) return;
            var lastMap = area is { } a ? location.Read(a, null, null) : null;
            book.Close(reason, Stamp.Now, actor =>
                reason == EndReason.Disabled ? CaptureEnd(actor) ?? lastMap : lastMap);
        }
    }

    private void ShutDown()
    {
        lock (gate)
        {
            if (stopped) return;
            stopped = true;
            End(EndReason.Unloaded);
            history.Flush();
            discord.Dispose();
            screenshots.Dispose();
            settings.Flush();
        }
    }

    public void Dispose()
    {
        shutdown.Dispose();
        pi.UiBuilder.Draw -= Draw;
        pi.UiBuilder.OpenMainUi -= Open;
        pi.UiBuilder.OpenConfigUi -= OpenSettings;
        client.Logout -= Logout;
        client.Login -= Login;
        client.ZoneInit -= Zone;
        client.MapIdChanged -= MapChanged;
        framework.Update -= Update;
        if (registered) commands.RemoveHandler(Command);
        feed.Dispose();
        ShutDown();
        history.Dispose();
        settings.Dispose();
        window.Dispose();
    }
}
