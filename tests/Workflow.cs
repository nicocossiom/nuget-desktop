using System.IO.Compression;
using NuGetDesktop;
using Xunit;

public sealed class Workflow : IDisposable
{
    readonly string root = Directory.CreateTempSubdirectory("NuGetDesktop-").FullName;

    internal static Archive Fixture(string version, string id = "Example.Engine", string markdown = "# Hello", string dependencies = "")
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
        {
            using (var manifest = new StreamWriter(zip.CreateEntry(id + ".nuspec").Open()))
                manifest.Write($"<package><metadata><id>{id}</id><version>{version}</version><authors>Example Team</authors><description>Fixture</description><readme>README.md</readme>{dependencies}</metadata></package>");
            using (var readme = new StreamWriter(zip.CreateEntry("README.md").Open())) readme.Write(markdown);
            zip.CreateEntryFromFile(typeof(Archive).Assembly.Location, "lib/net8.0/Example.dll");
        }
        return new Archive(buffer.ToArray());
    }

    [Fact]
    public void RelativeDatesUseCalendarMonths()
    {
        var date = new DateTimeOffset(2024, 1, 31, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal("just now", Shell.RelativeTime(date, date));
        Assert.Equal("1 hour ago", Shell.RelativeTime(date, date.AddHours(1)));
        Assert.Equal("3 days ago", Shell.RelativeTime(date, date.AddDays(3)));
        Assert.Equal("1 month ago", Shell.RelativeTime(date, date.AddMonths(1)));
        Assert.Equal("3 months ago", Shell.RelativeTime(date, date.AddMonths(3)));
        Assert.Equal("1 year ago", Shell.RelativeTime(date, date.AddYears(1)));
    }

    [Fact]
    public async Task FolderTagsMatchWholeTokensBeforePaging()
    {
        foreach (var (id, tags) in new[] { ("A", "notlogging"), ("B", "Logging;json"), ("C", "foo logging") })
        {
            var package = Fixture("1.0.0", id, dependencies: $"<tags>{tags}</tags>");
            await package.Save(Path.Combine(root, package.FileName), default);
        }
        var catalog = new Catalog(new Feed("Test", root));
        var first = await catalog.Search("Tags:\"logging\"", false, null, 0, 1, default);
        var second = await catalog.Search("tags:logging", false, null, 1, 1, default);
        Assert.Equal(2, first.Total);
        Assert.True(first.HasNext);
        Assert.False(second.HasNext);
        Assert.Equal(new[] { "B", "C" }, first.Items.Concat(second.Items).Select(x => x.Identity.Id).Order());
    }

    [Fact]
    public async Task NuGetOrgReleaseMetadata()
    {
        if (Environment.GetEnvironmentVariable("TEST_LIVE_NUGET") != "1") return;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var catalog = new Catalog(new Feed("nuget.org", "https://api.nuget.org/v3/index.json"));
        var tagged = await catalog.Search("Tags:\"serilog\"", false, null, 0, 5, timeout.Token);
        Assert.Contains(tagged.Items, item => PackageTags.Split(item.Tags).Contains("serilog", StringComparer.OrdinalIgnoreCase));
        var json = await catalog.Versions("Newtonsoft.Json", timeout.Token);
        var vulnerable = await PackageRelease.Read(json.Single(m => m.Identity.Version.ToNormalizedString() == "12.0.3"), timeout.Token);
        Assert.Contains(vulnerable.Advisories, a => a.Url?.Scheme == "https" && a.Level == "High");
        var old = await catalog.Versions("Microsoft.Extensions.DiagnosticAdapter", timeout.Token);
        var deprecated = await PackageRelease.Read(old[0], timeout.Token);
        Assert.True(deprecated.Deprecated);
    }

    [Fact]
    public async Task SdkSymbolManifestCanOmitAuthorsButRegularPackageCannot()
    {
        var path = Path.Combine(root, "Example.Engine.1.2.3.snupkg");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            zip.CreateEntryFromFile(Path.ChangeExtension(typeof(Workflow).Assembly.Location, ".pdb"), "lib/net10.0/Example.pdb");
            using var manifest = new StreamWriter(zip.CreateEntry("Example.Engine.nuspec").Open());
            manifest.Write("""<package><metadata><id>Example.Engine</id><version>1.2.3</version><description>Test</description><packageTypes><packageType name="SymbolsPackage" /></packageTypes></metadata></package>""");
        }
        Assert.True((await Archive.Load(path, default)).Symbols);
        Assert.Throws<InvalidDataException>(() => new Archive(File.ReadAllBytes(path)));
    }

    [Fact]
    public async Task SymbolsAreInspectedAndPublishedSeparately()
    {
        var original = Fixture("1.2.3");
        var path = Path.Combine(root, "Example.Engine.1.2.3.snupkg");
        await original.Save(path, default);
        await Assert.ThrowsAsync<InvalidDataException>(() => Archive.Load(path, default));
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Update))
        {
            zip.GetEntry("lib/net8.0/Example.dll")!.Delete();
            zip.CreateEntryFromFile(Path.ChangeExtension(typeof(Workflow).Assembly.Location, ".pdb"), "lib/net8.0/Example.pdb");
        }
        var symbols = await Archive.Load(path, default);
        Assert.True(symbols.Symbols);
        Assert.Contains("Portable PDB", symbols.Preview("lib/net8.0/Example.pdb"));
        var target = new Catalog(new("Test", Directory.CreateDirectory(Path.Combine(root, "out")).FullName));
        var destination = await target.CheckDestination(symbols, default);
        Assert.EndsWith(".snupkg", destination);
        await target.Publish(symbols, destination, "", default);
        Assert.Equal(File.ReadAllBytes(path), File.ReadAllBytes(destination));
        await Assert.ThrowsAsync<InvalidOperationException>(() => target.CheckDestination(symbols, default));
    }

    [Fact]
    public async Task RoundTrip()
    {
        var source = new Catalog(new("Fixtures", Directory.CreateDirectory(Path.Combine(root, "src")).FullName));
        var target = new Catalog(new("Destination", Directory.CreateDirectory(Path.Combine(root, "out")).FullName));
        var package = Fixture("1.2.3");
        await package.Save(Path.Combine(source.Feed.Address, package.FileName), default);
        var preview = Fixture("2.0.0-beta");
        await preview.Save(Path.Combine(source.Feed.Address, preview.FileName), default);
        var result = Assert.Single((await source.Search("Engine", false, null, 0, 10, default)).Items);
        Assert.Equal(package.Identity, result.Identity);
        Assert.Single((await source.Search("Engine", false, null, 0, 10, default, packageType: "Dependency")).Items);
        Assert.Empty((await source.Search("Engine", false, null, 0, 10, default, packageType: "Template")).Items);
        Assert.Empty((await source.Search("Engine", false, null, 0, 10, default, exact: true)).Items);
        Assert.Equal(package.Identity, Assert.Single((await source.Search("example.engine", false, null, 0, 10, default, exact: true)).Items).Identity);
        Assert.Equal(preview.Identity, Assert.Single((await source.Search("Example.Engine", true, null, 0, 10, default, exact: true)).Items).Identity);
        Assert.Empty((await source.Search("Engine", false, new(["net48"]), 0, 10, default)).Items);
        Assert.Single((await source.Search("Engine", false, new(["net10.0"]), 0, 10, default)).Items);
        Assert.Equal(2, (await source.Versions(result.Identity.Id, default)).Count);
        var copy = await source.Download(result.Identity, default);
        Assert.Equal("# Hello", copy.Preview("README.md"));
        Assert.Contains("NuGetDesktop", copy.Preview("lib/net8.0/Example.dll"));
        Assert.True(copy.Compatible("net10.0"));
        Assert.False(new FrameworkFilter(["net8.0", "net48"]).Matches(copy));
        Assert.True(new FrameworkFilter(["net8.0", "net48"], All: false).Matches(copy));
        Assert.False(new FrameworkFilter(["net10.0"], Compatible: false).Matches(copy));
        Assert.True(new FrameworkFilter(["net8.0"], Compatible: false).Matches(copy));
        var path = await target.CheckDestination(copy, default);
        Assert.False(File.Exists(path));
        await target.Publish(copy, path, "", default);
        Assert.Equal(File.ReadAllBytes(Path.Combine(source.Feed.Address, package.FileName)), File.ReadAllBytes(path));
        await Assert.ThrowsAsync<InvalidOperationException>(() => target.Publish(copy, path, "", default));
        Assert.Single((await target.Search("Engine", false, null, 0, 10, default)).Items);
    }

    [Fact]
    public void ExistingSourceGetsConfiguredCredentialsOnlyForTheOriginalAddress()
    {
        const string address = "https://registry.invalid/group/index.json";
        var feed = Feed.Create("Renamed", address);
        var prefs = new Preferences { Sources = [feed], Hidden = [address], FileName = Path.Combine(root, "prefs.json") };
        var credential = new NuGet.Configuration.PackageSourceCredential("Private", "test-user", "fixture-secret", true, "basic");
        prefs.Import(new NuGet.Configuration.PackageSource(address, "Private") { Credentials = credential });
        Assert.Same(credential, prefs.CredentialsFor(Assert.Single(prefs.Sources)));
        Assert.Null(prefs.CredentialsFor(feed with { Address = "https://registry.invalid/other/index.json" }));
        Assert.Null(prefs.CredentialsFor(feed with { Address = "https://other.invalid/group/index.json" }));
        prefs.Save();
        var json = File.ReadAllText(prefs.FileName);
        Assert.DoesNotContain("fixture-secret", json);
        Assert.DoesNotContain("test-user", json);
        Assert.Null(Preferences.Load(out _, prefs.FileName).CredentialsFor(feed));
    }

    [Fact]
    public void CredentialRoundTripIsScopedToProfileAndUrl()
    {
        if (OperatingSystem.IsLinux())
        {
            if (Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") == null) return;
            if (!System.Runtime.InteropServices.NativeLibrary.TryLoad("libsecret-1.so.0", out var library))
            {
                var unavailable = new CredentialVault(Path.Combine(root, "test.json"));
                Assert.False(unavailable.Store("feed", "https://registry.invalid/test", new SessionLogin("fixture", "dummy-password")));
                return;
            }
            System.Runtime.InteropServices.NativeLibrary.Free(library);
        }
        var vault = new CredentialVault(Path.Combine(root, "test.json"));
        const string address = "https://registry.invalid/test";
        try
        {
            Assert.True(vault.Store("feed", address, new SessionLogin("fixture", "dummy-password")));
            var reopened = new CredentialVault(Path.Combine(root, "test.json"));
            Assert.Equal("dummy-password", reopened.Load<SessionLogin>("feed", address)?.Password);
            Assert.Null(reopened.Load<SessionLogin>("feed", address + "/other"));
            Assert.Null(new CredentialVault(Path.Combine(root, "other.json")).Load<SessionLogin>("feed", address));
            Assert.True(vault.Store("feed", address, new SessionLogin("fixture", "replacement")));
            Assert.Equal("replacement", reopened.Load<SessionLogin>("feed", address)?.Password);
        }
        finally { Assert.True(vault.Forget("feed", address)); }
        Assert.Null(vault.Load<SessionLogin>("feed", address));
    }

    [Fact]
    public void AuthenticationChoicePersistsWithoutSecrets()
    {
        var feed = Feed.Create("Remote", "https://registry.invalid/index.json") with { Authentication = FeedAuth.Token };
        var prefs = new Preferences { FileName = Path.Combine(root, "prefs.json"), Sources = [feed] };
        prefs.OpenCatalog(feed, new SessionLogin("fixture-user", "fixture-secret"));
        prefs.Save();
        var saved = File.ReadAllText(prefs.FileName);
        Assert.DoesNotContain("fixture-secret", saved);
        Assert.DoesNotContain("fixture-user", saved);
        var reopened = Preferences.Load(out _, prefs.FileName);
        var restored = Assert.Single(reopened.Sources);
        Assert.Equal(FeedAuth.Token, restored.Authentication);
        foreach (var mode in new[] { FeedAuth.Basic, FeedAuth.Token, FeedAuth.GitLab, FeedAuth.Config })
            Assert.Throws<InvalidOperationException>(() => reopened.OpenCatalog(restored with { Authentication = mode }));
        reopened.OpenCatalog(restored with { Authentication = FeedAuth.Anonymous });
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public void WrappedAuthenticationErrorsHideServerText(int status)
    {
        var ex = new Exception("protocol", new HttpRequestException("private details", null, (System.Net.HttpStatusCode)status));
        var error = Shell.AuthenticationError(ex);
        Assert.Contains(status.ToString(), error);
        Assert.DoesNotContain("private details", error);
    }

    [Fact]
    public void RejectsSensitiveAddresses()
    {
        Assert.Throws<ArgumentException>(() => Feed.Create("A", "https://user:token@example.org/index.json"));
        Assert.Throws<ArgumentException>(() => Feed.Create("A", "https://example.org/index.json?token=abc"));
    }

    public void Dispose() => Directory.Delete(root, true);
}
