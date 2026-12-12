using System.Numerics;
using System.Text.Json.Serialization;

namespace TargetLedger;

internal readonly record struct Point(float X, float Y);
internal sealed record Location(uint TerritoryId, uint MapId, string Map, Point? Self, Point? Other)
{
    // Map links need unrounded world positions only while announcing an observation.
    [JsonIgnore] internal Vector2? SelfWorld { get; init; }
    [JsonIgnore] internal Vector2? OtherWorld { get; init; }
}
internal enum EndReason { Released, Lost, Zone, Logout, Disabled, Unloaded, Interrupted, CombatDuty }
internal sealed record ActiveTarget(string Owner, string Player, DateTimeOffset Start, Location From, long StartTick,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ScreenshotId = null);
internal sealed record TargetSession(Guid Id, string Owner, string Player, DateTimeOffset Start, DateTimeOffset End,
    long DurationMs, Location From, Location To, EndReason Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Guid? ScreenshotId = null)
{
    // Live observations only. Reading history can never restore permission to upload an image.
    [JsonIgnore] internal Task<byte[]?>? ScreenshotDigest { get; init; }
}
