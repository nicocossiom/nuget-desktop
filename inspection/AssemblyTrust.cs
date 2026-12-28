using System.Diagnostics;
using System.Reflection.PortableExecutable;

namespace NuGetDesktop;

public static class AssemblyTrust
{
    const string Sdk = "Verified with .NET SDK roots (revocation unchecked)";
    const string OpenSsl = "Verified with OpenSSL roots (revocation unchecked)";
    public static bool IsVerified(string result) => result is "Verified by Windows" or Sdk or OpenSsl;

    public static string Verify(Archive archive, string path)
    {
        var bytes = archive.Read(path, 32 << 20);
        using var pe = new PEReader(new MemoryStream(bytes, false));
        if (pe.PEHeaders.PEHeader?.CertificateTableDirectory.Size == 0)
            return "No Authenticode signature";

        var directory = Directory.CreateTempSubdirectory("NuGetDesktop-");
        var name = Path.Combine(directory.FullName, path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? "assembly.exe" : "assembly.dll");
        try
        {
            File.WriteAllBytes(name, bytes);
            return OperatingSystem.IsWindows() ? WindowsTrust.Verify(name) : VerifyPortable(name);
        }
        finally
        {
            File.Delete(name);
            directory.Delete();
        }
    }

    static string? TrustBundle()
    {
        foreach (var sdk in new[] { "/usr/share/dotnet/sdk", "/usr/lib/dotnet/sdk", "/usr/local/share/dotnet/sdk", "/opt/homebrew/share/dotnet/sdk" })
        {
            if (!Directory.Exists(sdk)) continue;
            foreach (var version in Directory.EnumerateDirectories(sdk)
                .OrderByDescending(d => Version.TryParse(Path.GetFileName(d), out var v) ? v : null))
            {
                var roots = Path.Combine(version, "trustedroots");
                if (File.Exists(Path.Combine(roots, "codesignctl.pem")) && File.Exists(Path.Combine(roots, "timestampctl.pem")))
                    return roots;
            }
        }
        return null;
    }

    static string VerifyPortable(string name)
    {
        var tool = new[] { Path.Combine(AppContext.BaseDirectory, "osslsigncode"),
            "/usr/bin/osslsigncode", "/usr/local/bin/osslsigncode", "/opt/homebrew/bin/osslsigncode" }.FirstOrDefault(File.Exists);
        if (tool == null) return "Install osslsigncode to verify this signature";
        var start = new ProcessStartInfo(tool)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(name)!,
            ArgumentList = { "verify", "-ignore-crl" }
        };
        // Keep certificate checks offline. Use separate signing and timestamp roots when installed.
        var roots = TrustBundle();
        if (roots != null)
        {
            start.ArgumentList.Add("-CAfile");
            start.ArgumentList.Add(Path.Combine(roots, "codesignctl.pem"));
            start.ArgumentList.Add("-TSA-CAfile");
            start.ArgumentList.Add(Path.Combine(roots, "timestampctl.pem"));
        }
        start.ArgumentList.Add("-in");
        start.ArgumentList.Add(name);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.BaseStream.CopyToAsync(Stream.Null);
        if (!process.WaitForExit(20000))
        {
            process.Kill();
            process.WaitForExit();
            return "Verification unavailable";
        }
        errors.GetAwaiter().GetResult();
        var report = output.GetAwaiter().GetResult();
        if (process.ExitCode == 0) return roots == null ? OpenSsl : Sdk;
        if (report.Contains("MISMATCH!!!", StringComparison.Ordinal)) return "Invalid file digest";
        if (report.Contains("Usage:", StringComparison.OrdinalIgnoreCase)) return "Verification unavailable";
        return "Signature or certificate chain could not be verified";
    }
}
