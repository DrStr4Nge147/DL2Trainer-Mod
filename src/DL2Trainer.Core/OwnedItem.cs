using System.Globalization;

namespace DL2Trainer.Core;

/// <summary>Where the player keeps things.</summary>
public enum OwnedPlace { Backpack, Storage }

/// <summary>The lists the game sorts items into, in the order the page shows them.</summary>
public enum OwnedKind { Weapon, Throwable, Consumable, Ammo, Material, Gear, Token, Quest }

/// <summary>The one value of an item that can be changed.</summary>
public enum OwnedValue { None, Quantity, Durability }

/// <summary>
/// One item or stack the player owns, as it was when read. A value the trainer cannot be sure of is null.
/// </summary>
/// <param name="Address">Where the item is. The game moves items, so this alone does not identify one.</param>
/// <param name="Serial">The game's own number for this copy. It is new after every load.</param>
public sealed record OwnedItem(OwnedPlace Place, OwnedKind Kind, ulong Address, ulong Definition, ulong Serial, uint Seed, string Code)
{
    private static readonly string[] Qualities = ["Common", "Uncommon", "Rare", "Unique", "Artifact", "Platinum", "Exotic"];

    public string Title { get; init; } = Code;
    /// <summary>What tells it apart from others of the same name; empty if nothing.</summary>
    public string Variant { get; init; } = "";
    /// <summary>The game's count. For a weapon this is not a quantity.</summary>
    public int Count { get; init; }
    /// <summary>The most one stack can hold; 1 for things that do not stack.</summary>
    public int? Limit { get; init; }
    /// <summary>0 to 6, from common to exotic.</summary>
    public int? Quality { get; init; }
    /// <summary>0 for things without a level.</summary>
    public int? Level { get; init; }
    /// <summary>False only for things that do not wear.</summary>
    public bool Wears { get; init; }
    public float? Durability { get; init; }
    public float? MaxDurability { get; init; }
    /// <summary>Whether the game's menu would let the player drop it.</summary>
    public bool? CanDrop { get; init; }
    /// <summary>Whether the player holds it or has it in a quick slot. Null if that cannot be told.</summary>
    public bool? InSlot { get; init; }
    /// <summary>Whether it has a place in the game's item grid. The quick slots are the first of those places.</summary>
    public bool InGrid { get; init; }

    /// <summary>True if this is the same copy of the same item in the same place, whatever its values are now.</summary>
    public bool IsSame(OwnedItem other) =>
        (Place, Kind, Address, Definition, Serial, Seed, Code) == (other.Place, other.Kind, other.Address, other.Definition, other.Serial, other.Seed, other.Code);

    // Quests can count on what was handed out, so those stay as they are. Nothing that stacks wears.
    private bool CanCount => Kind is not (OwnedKind.Weapon or OwnedKind.Quest) && !Wears && Limit > 1 && Count >= 1;
    // At 0 the item is broken, which is more than this one value.
    private bool CanMend => Kind == OwnedKind.Weapon && Durability > 0 && MaxDurability is >= 1 and <= 1_000_000;

    public OwnedValue Editable => CanMend ? OwnedValue.Durability : CanCount ? OwnedValue.Quantity : OwnedValue.None;
    /// <summary>The value that can be changed, as a whole number the way the game's menu shows it.</summary>
    public int Current => Editable switch { OwnedValue.Durability => (int)Durability!.Value, OwnedValue.Quantity => Count, _ => 0 };
    /// <summary>The highest value it can be given.</summary>
    public int Highest => Editable switch { OwnedValue.Durability => (int)MaxDurability!.Value, OwnedValue.Quantity => Limit!.Value, _ => 0 };
    public string Rule => $"{Editable} must be a whole number from 1 to {Number(Highest)}.";

    /// <summary>Whether the whole stack can be deleted. Everything that is not known to be safe stays.</summary>
    public bool CanDelete => KeepReason.Length == 0;
    /// <summary>Why it cannot be deleted; empty if it can.</summary>
    public string KeepReason => Kind switch
        {
            OwnedKind.Quest => "Quest items cannot be deleted.",
            OwnedKind.Token => "Tokens cannot be deleted.",
            OwnedKind.Gear => "Special gear cannot be deleted.",
            OwnedKind.Weapon => "Weapons cannot be deleted here.",
            OwnedKind.Ammo => "Ammo cannot be deleted here.",
            _ when Code.Contains("Quest_", StringComparison.OrdinalIgnoreCase) || Code.Contains("_Mission_", StringComparison.OrdinalIgnoreCase) => "This may belong to a quest, so it cannot be deleted.",
            _ when Limit is not > 1 || Wears => "Only things that stack can be deleted.",
            _ when Count < 1 => "Its quantity could not be understood, so it cannot be deleted.",
            _ when CanDrop != true => "The game does not let you drop this, so it cannot be deleted.",
            _ when InSlot is null => "It could not be read whether you are using this, so it cannot be deleted.",
            _ when InSlot == true => "This is in a quick slot or in your hands, so it cannot be deleted.",
            // The game should clear these places like the others, but that has not been tried yet.
            _ when InGrid => "This has a place in the game's item grid, and deleting such items has not been tested yet.",
            _ => "",
        };

    // ---- What the page shows ----

    public string PlaceText => Place == OwnedPlace.Backpack ? "backpack" : "storage";

    public string FullName => Variant.Length > 0 ? $"{Title} ({Variant})" : Title;
    public string KindText => Kind switch
    {
        OwnedKind.Material => "Materials, valuables and outfits", OwnedKind.Gear => "Special gear", OwnedKind.Ammo => "Ammo",
        OwnedKind.Quest => "Quest item", _ => Kind.ToString(),
    };
    public string QualityText => Quality is { } q ? Qualities[q] : "";
    public string LevelText => Level is > 0 and { } level ? Number(level) : "";
    /// <summary>The last column: durability for what wears, otherwise the size of the stack.</summary>
    public string ValueText => Wears ? $"{Whole(Durability)} / {Whole(MaxDurability)}"
        : Kind != OwnedKind.Weapon && (Limit > 1 || Count > 1) ? Number(Count) : "";
    /// <summary>What a screen reader calls the row.</summary>
    public string Spoken => string.Join(", ", new[] { FullName, QualityText, LevelText.Length > 0 ? $"level {LevelText}" : "",
        ValueText.Length == 0 ? "" : Wears ? $"durability {ValueText}" : $"quantity {ValueText}" }.Where(t => t.Length > 0));
    /// <summary>Why nothing can be changed; empty if something can.</summary>
    public string Reason => Editable != OwnedValue.None ? ""
        : Kind == OwnedKind.Quest ? "Quest items can only be viewed."
        : Wears && Durability == 0 ? "This is broken. Only something that still works can be changed."
        : Wears ? "Its durability limit is not known, so it can only be viewed."
        : Kind == OwnedKind.Weapon ? "This weapon does not wear, so there is nothing to change."
        : Limit is null ? "Its stack limit is not known, so it can only be viewed."
        : Limit > 1 ? "Its quantity could not be understood, so it can only be viewed."
        : "This does not stack, so there is no quantity to change.";

    private static string Number(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    private static string Whole(float? value) => value is { } v ? Number((int)v) : "?";
}
