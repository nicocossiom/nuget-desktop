using NuGetDesktop;
using Xunit;

public class GitHubLiveTests
{
    sealed class LiveGitHubFactAttribute : FactAttribute
    {
        public LiveGitHubFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("NUGET_TEST_GITHUB_USER")))
                Skip = "Set NUGET_TEST_GITHUB_USER to check a remembered GitHub account.";
        }
    }

    [LiveGitHubFact]
    public async Task ReadPersonalRegistry()
    {
        var user = Environment.GetEnvironmentVariable("NUGET_TEST_GITHUB_USER");
        if (string.IsNullOrEmpty(user)) return;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "NuGetDesktop", "preferences.json");
        var login = new CredentialVault(path).Load<SessionLogin>("github", user);
        Assert.NotNull(login);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var ct = timeout.Token;
        var profile = await GitHubPackages.Verify(GitHubPackages.Http, login.Password, ct);
        Assert.Equal(user, profile.User);
        var page = await new Catalog(GitHubPackages.Source(user, user), login).Search("", true, null, 0, 10, ct);
        Assert.Equal(0, page.Unavailable);
        Console.WriteLine($"Registry results: {page.Items.Count}");
        await GitHubPackages.Organizations(GitHubPackages.Http, login, ct);
    }
}
