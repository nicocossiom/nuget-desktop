using NuGetDesktop;
using NuGet.Configuration;
using Xunit;

public class RotationTests
{
    sealed class Handler : HttpMessageHandler
    {
        public int Posts;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
        {
            Assert.Equal("git.invalid", req.RequestUri!.Host);
            if (req.Method == HttpMethod.Get)
            {
                Assert.Equal("/api/v4/personal_access_tokens/self", req.RequestUri.AbsolutePath);
                return new() { Content = new StringContent("""{"active":true,"id":1,"scopes":["api"],"expires_at":"2026-02-01","created_at":"2026-01-01T10:00:00Z"}""") };
            }
            Posts++;
            Assert.Equal(HttpMethod.Post, req.Method);
            Assert.Equal("/api/v4/personal_access_tokens/self/rotate", req.RequestUri.AbsolutePath);
            Assert.Equal("fixture", req.Headers.GetValues("PRIVATE-TOKEN").Single());
            Assert.Equal("expires_at=2026-02-25", await req.Content!.ReadAsStringAsync(ct));
            return new() { Content = new StringContent("""{"id":2,"token":"replacement","expires_at":"2026-02-25"}""") };
        }
    }

    [Fact]
    public async Task OnlyRenewsDuringWindowAndPreservesLifetime()
    {
        var handler = new Handler();
        using var http = new HttpClient(handler);
        var server = new Uri("https://git.invalid");
        var plan = await RotationPlan.Inspect(http, server, "fixture", default);
        Assert.Equal(new DateOnly(2026,1,25), plan.Due);
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.Rotate(http, server, "fixture", plan.Due.AddDays(-1)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.Rotate(http, server, "fixture", plan.Expires));
        var result = await plan.Rotate(http, server, "fixture", plan.Due);
        Assert.Equal(1, handler.Posts);
        Assert.Equal("replacement", result.Token);
        Assert.Equal(new RotationPlan(2, new DateOnly(2026,2,25), 31), result.Plan);
    }

    [Fact]
    public async Task ManualRenewalCanExtendShortTokenBeforeDueDate()
    {
        var handler = new Handler();
        using var http = new HttpClient(handler);
        var plan = new RotationPlan(1, new DateOnly(2026,1,29), 3);
        var today = new DateOnly(2026,1,26);
        Assert.False(plan.IsExpired(today));
        Assert.True(plan.IsExpired(plan.Expires));
        var result = await plan.Rotate(http, new Uri("https://git.invalid"), "fixture", today, 30);
        Assert.Equal(30, result.Plan.Days);
        Assert.Equal(today.AddDays(30), result.Plan.Expires);
        await Assert.ThrowsAsync<InvalidOperationException>(() => plan.Rotate(http, new Uri("https://git.invalid"), "fixture", plan.Expires, 30));
        Assert.Equal(1, handler.Posts);
    }

    sealed class Response(int code, string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage((System.Net.HttpStatusCode)code) { Content = new StringContent(json) });
    }

    [Theory]
    [InlineData(401, "", true)]
    [InlineData(200, "{\"active\":false}", true)]
    [InlineData(200, "{\"active\":true,\"revoked\":true}", true)]
    [InlineData(403, "", false)]
    [InlineData(503, "", false)]
    public async Task ReconnectOnlyOnRejectedCredentials(int code, string payload, bool rejected)
    {
        using var http = new HttpClient(new Response(code, payload));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() =>
            RotationPlan.Inspect(http, new Uri("https://git.invalid"), "fixture", default));
        Assert.Equal(rejected, RotationPlan.Rejected(error));
        Assert.False(RotationPlan.Rejected(new TaskCanceledException()));
    }

    [Fact]
    public void ReplacesOnlyMatchingEncryptedSources()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "NuGet.Config");
            foreach (var (name, host, token) in new[] { ("A","git","old-key"), ("B","git","different"), ("C","other","old-key"), ("D","git","old-key") })
                GroupFeeds.AddToUserConfig(path, Feed.Create(name, $"https://{host}.invalid/api/v4/groups/{name}/-/packages/nuget/index.json"), new SessionLogin("tester", token));
            var changed = GroupFeeds.ReplaceToken(path, new Uri("https://git.invalid"), "tester", "old-key", "new-key");
            Assert.Equal(2, changed.Count);
            Assert.DoesNotContain("new-key", File.ReadAllText(path));
            var sources = new PackageSourceProvider(Settings.LoadSpecificSettings(root.FullName, "NuGet.Config")).LoadPackageSources();
            Assert.Equal(4, sources.Count());
            foreach (var source in sources)
                Assert.Equal(source.Name switch { "C" => "old-key", "B" => "different", _ => "new-key" }, source.Credentials!.Password);
        }
        finally { root.Delete(true); }
    }
}
