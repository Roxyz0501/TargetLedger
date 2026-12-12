using System.Numerics;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;

namespace TargetLedger;

internal sealed record Observer(ulong Id, string Name, Area Area)
{
    // A floor change preserves the observation lifetime. Zone/login changes replace it.
    public object Lifetime { get; } = new();
}
internal readonly record struct Edge(Observer Observer, Actor Actor, Stamp At, string? StartName,
    ushort World, Vector2? Self, Vector2 Other, bool Screenshot = false);

// The hook copies value data only. Decoding map/world names, updating the UI and
// writing history happen outside the detour. No game pointers survive the callback.
internal sealed unsafe class TargetFeed(IGameInteropProvider interop, IFramework framework,
    IObjectTable objects, Configuration config) : IDisposable
{
    private readonly Queue<Edge> inbox = new(16);
    private Hook<Character.Delegates.SetTargetId>? hook;
    private volatile Observer? observer;
    private volatile bool failed;
    private int pending;
    public bool Failed => failed;
    public Exception? Error { get; private set; }
    public Observer? Current => observer;
    public bool HasPending => Volatile.Read(ref pending) != 0;
    public bool Ready => hook?.IsEnabled == true;

    public void Install()
    {
        if (Ready) return;
        var address = Character.Addresses.SetTargetId.Value;
        if (address == 0) throw new InvalidOperationException("SetTargetId is unavailable.");
        hook ??= interop.HookFromAddress<Character.Delegates.SetTargetId>(address, Detour);
        hook.Enable();
    }

    public void Bind(Observer? next) { lock (inbox) observer = next; }
    public void Retry() { Error = null; failed = false; }
    public bool TryRead(out Edge edge)
    {
        lock (inbox)
        {
            var found = inbox.TryDequeue(out edge);
            Volatile.Write(ref pending, inbox.Count);
            return found;
        }
    }

    private void Detour(Character* source, GameObjectId target)
    {
        var seen = observer;
        bool pc = seen != null && source != null && source->ObjectKind == ObjectKind.Pc;
        var before = pc ? source->TargetId.Id : 0UL;
        hook!.OriginalDisposeSafe(source, target);
        if (pc) Observe(seen!, source, before);
    }

    internal void Observe(Observer seen, Character* source, ulong before)
    {
        if (failed || !config.Enabled ||
            !TargetChange.Relevant(seen.Id, source->EntityId, before, source->TargetId.Id)) return;
        try
        {
            Vector2? self = null;
            if (framework.IsInFrameworkUpdateThread && objects.LocalPlayer is { } me && me.GameObjectId == seen.Id)
            {
                var pos = me.Position;
                self = new(pos.X, pos.Z);
            }
            var signal = Copy(seen, source, self, Stamp.Now, config.ScreenshotsEnabled);
            lock (inbox)
            {
                if (seen.Lifetime != observer?.Lifetime) return;
                if (inbox.Count >= 512) { failed = true; return; }
                inbox.Enqueue(signal);
                Volatile.Write(ref pending, inbox.Count);
            }
        }
        catch (Exception ex)
        {
            // Report on the update thread, never unwind through the game's callback.
            Error = ex;
            failed = true;
        }
    }

    internal static Edge Copy(Observer seen, Character* source, Vector2? self, Stamp now, bool screenshot = false)
        => new(seen, new(source->ObjectIndex, source->EntityId), now,
            source->TargetId.Id == seen.Id ? source->NameString : null, source->HomeWorld,
            self, new(source->Position.X, source->Position.Z), screenshot && source->TargetId.Id == seen.Id);

    public void Dispose()
    {
        Bind(null);
        hook?.Dispose();
    }
}
