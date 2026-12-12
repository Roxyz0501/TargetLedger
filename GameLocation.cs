using System.Numerics;
using Dalamud.Plugin.Services;
using Dalamud.Utility;
using Lumina.Excel.Sheets;

namespace TargetLedger;

internal readonly record struct Area(uint Territory, uint Map);
internal sealed class GameLocation(Func<uint, TerritoryType?> findTerritory, Func<uint, Map?> findMap,
    Func<uint, World?> findWorld, Action<Exception> warn)
{
    public GameLocation(IDataManager data, IPluginLog log) : this(
        id => data.GetExcelSheet<TerritoryType>().GetRowOrDefault(id),
        id => data.GetExcelSheet<Map>().GetRowOrDefault(id),
        id => data.GetExcelSheet<World>().GetRowOrDefault(id),
        ex => log.Warning(ex, "World or map data unavailable. Falling back to numeric IDs.")) { }

    private readonly Dictionary<ushort, string> worlds = [];
    private Area? cached;
    private Map? map;
    private string label = "";
    private bool warned;

    public string Identity(string name, ushort world)
    {
        if (world == 0) return name;
        if (!worlds.TryGetValue(world, out var text))
        {
            try { text = findWorld(world)?.Name.ExtractText(); }
            catch (Exception ex) { Warn(ex); }
            if (string.IsNullOrWhiteSpace(text)) text = $"#{world}";
            if (worlds.Count < 256) worlds.Add(world, text);
        }
        return name + "@" + text;
    }

    public TerritoryType? Territory(uint id) => findTerritory(id);

    public Location Read(Area area, Vector2? self, Vector2? other)
    {
        if (cached != area)
        {
            cached = area;
            label = "";
            map = null;
            try
            {
                var territory = findTerritory(area.Territory);
                var defaultId = territory?.Map.RowId ?? 0;
                if (area.Map != 0) map = findMap(area.Map);
                // MapId and territory can change in different frames. Shared maps may
                // legitimately belong to a different territory, including sub-floors.
                if (defaultId != 0 && map?.RowId != defaultId &&
                    (map == null || (map.Value.TerritoryType.RowId != 0 && map.Value.TerritoryType.RowId != area.Territory)))
                {
                    var fallback = findMap(defaultId);
                    if (map == null || map.Value.TerritoryType.RowId != fallback?.TerritoryType.RowId) map = fallback;
                }
                if (map is { } row)
                {
                    label = row.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
                    var floor = row.PlaceNameSub.ValueNullable?.Name.ExtractText();
                    if (!string.IsNullOrEmpty(floor) && floor != label)
                        label = label.Length == 0 ? floor : $"{label} · {floor}";
                }
                if (label.Length == 0) label = territory?.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            }
            catch (Exception ex) { Warn(ex); }
            if (label.Length == 0) label = $"#{area.Territory} / #{area.Map}";
        }
        return new(area.Territory, map?.RowId ?? area.Map, label, ToMap(self, map), ToMap(other, map))
            { SelfWorld = self, OtherWorld = other };
    }

    private void Warn(Exception ex)
    {
        if (warned) return;
        warned = true;
        warn(ex);
    }

    private static Point? ToMap(Vector2? position, Map? map)
    {
        if (position is not { } raw || map is not { SizeFactor: > 0 } row) return null;
        var xy = MapUtil.WorldToMap(raw, row);
        return float.IsFinite(xy.X) && float.IsFinite(xy.Y) ? new Point(xy.X, xy.Y) : null;
    }
}
