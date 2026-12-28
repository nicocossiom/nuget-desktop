using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace NuGetDesktop;

// Keep profiles, feed URLs and GitLab origins isolated across all platform stores.
internal sealed class CredentialVault(string profile)
{
    string Key(string kind, string address) => "NuGetDesktop/" + kind + "/" + Convert.ToHexString(
        System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(profile) + "\n" + address)));
    public static string Name => OperatingSystem.IsBrowser() ? "Browser vault" : OperatingSystem.IsMacOS() ? "macOS Keychain" : OperatingSystem.IsLinux() ? "Linux Secret Service" : "Windows Credential Manager";
    static TResult Native<TResult>(Func<TResult> operation, TResult fallback)
    {
        try { return operation(); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { return fallback; }
    }
    public bool Store<T>(string kind, string address, T value)
    {
        var key = Key(kind, address);
        var json = JsonSerializer.Serialize(value, typeof(T), AppJson.Default);
        return Native(() => OperatingSystem.IsMacOS() ? MacVault.Store(key, json) : OperatingSystem.IsLinux() ? LinuxVault.Store(key, json) : Save(key, json), false);
    }
    public T? Load<T>(string kind, string address) where T : class
    {
        var key = Key(kind, address);
        var json = Native(() => OperatingSystem.IsMacOS() ? MacVault.Read(key) : OperatingSystem.IsLinux() ? LinuxVault.Read(key) : Read(key), null);
        try { return json == null ? null : (T?)JsonSerializer.Deserialize(json, typeof(T), AppJson.Default); }
        catch (JsonException) { return null; }
    }
    public bool Forget(string kind, string address)
    {
        var key = Key(kind, address);
        return Native(() => OperatingSystem.IsMacOS() ? MacVault.Forget(key) : OperatingSystem.IsLinux() ? LinuxVault.Forget(key) : OperatingSystem.IsWindows() && (CredDelete(key, 1, 0) || Marshal.GetLastWin32Error() == 1168), false);
    }
    /// <summary>Saves the secret; false if the Credential Manager is not available in this Windows session.</summary>
    static bool Save(string target, string secret)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var bytes = Encoding.UTF8.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var c = new CREDENTIAL
            {
                Type = 1, // CRED_TYPE_GENERIC
                TargetName = target,
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = 2, // CRED_PERSIST_LOCAL_MACHINE: only this user on this computer
                UserName = "NuGet Desktop",
            };
            return CredWrite(ref c, 0);
        }
        finally { Marshal.FreeHGlobal(blob); }
    }

    static string? Read(string target)
    {
        if (!OperatingSystem.IsWindows() || !CredRead(target, 1, 0, out var p)) return null;
        try
        {
            var c = Marshal.PtrToStructure<CREDENTIAL>(p);
            if (c.CredentialBlobSize == 0) return "";
            var bytes = new byte[c.CredentialBlobSize];
            Marshal.Copy(c.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally { CredFree(p); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct CREDENTIAL
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref CREDENTIAL credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr buffer);
}
