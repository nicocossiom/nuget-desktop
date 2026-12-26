using NuGetDesktop;
using Xunit;

public sealed class PackageDiskTests : IDisposable
{
    readonly DirectoryInfo folder = Directory.CreateTempSubdirectory("NuGetDesktop-Cache-");
    PackageDisk Store(long budget = 1024 * 1024) => new(Path.Combine(folder.FullName, "preferences.json"), budget);
    public void Dispose() => folder.Delete(true);

    [Fact]
    public async Task ReopenWithoutNetworkAndRespectScope()
    {
        var original = Store();
        var package = Workflow.Fixture("1.2.3");
        await original.Save("feed-a/user-a", package, original.Generation, default);
        var reopened = Store();
        var catalog = new Catalog(new Feed("Test", "https://example.invalid/index.json"))
        {
            Persistence = (reopened, "feed-a/user-a", reopened.Generation)
        };
        var cached = await catalog.OpenVersion(package.Identity, default);
        Assert.Equal("# Hello", cached.Preview("README.md"));
        Assert.Null(await reopened.Find("feed-b/user-a", package.Identity, TimeSpan.FromDays(1), default));
        Assert.Null(await reopened.Find("feed-a/user-b", package.Identity, TimeSpan.FromDays(1), default));
        var entry = Assert.Single(folder.GetFiles("*.cache", SearchOption.AllDirectories));
        File.SetLastWriteTimeUtc(entry.FullName, DateTime.UtcNow.AddHours(-2));
        Assert.Null(await reopened.Find("feed-a/user-a", package.Identity, TimeSpan.FromHours(1), default));
        await File.WriteAllTextAsync(entry.FullName, "corrupt");
        Assert.Null(await reopened.Find("feed-a/user-a", package.Identity, TimeSpan.FromDays(1), default));
    }

    [Fact]
    public async Task ClearingPreventsLateWritesAndEvictsOverBudget()
    {
        var package = Workflow.Fixture("1.0.0");
        var disk = Store(package.Length);
        await disk.Save("one", package, disk.Generation, default);
        await disk.Save("two", package, disk.Generation, default);
        Assert.Single(folder.GetFiles("*.cache", SearchOption.AllDirectories));
        var epoch = disk.Generation;
        await disk.Clear();
        await disk.Save("one", package, epoch, default);
        Assert.Empty(folder.GetFiles("*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task SignOutRemovesPrivateCopiesAndKeepsPublicOnes()
    {
        var disk = Store();
        var package = Workflow.Fixture("1.0.0");
        const string scope = "https://api.nuget.org/v3/index.json\nAnonymous\n";
        await disk.Save(scope, package, disk.Generation, default);
        await disk.Save("private", package, disk.Generation, default);
        await disk.Image(new Uri("https://images.example.org/icon"), () => Task.FromResult<byte[]?>([1, 2]), 100, default);
        Assert.Single(folder.GetFiles("image-*.cache", SearchOption.AllDirectories));
        await disk.Clear(otherOnly: true);
        Assert.Empty(folder.GetFiles("image-*.cache", SearchOption.AllDirectories));
        Assert.NotNull(await disk.Find(scope, package.Identity, TimeSpan.FromDays(1), default));
        Assert.Null(await disk.Find("private", package.Identity, TimeSpan.FromHours(1), default));
    }

    [Fact]
    public async Task LandingSurvivesRestartAndRejectsBadData()
    {
        var disk = Store();
        var card = new PackageCard("Fixture", "1.0.0", "Example", "Test", "dotnet", 42, null, null, ["net8.0"]);
        await disk.SaveLanding(25, [card], disk.Generation, default);
        var cached = Assert.Single(await Store().Landing(25, default));
        Assert.Equal(card.Identity, cached.Identity);
        Assert.Equal(card.Frameworks, cached.Frameworks);
        Assert.Empty(await Store().Landing(50, default));
        await File.WriteAllTextAsync(Assert.Single(folder.GetFiles("*.cache", SearchOption.AllDirectories)).FullName, "{");
        Assert.Empty(await Store().Landing(25, default));
        Assert.False(PackageDisk.Public(new Feed("nuget.org", "https://api.nuget.org.example/index.json")));
        Assert.True(new Preferences().CacheOtherFeeds);
        var settings = Path.Combine(folder.FullName, "preferences.json");
        File.WriteAllText(settings, "{}");
        Assert.True(Preferences.Load(out _, settings).CacheOtherFeeds);
        new Preferences { FileName = settings, CacheOtherFeeds = false }.Save();
        Assert.False(Preferences.Load(out _, settings).CacheOtherFeeds);
    }
}
