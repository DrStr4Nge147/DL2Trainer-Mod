using System.Globalization;

namespace DL2Trainer.Core;

/// <summary>The quantity of an item to add, as typed.</summary>
internal static class GiveQuantity
{
    public static string Rule => $"Quantity must be a whole number from 1 to {Trainer.MaxGive.ToString("N0", CultureInfo.InvariantCulture)}.";

    public static bool TryParse(string text, out int quantity) =>
        int.TryParse(text.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out quantity) && quantity >= 1 && quantity <= Trainer.MaxGive;
}

/// <summary>The quick "give me an item" box without any drawing: search, choose, give and close.</summary>
public sealed class QuickGive : Observable
{
    private const string HintText = "Items go to your backpack. For blueprints, start with bp, for example: bp medkit";
    private readonly Trainer trainer;
    private readonly Action<PackDefinition, int> give;
    private Pack? pack;
    private PackPicker? picker;
    private PackField quantity = null!;
    private string query = "", message = "";
    private bool isOpen, messageIsError;

    public QuickGive(Trainer trainer) : this(trainer, trainer.GiveItem) { }

    /// <param name="give">Adds an item; replaced by tests.</param>
    internal QuickGive(Trainer trainer, Action<PackDefinition, int> give)
    {
        (this.trainer, this.give) = (trainer, give);
        Reset();
    }

    /// <summary>The window should hide: the item is on its way, or the game is gone.</summary>
    public event Action? CloseRequested;

    public bool IsOpen => isOpen;
    public PackField Quantity => quantity;
    /// <summary>Why there is nothing to choose, or what went wrong. Empty otherwise.</summary>
    public string Message { get => message; private set => Set(ref message, value); }
    public bool MessageIsError { get => messageIsError; private set => Set(ref messageIsError, value); }
    /// <summary>What to know before typing. Empty once something is typed, and while there is a message.</summary>
    public string Hint => picker is not null && !Typed && message == "" ? HintText : "";
    /// <summary>Nothing until something is typed.</summary>
    public IReadOnlyList<PackDefinition> Results => Typed ? picker!.Results : [];
    public PackDefinition? Selected
    {
        get => Typed ? picker!.Selected : null;
        // The list reports no selection while its entries are replaced.
        set
        {
            if (!Typed || value is null || ReferenceEquals(value, picker!.Selected)) return;
            picker.Selected = value;
            OnChanged(nameof(Selected));
        }
    }

    public string Query
    {
        get => query;
        set
        {
            if (!Set(ref query, value)) return;
            if (picker is not null)
            {
                picker.Query = value;
                Say(Typed && picker.Results.Count == 0 ? picker.CountText : "", false);
            }
            OnChanged(nameof(Results));
            OnChanged(nameof(Selected));
        }
    }

    private bool Typed => picker is not null && !string.IsNullOrWhiteSpace(query);

    /// <summary>Starts afresh. It opens even when nothing can be added, and says why.</summary>
    public void Open()
    {
        Reset();
        isOpen = true;
        pack = trainer.Pack;
        if (pack is null) { Say("Start Dying Light 2 first.", true); return; }
        try
        {
            if (!trainer.Ready || !pack.Refresh() || pack.Catalog.Count == 0) { Say("Load your save first.", true); return; }
            picker = new PackPicker(pack.Addable(), d => give(d, int.Parse(quantity.Value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture)), PickerPlans.Hidden);
            OnChanged(nameof(Hint));
        }
        catch (TrainerException e) { Say(e.Message, true); }
    }

    public void Close() => isOpen = false;

    /// <summary>Call a few times a second while open.</summary>
    public void Watch()
    {
        if (isOpen && pack is not null && !ReferenceEquals(trainer.Pack, pack)) Leave();
    }

    public void Move(int way)
    {
        if (!Typed) return;
        picker!.Move(way);
        OnChanged(nameof(Selected));
    }

    /// <summary>Adds the selected item. <see cref="Trainer.Given"/> reports the result later.</summary>
    public void Give()
    {
        if (!isOpen || Selected is null) return;
        if (!GiveQuantity.TryParse(quantity.Value, out _))
        {
            quantity.IsInvalid = true;
            Say(GiveQuantity.Rule, true);
            return;
        }
        try { picker!.Choose(); }
        catch (TrainerException e) { Say(e.Message, true); return; }
        Leave();
    }

    private void Leave()
    {
        Close();
        CloseRequested?.Invoke();
    }

    private void Reset()
    {
        (pack, picker, query) = (null, null, "");
        quantity = new PackField("1");
        // A new number makes an old complaint about it stale.
        quantity.Changed += () => { if (picker is not null && Selected is not null) Say("", false); };
        Say("", false);
        OnChanged(nameof(Query));
        OnChanged(nameof(Quantity));
        OnChanged(nameof(Results));
        OnChanged(nameof(Selected));
    }

    private void Say(string text, bool error)
    {
        (MessageIsError, Message) = (error, text);
        OnChanged(nameof(Hint));
    }
}
