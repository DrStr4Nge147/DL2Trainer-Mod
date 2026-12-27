namespace DL2Trainer.Core;

/// <summary>
/// One entry of the game's catalog. <paramref name="Address"/> is the pointer as the game stores it.
/// </summary>
public sealed record PackDefinition(ulong Address, int Index, string Code, string Title)
{
    /// <summary>What kind of thing it is. Only the entries of <see cref="Pack.Addable"/> say.</summary>
    public string? Type { get; init; }
    /// <summary>What tells it apart from others of the same name, such as "Upgrade 3"; empty if nothing. Only the entries of <see cref="Pack.Addable"/> say.</summary>
    public string Variant { get; init; } = "";
    /// <summary>The name with the variant.</summary>
    public string FullName => Variant.Length > 0 ? $"{Title} ({Variant})" : Title;
    /// <summary>What a screen reader calls a row of a list of entries.</summary>
    public string Spoken => Variant.Length > 0 ? $"{Title}, {Variant}" : Title;
    /// <summary>The second column of a list of entries: the type where known, otherwise the ID.</summary>
    public string Detail => Type ?? Code;
    /// <summary>The tooltip of the name: the ID where the list does not show it.</summary>
    public string Tip => Type is null ? Title : Code;
    /// <summary>A blueprint or craftplan, going by <see cref="Type"/>.</summary>
    public bool IsPlan => Type == PackTypeLabel.Blueprint;
}
