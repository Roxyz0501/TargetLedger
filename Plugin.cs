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
    private const string Command = "/targetledger";
    private readonly IDalamudPluginInterface pi;
    private readonly IClientState client;
    private readonly IObjectTable objects;
    private readonly IFramework framework;
    private readonly ICommandManager commands;
    private readonly IChatGui chat;
    private readonly IPluginLog log;
    private readonly ConfigurationStore settings;
    private readonly HistoryStore history;
    private readonly DiscordSender discord;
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

    public Plugin(IDalamudPluginInterface pi, IClientState client, IObjectTable objects,
        IFramework framework, IGameLifecycle lifecycle, IGameInteropProvider interop,
        IDataManager data, ICommandManager commands, IChatGui chat, IPluginLog log)
    {
        this.pi = pi;
        this.client = client;
        this.objects = objects;
        this.framework = framework;
        this.commands = commands;
        this.chat = chat;
        this.log = log;
        settings = new(pi.ConfigFile.FullName, () => Loc.Resolve(client.ClientLanguage.ToString(), pi.UiLanguage),
            ex => log.Error(ex, "Could not persist Target Ledger settings."));
        recoveryNotice = settings.Recovered;
        location = new(data, log);
        discord = new(settings.Value);
        history = new(Path.Combine(pi.GetPluginConfigDirectory(), "history"), discord.OnCommitted, discord.Pause);
        book = new((row, started) => { if (!history.TryAdd(row, discord.RouteFor(started))) saturated = true; });
        feed = new(interop, framework, objects, settings.Value);
        present = IsPresent;
        here = () => CaptureEnd(null);
        window = new(pi, settings.Value, history, () => book.Active, Failed, Retry, discord);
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
            window.Draw();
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
        if (!settings.Value.Enabled || now < nextAttempt) return;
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
                    if (!client.IsLoggedIn || objects.LocalPlayer is not { } me || !Actor.Valid(me.EntityId) ||
                        !Actor.Valid((uint)me.GameObjectId) || string.IsNullOrWhiteSpace(me.Name.TextValue)) return;
                    feed.Install();
                    feed.Bind(new(me.GameObjectId, location.Identity(me.Name.TextValue, (ushort)me.HomeWorld.RowId),
                        new(client.TerritoryType, client.MapId)));
                }
                Drain();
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

    private void NotifyStart(string player, Location start, in Edge edge)
    {
        if (stopped || !settings.Value.ChatEnabled || chatFailures >= 3) return;
        try
        {
            // Local chat output only. Begin has already rejected duplicate assignments.
            chat.Print(ChatNotice.Build(settings.Value.Language, player, start, edge.Other, edge.Self), "Target Ledger");
            chatFailures = 0;
        }
        catch (Exception)
        {
            if (++chatFailures == 3)
                log.Warning("Local chat output paused. Toggle chat notifications in Settings to resume.");
        }
    }

    private void Drain()
    {
        while (feed.TryRead(out var edge))
        {
            var actor = edge.Actor;
            if (edge.StartName != null)
            {
                if (book.Contains(actor) || string.IsNullOrWhiteSpace(edge.StartName)) continue;
                var player = location.Identity(edge.StartName, edge.World);
                var start = location.Read(edge.Observer.Area, edge.Self, edge.Other);
                if (book.Begin(actor, edge.Observer.Name, player, edge.At, start))
                    NotifyStart(player, start, edge);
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

    private void Login() => End(EndReason.Logout);
    private void Zone(ZoneInitEventArgs _) => End(EndReason.Zone);
    private void Logout(int type, int code) { End(EndReason.Logout); Flush(); }
    private void Flush() { history.Flush(); settings.Flush(); }

    private void End(EndReason reason)
    {
        lock (gate)
        {
            var area = feed.Current?.Area;
            feed.Bind(null);
            nextBind = 0;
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
