namespace TargetLedger;

internal readonly record struct Point(float X, float Y);
internal sealed record Location(uint TerritoryId, uint MapId, string Map, Point? Self, Point? Other);
internal enum EndReason { Released, Lost, Zone, Logout, Disabled, Unloaded, Interrupted }
internal sealed record ActiveTarget(string Owner, string Player, DateTimeOffset Start, Location From, long StartTick);
internal sealed record TargetSession(Guid Id, string Owner, string Player, DateTimeOffset Start, DateTimeOffset End,
    long DurationMs, Location From, Location To, EndReason Reason);
