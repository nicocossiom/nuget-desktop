using System.Runtime.InteropServices;

namespace NuGetDesktop;

public static unsafe class WindowsTrust
{
    [StructLayout(LayoutKind.Sequential)]
    struct FileInfo
    {
        public uint Size;
        public char* Path;
        public nint Handle, Subject;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct TrustData
    {
        public uint Size;
        public nint Policy, Callback;
        public uint UI, Revocation, Choice;
        public FileInfo* File;
        public uint Action;
        public nint State, Url;
        public uint Flags, Context;
        public nint Settings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    static extern int WinVerifyTrust(nint window, Guid* action, TrustData* data);

    internal static string Verify(string name)
    {
        using var stream = File.OpenRead(name);
        fixed (char* pointer = name)
        {
            var policy = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var file = new FileInfo { Size = (uint)sizeof(FileInfo), Path = pointer, Handle = stream.SafeFileHandle.DangerousGetHandle() };
            // WTD_UI_NONE, WTD_REVOKE_WHOLECHAIN, WTD_CHOICE_FILE, WTD_STATEACTION_VERIFY.
            var data = new TrustData { Size = (uint)sizeof(TrustData), UI = 2, Revocation = 1, Choice = 1, File = &file, Action = 1, Flags = 0x80 };
            try
            {
                return (uint)WinVerifyTrust(-1, &policy, &data) switch
                {
                    0 => "Verified by Windows",
                    0x800B0100 => "No Authenticode signature",
                    0x80096010 => "Invalid file digest",
                    0x800B0109 => "Untrusted root certificate",
                    0x800B0101 => "Expired certificate",
                    0x800B010C => "Revoked certificate",
                    0x80092013 or 0x800B010E => "Revocation status unavailable",
                    var code => $"Windows Trust · 0x{code:X8}"
                };
            }
            finally
            {
                data.Action = 2;
                WinVerifyTrust(-1, &policy, &data);
                GC.KeepAlive(stream);
            }
        }
    }
}
