using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NuGet.Packaging;
using NuGet.Packaging.Core;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace NuGetDesktop;

[JsonSerializable(typeof(PackageCard[]))]
internal partial class CacheJson : JsonSerializerContext { }

internal record PackageCard(string Id, string Version, string Description, string? Authors, string? Tags,
    long? DownloadCount, DateTimeOffset? Published, Uri? IconUrl, string[] Frameworks)
{
    [JsonIgnore] public PackageIdentity Identity => new(Id, NuGetVersion.Parse(Version));
    public static PackageCard From(IPackageSearchMetadata m) => new(m.Identity.Id, m.Identity.Version.ToNormalizedString(),
        m.Description ?? "", m.Authors, m.Tags, m.DownloadCount, m.Published,
        m.IconUrl is { IsAbsoluteUri: true, Scheme: "https", UserInfo: "" } uri ? uri : null,
        (m.DependencySets ?? []).Select(d => d.TargetFramework).Where(f => f != null && !f.IsAny && !f.IsUnsupported)
            .Select(f => f.GetShortFolderName()).Distinct().Take(8).ToArray());
}

// Store only public landing cards and explicitly opened archives. Never persist search terms or credentials.
internal sealed class PackageDisk(string profile, long budget = 256L << 20)
{
    readonly string root = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(profile))!, "package-cache-v1");
    readonly SemaphoreSlim gate = new(1);
    int generation;
    internal int Generation => Volatile.Read(ref generation);
    internal static bool Public(Feed feed) => feed.Address == "https://api.nuget.org/v3/index.json";
    static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
    string Location(string key)
    {
        var prefix = key.StartsWith("landing-", StringComparison.Ordinal) ? "page-" :
            key.StartsWith("https://api.nuget.org/v3/index.json\n", StringComparison.Ordinal) ? "public-" : "other-";
        return Path.Combine(root, prefix + Hash(key) + ".cache");
    }
    static string Key(string scope, PackageIdentity id) => $"{scope}\n{id.Id.ToLowerInvariant()}\n{id.Version.ToNormalizedString()}";

    internal async Task<Archive?> Find(string scope, PackageIdentity id, TimeSpan age, CancellationToken ct)
    {
        try
        {
            var file = new FileInfo(Location(Key(scope, id)));
            if (!Fresh(file, age, Archive.MaxBytes)) return null;
            var archive = await Archive.ReadArchive(file.FullName, false, ct);
            if (archive.Identity.Equals(id)) return archive;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { /* A bad cache entry is a miss. */ }
        return null;
    }

    static bool Fresh(FileInfo file, TimeSpan age, int limit) => file.Exists && file.LinkTarget == null &&
        file.Length <= limit && file.LastWriteTimeUtc >= DateTime.UtcNow - age && file.LastWriteTimeUtc <= DateTime.UtcNow;

    internal async Task<PackageCard[]> Landing(int take, CancellationToken ct)
    {
        try
        {
            var file = new FileInfo(Location($"landing-{take}"));
            if (!Fresh(file, TimeSpan.FromDays(1), 1024 * 1024)) return [];
            var cards = JsonSerializer.Deserialize(await File.ReadAllBytesAsync(file.FullName, ct), CacheJson.Default.PackageCardArray);
            if (cards != null && cards.Length <= take && cards.All(c => c != null && c.Frameworks != null &&
                PackageIdValidator.IsValidPackageId(c.Id) && NuGetVersion.TryParse(c.Version, out _))) return cards;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { }
        return [];
    }

    internal Task SaveLanding(int take, PackageCard[] cards, int epoch, CancellationToken ct) =>
        Write($"landing-{take}", path => File.WriteAllBytesAsync(path, JsonSerializer.SerializeToUtf8Bytes(cards, CacheJson.Default.PackageCardArray), ct), epoch, ct);

    internal Task Save(string scope, Archive archive, int epoch, CancellationToken ct) =>
        Write(Key(scope, archive.Identity), path => archive.Save(path, ct), epoch, ct);

    async Task Write(string key, Func<string, Task> save, int epoch, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            if (Generation != epoch) return;
            var folder = Directory.CreateDirectory(root);
            var temp = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                await save(temp);
                ct.ThrowIfCancellationRequested();
                File.Move(temp, Location(key), true);
            }
            finally { File.Delete(temp); }
            Prune(folder);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        finally { gate.Release(); }
    }

    void Prune(DirectoryInfo folder)
    {
        long used = 0;
        var now = DateTime.UtcNow;
        foreach (var file in folder.EnumerateFiles("*.cache").OrderByDescending(f => f.LastWriteTimeUtc))
        {
            var hours = file.Name.StartsWith("other-", StringComparison.Ordinal) ? 1 :
                file.Name.StartsWith("page-", StringComparison.Ordinal) ? 24 : 168;
            if (file.LastWriteTimeUtc < now.AddHours(-hours) || used + file.Length > budget) file.Delete();
            else used += file.Length;
        }
        foreach (var temp in folder.EnumerateFiles("*.tmp"))
            if (temp.LastWriteTimeUtc < now.AddHours(-1)) temp.Delete();
    }

    internal async Task Cleanup()
    {
        await gate.WaitAsync();
        try { if (Directory.Exists(root)) Prune(new DirectoryInfo(root)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { gate.Release(); }
    }

    internal Task Clear(bool otherOnly = false)
    {
        Interlocked.Increment(ref generation);
        return Task.Run(() => ClearFiles(otherOnly));
    }

    async Task ClearFiles(bool otherOnly)
    {
        await gate.WaitAsync();
        try
        {
            if (Directory.Exists(root))
                foreach (var path in Directory.EnumerateFiles(root, otherOnly ? "other-*.cache" : "*.cache")) File.Delete(path);
        }
        finally { gate.Release(); }
    }
}
