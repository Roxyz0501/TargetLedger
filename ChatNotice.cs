using System.Globalization;
using System.Numerics;
using Dalamud.Game.Text;
using Dalamud.Game.Text.SeStringHandling;
using Dalamud.Game.Text.SeStringHandling.Payloads;

namespace TargetLedger;

internal static class ChatNotice
{
    public static SeString Build(string language, string player, Location start, Vector2 other, Vector2? self)
    {
        var message = new SeStringBuilder()
            .AddText(string.Format(Loc.Get(language, "ChatStart"), player));
        if (start.TerritoryId is 0 or > ushort.MaxValue || start.MapId is 0 or > ushort.MaxValue)
            return message.Build();

        bool named = false;
        AddLink("Other", start.Other, other);
        AddLink("Self", start.Self, self);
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
                message.AddText("  " + start.Map);
                named = true;
            }
            message.AddText("  " + Loc.Get(language, label) + " ")
                .AddMapLink(start.TerritoryId, start.MapId, (int)x, (int)y)
                .AddUiForeground(500)
                .AddText(string.Create(CultureInfo.InvariantCulture,
                    $"{(char)SeIconChar.LinkMarker} X {p.X:F1} Y {p.Y:F1}"))
                .AddUiForegroundOff()
                .Add(RawPayload.LinkTerminator);
        }
    }
}
