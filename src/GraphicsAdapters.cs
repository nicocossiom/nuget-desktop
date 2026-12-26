using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace NuGetDesktop;

internal static class GraphicsAdapters
{
    // Match Avalonia's DXGI descriptions. Adapter indices can change after reboot or undocking.
    internal static int Select(IReadOnlyList<PlatformGraphicsDeviceAdapterDescription> devices, string preferred)
    {
        for (int i = 0; i < devices.Count; i++)
            if (string.Equals(devices[i].Description, preferred, StringComparison.OrdinalIgnoreCase))
                return i;
        return 0;
    }

    [DllImport("dxgi.dll")]
    static extern int CreateDXGIFactory1(in Guid iid, out nint factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int EnumAdapters1(nint factory, uint index, out nint adapter);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int GetDesc1(nint adapter, out AdapterDescription description);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct AdapterDescription
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Name;
        public uint Vendor, Device, Subsystem, Revision;
        public nuint VideoMemory, SystemMemory, SharedMemory;
        public uint LuidLow, LuidHigh, Flags;
    }

    static T Method<T>(nint instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    internal static List<string> Names()
    {
        List<string> names = [];
        if (!OperatingSystem.IsWindows()) return names;
        try
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387"); // IDXGIFactory1
            if (CreateDXGIFactory1(iid, out var factory) < 0) return names;
            try
            {
                var next = Method<EnumAdapters1>(factory, 12);
                for (uint i = 0; next(factory, i, out var adapter) == 0; i++)
                {
                    try
                    {
                        var describe = Method<GetDesc1>(adapter, 10); // IDXGIAdapter1
                        if (describe(adapter, out var info) == 0 && (info.Flags & 2) == 0 &&
                            !string.IsNullOrWhiteSpace(info.Name) && !names.Contains(info.Name))
                            names.Add(info.Name);
                    }
                    finally { Marshal.Release(adapter); }
                }
            }
            finally { Marshal.Release(factory); }
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        return names;
    }
}
