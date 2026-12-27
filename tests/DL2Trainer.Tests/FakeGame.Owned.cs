using System.Text;
using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>The part of the stand-in game that holds what the player has.</summary>
internal sealed unsafe partial class FakeGame
{
    // Classes of definitions: a weapon, something that stacks, and one that answers in ways of its own.
    private const ulong WeaponClass = 0x2757B78, StackClass = 0x2756570, OddClass = 0x275D490;
    public ulong Self, Bonus;
    private ulong nextName = 0x3700000, serial = 1000;

    /// <summary>Gives a function table the type information of a class.</summary>
    private ulong Class(ulong table, string name)
    {
        var (info, type) = (Dll + nextName, nextName + 0x40);
        nextName += 0x100;
        At<uint>(info) = 1; At<uint>(info + 12) = (uint)type;
        Encoding.Latin1.GetBytes($".?AV{name}@@").CopyTo(new Span<byte>((void*)(Dll + type + 16), 64));
        At<ulong>(table - 8) = info;
        return table;
    }

    /// <summary>The player with an empty backpack and storage, in the form the item page reads.</summary>
    public void AddOwned()
    {
        Variable(0x3348, VarKind.Bool, 0);
        Self = New(0x4000);
        At<ulong>(Self) = Class(Dll + 0x3701000 + 0x10000, "PlayerDI_PH");
        At<ulong>(Dll + Layout.Owner) = Self;
        foreach (var offset in new[] { Layout.Backpack, Layout.OwnedStorage })
        {
            var group = New(0xA8);
            At<ulong>(group) = Dll + Layout.ContainerType;
            At<ulong>(Self + offset) = group;
            foreach (var (type, list) in new[] { (1, Layout.AmmoListType), (3, Layout.LooseListType), (5, Layout.ItemsListType), (6, Layout.SpecialListType), (8, Layout.TokenListType) })
                At<ulong>(group + 0x38 + 8 * (ulong)type) = OwnedList(list);
            var main = New(0x60);
            At<ulong>(main) = Dll + Layout.MainListsType;
            foreach (var inner in new ulong[] { 0x40, 0x48, 0x50 }) At<ulong>(main + inner) = OwnedList(Layout.PlainListType);
            At<ulong>(group + 0x58) = main;
        }
        foreach (var type in new[] { WeaponClass, StackClass })
        {
            At<ulong>(Dll + type + 0x818) = Dll + Layout.StackLimit;
            At<ulong>(Dll + type + 0x1240) = Dll + Layout.ItemLevel;
            At<ulong>(Dll + type + 0x278) = Dll + Layout.QualitySource;
            At<ulong>(Dll + type + 0x268) = Dll + Layout.FixedQuality;
        }
        At<ulong>(Dll + WeaponClass + 0xEC0) = Dll + Layout.BaseDurability;

        // Durability by quality: a root with two children, one of which has a child.
        ulong Node(int quality, float bonus) { var n = New(0x20) + 8; At<int>(n - 8) = quality; At<float>(n - 4) = bonus; return n; }
        Bonus = At<ulong>(At<ulong>(Dll + Layout.Core) + Layout.Registry);
        // The registry of the other tests is smaller than this tree's place in it.
        var manager = New(0x260);
        new Span<byte>((void*)Bonus, 0x40).CopyTo(new Span<byte>((void*)manager, 0x40));
        At<ulong>(At<ulong>(Dll + Layout.Core) + Layout.Registry) = Bonus = manager;
        var (root, low, high, last) = (Node(3, 150), Node(0, 20), Node(6, 250), Node(4, 210));
        At<ulong>(root) = low; At<ulong>(root + 0x10) = high; At<ulong>(high) = last;
        At<ulong>(manager + 0x240) = root; At<uint>(manager + 0x248) = 4;
    }

    private ulong OwnedList(ulong type) { var list = New(0x68); At<ulong>(list) = Dll + type; return list; }

