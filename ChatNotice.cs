using System.Globalization;
using System.Numerics;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace TargetLedger;

internal static class ChatNotice
{
    public static SeString Build(string language, string player, Location start, Vector2? other, Vector2? self)
        => BuildMessage(language, string.Format(Loc.Get(language, "ChatStart"), player), start, other, self);

    public static SeString End(string language, TargetSession row)
    {
        long ms = Math.Max(0, row.DurationMs);
        var duration = string.Create(CultureInfo.InvariantCulture,
            $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00}.{ms % 1000:000}");
        string text = string.Format(Loc.Get(language, "ChatEnd"), row.Player, duration,
            Loc.Get(language, row.Reason.ToString()));
        return BuildMessage(language, text, row.To, row.To.OtherWorld, row.To.SelfWorld);
    }

    private static SeString BuildMessage(string language, string text, Location location, Vector2? other, Vector2? self)
    {
        var message = new SeStringBuilder().AddText(text);
        if (location.TerritoryId is 0 or > ushort.MaxValue || location.MapId is 0 or > ushort.MaxValue)
            return message.Build();

        bool named = false;
        AddLink("Other", location.Other, other);
        AddLink("Self", location.Self, self);
        return message.Build();

        void AddLink(string label, Point? display, Vector2? world)
        {
            if (display is not { } p || world is not { } w || !float.IsFinite(p.X) || !float.IsFinite(p.Y))
                return;

            // Raw link units are thousandths of world X/Z. The visible map coordinates
            // are rounded only for the label and never used to position the flag.
            double x = Math.Round(w.X * 1000d);
            double y = Math.Round(w.Y * 1000d);
            if (!(x is >= int.MinValue and <= int.MaxValue && y is >= int.MinValue and <= int.MaxValue)) return;
            if (!named)
            {
                message.AddText("  " + location.Map);
                named = true;
            }
            message.AddText("  " + Loc.Get(language, label) + " ")
                .AddMapLink(location.TerritoryId, location.MapId, (int)x, (int)y)
                .AddUiForeground(500)
                .AddText(string.Create(CultureInfo.InvariantCulture,
                    $"{(char)SeIconChar.LinkMarker} X {p.X:F1} Y {p.Y:F1}"))
                .AddUiForegroundOff()
                .Add(RawPayload.LinkTerminator);
        }
    }
}
