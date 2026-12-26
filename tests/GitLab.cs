using NuGetDesktop;
using System.Text.Json;
using Xunit;

public class GitLabTests
{
    [Theory]
    [InlineData(true, true, FeedAuth.Config)]
    [InlineData(true, false, FeedAuth.GitLab)]
    [InlineData(false, true, FeedAuth.GitLab)]
    [InlineData(false, false, FeedAuth.GitLab)]
    public void BrowserSignInPreservesConfiguredRegistryAccess(bool oauth, bool configured, FeedAuth expected)
        => Assert.Equal(expected, GitLabRegistry.RegistryAuth(oauth, configured));

    [Fact]
    public void SharedClientsAreScopedToExactHttpsOrigins()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "gitlab-oauth.json");
            Assert.Empty(GitLabOAuth.SharedClients(dir.FullName));
            File.WriteAllText(file, """{"https://Git.invalid":"one","https://git.invalid:8443/":"two","http://git.invalid":"three","https://example.invalid/path":"four"}""");
            var clients = GitLabOAuth.SharedClients(dir.FullName);
            Assert.Equal(2, clients.Count);
            Assert.Equal("one", clients["https://git.invalid/"]);
            Assert.Equal("two", clients["https://git.invalid:8443/"]);
            File.WriteAllText(file, "{");
            Assert.Empty(GitLabOAuth.SharedClients(dir.FullName));
        }
        finally { dir.Delete(true); }
    }

    sealed class LiveGitLabFactAttribute : FactAttribute
    {
        public LiveGitLabFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NUGET_TEST_GITLAB_GROUP")))
                Skip = "Set NUGET_TEST_GITLAB_GROUP to run the read-only GitLab registry check.";
        }
    }

    [LiveGitLabFact]
    public async Task GroupDownloadMatchesProject()
    {
        static string Setting(string key) => Environment.GetEnvironmentVariable("NUGET_TEST_GITLAB_" + key)
            ?? throw new InvalidOperationException($"Missing GitLab test setting {key}.");
        var group = Feed.Create("Group", Setting("GROUP"));
        Assert.True(group.GitLabGroup);
        var server = Assert.IsType<Uri>(GitLabRegistry.Server(group));
        var projectId = long.Parse(Setting("PROJECT"));
        var project = Feed.Create("Project", new Uri(server, $"/api/v4/projects/{projectId}/packages/nuget/index.json").AbsoluteUri);
        var package = Setting("PACKAGE");
        var version = NuGet.Versioning.NuGetVersion.Parse(Setting("VERSION"));
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        var ct = limit.Token;
        using var cli = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("glab")
        {
            ArgumentList = { "config", "get", "token", "--host", server.Authority },
            RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true
        })!;
        var token = (await cli.StandardOutput.ReadToEndAsync(ct)).Trim();
        await cli.WaitForExitAsync(ct);
        Assert.Equal(0, cli.ExitCode);
        Assert.False(string.IsNullOrEmpty(token));

        // Bearer authenticates the REST API. Let the app handle NuGet credentials and
        // follow group registration metadata to the owning project's package URL.
        var user = await GitLabRegistry.Get(GitLabRegistry.Http, server, "user", token, ct);
        var login = new SessionLogin(user.GetProperty("username").GetString()!, token);
        async Task<byte[]> DownloadHash(Feed feed)
        {
            var catalog = new Catalog(feed, login);
            var versions = await catalog.Versions(package, ct);
            var match = Assert.Single(versions, item => item.Identity.Version.Equals(version));
            Assert.Equal(package, match.Identity.Id, ignoreCase: true);
            var archive = await catalog.OpenVersion(match.Identity, ct);
            using var stream = archive.Open();
            return await System.Security.Cryptography.SHA256.HashDataAsync(stream, ct);
        }
        Assert.Equal(await DownloadHash(group), await DownloadHash(project));
    }

    sealed class Handler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal("Bearer example", request.Headers.Authorization?.ToString());
            Assert.Equal("/api/v4/groups/683/projects", request.RequestUri!.AbsolutePath);
            Assert.Contains("include_subgroups=true", request.RequestUri.Query);
            Assert.Contains("search=a%26b", request.RequestUri.Query);
            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent("""[{"id":42,"path_with_namespace":"group/sub/repo","avatar_url":"https://other.invalid/private.png","web_url":"https://other.invalid"}]""") });
        }
    }
    [Fact]
    public async Task GroupUsesSelectedProjectOnSameServer()
    {
        using var http = new HttpClient(new Handler());
        var group = Feed.Create("Group", "https://git.invalid/api/v4/groups/683/-/packages/nuget/index.json");
        var server = GitLabRegistry.Server(group)!;
        var streamed = new List<Feed>();
        var avatars = new Dictionary<Feed, Uri>();
        var projects = await GitLabRegistry.Discover(http, server, "example", group, false, "a&b", default, streamed.Add, avatars.Add);
        Assert.Equal("https://git.invalid/api/v4/projects/42/avatar", avatars[projects.Single()].AbsoluteUri);
        Assert.Equal(projects, streamed);
        var project = Assert.Single(projects);
        Assert.Equal("https://git.invalid/api/v4/projects/42/packages/nuget/index.json", project.Address);
        Assert.Equal(server, GitLabRegistry.Server(project));
        await Assert.ThrowsAsync<ArgumentException>(() => GitLabRegistry.Discover(http, new Uri("https://other.invalid"), "example", group, false, "", default));
        var json = JsonSerializer.Deserialize<JsonElement>("""{"package_registry_access_level":"disabled","permissions":{"project_access":{"access_level":20},"group_access":{"access_level":30}}}""");
        Assert.Equal("Developer", GitLabRegistry.Access(json));
        Assert.True(GitLabRegistry.Disabled(json));
    }
}
