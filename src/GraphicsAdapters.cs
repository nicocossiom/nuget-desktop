using System.Runtime.InteropServices;
using Avalonia.Platform;

namespace NuGetDesktop;

internal static class GraphicsAdapters
{
    // Mesa reads the process environment directly when it creates the GL context.
    [DllImport("libc", EntryPoint = "setenv")]
    static extern int SetEnvironment(string name, string value, int overwrite);

    internal static string? MesaDevice(string slot)
    {
        if (slot.Length != 12 || slot[4] != ':' || slot[7] != ':' || slot[10] != '.') return null;
        for (int i = 0; i < slot.Length; i++)
            if (i is not (4 or 7 or 10) && !char.IsAsciiHexDigit(slot[i])) return null;
        return "pci-" + slot.Replace(':', '_').Replace('.', '_');
    }

    static IEnumerable<(string Name, string Device)> LinuxDevices()
    {
        const string drm = "/sys/class/drm";
        if (!Directory.Exists(drm)) yield break;
        foreach (var node in Directory.EnumerateDirectories(drm, "renderD*"))
        {
            var file = Path.Combine(node, "device", "uevent");
            if (!File.Exists(file)) continue;
            var lines = File.ReadAllLines(file);
            var slot = lines.FirstOrDefault(l => l.StartsWith("PCI_SLOT_NAME="))?[14..];
            var driver = lines.FirstOrDefault(l => l.StartsWith("DRIVER="))?[7..];
            if (slot != null && driver is "amdgpu" or "radeon" or "i915" or "xe" or "nouveau" &&
                MesaDevice(slot) is { } device)
                yield return ($"{driver} · {slot}", device);
        }
    }

    internal static void PreferLinuxDevice(string name)
    {
        try
        {
            foreach (var device in LinuxDevices())
                if (device.Name == name) { SetEnvironment("DRI_PRIME", device.Device, 1); return; }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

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
        if (OperatingSystem.IsLinux())
        {
            try { names.AddRange(LinuxDevices().Select(d => d.Name)); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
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
