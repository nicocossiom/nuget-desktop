using NuGet.Protocol.Core.Types;
using NuGet.Versioning;
using Avalonia.Threading;
namespace NuGetDesktop;

public sealed partial class Shell
{
    sealed record Criteria(string Author, string Tag, string License, bool Vulnerable, bool Deprecated)
    {
        public static Criteria? Create(string? author, string? tag, string? license, bool vulnerable, bool deprecated) =>
            string.IsNullOrWhiteSpace(author + tag + license) && !vulnerable && !deprecated ? null :
                new(author?.Trim() ?? "", tag?.Trim() ?? "", license?.Trim() ?? "", vulnerable, deprecated);

        public async Task<PackageCard[]> Filter(List<IPackageSearchMetadata> items, Catalog catalog, CancellationToken token)
        {
            var results = new List<PackageCard>();
            foreach (var item in items)
            {
                token.ThrowIfCancellationRequested();
                if (!(item.Authors ?? "").Contains(Author, StringComparison.OrdinalIgnoreCase) ||
                    Tag.Length > 0 && !PackageTags.Split(item.Tags).Contains(Tag, StringComparer.OrdinalIgnoreCase)) continue;
                var meta = item;
                if (Vulnerable || Deprecated || License.Length > 0 && item.LicenseMetadata == null)
                    meta = (await catalog.Versions(item.Identity.Id, token)).Find(m => m.Identity.Equals(item.Identity)) ?? item;
                if (License.Length > 0 && !(meta.LicenseMetadata?.License ?? meta.LicenseUrl?.ToString() ?? "").Contains(License, StringComparison.OrdinalIgnoreCase)) continue;
                if (Vulnerable || Deprecated)
                {
                    var release = await PackageRelease.Read(meta, token);
                    if (Vulnerable && !release.Vulnerable || Deprecated && !release.Deprecated) continue;
                }
                results.Add(PackageCard.From(item));
            }
            return results.ToArray();
        }
    }

    readonly DispatcherTimer watch = new() { Interval = TimeSpan.FromHours(6) };
    readonly CancellationTokenSource lifetime = new();
    readonly Dictionary<string,string> announced = [];
    bool checking;
    async void CheckFavorites(bool manual)
    {
        if (checking) return;
        checking = true;
        int failed = 0, updates = 0;
        var ct = lifetime.Token;
        try
        {
            foreach (var item in state.Favorites.ToArray())
            {
                if (ct.IsCancellationRequested) return;
                var feed = state.Sources.Find(f => f.Enabled && f.Address == item.Address);
                if (feed == null || !NuGetVersion.TryParse(item.Version, out var saved)) { failed++; continue; }
                try
                {
                    var catalog = await Client(feed, ct, fresh: true);
                    var versions = await Task.Run(() => catalog.Versions(item.Id, ct), ct);
                    var latest = versions.Select(m => m.Identity.Version).FirstOrDefault(v => saved.IsPrerelease || !v.IsPrerelease);
                    if (latest == null || latest <= saved || ct.IsCancellationRequested) continue;
                    updates++;
                    var key = VisitKey(item);
                    if (manual || announced.GetValueOrDefault(key) != latest.ToNormalizedString())
                        Notify($"{item.Id} · {item.Version} → {latest} available on {feed.Name}");
                    announced[key] = latest.ToNormalizedString();
                }
                catch (Exception) when (!ct.IsCancellationRequested) { failed++; }
            }
            if (manual) status.Text = $"{updates} updates available · {failed} unavailable";
        }
        catch (Exception) when (ct.IsCancellationRequested) { }
        finally { checking = false; }
    }
}
