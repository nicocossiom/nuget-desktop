using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace NuGetDesktop.Markdown;

internal static class VideoRuntime
{
    const string Name = "libmpv-2.dll";
    const string Package = "https://api.nuget.org/v3-flatcontainer/endpne.libmpv.windows/0.41.0/endpne.libmpv.windows.0.41.0.nupkg";
    static readonly string Arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
    static readonly string Cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "NuGetDesktop", "Video", "0.41.0", Arch, Name);
    static readonly string Bundled = Path.Combine(AppContext.BaseDirectory, Name);
    public static bool NeedsInstall => OperatingSystem.IsWindows() && !File.Exists(Bundled) && !File.Exists(Cache);
    public static string Library => File.Exists(Bundled) ? Bundled : Cache;

    static void Check(Stream file)
    {
        string expected = Arch == "arm64" ? "36581BC79D5AEE5F27823C5A2E35F4D44046C0C25440674D1D60376A425858E6"
            : "38ACD030006062830D792A958C5F2ADC293FA965996797980EC73D9610C309F4";
        if (Convert.ToHexString(SHA256.HashData(file)) != expected) throw new InvalidDataException();
    }

    public static nint Load()
    {
        using var file = File.OpenRead(Library);
        Check(file);
        return NativeLibrary.Load(Library);
    }

    public static async Task Install(CancellationToken token)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Cache)!);
        string temp = Cache + Guid.NewGuid().ToString("N");
        try
        {
            using var client = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false });
            using var download = await client.GetStreamAsync(Package, token);
            using var package = new FileStream(temp + ".zip", FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            await download.CopyToAsync(package, token);
            package.Position = 0;
            using var zip = new ZipArchive(package);
            using var entry = zip.GetEntry($"build/{Arch}/{Name}")!.Open();
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                await entry.CopyToAsync(file, token);
                file.Position = 0;
                Check(file);
            }
            if (!File.Exists(Cache)) File.Move(temp, Cache);
        }
        finally { File.Delete(temp); }
    }
}
