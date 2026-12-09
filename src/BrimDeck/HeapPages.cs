using System.Runtime.InteropServices;

namespace BrimDeck;

// Takes the pages of the process heap and of the managed heap out of the working set, the figure Task Manager shows, every
// HeapPagesEvery while every panel is collapsed and the settings are closed (App.Memory.cs). While the row is collapsed the render
// thread, the system's components and the collector allocate and free several MB a second; the heaps spread that over everything
// they have committed, so pages given back (a release) were in the working set again within minutes, and the figure rose to
// 120-180 MB with nothing opened (2026-12-08). VirtualUnlock on pages that are not locked only takes them out of the working set:
// their contents stay, a page used again comes back from memory in microseconds, and no heap is locked. A page used all the time
// is back at once; one used now and then, or holding nothing, stays out. Measured against the build before, alternating, four
// minutes each: 134 and 120 MB on average became 75 and 58 MB, the processor time did not rise. The images and the graphics memory
// are not touched. Before a panel opens (the pointer comes near the row, a panel expands) the pages come back in one batch
// (Prefetch), so what the panel draws with does not fault them back one by one on its first frames.
internal static class HeapPages
{
    // The process heap's segments are the private allocations whose header carries the segment signature (0xFFEEFFEE at 0x10)
    // and names the process heap (0x28); a heap of another kind has none, and nothing of it is taken out. The managed heap is the
    // one private reservation of many GB (the collector's regions).
    internal static long Trim()
    {
        long taken = Visit(trim: true);
        Volatile.Write(ref _out, taken > 0);
        return taken;
    }

    // Whether pages were taken out since the last Prefetch: the pointer moving near the row asks on every move.
    internal static bool Out => Volatile.Read(ref _out);

    // Once after each Trim.
    internal static void Prefetch()
    {
        if (!Interlocked.Exchange(ref _out, false)) return;
        Visit(trim: false);
    }

    private static bool _out;

    private static HashSet<nint> AllHeaps()
    {
        var set = new HashSet<nint>();
        nint def = GetProcessHeap();
        if (def != 0) set.Add(def);
        uint count = GetProcessHeaps(0, null);
        if (count > 0 && count <= 256)
        {
            var heaps = new nint[count];
            uint read = GetProcessHeaps(count, heaps);
            for (uint i = 0; i < read && i < heaps.Length; i++)
                if (heaps[i] != 0) set.Add(heaps[i]);
        }
        return set;
    }

    internal static void CompactAllHeaps()
    {
        foreach (var heap in AllHeaps()) HeapCompact(heap, 0);
    }

    private static long Visit(bool trim)
    {
        var heaps = AllHeaps();
        var ranges = trim ? null : new List<MemoryRange>();
        long taken = 0;
        nint address = 0;
        var info = default(MemoryInfo);
        nint size = Marshal.SizeOf<MemoryInfo>();
        // The managed heap's reservation, found in a first pass.
        var managed = new HashSet<nint>();
        var reserved = new Dictionary<nint, long>();
        while (VirtualQuery(address, out info, size) != 0)
        {
            nint after = info.BaseAddress + info.RegionSize;
            if (info.Type == MemPrivate && info.State != MemFree)
            {
                reserved.TryGetValue(info.AllocationBase, out long sum);
                reserved[info.AllocationBase] = sum + info.RegionSize;
            }
            if (after <= address) break;
            address = after;
        }
        foreach (var (start, total) in reserved) if (total >= ManagedReservation) managed.Add(start);
        address = 0;
        nint segment = 0;
        bool ours = false;
        while (VirtualQuery(address, out info, size) != 0)
        {
            nint next = info.BaseAddress + info.RegionSize;
            if (info.Type == MemPrivate && info.State == MemCommit)
            {
                if (info.AllocationBase != segment)
                {
                    segment = info.AllocationBase;
                    ours = heaps.Contains(segment) || managed.Contains(segment)
                        || info.BaseAddress == segment && Readable(info.Protect) && info.RegionSize >= 0x30
                        && unchecked((uint)Marshal.ReadInt32(segment, 0x10)) == 0xFFEEFFEE && heaps.Contains(Marshal.ReadIntPtr(segment, 0x28));
                }
                if (ours && Readable(info.Protect))
                {
                    if (ranges is null) VirtualUnlock(info.BaseAddress, info.RegionSize);
                    else ranges.Add(new MemoryRange { Address = info.BaseAddress, Size = info.RegionSize });
                    taken += info.RegionSize;
                }
            }
            if (next <= address) break;
            address = next;
        }
        if (ranges is { Count: > 0 }) PrefetchVirtualMemory(GetCurrentProcess(), (nuint)ranges.Count, [.. ranges], 0);
        return taken;
    }

    private static bool Readable(uint protect) => (protect & 0x100) == 0 && (protect & 0x66) != 0;

    private const uint MemCommit = 0x1000, MemFree = 0x10000, MemPrivate = 0x20000;
    private const long ManagedReservation = 16L << 30;

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryInfo
    {
        public nint BaseAddress, AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public nint RegionSize;
        public uint State, Protect, Type;
    }

    [DllImport("kernel32.dll")] private static extern nint VirtualQuery(nint address, out MemoryInfo info, nint length);
    [DllImport("kernel32.dll")] private static extern bool VirtualUnlock(nint address, nint size);
    [DllImport("kernel32.dll")] private static extern nint GetProcessHeap();
    [DllImport("kernel32.dll")] private static extern uint GetProcessHeaps(uint count, [Out] nint[]? heaps);
    [DllImport("kernel32.dll")] private static extern nuint HeapCompact(nint heap, uint flags);
    [DllImport("kernel32.dll")] private static extern nint GetCurrentProcess();
    [StructLayout(LayoutKind.Sequential)] private struct MemoryRange { public nint Address, Size; }
    [DllImport("kernel32.dll")] private static extern bool PrefetchVirtualMemory(nint process, nuint count, MemoryRange[] ranges, uint flags);
}