    /// <summary>Address of the list of a kind of item.</summary>
    public ulong ListOf(OwnedPlace place, OwnedKind kind)
    {
        var group = At<ulong>(Self + (place == OwnedPlace.Backpack ? Layout.Backpack : Layout.OwnedStorage));
        ulong Inner(ulong at) => At<ulong>(At<ulong>(group + 0x58) + at);
        return kind switch
        {
            OwnedKind.Weapon => Inner(0x50), OwnedKind.Throwable => Inner(0x48), OwnedKind.Consumable => Inner(0x40),
            _ => At<ulong>(group + 0x38 + 8 * (kind switch { OwnedKind.Ammo => 1u, OwnedKind.Quest => 3, OwnedKind.Material => 5, OwnedKind.Gear => 6, _ => 8 })),
        };
    }

    /// <summary>Replaces the contents of a list, in the short or the long form.</summary>
    public void Put(ulong list, bool shortForm, params ulong[] items)
    {
        var data = New(Math.Max(1, items.Length) * 8);
        for (var i = 0; i < items.Length; i++) At<ulong>(data + (ulong)i * 8) = items[i];
        At<ulong>(list + 0x38) = shortForm ? data | (ulong)(items.Length + 1) << 56 : data;
        At<uint>(list + 0x40) = shortForm ? 0xDEAD : (uint)items.Length;
    }

    public ulong StackDefinition(string code, int limit, int quality, bool odd = false)
    {
        var d = Definition(code, 0, null, odd ? OddClass : StackClass);
        At<int>(d + 0x194) = limit;
        At<uint>(d + 0x84) = 0xFu << 24 | (uint)(quality & 15) << 20 | 5 << 8;
        At<byte>(d + 0x1AC) = 4; // may be dropped
        return d;
    }

    public ulong WeaponDefinition(string code, float durability, byte level)
    {
        var d = New(0x3C0);
        At<ulong>(d) = Dll + WeaponClass; At<ulong>(d + 8) = Text(code) | 1UL << 61;
        At<int>(d + 0x194) = 1; At<byte>(d + 0x80) = level; At<float>(d + 0x2AC) = durability;
        return d;
    }

    public ulong OwnedThing(ulong definition, int count, float durability = -1, uint seed = 0, ulong modification = 0)
    {
        var item = New(0x1D0);
        At<ulong>(item) = Dll + Layout.ItemType; At<int>(item + 0x10) = count; At<ulong>(item + 0x40) = Dll + Layout.DescriptionType;
        At<ulong>(item + 0x48) = definition; At<uint>(item + 0x50) = seed; At<ulong>(item + 0x80) = modification;
        At<float>(item + 0xF8) = durability; At<ulong>(item + 0x1A8) = ++serial;
        return item;
    }

    public ulong Modification(float times, float plus)
    {
        var m = New(0x480);
        At<ulong>(m) = Class(Dll + 0x3701000 + 0x20000, "ItemDescWeaponModification");
        At<float>(m + 0x478) = times; At<float>(m + 0x47C) = plus;
        return m;
    }
}

/// <summary>Memory that can fail or be watched at chosen places.</summary>
internal sealed class Unreliable(IMemory inner) : IMemory
{
    public Func<ulong, int, bool> NoRead = (_, _) => false;
    public bool NoWrite, IgnoreWrite;
    public Action<ulong>? BeforeRead;
    public readonly List<(ulong At, int Size)> Writes = [];

    public bool Read(ulong address, Span<byte> buffer)
    {
        BeforeRead?.Invoke(address);
        return !NoRead(address, buffer.Length) && inner.Read(address, buffer);
    }
    public bool Write(ulong address, ReadOnlySpan<byte> data)
    {
        if (NoWrite) return false;
        Writes.Add((address, data.Length));
        return IgnoreWrite || inner.Write(address, data);
    }
    public bool WriteProtected(ulong address, ReadOnlySpan<byte> data) => throw new InvalidOperationException("Items are not code.");
    public ulong Allocate(ulong near, int size) => throw new InvalidOperationException("Items need no memory of their own.");
}
