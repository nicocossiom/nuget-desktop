using NuGetDesktop;
using System.Net;
using Xunit;

public sealed class Publishing
{
    [Fact]
    public async Task ReviewsVersionsAndRechecksBeforeWriting()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var feed = new Feed("Test", root.FullName);
            var candidate = Workflow.Fixture("2.0.0");
            Catalog.VersionReview? result = null;
            async Task<string> Review() => await new Catalog(feed).CheckDestination(candidate, default, v => result = v);
            await Review();
            Assert.Equal("New package", result?.Description);
            async Task Seed(string version)
            {
                var item = Workflow.Fixture(version);
                await item.Save(Path.Combine(root.FullName, item.FileName), default);
            }
            await Seed("2.0.0-rc.2");
            await Seed("2.0.0-rc.10");
            var endpoint = await Review();
            Assert.Equal("Upgrade from 2.0.0-rc.10", result?.Description);
            await Seed("2.1.0");
            await Assert.ThrowsAsync<InvalidOperationException>(() => new Catalog(feed).Publish(candidate, endpoint, "", default, result));
            Assert.False(File.Exists(endpoint));
            await Review();
            Assert.True(result?.Older);
            await new Catalog(feed).Publish(candidate, endpoint, "", default, result);
            await Assert.ThrowsAsync<InvalidOperationException>(Review);
        }
        finally { root.Delete(true); }
    }
    [Theory]
    [InlineData("https://packages.invalid", "https://packages.invalid/api/v2/package/")]
    [InlineData("https://packages.invalid:9443/nuget/MyFeed", "https://packages.invalid:9443/nuget/MyFeed/")]
    [InlineData("https://packages.invalid/api/v2/", "https://packages.invalid/api/v2/")]
    public void V2PushUsesNuGetEndpointRules(string source, string expected) =>
        Assert.Equal(expected, Catalog.V2PublishUrl(new Uri(source)));

    [Theory]
    [InlineData("http://packages.invalid/feed")]
    [InlineData("https://user@packages.invalid/feed")]
    [InlineData("https://packages.invalid/feed?key=value")]
    [InlineData("https://packages.invalid/feed#fragment")]
    public void RejectsUnsafeV2Destinations(string source) =>
        Assert.Throws<NotSupportedException>(() => Catalog.V2PublishUrl(new Uri(source)));

    [Fact]
    public async Task ConfiguredV2CredentialsStayOnTheFeedOrigin()
    {
        var feed = Feed.Create("Private", "https://packages.invalid/feed");
        var credentials = new NuGet.Configuration.PackageSourceCredential(feed.Name, "fixture", "password", true, "basic");
        var catalog = new Catalog(feed, configured: credentials);
        using var http = new HttpClient(new Capture(request =>
        {
            var expected = request.RequestUri!.GetLeftPart(UriPartial.Authority) == "https://packages.invalid";
            Assert.Equal(expected, request.Headers.Authorization?.Scheme == "Basic");
            return Task.CompletedTask;
        }));
        var archive = Workflow.Fixture("1.0.0");
        foreach (var endpoint in new[] { "https://packages.invalid/feed/", "https://other.invalid/feed/", "http://packages.invalid/feed/" })
            await catalog.Upload(http, archive, endpoint, "", default);
    }

    [Fact]
    public void GitLabUsesDirectoryUrlsOnlyForTheSelectedProject()
    {
        const string project = "https://git.invalid/api/v4/projects/42/packages/nuget";
        var feed = Feed.Create("GitLab", project + "/index.json");
        var catalog = new Catalog(feed);
        Assert.Equal("https://git.invalid/team/sub/repo/", Shell.RepositoryLink(feed, "team/sub/repo")?.AbsoluteUri);
        Assert.Equal("https://git.invalid/team/sub/repo/-/packages", Shell.RegistryLink(feed, "team/sub/repo")?.AbsoluteUri);
        Assert.Null(Shell.RegistryLink(feed, "../repo"));
        Assert.Null(Shell.RegistryLink(feed, "//example.org/repo"));
        foreach (var endpoint in new[] { project, project + "/symbolpackage" })
        {
            Assert.Equal(endpoint + "/", catalog.PublishUrl(new Uri(endpoint)));
            Assert.Equal(endpoint + "/", catalog.PublishUrl(new Uri(endpoint + "/")));
        }
        foreach (var other in new[] { project.Replace("42", "43"), project.Replace("git.", "other."), project + "/custom" })
            Assert.Equal(other, catalog.PublishUrl(new Uri(other)));
    }

    sealed class Capture(Func<HttpRequestMessage, Task> inspect) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            await inspect(request);
            return new(HttpStatusCode.Created);
        }
    }

    [Theory]
    [InlineData("registry.invalid", true)]
    [InlineData("other.invalid", false)]
    public async Task UploadUsesReviewedBytesAndScopesBasicCredentials(string host, bool sameOrigin)
    {
        var feed = Feed.Create("Private", "https://registry.invalid/project/index.json");
        var client = new Catalog(feed, new SessionLogin("fixture", "fake-token"));
        var archive = Workflow.Fixture("1.2.3");
        var endpoint = $"https://{host}/publish";
        using var http = new HttpClient(new Capture(async request =>
        {
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.Equal(endpoint, request.RequestUri!.AbsoluteUri);
            Assert.Equal(sameOrigin, request.Headers.Authorization?.Scheme == "Basic");
            Assert.Equal("test-key", Assert.Single(request.Headers.GetValues("X-NuGet-ApiKey")));
            var content = Assert.Single(Assert.IsType<MultipartFormDataContent>(request.Content));
            using var expected = new MemoryStream();
            await archive.Open().CopyToAsync(expected);
            Assert.Equal(expected.ToArray(), await content.ReadAsByteArrayAsync());
        }));
        await client.Upload(http, archive, endpoint, "test-key", default);
    }

    [Fact]
    public async Task RejectsGroupAndDisabledDestinationsBeforeNetworkAccess()
    {
        var archive = Workflow.Fixture("1.2.3");
        var feed = Feed.Create("Group", "https://registry.invalid/api/v4/groups/1/-/packages/nuget/index.json");
        await Assert.ThrowsAsync<InvalidOperationException>(() => new Catalog(feed).CheckDestination(archive, default));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Catalog(feed with { Enabled = false }).CheckDestination(archive, default));
    }
}
