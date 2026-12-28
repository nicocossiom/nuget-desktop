using NuGet.Protocol;
using NuGet.Packaging;
using NuGet.Frameworks;
using NuGet.Protocol.Core.Types;
using NuGet.Configuration;
using NuGet.Common;
using NuGet.Packaging.Core;
using NuGet.Versioning;
using System.Net.Http.Headers;
using System.Text;

namespace NuGetDesktop;

public sealed record FrameworkFilter(string[] Targets, bool All = true, bool Compatible = true)
{
    public bool Matches(Archive package) => Matches(package.Targets);

    internal bool Matches(NuGetFramework[] targets)
    {
        bool Match(string name) => Compatible ? targets.Any(f => DefaultCompatibilityProvider.Instance.IsCompatible(NuGetFramework.ParseFolder(name), f)) :
            targets.Any(t => t.GetShortFolderName().Equals(name, StringComparison.OrdinalIgnoreCase));
        return Targets.Length == 0 || (All ? Targets.All(Match) : Targets.Any(Match));
    }
}


public record SearchPage(List<IPackageSearchMetadata> Items, bool HasNext, long? Total = null, int Unavailable = 0);

public sealed class Catalog(Feed feed, SessionLogin? login = null, PackageSourceCredential? configured = null)
{
    static readonly ILogger Log = NullLogger.Instance;
    public Feed Feed => feed;
    readonly SourceRepository repository = Connect(feed, login, configured);

    static SourceRepository Connect(Feed feed, SessionLogin? login, PackageSourceCredential? configured)
    {
        var source = new PackageSource(feed.Address, feed.Name);
        if (!feed.Local)
            source.Credentials = login == null ? configured : new PackageSourceCredential(feed.Name, login.User, login.Password, true, "basic");
#if BROWSER
        // Avoid desktop providers that initialize NuGet.Config, proxy, plugin and credential services.
        return new SourceRepository(source, new INuGetResourceProvider[]
        {
            new BrowserHttpProvider(new Uri(feed.Address), login), new HttpSourceResourceProvider(), new ServiceIndexResourceV3Provider(),
            new RawSearchResourceV3Provider(), new PackageSearchResourceV3Provider(),
            new RegistrationResourceV3Provider(), new PackageMetadataResourceV3Provider(),
            new ReportAbuseResourceV3Provider(), new PackageDetailsUriResourceV3Provider(),
            new FeedTypeResourceProvider()
        });
#else
        return Repository.Factory.GetCoreV3(source);
#endif
    }

    async Task<T> Resource<T>(CancellationToken token) where T : class, INuGetResource =>
        await repository.GetResourceAsync<T>(token) ??
        throw new NotSupportedException($"Source does not support {typeof(T).Name}.");

    internal (PackageDisk Disk, string Scope, int Epoch)? Persistence { get; set; }

    // Only called after the current feed has confirmed the version. Filtering must not fill the disk.
    internal Task<Archive> OpenVersion(PackageIdentity identity, CancellationToken token)
    {
        if (Persistence is not { } store || store.Epoch != store.Disk.Generation) return Download(identity, token);
        async Task<Archive> Load()
        {
            var age = PackageDisk.Public(feed) ? TimeSpan.FromDays(7) : TimeSpan.FromHours(1);
            var cached = await store.Disk.Find(store.Scope, identity, age, token);
            if (cached != null) return cached;
            var archive = await LoadArchive(identity, token);
            await store.Disk.Save(store.Scope, archive, store.Epoch, token);
            return archive;
        }
        return Cache == null ? Load() : Cache.Read((scope, "opened", identity), 90, Load,
            archive => archive.Capacity + 4096L + archive.Files.Length * 128L, token);
    }

    internal ReadCache? Cache { get; set; }
    readonly object scope = new();
    static readonly SemaphoreSlim filterSlots = new(3);
    sealed record Facts(NuGetFramework[] Targets, string[] Types);
    async Task<Facts> Inspect(PackageIdentity identity, CancellationToken token)
    {
        await filterSlots.WaitAsync(token);
        try
        {
            var archive = await Download(identity, token);
            return new(archive.Targets, archive.Manifest.GetPackageTypes().Select(t => t.Name).ToArray());
        }
        finally { filterSlots.Release(); }
    }
    public Task<SearchPage> Search(string query, bool prerelease, FrameworkFilter? framework, int skip, int take,
        CancellationToken token, bool exact = false, bool count = false, string? packageType = null)
    {
        Task<SearchPage> Load() => SearchCore(query, prerelease, framework, skip, take, token, exact, count, packageType);
        if (feed.Local || Cache == null) return Load();
        var key = (scope, query, prerelease, framework?.All, framework?.Compatible,
            framework == null ? null : string.Join(",", framework.Targets), skip, take, exact, count, packageType);
        return Cache.Read(key, 30, Load, page => page.Unavailable == 0 ? 512L + page.Items.Count * 4096L : long.MaxValue, token);
    }

