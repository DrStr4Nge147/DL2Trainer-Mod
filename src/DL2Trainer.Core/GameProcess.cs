using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DL2Trainer.Core;

/// <summary>An open handle to a running process, with only the rights the trainer needs.</summary>
public sealed partial class GameProcess : IMemory, IDisposable
{
    private const uint Access = 0x0008 | 0x0010 | 0x0020 | 0x1000 | 0x00100000; // VM operation, read, write, query limited, synchronize
    private const uint CommitReserve = 0x3000, ExecuteReadWrite = 0x40;
    private readonly nint handle;

    public int Id { get; }

    private GameProcess(int id, nint handle) => (Id, this.handle) = (id, handle);

    public static GameProcess Open(int id)
    {
        var h = OpenProcess(Access, false, id);
        if (h == 0)
        {
            throw new TrainerException(Marshal.GetLastPInvokeError() == 5
                ? "Windows denied access to the game. If the game runs as administrator, run this app as administrator too."
                : "The game could not be opened.");
        }
        return new GameProcess(id, h);
    }

    public bool HasExited => WaitForSingleObject(handle, 0) == 0;

    /// <summary>Base address of a loaded module, or 0 while it is not loaded.</summary>
    public ulong Module(string name) => Find(name, m => (ulong)m.BaseAddress);

    /// <summary>File a loaded module came from, or null while it is not loaded.</summary>
    public string? ModulePath(string name) => Find(name, m => m.FileName);

    private T? Find<T>(string name, Func<ProcessModule, T> get)
    {
        try
        {
            using var p = Process.GetProcessById(Id);
            foreach (ProcessModule m in p.Modules)
            {
                using (m)
                {
                    if (string.Equals(m.ModuleName, name, StringComparison.OrdinalIgnoreCase)) return get(m);
                }
            }
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or ArgumentException) { }
        return default;
    }

    public unsafe bool Read(ulong address, Span<byte> buffer)
    {
        fixed (byte* p = buffer) return ReadProcessMemory(handle, address, p, (nuint)buffer.Length, out var n) && n == (nuint)buffer.Length;
    }

    public unsafe bool Write(ulong address, ReadOnlySpan<byte> data)
    {
        fixed (byte* p = data) return WriteProcessMemory(handle, address, p, (nuint)data.Length, out var n) && n == (nuint)data.Length;
    }

    public bool WriteProtected(ulong address, ReadOnlySpan<byte> data)
    {
        if (!VirtualProtectEx(handle, address, (nuint)data.Length, ExecuteReadWrite, out var before)) return false;
        var ok = Write(address, data);
        VirtualProtectEx(handle, address, (nuint)data.Length, before, out _);
        FlushInstructionCache(handle, address, (nuint)data.Length);
        return ok;
    }

    public ulong Allocate(ulong near, int size)
    {
        const ulong step = 0x10000, reach = 0x70000000;
        var start = near & ~(step - 1);
        for (var distance = step; distance < reach; distance += step)
        {
            foreach (var at in new[] { start - distance, start + distance })
            {
                if (at is < step or > 0x7FFFFFFF0000) continue;
                var got = VirtualAllocEx(handle, at, (nuint)size, CommitReserve, ExecuteReadWrite);
                if (got != 0) return got;
            }
        }
        return 0;
    }

    public void Dispose() => CloseHandle(handle);

    [LibraryImport("kernel32", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool ReadProcessMemory(nint h, ulong at, byte* buffer, nuint size, out nuint done);
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool WriteProcessMemory(nint h, ulong at, byte* buffer, nuint size, out nuint done);
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool VirtualProtectEx(nint h, ulong at, nuint size, uint protect, out uint before);
    [LibraryImport("kernel32")]
    private static partial ulong VirtualAllocEx(nint h, ulong at, nuint size, uint type, uint protect);
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool FlushInstructionCache(nint h, ulong at, nuint size);
    [LibraryImport("kernel32")]
    private static partial uint WaitForSingleObject(nint h, uint wait);
    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint h);
}
