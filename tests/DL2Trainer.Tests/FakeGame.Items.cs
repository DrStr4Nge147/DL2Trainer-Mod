using System.Runtime.InteropServices;
using DL2Trainer.Core;

namespace DL2Trainer.Tests;

/// <summary>The part of the stand-in game that builds items and adds them to the backpack.</summary>
internal sealed unsafe partial class FakeGame
{
    private const int LoadedCategory = 0x17;

    // How the game behaves, and what the native code did with it.
    public static bool FillFails, Invalid, Temporary, Raised;
    public static int Room, Inits, Frees, Sets, BadCalls;
    public static readonly List<(ulong Definition, int Count)> Added = [];
    private static readonly HashSet<ulong> Descriptions = [];

    private void AddItemFunctions()
    {
        (FillFails, Invalid, Temporary, Room, Inits, Frees, Sets, BadCalls) = (false, false, false, int.MaxValue, 0, 0, 0, 0);
        Added.Clear();
        Descriptions.Clear();
        Stub(Dll + Layout.DescriptorInit, (delegate* unmanaged<ulong, void>)&OnInit);
        Stub(Dll + Layout.DescriptorFill, (delegate* unmanaged<ulong, ulong, ulong, ulong, ulong, ulong, ulong, byte>)&OnFill);
        Stub(Dll + Layout.DescriptorValid, (delegate* unmanaged<ulong, byte>)&OnValid);
        Stub(Dll + Layout.SetCount, (delegate* unmanaged<ulong, int, void>)&OnSetCount);
        Stub(Dll + Layout.DescriptorFree, (delegate* unmanaged<ulong, void>)&OnFree);
        Stub(Dll + Layout.IsLoadedAmmo, (delegate* unmanaged<int, byte>)&OnLoaded);
        foreach (var (type, name) in Pack.AddableClasses)
        {
            At<ulong>(Dll + type + 0x2A8) = (ulong)(delegate* unmanaged<ulong, int>)&OnCategory;
            At<ulong>(Dll + type + 0x818) = (ulong)(delegate* unmanaged<ulong, int>)&OnStack;
            At<ulong>(Dll + type + 0x848) = Dll + (name is "Token" or "Blueprint" ? 0x21A450 : Layout.NamedLookup);
        }
        var inventory = New(0xE8);
        At<ulong>(inventory + 0x68) = (ulong)(delegate* unmanaged<ulong, ulong, uint, uint, ulong, ulong, ulong, ulong>)&OnAdd;
        At<ulong>(inventory + 0xE0) = (ulong)(delegate* unmanaged<ulong, uint>)&OnUsesTemporary;
        At<ulong>(Player + 0x468) = inventory;
    }

    /// <summary>Sets what a definition tells the game about itself.</summary>
    public ulong Kind(ulong definition, int stack, bool loaded = false)
    {
        At<int>(definition + 0x100) = loaded ? LoadedCategory : 1;
        At<int>(definition + 0x104) = stack;
        return definition;
    }

    // A description here holds the definition at 0 and the count at 8.
    [UnmanagedCallersOnly]
    private static void OnInit(ulong description)
    {
        if ((description & 15) != 0 || !Descriptions.Add(description)) BadCalls++;
        new Span<byte>((void*)description, 0x190).Clear();
        At<int>(description + 8) = 1;
        Inits++;
    }

    [UnmanagedCallersOnly]
    private static byte OnFill(ulong unused, ulong definition, ulong description, ulong zero, ulong none, ulong seed, ulong quality)
    {
        if (unused != 0 || zero != 0 || none != 0 || (uint)seed != 0 || (int)quality != -1 || !Descriptions.Contains(description)) BadCalls++;
        At<ulong>(description) = definition;
        return (byte)(FillFails ? 0 : 1);
    }

    [UnmanagedCallersOnly]
    private static byte OnValid(ulong description) => (byte)(!Invalid && Descriptions.Contains(description) ? 1 : 0);

    [UnmanagedCallersOnly]
    private static void OnSetCount(ulong description, int count) { At<int>(description + 8) = count; Sets++; }

    [UnmanagedCallersOnly]
    private static void OnFree(ulong description)
    {
        if (!Descriptions.Remove(description)) BadCalls++;
        Frees++;
    }

    [UnmanagedCallersOnly]
    private static byte OnLoaded(int category) => (byte)(category == LoadedCategory ? 1 : 0);

    [UnmanagedCallersOnly]
    private static int OnCategory(ulong definition) => At<int>(definition + 0x100);

    [UnmanagedCallersOnly]
    private static int OnStack(ulong definition) => At<int>(definition + 0x104);

    // The game answers in the lowest byte only, so the rest is not zero here.
    [UnmanagedCallersOnly]
    private static uint OnUsesTemporary(ulong inventory)
    {
        if (inventory != currentPlayer + 0x468) BadCalls++;
        return 0xABCDEF00 | (Temporary ? 1u : 0u);
    }

    [UnmanagedCallersOnly]
    private static ulong OnAdd(ulong inventory, ulong description, uint reason, uint flag, ulong none, ulong place, ulong last)
    {
        if (inventory != currentPlayer + 0x468 || reason != 0 || flag != 0 || (uint)none != 0 || (uint)place != (Temporary ? 3u : 0u) || last != 0 || !Descriptions.Contains(description)) BadCalls++;
        Raised = Limited.All(l => l != 0 && At<int>(l + 0x48) == 500);
        if (Room <= 0) return 0;
        Room--;
        Added.Add((At<ulong>(description), At<int>(description + 8)));
        return 1;
    }
}

/// <summary>
/// Shows the game's own first bytes where the fake has its stand-in functions, which start differently.
/// </summary>
internal sealed class Disguise : IMemory
{
    private readonly IMemory inner;
    public readonly Dictionary<ulong, byte[]> Shown = [];

    public Disguise(FakeGame game)
    {
        inner = game.Memory;
        foreach (var (offset, start) in Cave.GiveFunctions.Concat(Cave.RemoveFunctions)) Shown[game.Dll + offset] = start;
    }

    public bool Read(ulong address, Span<byte> buffer)
    {
        if (!Shown.TryGetValue(address, out var bytes) || bytes.Length != buffer.Length) return inner.Read(address, buffer);
        bytes.CopyTo(buffer);
        return true;
    }
    public bool Write(ulong address, ReadOnlySpan<byte> data) => inner.Write(address, data);
    public bool WriteProtected(ulong address, ReadOnlySpan<byte> data) => inner.WriteProtected(address, data);
    public ulong Allocate(ulong near, int size) => inner.Allocate(near, size);
}
