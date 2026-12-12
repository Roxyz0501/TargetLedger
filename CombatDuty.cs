using Lumina.Excel.Sheets;

namespace TargetLedger;

internal static class CombatDuty
{
    // A live duty can share its territory with other activities. Use its own
    // ContentType first, falling back to the territory only when necessary.
    public static bool Contains(TerritoryType? territory, ContentFinderCondition? current)
    {
        var duty = current is { RowId: > 0 } ? current : territory?.ContentFinderCondition.ValueNullable;
        uint use = territory?.TerritoryIntendedUse.RowId ?? 0;
        return Classify(duty?.ContentType.RowId ?? 0, use, duty?.RowId ?? 0);
    }

    internal static bool Classify(uint type, uint use, uint id) => type switch
    {
        // Dungeons, guildhests, trials, raids, PvP, quest battles and treasure vaults.
        >= 2 and <= 7 or 9 => true,
        // Training, deep dungeons, Eureka, Masked Carnivale, ultimates, Bozja,
        // variant/criterion, chaotic raids, Crescent Isle and special battles.
        20 or 21 or >= 26 and <= 30 or >= 37 and <= 40 => true,
        22 => use == 43, // Seasonal military exercise only.
        23 => id is 131 or 132 or 133 or 202 or 203 or 225, // Legacy Diadem hunts.
        // Solo quest battles, PvP maps, deep dungeon floors and battle arenas
        // sometimes lack a content row. General dungeon use also includes Mahjong.
        0 => use is 9 or 28 or 31 or 37 or 43 or 62,
        _ => false,
    };
}
