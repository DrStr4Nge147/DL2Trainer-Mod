using System.Runtime.InteropServices;
using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>The part of the stand-in game that removes items: its inventory menu and the player's inventory.</summary>
internal sealed unsafe partial class FakeGame
{
    public enum Removes { Normally, Nothing, TooMuch }
    public static Removes Behaviour;
    public static readonly List<(ulong Item, int Amount, uint Reason, ulong Group)> RemoveCalls = [];
    public static int MenuMessages, BadMessages;
    private static ulong self;
    private static readonly System.Threading.Lock Gate = new();

    public void AddRemoval()
    {
        (Behaviour, MenuMessages, BadMessages, self) = (Removes.Normally, 0, 0, Self);
        RemoveCalls.Clear();
        At<ulong>(Self + Layout.Inventory) = Dll + Layout.InventoryType;
        At<ulong>(Dll + Layout.InventoryType + 0x80) = Dll + Layout.RemoveOwned;
        At<byte>(Self + Layout.Inventory + Layout.HearsRemovals) = 1;
        Stub(Dll + Layout.RemoveOwned, (delegate* unmanaged<ulong, ulong, int, uint, ulong, int>)&OnRemove);
        Stub(Dll + Layout.MenuHandler, (delegate* unmanaged<ulong, ulong, ulong, ulong, ulong>)&OnMessage);
        Cave.MenuMessage.Original.CopyTo(new Span<byte>((void*)(Dll + Cave.MenuMessage.Offset), 16));
        Cave.MenuMessage.Context.CopyTo(new Span<byte>((void*)(Dll + Cave.MenuMessage.Offset + 5), 16));
        foreach (var set in Layout.SlotSets)
        {
            At<int>(Self + set + 0x0C) = 4; At<ulong>(Self + set + 0x10) = New(8 * 0x20); At<int>(Self + set + 0x18) = 8;
            At<int>(Self + set + 0x48) = 3; At<int>(Self + set + 0x50) = -1;
        }
    }

    /// <summary>Puts an item into a place of the item grid, or takes it out.</summary>
    public void Assign(ulong set, int index, ulong item, bool on, ulong column = 8)
    {
        At<ulong>(At<ulong>(Self + set + 0x10) + (ulong)index * 0x20 + column) = on ? item : 0;
        At<byte>(item + 0x1B0) = on ? (byte)4 : (byte)0;
    }

    /// <summary>One message of the inventory menu.</summary>
    public void Message()
    {
        if (((delegate* unmanaged<ulong, ulong, ulong, ulong, ulong>)(Dll + Cave.MenuMessage.Offset))(11, 22, 33, 44) != 55) throw new Exception("The menu handler did not run.");
    }

    public bool MenuClean => new Span<byte>((void*)(Dll + Cave.MenuMessage.Offset), 5).SequenceEqual(Cave.MenuMessage.Original);

    [UnmanagedCallersOnly]
    private static ulong OnMessage(ulong a, ulong b, ulong c, ulong d)
    {
        Interlocked.Increment(ref MenuMessages);
        if ((a, b, c, d) != (11, 22, 33, 44)) Interlocked.Increment(ref BadMessages);
        return 55;
    }

    [UnmanagedCallersOnly]
    private static int OnRemove(ulong inventory, ulong item, int amount, uint reason, ulong group)
    {
        lock (Gate)
        {
            RemoveCalls.Add((item, amount, reason, group));
            if (inventory != self + Layout.Inventory || Behaviour == Removes.Nothing) return 0;
            var box = At<ulong>(self + Layout.Backpack + 8 * group);
            var main = At<ulong>(box + 0x58);
            foreach (var list in new[] { At<ulong>(main + 0x40), At<ulong>(main + 0x48), At<ulong>(box + 0x60) })
            {
                var raw = At<ulong>(list + 0x38);
                var (data, tag) = (raw & Core.MemoryExtensions.PointerMask, (int)(raw >> 56));
                var count = tag != 0 ? tag - 1 : At<int>(list + 0x40);
                for (var i = 0; i < count; i++)
                {
                    if ((At<ulong>(data + (ulong)i * 8) & Core.MemoryExtensions.PointerMask) != item) continue;
                    var had = At<int>(item + 0x10);
                    var gone = Behaviour == Removes.TooMuch ? Math.Min(2, count - i) : 1;
                    for (var j = i; j < count - gone; j++) At<ulong>(data + (ulong)j * 8) = At<ulong>(data + (ulong)(j + gone) * 8);
                    if (tag != 0) At<ulong>(list + 0x38) = data | (ulong)(count - gone + 1) << 56; else At<int>(list + 0x40) = count - gone;
                    At<ulong>(item) = 1; // freed
                    return had;
                }
            }
            return 0;
        }
    }
}
