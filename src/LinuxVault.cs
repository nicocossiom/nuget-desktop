using System.Runtime.InteropServices;

namespace NuGetDesktop;

// libsecret talks to the desktop's Secret Service over the user's session bus.
internal static class LinuxVault
{
    const string Secret = "libsecret-1.so.0", Glib = "libglib-2.0.so.0";
    static readonly Lazy<nint> Library = new(() => NativeLibrary.Load(Glib));
    static T WithKey<T>(string target, Func<nint, T> action)
    {
        var table = g_hash_table_new(NativeLibrary.GetExport(Library.Value, "g_str_hash"), NativeLibrary.GetExport(Library.Value, "g_str_equal"));
        var key = Marshal.StringToCoTaskMemUTF8("nuget-desktop");
        var value = Marshal.StringToCoTaskMemUTF8(target);
        try
        {
            g_hash_table_insert(table, key, value);
            return action(table);
        }
        finally
        {
            g_hash_table_unref(table);
            Marshal.FreeCoTaskMem(value);
            Marshal.FreeCoTaskMem(key);
        }
    }

    public static bool Store(string target, string json) => WithKey(target, attrs =>
        secret_password_storev_sync(0, attrs, 0, "NuGet Desktop", json, 0, 0) != 0);

    public static string? Read(string target) => WithKey(target, attrs =>
    {
        var ptr = secret_password_lookupv_sync(0, attrs, 0, 0);
        if (ptr == 0) return null;
        try { return Marshal.PtrToStringUTF8(ptr); }
        finally { secret_password_free(ptr); }
    });

    public static bool Forget(string target) => WithKey(target, attrs =>
    {
        // Clear only reports unlocked items. Verify absence before reporting success.
        secret_password_clearv_sync(0, attrs, 0, out var error);
        if (error != 0) { g_error_free(error); return false; }
        var ptr = secret_password_lookupv_sync(0, attrs, 0, out error);
        if (ptr != 0) secret_password_free(ptr);
        if (error != 0) g_error_free(error);
        return ptr == 0 && error == 0;
    });

    [DllImport(Glib)] static extern nint g_hash_table_new(nint hash, nint equal);
    [DllImport(Glib)] static extern int g_hash_table_insert(nint table, nint key, nint value);
    [DllImport(Glib)] static extern void g_hash_table_unref(nint table);
    [DllImport(Glib)] static extern void g_error_free(nint error);
    [DllImport(Secret)] static extern int secret_password_storev_sync(nint schema, nint attrs, nint collection, string label, string password, nint cancel, nint error);
    [DllImport(Secret)] static extern nint secret_password_lookupv_sync(nint schema, nint attrs, nint cancel, nint error);
    [DllImport(Secret)] static extern nint secret_password_lookupv_sync(nint schema, nint attrs, nint cancel, out nint error);
    [DllImport(Secret)] static extern int secret_password_clearv_sync(nint schema, nint attrs, nint cancel, out nint error);
    [DllImport(Secret)] static extern void secret_password_free(nint password);
}
