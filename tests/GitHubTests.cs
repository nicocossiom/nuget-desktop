using System.Net;
using NuGetDesktop;
using Xunit;

public class GitHubTests
{
    sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(respond(request));
    }

    [Fact]
    public void EncryptedUserSetupPreservesAccountBinding()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "NuGet.Config");
            var feed = GitHubPackages.Source("team-a", "alice");
            var login = new SessionLogin("alice", "fixture-password");
            GroupFeeds.AddToUserConfig(path, feed, login);
            Assert.DoesNotContain(login.Password, File.ReadAllText(path));
            var settings = NuGet.Configuration.Settings.LoadSpecificSettings(root.FullName, "NuGet.Config");
            var source = Assert.Single(new NuGet.Configuration.PackageSourceProvider(settings).LoadPackageSources());
            Assert.Equal(feed.Address, source.Source);
            Assert.True(source.Credentials?.Password == login.Password);
            Assert.Throws<InvalidOperationException>(() => GroupFeeds.AddToUserConfig(path, feed, new("bob", "another")));
            var prefs = new Preferences { FileName = Path.Combine(root.FullName, "prefs.json"), Sources = [feed],
                RememberedGitHub = [new("alice", true, null), new("bob", false, null)] };
            prefs.Save();
            var restored = Preferences.Load(out _, prefs.FileName);
            Assert.Equal(2, restored.RememberedGitHub.Count);
            Assert.Equal(feed, Assert.Single(restored.Sources));
        }
        finally { root.Delete(true); }
    }

    [Theory]
    [InlineData("read:packages", false)]
    [InlineData("read:packages, write:packages", true)]
    public async Task AccountAndOrganizations(string scopes, bool write)
    {
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("api.github.com", request.RequestUri!.Host);
            Assert.Equal("Bearer fixture", request.Headers.Authorization!.ToString());
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(request.RequestUri.AbsolutePath == "/user"
                    ? """{"login":"alice"}""" : """[{"login":"team-a"},{"login":"../bad"}]""")
            };
            response.Headers.Add("X-OAuth-Scopes", scopes);
            response.Headers.Add("GitHub-Authentication-Token-Expiration", "2030-01-03 12:00:00 UTC");
            return response;
        }));
        var profile = await GitHubPackages.Verify(http, "fixture", default);
        Assert.Equal("alice", profile.User);
        Assert.Equal(write, profile.Write);
        Assert.Equal(2030, profile.Expires?.Year);
        Assert.Equal("team-a", Assert.Single(await GitHubPackages.Organizations(http, new("alice", "fixture"), default)));
    }

    [Fact]
    public async Task RejectMissingPermissions()
    {
        using var http = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => GitHubPackages.Verify(http, "fixture", default));
    }

    [Fact]
    public async Task AccountBindingAndUpload()
    {
        var source = GitHubPackages.Source("team-a", "alice");
        var state = new Preferences();
        var login = new SessionLogin("alice", "fixture");
        Assert.Throws<InvalidOperationException>(() => state.OpenCatalog(source, new("bob", "other")));
        Assert.Throws<InvalidOperationException>(() => state.OpenCatalog(source with { Address = "https://example.org/team-a/index.json" }, login));
        Assert.Throws<InvalidOperationException>(() => GitHubPackages.ValidateRepository(source.Address, "https://github.com/team-b/project"));
        GitHubPackages.ValidateRepository(source.Address, "https://github.com/Team-A/project");
        var catalog = state.OpenCatalog(source, login);
        int calls = 0;
        using var http = new HttpClient(new Handler(request =>
        {
            calls++;
            Assert.Equal("fixture", request.Headers.GetValues("X-NuGet-ApiKey").Single());
            return new HttpResponseMessage(HttpStatusCode.Created);
        }));
        var package = Workflow.Fixture("1.0.0");
        await catalog.Upload(http, package, "https://nuget.pkg.github.com/team-a/", "", default);
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.Upload(http, package, "https://other.invalid/team-a/", "", default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => catalog.Upload(http, package, "https://nuget.pkg.github.com/team-b/", "", default));
        Assert.Equal(1, calls);
    }
}
