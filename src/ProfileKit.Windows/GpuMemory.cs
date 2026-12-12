using System.Diagnostics;
using System.Runtime.InteropServices;
using ProfileKit.Core.Agent;

namespace ProfileKit.Windows;

/// <summary>
/// Liest den Grafikspeicher der größten Grafikkarte: Größe und Name über DXGI, Belegung insgesamt und je Prozess
/// über die Leistungsindikatoren „GPU Adapter Memory“ und „GPU Process Memory“ (dieselben wie im Task-Manager).
/// Nur lesend; schlägt etwas fehl, liefert <see cref="Read"/> null.
/// </summary>
public static class GpuMemory
{
    public static VramReport? Read()
    {
        try
        {
            if (LargestAdapter() is not { } adapter) return null;
            var luid = $"luid_0x{adapter.LuidHigh:X8}_0x{adapter.LuidLow:X8}_";

            var used = ReadCounter(@"\GPU Adapter Memory(*)\Dedicated Usage")
                .Where(c => c.Instance.StartsWith(luid, StringComparison.OrdinalIgnoreCase))
                .Sum(c => c.Value);

            var perProcess = new Dictionary<int, long>();
            foreach (var (instance, value) in ReadCounter(@"\GPU Process Memory(*)\Dedicated Usage"))
            {
                // pid_1234_luid_0x00000000_0x0000F1A2_phys_0
                if (!instance.StartsWith("pid_", StringComparison.OrdinalIgnoreCase) || !instance.Contains(luid, StringComparison.OrdinalIgnoreCase)) continue;
                var end = instance.IndexOf('_', 4);
                if (end < 0 || !int.TryParse(instance.AsSpan(4, end - 4), out var pid)) continue;
                perProcess[pid] = perProcess.GetValueOrDefault(pid) + value;
            }

            var processes = perProcess.Where(p => p.Value > 0)
                .Select(p => new GpuProcessMemory(p.Key, ProcessName(p.Key), p.Value))
                .OrderByDescending(p => p.DedicatedBytes)
                .ToList();
            return new VramReport(adapter.Name, adapter.DedicatedBytes, used, processes);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or COMException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string ProcessName(int pid)
    {
        try
        {
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return "pid " + pid;
        }
    }

    // ------------------------------------------------------------------ DXGI

    private sealed record Adapter(string Name, long DedicatedBytes, uint LuidLow, int LuidHigh);

    private static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public nuint DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow;
        public int LuidHigh;
        public uint Flags;
    }

    [DllImport("dxgi.dll")]
    private static extern int CreateDXGIFactory1(in Guid riid, out nint factory);

    /// <summary>Hardware-Grafikkarte mit dem meisten eigenen Speicher (Software-Adapter wie „Microsoft Basic Render“ ausgenommen).</summary>
    private static unsafe Adapter? LargestAdapter()
    {
        if (CreateDXGIFactory1(IidFactory1, out var factory) < 0 || factory == 0) return null;
        Adapter? best = null;
        try
        {
            var vtbl = *(nint**)factory;
            // IDXGIFactory1::EnumAdapters1 ist Eintrag 12 (IUnknown 3 + IDXGIObject 4 + IDXGIFactory 5)
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)vtbl[12];
            for (uint i = 0; ; i++)
            {
                nint adapter;
                if (enumAdapters1(factory, i, &adapter) < 0 || adapter == 0) break;   // DXGI_ERROR_NOT_FOUND = Ende
                try
                {
                    var avtbl = *(nint**)adapter;
                    // IDXGIAdapter1::GetDesc1 ist Eintrag 10 (IUnknown 3 + IDXGIObject 4 + IDXGIAdapter 3)
                    var getDesc1 = (delegate* unmanaged[Stdcall]<nint, nint, int>)avtbl[10];
                    var size = Marshal.SizeOf<DxgiAdapterDesc1>();
                    var buffer = Marshal.AllocHGlobal(size);
                    try
                    {
                        if (getDesc1(adapter, buffer) < 0) continue;
                        var desc = Marshal.PtrToStructure<DxgiAdapterDesc1>(buffer);
                        const uint software = 2;   // DXGI_ADAPTER_FLAG_SOFTWARE
                        if ((desc.Flags & software) != 0) continue;
                        var bytes = (long)desc.DedicatedVideoMemory;
                        if (best is null || bytes > best.DedicatedBytes)
                            best = new Adapter(desc.Description.Trim(), bytes, desc.LuidLow, desc.LuidHigh);
                    }
                    finally { Marshal.FreeHGlobal(buffer); }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return best is { DedicatedBytes: > 0 } ? best : null;
    }

    // ------------------------------------------------------------------- PDH

    private const uint PdhFmtLarge = 0x00000400;
    private const uint PdhMoreData = 0x800007D2;

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhOpenQueryW(string? dataSource, nint userData, out nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhAddEnglishCounterW(nint query, string path, nint userData, out nint counter);

    [DllImport("pdh.dll")]
    private static extern uint PdhCollectQueryData(nint query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern uint PdhGetFormattedCounterArrayW(nint counter, uint format, ref uint bufferSize, out uint itemCount, nint buffer);

    [DllImport("pdh.dll")]
    private static extern uint PdhCloseQuery(nint query);

    /// <summary>
    /// PDH_FMT_COUNTERVALUE_ITEM_W: Zeiger auf den Namen, dann PDH_FMT_COUNTERVALUE (CStatus, Ausrichtung, 8-Byte-Wert).
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct PdhItem
    {
        public nint Name;
        public uint Status;
        public uint Padding;
        public long Value;
    }

    /// <summary>Alle Instanzen eines Zählers mit Wert; leer, wenn es den Zähler nicht gibt.</summary>
    private static List<(string Instance, long Value)> ReadCounter(string path)
    {
        var result = new List<(string, long)>();
        if (PdhOpenQueryW(null, 0, out var query) != 0) return result;
        try
        {
            if (PdhAddEnglishCounterW(query, path, 0, out var counter) != 0) return result;
            if (PdhCollectQueryData(query) != 0) return result;
            uint size = 0;
            var status = PdhGetFormattedCounterArrayW(counter, PdhFmtLarge, ref size, out _, 0);
            if (status != PdhMoreData || size == 0) return result;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(counter, PdhFmtLarge, ref size, out var count, buffer) != 0) return result;
                var itemSize = Marshal.SizeOf<PdhItem>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<PdhItem>(buffer + i * itemSize);
                    if (item.Status > 1) continue;   // PDH_CSTATUS_VALID_DATA = 0, PDH_CSTATUS_NEW_DATA = 1
                    result.Add((Marshal.PtrToStringUni(item.Name) ?? "", item.Value));
                }
            }
            finally { Marshal.FreeHGlobal(buffer); }
        }
        finally { PdhCloseQuery(query); }
        return result;
    }
}
