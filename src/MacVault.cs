using System.Runtime.InteropServices;
using System.Text;

namespace NuGetDesktop;

internal static class MacVault
{
    const string Security = "/System/Library/Frameworks/Security.framework/Security";
    const string Core = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    const int NotFound = -25300;
    static readonly Lazy<nint> security = new(() => NativeLibrary.Load(Security));
    static readonly Lazy<nint> core = new(() => NativeLibrary.Load(Core));
    static nint Symbol(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(name.StartsWith("kSec") ? security.Value : core.Value, name));

    // The dictionaries retain their keys and values until CFRelease.
    static nint Dictionary() => CFDictionaryCreateMutable(0, 0, NativeLibrary.GetExport(core.Value, "kCFTypeDictionaryKeyCallBacks"), NativeLibrary.GetExport(core.Value, "kCFTypeDictionaryValueCallBacks"));
    static void String(nint dict, string key, string text)
    {
        var value = CFStringCreateWithCString(0, text, 0x08000100);
        try { CFDictionarySetValue(dict, Symbol(key), value); }
        finally { CFRelease(value); }
    }
    static T Query<T>(string target, Func<nint, T> action)
    {
        var query = Dictionary();
        try
        {
            CFDictionarySetValue(query, Symbol("kSecClass"), Symbol("kSecClassGenericPassword"));
            String(query, "kSecAttrService", "NuGetDesktop");
            String(query, "kSecAttrAccount", target);
            return action(query);
        }
        finally { CFRelease(query); }
    }
    public static bool Store(string target, string json) => Query(target, query =>
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var data = CFDataCreate(0, bytes, bytes.Length);
        var changes = Dictionary();
        try
        {
            CFDictionarySetValue(changes, Symbol("kSecValueData"), data);
            int status = SecItemUpdate(query, changes);
            if (status != NotFound) return status == 0;
            CFDictionarySetValue(query, Symbol("kSecValueData"), data);
            return SecItemAdd(query, 0) == 0;
        }
        finally { CFRelease(changes); CFRelease(data); Array.Clear(bytes); }
    });
    public static string? Read(string target) => Query(target, query =>
    {
        CFDictionarySetValue(query, Symbol("kSecReturnData"), Symbol("kCFBooleanTrue"));
        if (SecItemCopyMatching(query, out var data) != 0) return null;
        try { return Marshal.PtrToStringUTF8(CFDataGetBytePtr(data), checked((int)CFDataGetLength(data))); }
        finally { CFRelease(data); }
    });
    public static bool Forget(string target) => Query(target, query => SecItemDelete(query) is 0 or NotFound);

    [DllImport(Security)] static extern int SecItemCopyMatching(nint query, out nint result);
    [DllImport(Security)] static extern int SecItemAdd(nint attributes, nint result);
    [DllImport(Security)] static extern int SecItemUpdate(nint query, nint changes);
    [DllImport(Security)] static extern int SecItemDelete(nint query);
    [DllImport(Core)] static extern nint CFDictionaryCreateMutable(nint allocator, nint capacity, nint keys, nint values);
    [DllImport(Core)] static extern void CFDictionarySetValue(nint dict, nint key, nint value);
    [DllImport(Core)] static extern nint CFStringCreateWithCString(nint allocator, string value, uint encoding);
    [DllImport(Core)] static extern nint CFDataCreate(nint allocator, byte[] bytes, nint size);
    [DllImport(Core)] static extern nint CFDataGetBytePtr(nint data);
    [DllImport(Core)] static extern nint CFDataGetLength(nint data);
    [DllImport(Core)] static extern void CFRelease(nint value);
}
