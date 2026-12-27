namespace DL2Trainer.Core;

/// <summary>
/// The name of a kind of entry, for the lists that add items. The game's classes are broad, so some are split
/// by the category of the definition or by the start of its ID.
/// </summary>
internal static class PackTypeLabel
{
    public const string Blueprint = "Blueprint";
    private const string Other = "Item";

    /// <param name="kind">A name from <see cref="Pack.AddableClasses"/>.</param>
    /// <param name="category">The category the game gives the definition.</param>
    public static string Of(string kind, int category, PackDefinition definition)
    {
        var code = definition.Code;
        bool Starts(string start) => code.StartsWith(start, StringComparison.OrdinalIgnoreCase);
        bool Has(string part) => code.Contains(part, StringComparison.OrdinalIgnoreCase);

        if (kind == Blueprint || Starts("Craftplan_")) return Blueprint;
        return kind switch
        {
            // The rest of this class are kicks, shockwaves and the like.
            "Melee" => category switch { 11 or 12 or 13 or 17 or 18 or 22 => "Weapon", 57 => "Grappling hook", _ => Other },
            // Category 43 has the crossbows, but also cannons.
            "Firearm" => category == 41 ? "Bow"
                : Has("crossbow") || definition.Title.Contains("crossbow", StringComparison.OrdinalIgnoreCase) ? "Crossbow" : "Gun",
            "Outfit part" => "Outfit",
            "Throwable" => category switch { 32 or 33 or 35 or 46 or 52 or 53 or 131 or 134 => "Throwable", 54 => "Shield", 58 => "Paraglider", _ => Other },
            "Liquid throwable" => "Throwable",
            // Also drinks, food and a few gadgets.
            "Medkit" => category is not (2 or 3) ? Other : Has("medkit") ? "Medkit" : "Consumable",
            "Powerup" => category == 3 || Starts("Portable_Camouflage") ? "Consumable" : Other,
            "Craft part" => Starts("charm_") ? "Charm" : "Mod",
            "Inventory item" => category switch
            {
                1 => "Money",
                138 => "Lockpick",
                140 => "Valuable",
                154 => Has("key") ? "Key" : Other,
                5 or 9 when Starts("Valuable_") => "Valuable",
                5 when Starts("Craft_") || Starts("KeyCraft_") || Starts("Plant_") || Starts("EmptySyringe") => "Material",
                9 when Starts("Quest_") => "Quest item",
                _ => Other,
            },
            "Flashlight" or "Shield" or "Ammo" or "Token" => kind,
            _ => Other,
        };
    }
}