    async Task<SearchPage> SearchCore(string query, bool prerelease,
        FrameworkFilter? framework, int skip, int take, CancellationToken token, bool exact = false, bool count = false, string? packageType = null)
    {
        if (feed.Local && !Directory.Exists(feed.Address)) throw new DirectoryNotFoundException();
        async Task<bool> Matches(IPackageSearchMetadata item, bool checkType)
        {
            if (framework == null && (!checkType || packageType == null)) return true;
            if (feed.Local && LocalFolderUtility.GetPackageV2(feed.Address, item.Identity, Log, token)?.Path is { } path && File.Exists(path))
            {
                // Inspect the zip directory and manifest without copying the entire payload.
                using var file = File.OpenRead(path);
                if (file.Length > Archive.MaxBytes) throw new InvalidDataException("Package exceeds 128 MiB.");
                using var reader = new PackageArchiveReader(file);
                Archive.Read(reader, reader.GetNuspecFile(), 1024 * 1024);
                if (!reader.GetIdentity().Equals(item.Identity)) throw new InvalidDataException("Package identity changed.");
                var types = reader.NuspecReader.GetPackageTypes();
                return (framework == null || framework.Matches(reader.GetSupportedFrameworks().Where(f => !f.IsUnsupported).ToArray()))
                    && (!checkType || packageType == null || (types.Count == 0 ? packageType == "Dependency" :
                        types.Any(t => t.Name.Equals(packageType, StringComparison.OrdinalIgnoreCase))));
            }
            var facts = Cache == null || feed.Local ? await Inspect(item.Identity, token) :
                await Cache.Read((scope, "facts", item.Identity), 300, () => Inspect(item.Identity, token),
                    f => 512L + 128L * (f.Targets.Length + f.Types.Length), token);
            return (framework == null || framework.Matches(facts.Targets)) &&
                (!checkType || packageType == null || (facts.Types.Length == 0 ? packageType == "Dependency" :
                    facts.Types.Contains(packageType, StringComparer.OrdinalIgnoreCase)));
        }
        if (exact)
        {
            if (skip != 0 || !NuGet.Packaging.PackageIdValidator.IsValidPackageId(query)) return new([], false);
            var match = (await Versions(query, token)).FirstOrDefault(m =>
                m.Identity.Id.Equals(query, StringComparison.OrdinalIgnoreCase) &&
                (prerelease || !m.Identity.Version.IsPrerelease));
            if (match == null || !await Matches(match, true))
                return new([], false);
            return new([match], false);
        }
        var search = await Resource<PackageSearchResource>(token);
        var filter = new SearchFilter(prerelease);
        bool nativeType = packageType != null && !feed.Local && (await repository.GetResourceAsync<ServiceIndexResourceV3>(token))?.GetServiceEntryUri("SearchQueryService/3.5.0") != null;
        if (nativeType) filter.PackageTypes = [packageType!];
        List<IPackageSearchMetadata> hits;
        long? total;
        if (feed.Local && PackageTags.Query(query) is { } tag)
        {
            // Folder feeds don't interpret NuGet.org field syntax. Match before paging.
            var all = await search.SearchAsync("", filter, 0, int.MaxValue, Log, token);
            var tagged = all.Where(m => PackageTags.Split(m.Tags).Contains(tag, StringComparer.OrdinalIgnoreCase)).ToList();
            total = tagged.Count;
            hits = tagged.Skip(skip).Take(take + 1).ToList();
        }
        else
        {
            hits = (await search.SearchAsync(query, filter, skip, take + 1, Log, token)).ToList();
            total = hits.Count <= take && (hits.Count > 0 || skip == 0) ? skip + hits.Count : null;
        }
        if (count && total == null)
        {
            try
            {
                if (feed.Local) total = (await search.SearchAsync(query, filter, 0, int.MaxValue, Log, token)).LongCount();
                else total = await RemoteCount(query, prerelease, token, nativeType ? packageType : null);
            }
            catch (Exception) when (!token.IsCancellationRequested) { /* Optional count unavailable on some feeds. */ }
        }
        var items = hits.Take(take).ToList();
        int unavailable = 0;
        async Task<bool> TryMatch(IPackageSearchMetadata hit)
        {
            token.ThrowIfCancellationRequested();
            try { return await Matches(hit, !nativeType); }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is InvalidDataException or FileNotFoundException)
            {
                Interlocked.Increment(ref unavailable);
                return false;
            }
        }
        if (framework != null || packageType != null && !nativeType)
        {
            // Task.WhenAll preserves search order. The shared gate bounds archive reads across feeds.
            var matches = await Task.WhenAll(items.Select(TryMatch));
            items = items.Where((_, i) => matches[i]).ToList();
        }
        token.ThrowIfCancellationRequested();
        return new(items, hits.Count > take, total, unavailable);
    }

    static readonly HttpClient flatClient = new(OperatingSystem.IsBrowser() ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
    static readonly HttpClient counts = new(OperatingSystem.IsBrowser() ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(6), MaxResponseContentBufferSize = 1024 * 1024 };

    internal async Task<long?> PageCount(string query, bool prerelease, CancellationToken token, string? type)
    {
        try
        {
            if (type != null && (await Resource<ServiceIndexResourceV3>(token)).GetServiceEntryUri("SearchQueryService/3.5.0") == null)
                type = null;
            Task<long?> Load() => RemoteCount(query, prerelease, token, type);
            return Cache == null ? await Load() :
                await Cache.Read((scope, query, prerelease, type), 30, Load, _ => 64, token);
        }
        catch (Exception) when (!token.IsCancellationRequested) { return null; }
    }

    async Task<long?> RemoteCount(string query, bool prerelease, CancellationToken token, string? type)
    {
        var index = await Resource<ServiceIndexResourceV3>(token);
        var uri = index.GetServiceEntryUri("SearchQueryService/3.5.0", "SearchQueryService/3.0.0-rc", "SearchQueryService/3.0.0-beta", "SearchQueryService");
        if (uri == null || uri.Scheme != "https" || uri.UserInfo != "") return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri.AbsoluteUri + (uri.Query == "" ? "?" : "&") + $"q={Uri.EscapeDataString(query)}&prerelease={prerelease.ToString().ToLowerInvariant()}&semVerLevel=2.0.0&take=1" + (type == null ? "" : "&packageType=" + Uri.EscapeDataString(type)));
        if (uri.Authority == new Uri(feed.Address).Authority && (login != null || configured != null))
        {
            var basic = $"{login?.User ?? configured!.Username}:{login?.Password ?? configured!.Password}";
            request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(basic)));
        }
        using var response = await counts.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(token);
        using var result = System.Text.Json.JsonDocument.Parse(json);
        return result.RootElement.TryGetProperty("totalHits", out var hits) && hits.TryGetInt64(out var n) ? n : null;
    }

    public Task<List<IPackageSearchMetadata>> Versions(string id, CancellationToken token) =>
        feed.Local || Cache == null ? LoadVersions(id, token) :
            Cache.Read((scope, id), 60, () => LoadVersions(id, token), rows => 512L + rows.Count * 4096L, token);

    async Task<List<IPackageSearchMetadata>> LoadVersions(string id, CancellationToken token)
    {
        using var cache = new SourceCacheContext { NoCache = true };
        var metadata = await Resource<PackageMetadataResource>(token);
        return (await metadata.GetMetadataAsync(id, true, false, cache, Log, token))
            .OrderByDescending(m => m.Identity.Version).ToList();
    }

    public Task<Archive> Download(PackageIdentity identity, CancellationToken token) =>
        feed.Local || Cache == null ? LoadArchive(identity, token) :
            Cache.Read((scope, identity), 90, () => LoadArchive(identity, token),
                archive => archive.Capacity + 4096L + archive.Files.Length * 128L, token);

    // NuGet.Protocol 6.14 constructs its private version-list converter at runtime.
    // Read the v3 flat container directly. Local and registration-only feeds keep their providers.
    async Task<Uri?> FlatRoot(CancellationToken token)
    {
        if (feed.Local) return null;
        var index = await repository.GetResourceAsync<ServiceIndexResourceV3>(token);
        var root = index?.GetServiceEntryUri("PackageBaseAddress/3.0.0");
        if (root == null) return null;
        if (!Allowed(root) || root.Query.Length != 0) throw new InvalidDataException("Invalid package base address.");
        return root;
    }

    bool Allowed(Uri uri) => uri.IsAbsoluteUri && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0 &&
        (uri.Scheme == "https" || (uri.IsLoopback && uri.Scheme == "http" && new Uri(feed.Address).Scheme == "http"));

    static Uri FlatUrl(Uri root, string id, string suffix)
    {
        if (!PackageIdValidator.IsValidPackageId(id) || id is "." or "..") throw new InvalidDataException("Invalid package ID.");
        return new Uri($"{root.AbsoluteUri.TrimEnd('/')}/{id.ToLowerInvariant()}/{suffix}");
    }

    async Task<HttpResponseMessage> FlatGet(Uri uri, CancellationToken token)
    {
        var origin = new Uri(feed.Address);
        for (int hop = 0; hop <= 5 && Allowed(uri); hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            if (uri.Scheme == origin.Scheme && uri.Authority == origin.Authority && (login != null || configured != null))
            {
                var value = $"{login?.User ?? configured!.Username}:{login?.Password ?? configured!.Password}";
                request.Headers.Authorization = new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(value)));
            }
            var response = await flatClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
            if ((int)response.StatusCode is not (301 or 302 or 303 or 307 or 308)) return response;
            using (response)
            {
                if (response.Headers.Location is not { } target) break;
                uri = new Uri(uri, target);
            }
        }
        throw new InvalidDataException("Unsupported package redirect.");
    }

    public sealed record VersionReview(NuGetVersion? Latest, bool Older, bool Unknown = false)
    {
        public string Description => Unknown ? "Could not verify the latest version." :
            Latest == null ? "New package" :
            Older ? $"Older than the latest version ({Latest.ToNormalizedString()})" :
            $"Upgrade from {Latest.ToNormalizedString()}";
        public static VersionReview Compare(NuGetVersion candidate, IEnumerable<NuGetVersion> published)
        {
            var latest = published.MaxBy(v => v, VersionComparer.VersionRelease);
            return new(latest, latest != null && VersionComparer.VersionRelease.Compare(candidate, latest) < 0);
        }
    }

    internal async Task<bool> Exists(PackageIdentity identity, CancellationToken token, Action<VersionReview>? review = null)
    {
        var root = await FlatRoot(token);
        if (root == null)
        {
            using var cache = new SourceCacheContext { NoCache = true };
            var files = await Resource<FindPackageByIdResource>(token);
            if (await files.DoesPackageExistAsync(identity.Id, identity.Version, cache, Log, token)) return true;
            if (review == null) return false;
            VersionReview comparison;
            try
            {
                var versions = (await files.GetAllVersionsAsync(identity.Id, cache, Log, token)).ToList();
                if (versions.Any(v => VersionComparer.VersionRelease.Equals(v, identity.Version))) return true;
                comparison = VersionReview.Compare(identity.Version, versions);
            }
            catch (Exception) when (!token.IsCancellationRequested) { comparison = new(null, false, true); }
            review(comparison);
            return false;
        }
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var response = await FlatGet(FlatUrl(root, identity.Id, "index.json"), timeout.Token);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            review?.Invoke(new(null, false));
            return false;
        }
        response.EnsureSuccessStatusCode();
        await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, timeout.Token);
        using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(timeout.Token));
        var published = json.RootElement.GetProperty("versions").EnumerateArray().Select(i => NuGetVersion.Parse(i.GetString()!)).ToList();
        if (published.Any(v => VersionComparer.VersionRelease.Equals(v, identity.Version))) return true;
        review?.Invoke(VersionReview.Compare(identity.Version, published));
        return false;
    }

    async Task<Archive> LoadArchive(PackageIdentity identity, CancellationToken token)
    {
        using var cache = new SourceCacheContext { NoCache = true };
        using var data = new LimitedBuffer();
        var root = await FlatRoot(token);
        if (root != null)
        {
            var id = identity.Id.ToLowerInvariant();
            var version = Uri.EscapeDataString(identity.Version.ToNormalizedString().ToLowerInvariant());
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(3));
            using var response = await FlatGet(FlatUrl(root, id, $"{version}/{id}.{version}.nupkg"), timeout.Token);
            response.EnsureSuccessStatusCode();
            var length = response.Content.Headers.ContentLength;
            if (length > Archive.MaxBytes) throw new InvalidDataException("Package exceeds 128 MiB.");
            // Avoid repeated buffer growth for typical packages. Bound speculative allocation for untrusted lengths.
            if (length is > 0 and <= 8 * 1024 * 1024) data.Capacity = (int)length.Value;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            await stream.CopyToAsync(data, timeout.Token);
        }
        else
        {
            var files = await Resource<FindPackageByIdResource>(token);
            if (!await files.CopyNupkgToStreamAsync(identity.Id, identity.Version, data, cache, Log, token))
                throw new InvalidDataException("This version is no longer available.");
        }
        var archive = new Archive(data.GetBuffer(), length: (int)data.Length);
        if (!archive.Identity.Equals(identity)) throw new InvalidDataException("Downloaded identity differs from selection.");
        return archive;
    }

    // GitLab's service index omits the slash, but its upload handler expects the
    // directory URL used by the NuGet CLI. Review and send the same URL.
    internal string PublishUrl(Uri endpoint)
    {
        if (GitLabRegistry.Server(feed) == null || feed.GitLabGroup) return endpoint.AbsoluteUri;
        var project = feed.Address[..^"/index.json".Length];
        var url = endpoint.AbsoluteUri.TrimEnd('/');
        return url == project || url == project + "/symbolpackage" ? url + "/" : endpoint.AbsoluteUri;
    }

    // Match NuGet's v2 push convention. A non-root source is itself the service endpoint.
    internal static string V2PublishUrl(Uri source)
    {
        if (source.Scheme != "https" || source.UserInfo + source.Query + source.Fragment != "")
            throw new NotSupportedException("Publishing requires a clean HTTPS feed URL.");
        return source.AbsolutePath == "/" ? new Uri(source, "/api/v2/package/").AbsoluteUri :
            source.AbsoluteUri.TrimEnd('/') + "/";
    }

    internal async Task ChangeListing(string id, NuGetVersion version, bool relist, string key, CancellationToken token)
    {
        if (feed.Local || !feed.Enabled || feed.GitLabGroup || !NuGet.Packaging.PackageIdValidator.IsValidPackageId(id))
            throw new InvalidOperationException("Choose a remote project or package feed and a valid package ID.");
        var index = await Resource<ServiceIndexResourceV3>(token);
        var endpoint = index.GetServiceEntryUri("PackagePublish/2.0.0");
        var source = new Uri(feed.Address);
        if (endpoint == null || endpoint.Scheme != "https" || endpoint.UserInfo + endpoint.Query + endpoint.Fragment != "" ||
            (endpoint.Authority != source.Authority && !(PackageDisk.Public(feed) && endpoint.Authority == "www.nuget.org")))
            throw new NotSupportedException("No trusted v3 publishing endpoint for this feed.");
        var url = endpoint.AbsoluteUri.TrimEnd('/') + "/" + Uri.EscapeDataString(id) + "/" + Uri.EscapeDataString(version.ToNormalizedString());
        using var request = new HttpRequestMessage(relist ? HttpMethod.Post : HttpMethod.Delete, url);
        if (endpoint.Authority == source.Authority && (login != null || configured != null))
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{login?.User ?? configured!.Username}:{login?.Password ?? configured!.Password}")));
        if (!string.IsNullOrWhiteSpace(key)) request.Headers.Add("X-NuGet-ApiKey", key);
        using var client = new HttpClient(OperatingSystem.IsBrowser() ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
        using var response = await client.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
    }

    public async Task<string> CheckDestination(Archive package, CancellationToken token, Action<VersionReview>? review = null)
    {
        GitHubPackages.ValidateRepository(feed.Address, package.Manifest.GetRepositoryMetadata()?.Url);
        if (package.Symbols)
        {
            if (!feed.Enabled) throw new InvalidOperationException("Enable this source first.");
            if (feed.Local)
            {
                if (!Directory.Exists(feed.Address)) throw new DirectoryNotFoundException();
                var file = Path.Combine(feed.Address, package.FileName);
                if (File.Exists(file)) throw new InvalidOperationException("Symbols for this version already exist.");
                return file;
            }
            if (feed.GitLabGroup) throw new InvalidOperationException("Choose a project.");
            if (await repository.GetFeedType(token) == FeedType.HttpV2)
                throw new NotSupportedException("NuGet v2 does not advertise a symbol endpoint. Use a v3 feed with symbol publishing support.");
            var service = await Resource<ServiceIndexResourceV3>(token);
            var symbols = service.GetServiceEntryUri("SymbolPackagePublish/4.9.0");
            if (symbols == null || symbols.Scheme != "https" || symbols.UserInfo + symbols.Query + symbols.Fragment != "") throw new NotSupportedException("This feed does not advertise symbol publishing.");
            return PublishUrl(symbols);
        }
        if (!feed.Enabled) throw new InvalidOperationException("Enable this source first.");
        if (feed.Local && !Directory.Exists(feed.Address)) throw new DirectoryNotFoundException();
        if (feed.GitLabGroup)
            throw new InvalidOperationException("Use a project feed for publishing to GitLab.");
        if (await Exists(package.Identity, token, review))
            throw new InvalidOperationException("This version already exists. Choose a new version.");
        if (feed.Local) return Path.Combine(feed.Address, package.FileName);
        if (await repository.GetFeedType(token) == FeedType.HttpV2)
            return V2PublishUrl(new Uri(feed.Address));
        var index = await Resource<ServiceIndexResourceV3>(token);
        var uri = index.GetServiceEntryUri("PackagePublish/2.0.0");
        if (uri == null || uri.Scheme != "https" || uri.UserInfo + uri.Query + uri.Fragment != "")
            throw new NotSupportedException("No supported HTTPS publish endpoint on this feed.");
        return PublishUrl(uri);
    }

    public async Task Publish(Archive package, string reviewedDestination, string key, CancellationToken token, VersionReview? reviewed = null)
    {
        var destination = await CheckDestination(package, token, reviewed == null ? null : current =>
        {
            if (current != reviewed && (current.Older || current.Unknown))
                throw new InvalidOperationException("The latest version changed. Review the destination again.");
        });
        if (destination != reviewedDestination) throw new InvalidOperationException("Destination changed. Review again.");
        if (feed.Local)
        {
            var temp = Path.Combine(feed.Address, $".{Guid.NewGuid():N}.tmp");
            try
            {
                await package.Save(temp, token);
                File.Move(temp, destination, false);
            }
            finally { File.Delete(temp); }
            return;
        }

        using var client = new HttpClient(OperatingSystem.IsBrowser() ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromMinutes(5) };
        await Upload(client, package, destination, key, token);
    }

    internal async Task Upload(HttpClient client, Archive package, string destination, string key, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, destination);
        var source = new Uri(feed.Address);
        if ((login != null || configured != null) && source.Scheme == request.RequestUri!.Scheme && source.Authority == request.RequestUri.Authority)
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"{login?.User ?? configured!.Username}:{login?.Password ?? configured!.Password}")));
        if (feed.Authentication == FeedAuth.GitHub)
        {
            if (login == null || GitHubPackages.Owner(feed.Address) is not { } owner || request.RequestUri!.Scheme != "https" ||
                request.RequestUri.Authority != "nuget.pkg.github.com" ||
                !request.RequestUri.AbsolutePath.TrimEnd('/').Equals($"/{owner}", StringComparison.OrdinalIgnoreCase) || request.RequestUri.UserInfo != "")
                throw new InvalidOperationException("Unexpected GitHub Packages destination.");
            key = login.Password;
        }
        if (!string.IsNullOrWhiteSpace(key)) request.Headers.Add("X-NuGet-ApiKey", key);
        using var form = new MultipartFormDataContent();
        var content = new StreamContent(package.Open());
        content.Headers.ContentType = new("application/octet-stream");
        form.Add(content, "package", package.FileName);
        request.Content = form;
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
            throw new InvalidOperationException("The server rejected a duplicate version.");
        response.EnsureSuccessStatusCode();
    }
}

sealed class LimitedBuffer : MemoryStream
{
    void Check(int count)
    {
        if (Position + count > Archive.MaxBytes) throw new InvalidDataException("Package exceeds 128 MiB.");
    }
    public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
    public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
}
