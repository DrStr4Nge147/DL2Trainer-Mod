using System.Globalization;

namespace DL2Trainer.Core;

/// <summary>Everything the game compares right before it removes a stack.</summary>
public sealed record RemovalTarget(OwnedPlace Place, ulong Player, ulong Group, ulong List, ulong Item, ulong Definition, ulong Serial, int Count, uint Seed);

/// <summary>
/// Deletes one stack for good. The game does it itself, inside its inventory menu, so a request waits until the
/// player opens that menu. It is dropped as soon as anything about it changes. Not thread-safe.
/// </summary>
internal sealed class Removal(Owned owned, Cave cave)
{
    /// <summary>Ticks of 50 ms a request waits for the menu.</summary>
    public const int Patience = 1200;
    private const int CheckTicks = 5, ReadAttempts = 20;
    private uint number;
    private int waited, attempts;
    private IReadOnlyList<OwnedItem> before = [];

    /// <summary>The item that waits to be deleted, or null.</summary>
    public OwnedItem? Pending { get; private set; }

    public void Start(OwnedItem item)
    {
        if (Pending is not null) throw new TrainerException("Another item is still waiting to be deleted.");
        var target = owned.Target(item);
        before = owned.Everything();
        (waited, attempts) = (0, 0);
        number = cave.Remove(target);
        Pending = item;
    }

    /// <summary>Withdraws the request. Returns false if the game has already started on it.</summary>
    public bool Cancel()
    {
        if (Pending is null) return true;
        if (!cave.CancelRemoval(number)) return false;
        Pending = null;
        return true;
    }

    /// <summary>Lets go of a request whose game or save is gone.</summary>
    public void Forget()
    {
        if (Pending is null) return;
        cave.CancelRemoval(number);
        cave.EndRemoval();
        Pending = null;
    }

    /// <summary>One step. Returns what to tell the user once it is over, and whether that is a problem.</summary>
    public (string Text, bool Error)? Tick()
    {
        if (Pending is not { } item) return null;
        if (cave.RemovalResult(number) is var (outcome, amount)) return Finish(item, outcome, amount);
        if (!cave.RemovalWaits(number))
        {
            // The game is at it right now. That takes no time at all, so something is wrong if it lasts.
            return ++attempts < ReadAttempts ? null : End("The game did not say whether it deleted the item. Look at your items before you save.", true);
        }
        attempts = 0;
        if (++waited >= Patience) return Stop("Nothing was deleted, because the inventory was not opened in time.");
        cave.KeepRemoval();
        if (waited % CheckTicks != 0) return null;
        try
        {
            owned.Target(item);
            var now = owned.Everything();
            // Only a list from before the removal can be compared with later.
            if (cave.RemovalWaits(number)) before = now;
        }
        catch (TrainerException e) { return Stop($"Nothing was deleted. {e.Message}"); }
        return null;
    }

    // If the game was faster, its answer comes with the next step.
    private (string, bool)? Stop(string text) => Cancel() ? (text, true) : null;

    private (string, bool) End(string text, bool error)
    {
        cave.EndRemoval();
        Pending = null;
        return (text, error);
    }

    private (string, bool)? Finish(OwnedItem item, uint outcome, int amount)
    {
        if (outcome != 0)
        {
            return End("Nothing was deleted. " + outcome switch
            {
                1 => "The request was too old.",
                2 => "The save changed.",
                3 => "The game was busy with this list. Try again.",
                4 => "The item is no longer there.",
                _ => "The game changed this item in the meantime.",
            }, true);
        }
        IReadOnlyList<OwnedItem> after;
        try { after = owned.Everything(); }
        catch (TrainerException)
        {
            return ++attempts < ReadAttempts ? null : End($"It could not be confirmed that {item.FullName} was deleted. Look at your items before you save.", true);
        }
        var gone = !after.Any(i => i.Serial == item.Serial && i.Code == item.Code);
        static IEnumerable<(OwnedPlace, OwnedKind, ulong, ulong, string, int)> Rows(IEnumerable<OwnedItem> items) =>
            items.Select(i => (i.Place, i.Kind, i.Address, i.Serial, i.Code, i.Count));
        var alone = Rows(after).SequenceEqual(Rows(before.Where(i => !i.IsSame(item))));
        if (!gone) return End($"The game did not delete {item.FullName}. It is still there.", true);
        if (!alone || amount != item.Count) return End($"{item.FullName} is gone, but something else changed at the same time. Look at your items before you save.", true);
        return End($"Deleted {item.Count.ToString("N0", CultureInfo.InvariantCulture)} {item.FullName} from the {item.PlaceText}.", false);
    }
}
