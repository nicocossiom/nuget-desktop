using System.Net.Http.Headers;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace NuGetDesktop;

public record GitHubProfile(string User, bool Write, DateTimeOffset? Expires);

internal static class GitHubPackages
{
    internal static readonly HttpClient Http = new(OperatingSystem.IsBrowser() ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
        { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 2_000_000 };

    internal static bool Valid(string? name) => name is { Length: > 0 and <= 100 } &&
        name.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');

    internal static string? Owner(string address)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var u) || u.Scheme != "https" ||
            u.Authority != "nuget.pkg.github.com" || u.UserInfo + u.Query + u.Fragment != "" ||
            u.AbsolutePath.Split('/') is not ["", var owner, "index.json"] || !Valid(owner)) return null;
        return owner;
    }

    internal static Feed Source(string owner, string user)
    {
        if (!Valid(owner) || !Valid(user)) throw new ArgumentException("Enter a GitHub username or organization name.");
        return new Feed("GitHub · " + owner, $"https://nuget.pkg.github.com/{owner}/index.json")
            { Authentication = FeedAuth.GitHub, GitHubUser = user };
    }

    static async Task<HttpResponseMessage> Get(HttpClient http, string path, string token, CancellationToken ct, bool allowForbidden = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://api.github.com/" + path);
        request.Headers.UserAgent.ParseAdd("NuGetDesktop/1.0");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await http.SendAsync(request, ct);
        if (response.IsSuccessStatusCode || (allowForbidden && response.StatusCode == System.Net.HttpStatusCode.Forbidden)) return response;
        response.Dispose();
        throw new InvalidOperationException(response.StatusCode == System.Net.HttpStatusCode.Unauthorized
            ? "GitHub rejected the token. Check its expiration or create a new classic token."
            : "GitHub denied the request. Check token permissions, organization SSO and API limits.");
    }

    internal static async Task<GitHubProfile> Verify(HttpClient http, string token, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(token) || !token.All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            throw new ArgumentException("Enter a classic GitHub personal access token.");
        using var response = await Get(http, "user", token, ct);
        var scopes = response.Headers.TryGetValues("X-OAuth-Scopes", out var values)
            ? string.Join(",", values).Split(',', StringSplitOptions.TrimEntries) : [];
        bool write = scopes.Contains("write:packages");
        if (!write && !scopes.Contains("read:packages"))
            throw new InvalidOperationException("Use a classic token with read:packages or write:packages.");
        using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        var user = data.RootElement.GetProperty("login").GetString();
        if (!Valid(user)) throw new InvalidOperationException("Could not verify the GitHub username.");
        DateTimeOffset? expiry = null;
        if (response.Headers.TryGetValues("GitHub-Authentication-Token-Expiration", out var dates) &&
            DateTimeOffset.TryParse(dates.FirstOrDefault()?.Replace(" UTC", " +00:00"),
                System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var date)) expiry = date;
        return new(user!, write, expiry);
    }

    internal static async Task<List<string>> Organizations(HttpClient http, SessionLogin login, CancellationToken ct)
    {
        var result = new List<string>();
        var resource = "user/orgs";
        for (int page = 1; ; page++)
        {
            using var response = await Get(http, $"{resource}?per_page=100&page={page}", login.Password, ct,
                page == 1 && resource == "user/orgs");
            if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
            {
                resource = $"users/{Uri.EscapeDataString(login.User)}/orgs";
                page = 0;
                continue;
            }
            using var data = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            foreach (var org in data.RootElement.EnumerateArray())
                if (org.GetProperty("login").GetString() is { } name && Valid(name)) result.Add(name);
            if (page == 1 && result.Count == 0 && resource == "user/orgs")
            {
                resource = $"users/{Uri.EscapeDataString(login.User)}/orgs";
                page = 0;
                continue;
            }
            if (data.RootElement.GetArrayLength() < 100) return result;
        }
    }

    internal static void ValidateRepository(string address, string? repository)
    {
        if (Owner(address) is { } owner && Uri.TryCreate(repository, UriKind.Absolute, out var repo)
            && repo.Host == "github.com" && repo.Segments.Length >= 3 &&
            !owner.Equals(repo.Segments[1].TrimEnd('/'), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The GitHub repository owner in this package differs from the destination owner.");
    }
}

public sealed partial class Shell
{
    readonly Dictionary<string, (GitHubProfile Profile, SessionLogin Login)> github = new(StringComparer.OrdinalIgnoreCase);
    static Control GitHubMark(int size = 28)
    {
        var mark = new Avalonia.Controls.Shapes.Path { Data = Avalonia.Media.Geometry.Parse(
            "M12,1 A11,11 0 0 0 8.5,22.4 V20 C5,21 5,18 3.5,17 Q4.5,16.5 6,18 Q7,19 8.5,18.5 L9,17 C3,16 3,10 5.5,8 Q5,6 5.7,5 Q7,5 9,6.3 Q12,5.5 15,6.3 Q17,5 18.3,5 Q19,6 18.5,8 C21,10 21,16 15,17 Q16,18 15.5,22.4 A11,11 0 0 0 12,1 Z") };
        mark.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, mark.GetResourceObservable("Ink"));
        return new Viewbox { Width = size, Height = size, Child = mark };
    }

    Control GitHubConnections(MenuItem add, MenuItem gitLab)
    {
        var panel = Stack(12);
        var list = Stack(10);
        var toggle = Button("", null);
        var token = new TextBox { Name = "GitHubToken", PasswordChar = '•', PlaceholderText = L("Classic personal access token") };
        var write = new CheckBox { Content = L("Request publishing access (write:packages)") };
        var remember = new CheckBox { Content = RememberLabel, IsChecked = true };
        if (OperatingSystem.IsBrowser()) write.IsVisible = false;
        var create = ActionButton("Create token", "M10,3 V17 M3,10 H17", () => Work("Opening GitHub", async _ =>
        {
            var scope = write.IsChecked == true ? "write:packages" : "read:packages";
            await Launcher.LaunchUriAsync(new Uri($"https://github.com/settings/tokens/new?description=NuGet%20Desktop&scopes={scope}"));
        }));
        var cancel = Button("Cancel", null);
        var connect = ActionButton("Connect", PlugIcon, null, true);
        var form = Card(Stack(10, Columns("*,Auto", Row(GitHubMark(), Label("Connect GitHub.com", 18)), cancel),
            Label(L("Create a classic token in your browser with read:packages. For organizations using SSO, authorize the token there. Paste it below to verify its permissions."), 13, "Muted"),
            new TextBlock { IsVisible = OperatingSystem.IsBrowser(), TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                Text = "GitHub may allow account discovery but block NuGet registry requests through CORS." },
            write, create, token, remember, connect));
        form.IsVisible = false;
        gitLab.Click += (_, _) => { active?.Cancel(); form.IsVisible = false; token.Text = ""; };
        add.Click += (_, _) => { form.IsVisible = true; token.Focus(); };
        cancel.Click += (_, _) => { active?.Cancel(); form.IsVisible = false; token.Text = ""; };
        connect.Click += (_, _) => Work("Verifying GitHub account", async ct =>
        {
            var secret = token.Text?.Trim() ?? "";
            token.Text = "";
            var profile = await GitHubPackages.Verify(GitHubPackages.Http, secret, ct);
            ct.ThrowIfCancellationRequested();
            var prior = state.RememberedGitHub.Find(p => p.User.Equals(profile.User, StringComparison.OrdinalIgnoreCase));
            if (prior != null) profile = profile with { User = prior.User };
            var login = new SessionLogin(profile.User, secret);
            bool persist = remember.IsChecked == true;
            if (persist && !await StoreLogin("github", profile.User, login, profile))
            {
                if (!OperatingSystem.IsBrowser() || prior != null)
                    throw new InvalidOperationException("Secure storage unavailable. Uncheck Remember to connect for this session.");
                persist = false;
                status.Text = "Browser vault unavailable. Using this tab only.";
            }
            if (!persist && prior != null && !await ForgetLogin("github", prior.User))
                throw new InvalidOperationException("Could not remove the previous saved credential.");
            if (prior != null) state.RememberedGitHub.Remove(prior);
            if (persist) state.RememberedGitHub.Add(profile);
            github[profile.User] = (profile, login);
            Save();
            form.IsVisible = false;
            write.IsChecked = false;
            list.IsVisible = true;
            Draw();
            await ForgetPrivateCache();
        });
        void Header() => toggle.Content = Row(Glyph(list.IsVisible ? "M4,7 L10,13 16,7" : "M7,4 L13,10 7,16"),
            GitHubMark(), Label("GitHub", 17), Label(github.Count.ToString(), 13, "Muted"));
        toggle.Click += (_, _) => { list.IsVisible = !list.IsVisible; Header(); };
        void Draw()
        {
            Header();
            toggle.IsVisible = github.Count > 0;
            list.Children.Clear();
            foreach (var (profile, login) in github.Values)
            {
                var user = login.User;
                var saved = state.RememberedGitHub.Contains(profile);
                var signOut = Button("Sign out", () => Work("Signing out", async _ =>
                {
                    if (saved && !await ForgetLogin("github", user)) throw new InvalidOperationException("Could not remove the saved credential.");
                    github.Remove(user);
                    state.RememberedGitHub.Remove(profile);
                    Save(); Draw();
                    await ForgetPrivateCache();
                }));
                var owners = Stack(8);
                var manual = new TextBox { PlaceholderText = L("Organization or username") };
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                void Offer(string name)
                {
                    if (!GitHubPackages.Valid(name)) { status.Text = "Enter a GitHub organization or username."; return; }
                    if (!seen.Add(name)) return;
                    owners.Children.Add(GitHubOwner(name, login));
                }
                Offer(user);
                foreach (var feed in state.Sources.Where(f => string.Equals(f.GitHubUser, user, StringComparison.OrdinalIgnoreCase)))
                    if (GitHubPackages.Owner(feed.Address) is { } owner) Offer(owner);
                var discover = Button("Find organizations", () => Work("Finding organizations", async ct =>
                {
                    var names = await GitHubPackages.Organizations(GitHubPackages.Http, login, ct);
                    ct.ThrowIfCancellationRequested();
                    foreach (var name in names) Offer(name);
                    if (names.Count == 0) status.Text = "No visible organizations. Enter an owner below or grant read:org for private memberships.";
                }));
                var card = Stack(10, Columns("*,Auto", Row(GitHubMark(), Stack(3, Label($"GitHub · @{user}", 17),
                    Label((profile.Write ? "Read and publish" : "Read only") + " · " + (saved ? CredentialVault.Name : "This session"), 13, "Muted"))), signOut));
                if (profile.Expires is { } expiry)
                    card.Children.Add(Label((expiry <= DateTimeOffset.UtcNow ? "Expired · Reconnect" : "Expires") + $" · {expiry:u}", 13,
                        expiry < DateTimeOffset.UtcNow.AddDays(14) ? "Fail" : "Muted"));
                card.Children.Add(discover);
                card.Children.Add(Columns("*,Auto", manual, Button("Show feed", () => Offer(manual.Text?.Trim() ?? ""))));
                card.Children.Add(owners);
                list.Children.Add(Card(card));
            }
        }
        Draw();
        panel.Children.Add(form); panel.Children.Add(toggle); panel.Children.Add(list);
        return panel;
    }

    Control GitHubOwner(string owner, SessionLogin login)
    {
        var row = Stack(8);
        var feed = GitHubPackages.Source(owner, login.User);
        var avatar = new Border { Width = 24, Height = 24, Child = GitHubMark(22) };
        if (state.LoadRemoteImages) _ = ShowIcon(avatar, FetchIcon(new Uri($"https://avatars.githubusercontent.com/{owner}?s=48")));
        var link = new HyperlinkButton { Content = owner, NavigateUri = new Uri($"https://github.com/{owner}") };
        var tools = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        row.Children.Add(Row(avatar, link));
        row.Children.Add(Label(feed.Address, 12, "Muted"));
        row.Children.Add(tools);
        Feed? Existing() => state.Sources.Find(f => owner.Equals(GitHubPackages.Owner(f.Address), StringComparison.OrdinalIgnoreCase));
        void Apply(bool config)
        {
            if (github.GetValueOrDefault(login.User).Login != login) return;
            var old = Existing();
            var source = old ?? feed;
            if (state.Sources.Any(f => f != old && f.Name.Equals(source.Name, StringComparison.OrdinalIgnoreCase)))
            { status.Text = "This feed name is already in use."; return; }
            if (config)
            {
                try { state.Import(GroupFeeds.AddToUserConfig(GroupFeeds.ConfigPath, source, login)); }
                catch { status.Text = "Could not configure NuGet. Check existing sources and permissions. Existing credentials are preserved."; return; }
            }
            if (old == null)
            {
                state.Hidden.Remove(feed.Address);
                if (Existing() is { } imported) state.Sources[state.Sources.IndexOf(imported)] = feed;
                else state.Sources.Add(feed);
            }
            else if (!config) state.Sources[state.Sources.IndexOf(old)] = old with { GitHubUser = login.User, Authentication = FeedAuth.GitHub };
            Save(); ResetReads(); Navigation(); OpenSettings("Integrations");
        }
        void Draw()
        {
            tools.Children.Clear();
            var existing = Existing();
            if (existing == null) tools.Children.Add(Button("Add to app", () => Apply(false), true));
            else if (existing.Authentication == FeedAuth.GitHub && string.Equals(existing.GitHubUser, login.User, StringComparison.OrdinalIgnoreCase))
                tools.Children.Add(Button("Open feed", () => Browse(existing)));
            else if (existing.Authentication is FeedAuth.Basic or FeedAuth.Token)
                tools.Children.Add(Button("Manage existing login", () => Edit(existing, true)));
            else tools.Children.Add(Button($"Use @{login.User} in app", () => Apply(false)));
            if (OperatingSystem.IsWindows() && state.CredentialsFor(existing ?? feed) == null &&
                (existing == null || string.Equals(existing.GitHubUser, login.User, StringComparison.OrdinalIgnoreCase)))
                tools.Children.Add(Button("Set up for NuGet…", () =>
                {
                    tools.Children.Clear();
                    tools.Children.Add(Label($"Save @{login.User}’s token with all its permissions encrypted in {GroupFeeds.ConfigPath}? It stays there after sign-out. Existing settings are backed up.", 13, "Muted"));
                    tools.Children.Add(Button("Cancel", Draw));
                    tools.Children.Add(Button("Save for Windows user", () => Apply(true), true));
                }));
        }
        Draw();
        return SettingRow(row);
    }
}
