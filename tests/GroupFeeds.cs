using NuGet.Configuration;
using NuGetDesktop;
using Xunit;

public class GroupFeedTests
{
    [Fact]
    public void ProviderKeepsRotatingTokensOutOfConfig()
    {
        if (OperatingSystem.IsWindows() || OperatingSystem.IsLinux() &&
            Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS") == null) return;
        var root = Directory.CreateTempSubdirectory();
        var path = Path.Combine(root.FullName, "NuGet.Config");
        var feed = Feed.Create("A/Sub", "https://git.invalid/api/v4/groups/4/-/packages/nuget/index.json");
        try
        {
            GroupFeeds.AddToUserConfig(path, feed, new("tester", "fixture-password"));
            Assert.True(File.Exists(Path.Combine(root.FullName, "plugins/netcore/CredentialProvider.NuGetDesktop/CredentialProvider.NuGetDesktop.dll")));
            Assert.DoesNotContain("fixture-password", File.ReadAllText(path));
            Assert.Equal("fixture-password", NuGetAccess.Read(path, feed.Address)?.Password);
            Assert.Null(NuGetAccess.Read(path, feed.Address + "/other"));
            Assert.Throws<InvalidOperationException>(() => GroupFeeds.AddToUserConfig(path, feed, new("other", "different")));
            Assert.Single(GroupFeeds.ReplaceToken(path, new Uri("https://git.invalid"), "tester", "fixture-password", "new-key"));
            Assert.Equal("new-key", NuGetAccess.Read(path, feed.Address)?.Password);
            Assert.DoesNotContain("new-key", File.ReadAllText(path));
        }
        finally
        {
            new CredentialVault(path).Forget("nuget", feed.Address);
            root.Delete(true);
        }
    }

    sealed class Handler : HttpMessageHandler
    {
        internal readonly List<string> Calls = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            var uri = req.RequestUri!;
            Calls.Add(uri.AbsolutePath);
            var body = uri.AbsolutePath switch
            {
                "/api/v4/groups" => """[{"id":2,"full_path":"A/Sub"},{"id":1,"full_path":"A"},{"id":3,"full_path":"AB"},{"id":4,"full_path":"AB/Sub"}]""",
                "/api/v4/groups/3/packages" => "[]",
                "/api/v4/groups/1/packages" or "/api/v4/groups/4/packages" => """[{"package_type":"nuget"}]""",
                _ => throw new Exception("Unexpected subgroup request")
            };
            return Task.FromResult(new HttpResponseMessage { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task RecommendsHighestNonemptyGroupWithoutSiblingPrefixCollisions()
    {
        var handler = new Handler();
        using var http = new HttpClient(handler);
        var result = await GroupFeeds.Find(http, new Uri("https://git.invalid"), "fixture", default);
        Assert.Equal(new[] { "A", "AB/Sub" }, result.Feeds.Select(f => f.Name));
        Assert.Equal(4, handler.Calls.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AddsEncryptedCredentialWithoutChangingOtherSettings(bool existing)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "NuGet.Config");
            const string original = """<configuration><packageSources><add key="Other" value="https://example.test/" /></packageSources><packageSourceMapping><packageSource key="Other"><package pattern="Other.*" /></packageSource></packageSourceMapping></configuration>""";
            var feed = Feed.Create("A/Sub", "https://git.invalid/api/v4/groups/4/-/packages/nuget/index.json");
            var before = existing ? original.Replace("</packageSources>", $"<add key=\"{feed.Name}\" value=\"{feed.Address}\" /></packageSources>") : original;
            File.WriteAllText(path, before);
            var login = new SessionLogin("tester", "fixture-password");
            GroupFeeds.AddToUserConfig(path, feed, login);
            var xml = File.ReadAllText(path);
            Assert.DoesNotContain(login.Password, xml);
            Assert.Contains("Other.*", xml);
            Assert.Equal(before, File.ReadAllText(Assert.Single(root.GetFiles("*.bak")).FullName));
            var sources = new PackageSourceProvider(Settings.LoadSpecificSettings(root.FullName, "NuGet.Config")).LoadPackageSources().ToList();
            Assert.Equal(2, sources.Count);
            Assert.True(sources.Single(s => s.Name == feed.Name).Credentials?.Password == login.Password);
            Assert.Throws<InvalidOperationException>(() => GroupFeeds.AddToUserConfig(path, feed, login));
            Assert.Equal(xml, File.ReadAllText(path));
        }
        finally { root.Delete(true); }
    }
}
