using Avalonia.Controls;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NuGetDesktop;

internal static class GitLabRegistry
{
    // Browser sign-in can discover projects even when NuGet endpoints reject OAuth.
    internal static FeedAuth RegistryAuth(bool oauth, bool configured) =>
        oauth && configured ? FeedAuth.Config : FeedAuth.GitLab;

    internal static readonly HttpClient Http = new(OperatingSystem.IsBrowser() ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
    internal static Uri? Server(Feed feed)
    {
        if (feed.Local || !Uri.TryCreate(feed.Address, UriKind.Absolute, out var url) || url.Scheme != "https" || url.UserInfo != "" ||
           !Regex.IsMatch(url.AbsolutePath, @"^/api/v4/(groups/[^/]+/-|projects/[^/]+)/packages/nuget/index\.json$")) return null;
        return new Uri(url.GetLeftPart(UriPartial.Authority));
    }
    internal static async Task<JsonElement> Get(HttpClient http, Uri server, string path, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(server, "/api/v4/" + path));
        request.Headers.Authorization = new("Bearer", token);
        using var response = await http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync(AppJson.Default.JsonElement, ct);
    }
    internal static async Task<List<Feed>> Discover(HttpClient http, Uri server, string token, Feed? group, bool groups, string query, CancellationToken ct, Action<Feed>? discovered = null, Action<Feed, Uri>? avatar = null)
    {
        var path = groups ? "groups?all_available=false" : "projects?membership=true&archived=false";
        if (group != null)
        {
            if (Server(group) != server || !group.GitLabGroup) throw new ArgumentException("Invalid GitLab group address.");
            path = "groups/" + new Uri(group.Address).Segments[4].TrimEnd('/') + "/projects?include_subgroups=true&with_shared=false&archived=false";
        }
        var result = new Dictionary<long, Feed>();
        var seen = new HashSet<long>();
        for (int page = 1; ; page++)
        {
            var items = await Get(http, server, path + $"&search={Uri.EscapeDataString(query)}&per_page=100&page={page}", token, ct);

            var before = seen.Count;
            foreach (var item in items.EnumerateArray())
            {

                long id = item.GetProperty("id").GetInt64();
                if (!seen.Add(id) || !groups && Disabled(item)) continue;
                var name = item.GetProperty(groups ? "full_path" : "path_with_namespace").GetString()!;
                var registry = Feed.Create(name, new Uri(server, $"/api/v4/{(groups ? $"groups/{id}/-" : $"projects/{id}")}/packages/nuget/index.json").AbsoluteUri);
                ct.ThrowIfCancellationRequested();
                if (!groups && Avatar(server, item) is { } image) avatar?.Invoke(registry, image);
                if (result.TryAdd(id, registry)) discovered?.Invoke(registry);
            }
            if (items.GetArrayLength() < 100 || seen.Count == before) break;
        }
        return result.Values.OrderBy(f => f.Name).ToList();
    }
    // Never send the account token to a URL supplied in project metadata.
    internal static Uri? Avatar(Uri server, JsonElement project) =>
        project.TryGetProperty("avatar_url", out var url) && url.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(url.GetString()) && project.TryGetProperty("id", out var id) && id.TryGetInt64(out var number)
            ? new Uri(server, $"/api/v4/projects/{number}/avatar") : null;

    internal static bool Disabled(JsonElement project) => project.TryGetProperty("packages_enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False || project.TryGetProperty("package_registry_access_level", out var access) && access.GetString() == "disabled";
    internal static string Access(JsonElement project)
    {
        int Level(string kind) => project.TryGetProperty("permissions", out var p) && p.ValueKind == JsonValueKind.Object && p.TryGetProperty(kind, out var a) && a.ValueKind == JsonValueKind.Object && a.TryGetProperty("access_level", out var l) ? l.GetInt32() : 0;
        return Math.Max(Level("project_access"), Level("group_access")) switch
        {
            >= 50 => "Owner",
            >= 40 => "Maintainer",
            >= 30 => "Developer",
            >= 20 => "Reporter",
            >= 10 => "Guest",
            _ => "Role unavailable"
        };
    }
}

public sealed partial class Shell
{
    internal sealed record SavedGit(string User, string Token, OAuthSession? Session, string Client, RotationPlan? Plan = null, RotationPlan? Info = null, DateOnly? LastRotation = null, bool Reconnect = false);
    async Task StoreGit(Uri server, GitAccount account, bool remember)
    {
        var address = server.AbsoluteUri;
#if BROWSER
        var stored = remember && await StoreLogin("gitlab", address, new SessionLogin(account.User, account.Token));
        if (remember && !stored && state.RememberedGitLab.Contains(address))
            throw new InvalidOperationException("Unable to replace the saved credential. The previous login is unchanged.");
        if (stored)
#else
        if (remember && await Task.Run(() => vault.Store("gitlab", address, new SavedGit(account.User, account.Session == null ? account.Token : "", account.Session, account.Client, account.Plan, account.Info, account.LastRotation))))
#endif
        {
            if (!state.RememberedGitLab.Contains(address)) state.RememberedGitLab.Add(address);
        }
        else
        {
            if (state.RememberedGitLab.Contains(address) && !await ForgetLogin("gitlab", address)) throw new InvalidOperationException("Could not remove the previous GitLab credential.");
            state.RememberedGitLab.Remove(address);
            if (remember) status.Text = CredentialVault.Name + " unavailable. Using this session only.";
        }
        Save();
    }
    sealed class GitAccount(string user, string token, OAuthSession? session, string client)
    {
        public string User = user, Token = token, Client = client;
        public OAuthSession? Session = session;
        public RotationPlan? Plan, Info;
        public DateOnly? LastRotation;
        public bool Reconnect;
        public string? RotationWarning;
        public Action? RefreshRotation;
        public SemaphoreSlim Refresh = new(1, 1);
    }
    readonly Dictionary<Uri, GitAccount> accounts = [];
    const int CallbackPort = 51863;
    async Task<string> ApiToken(Uri server, CancellationToken ct)
    {
        if (!accounts.TryGetValue(server, out var account)) throw new InvalidOperationException($"Connect to {server.Authority} in Settings → Integrations first.");
        await account.Refresh.WaitAsync(ct);
        try
        {
            if (account.Reconnect || account.Info?.IsExpired(Today) == true)
                throw new InvalidOperationException("Reconnect GitLab in Settings → Integrations.");
            if (account.Session is { } s && s.AboutToExpire(DateTimeOffset.UtcNow))
            {
                var fresh = await GitLabOAuth.Renew(server, account.Client, CallbackPort, s.Renewal);
                account.Session = fresh;
                account.Token = fresh.Access;
                if (accounts.GetValueOrDefault(server) == account && state.RememberedGitLab.Contains(server.AbsoluteUri)) await StoreGit(server, account, true);
            }
            ct.ThrowIfCancellationRequested();
            return account.Token;
        }
        finally { account.Refresh.Release(); }
    }
    static Control GitLabMark()
    {
        var mark = new Canvas { Width = 32, Height = 32 };
        void Part(string path, string color) => mark.Children.Add(new Avalonia.Controls.Shapes.Path
        {
            Data = Avalonia.Media.Geometry.Parse(path),
            Fill = Avalonia.Media.SolidColorBrush.Parse(color)
        });
        Part("M1,18 L6,3 10,13 H22 L26,3 31,18 Q32,21 29,23 L16,32 3,23 Q0,21 1,18", "#E24329");
        Part("M1,18 L10,13 16,32 3,23 Q0,21 1,18 M31,18 L22,13 16,32 29,23 Q32,21 31,18", "#FC6D26");
        Part("M1,18 L16,32 3,23 Q0,21 1,18 M31,18 L16,32 29,23 Q32,21 31,18", "#FCA326");
        return mark;
    }
    internal static Uri TokenForm(Uri server) => new(server, "/-/user_settings/personal_access_tokens?name=NuGet+Desktop&description=Discover+GitLab+projects+and+publish+NuGet+packages&scopes=api");
    Control GitLabSettings() => GitLabSettings(null, null);
    Control GitLabSettings(Uri? target, Action? connected)
    {
#if BROWSER
        if (BrowserVault.PublicPreview) return Card(Label(BrowserVault.PreviewNotice));
#endif
        var url = new TextBox { Name = "GitLabServer", IsReadOnly = target != null, Text = target?.AbsoluteUri ?? reconnectServer?.AbsoluteUri ?? accounts.Keys.FirstOrDefault()?.AbsoluteUri ?? state.Sources.Select(GitLabRegistry.Server).FirstOrDefault(s => s != null)?.AbsoluteUri ?? "https://gitlab.com" };
        var pat = new TextBox { Name = "GitLabToken", PasswordChar = '•', PlaceholderText = L("Personal access token") };
        var list = Stack(10);
        var form = new Border { IsVisible = target != null || reconnectServer != null };
        var count = Label("", 13, "Muted");
        var chevron = new Border();
        void Expand(bool expanded)
        {
            list.IsVisible = expanded;
            chevron.Child = Glyph(expanded ? "M4,7 L10,13 16,7" : "M7,4 L13,10 7,16");
        }
        var group = Stack(10);
        var remember = new CheckBox { Name = "RememberGitLab", Content = RememberLabel, IsChecked = true };
        var automatic = new CheckBox { Name = "AutomaticRotation", Content = L("Automatically renew this dedicated token"), IsChecked = true };
        if (OperatingSystem.IsBrowser())
        {
            automatic.IsChecked = false;
            automatic.IsVisible = false;
        }
        remember.IsCheckedChanged += (_, _) => automatic.IsEnabled = remember.IsChecked == true;
        void Reconnect(Uri server)
        {
            form.IsVisible = true;
            url.Text = server.AbsoluteUri;
            automatic.IsChecked = accounts[server].Plan != null;
            pat.BringIntoView();
            pat.Focus();
        }
        Uri? Origin()
        {
            if (Uri.TryCreate(url.Text, UriKind.Absolute, out var origin) && origin.Scheme == "https" && origin.UserInfo + origin.Query + origin.Fragment == "" && origin.AbsolutePath == "/") return origin;
            return null;
        }
        url.TextChanging += (_, _) => pat.Text = "";
        void Open()
        {
            if (Origin() is not { } server) { status.Text = "Enter an HTTPS GitLab server origin."; return; }
            Work("Opening GitLab", async _ => await Launcher.LaunchUriAsync(TokenForm(server)));
        }
        void Connect()
        {
            if (Origin() is not { } server) { status.Text = "Enter an HTTPS GitLab server origin."; return; }
            var token = pat.Text?.Trim() ?? "";
            pat.Text = "";
            if (token.Length == 0) { status.Text = "Enter a personal access token."; return; }
            var persist = remember.IsChecked == true;
            var renew = persist && automatic.IsChecked == true;
            Work("Connecting to GitLab", async ct =>
            {
                var user = await GitLabRegistry.Get(GitLabRegistry.Http, server, "user", token, ct);
                ct.ThrowIfCancellationRequested();
                var next = new GitAccount(user.GetProperty("username").GetString()!, token, null, "");
                try
                {
                    if (!OperatingSystem.IsBrowser()) next.Info = await RotationPlan.Inspect(GitLabRegistry.Http, server, token, ct);
                    if (renew && next.Info?.Days >= 2) next.Plan = next.Info;
                }
                catch (Exception) when (!ct.IsCancellationRequested)
                {
                    next.RotationWarning = "Expiry unavailable. Check token permissions before enabling renewal.";
                }
                ct.ThrowIfCancellationRequested();
                IsEnabled = false;
                try
                {
                    var prior = accounts.GetValueOrDefault(server);
                    if (prior != null) await prior.Refresh.WaitAsync(ct);
                    try
                    {
                        await StoreGit(server, next, persist);
                        if (!state.RememberedGitLab.Contains(server.AbsoluteUri)) next.Plan = null;
                        accounts[server] = next; Navigation();
                        if (prior is { Reconnect: true } && prior.User == next.User && persist && state.RememberedGitLab.Contains(server.AbsoluteUri))
                            UpdateWindowsToken(server, next, prior.Token);
                        RefreshNotices();
                        if (prior != null) await ForgetPrivateCache(); else ResetReads();
                    }
                    finally { prior?.Refresh.Release(); }
                }
                finally { IsEnabled = true; }
                ct.ThrowIfCancellationRequested();
                if (connected != null) connected(); else { form.IsVisible = false; Expand(true); Draw(server); }
                if (next.Plan?.Due <= Today) CheckRenewals(server);
            });
        }
        void Draw(Uri? signedIn = null)
        {
            list.Children.Clear();
            count.Text = accounts.Count.ToString();
            group.IsVisible = accounts.Count > 0;
            foreach (var (server, account) in accounts)
            {
                list.Children.Add(Card(Stack(10, Columns("Auto,*,Auto", Row(GitLabMark(), new Border()), Stack(3,
                    Label($"@{account.User} · {server.Authority}", 17),
                    Label("GitLab · " + (state.RememberedGitLab.Contains(server.AbsoluteUri) ? CredentialVault.Name : "This session"), 12, "Muted")), Button("Sign out", async () =>
                {
                    active?.Cancel();
                    IsEnabled = false;
                    await account.Refresh.WaitAsync();
                    try
                    {
                        if (state.RememberedGitLab.Contains(server.AbsoluteUri) && !await ForgetLogin("gitlab", server.AbsoluteUri)) { status.Text = "Could not remove the saved GitLab credential."; return; }
                        state.RememberedGitLab.Remove(server.AbsoluteUri); accounts.Remove(server); Navigation(); RefreshNotices(); Save(); Draw();
                        await ForgetPrivateCache();
                    }
                    finally { account.Refresh.Release(); IsEnabled = true; }
                })), OperatingSystem.IsBrowser() ? new Border() : RotationSettings(server, account, () => Reconnect(server)), GroupRecommendations(server, account, !OperatingSystem.IsBrowser() && signedIn == server), RegistryBrowser(server))));
            }
        }
        if (target == null) Draw();
        var methods = OperatingSystem.IsBrowser()
            ? Stack(10, Label("Use a personal access token with read_api access. Your server must allow cross-origin API and registry requests.", 13, "Muted"),
                pat, remember, ActionButton("Connect", PlugIcon, Connect, true))
            : Stack(10,
            Label(L("Create a dedicated personal access token with the api scope. This grants broad read and write access, including publishing. Choose a legacy token and the latest expiration date GitLab allows."), 13, "Muted"),
            ActionButton("Create token", "M10,3 V17 M3,10 H17", Open), pat, remember, automatic,
            Label(L("Renewal runs only while the app is open. It invalidates copies in scripts and on other devices. Matching encrypted Windows user NuGet.Config entries are updated on renewal or reconnect."), 12, "Muted"),
            ActionButton("Connect", PlugIcon, Connect, true));
        var cancel = Button("Cancel", () => { pat.Text = ""; form.IsVisible = false; });
        cancel.IsVisible = target == null;
        form.Child = Card(Stack(12, Columns("*,Auto", Row(GitLabMark(), Label(L("Connect GitLab"), 18)), cancel),
            Label(L("Server"), 13, "Muted"), url, methods));
        if (target != null) return form;

        var add = ActionButton("Add integration", "M10,3 V17 M3,10 H17", null, true);
        static MenuItem Provider(string name, Control icon, string description)
        {
            var item = new MenuItem
            {
                Name = "Add" + name,
                Header = Columns("42,*", new Viewbox { Width = 26, Height = 26, Child = icon },
                    Stack(2, Label(name, 15), Label(description, 12, "Muted"))),
                MinWidth = 250
            };
            Avalonia.Automation.AutomationProperties.SetName(item, name);
            return item;
        }
        var git = Provider("GitLab", GitLabMark(), "Connect a package registry");
        var hub = Provider("GitHub", GitHubMark(), "Connect GitHub Packages");
        var menu = new MenuFlyout { Items = { git, hub } };
        hub.Click += (_, _) => { active?.Cancel(); menu.Hide(); form.IsVisible = false; pat.Text = ""; };
        var connections = GitHubConnections(hub, git);
        add.Flyout = menu;
        git.Click += (_, _) =>
        {
            menu.Hide();
            pat.Text = "";
            form.IsVisible = true;
            url.Focus();
            url.SelectAll();
        };
        var toggle = Button("", null);
        toggle.Name = "ToggleGitLab";
        toggle.Content = Row(chevron, GitLabMark(), Label("GitLab", 17), count);
        toggle.Click += (_, _) => Expand(!list.IsVisible);
        Expand(true);
        group.Children.Add(toggle);
        group.Children.Add(list);
        return Stack(14, Columns("*,Auto", Label(L("Connections"), 18), add), form, connections, group);
    }
    Control RegistryBrowser(Uri server)
    {
        var query = new TextBox { Name = "GitLabRegistrySearch", PlaceholderText = L("Search by name") };
        var output = Stack(8);
        void Search(bool groups)
        {
            output.Children.Clear();
            Work("Finding GitLab registries", async ct =>
            {
                var token = await ApiToken(server, ct);
                var feeds = new System.Collections.ObjectModel.ObservableCollection<Feed>();
                var combo = new ComboBox { Name = "GitLabRegistry", ItemsSource = feeds, PlaceholderText = groups ? "Choose group" : "Choose project", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                var details = Stack(8);
                output.Children.Add(combo); output.Children.Add(details);
                combo.SelectionChanged += (_, _) =>
                {
                    active?.Cancel(); details.Children.Clear();
                    if (combo.SelectedItem is not Feed feed) return;
                    void Ready()
                    {

                        details.Children.Add(Label(feed.Address, 13, "Muted"));
                        var existing = state.Sources.Find(f => f.Address == feed.Address);
                        details.Children.Add(Button(existing == null ? "Add feed" : existing.Enabled ? "Open feed" : "Edit disabled feed", () =>
                        {
                            if (existing != null) { if (existing.Enabled) Browse(existing); else Edit(existing); return; }
                            if (state.Sources.Any(f => f.Name == feed.Name)) { status.Text = "Source name already in use."; return; }
                            state.Hidden.Remove(feed.Address); state.Sources.Add(feed); Save(); Browse(feed);
                        }));
                    }
                    if (groups) { Ready(); return; }
                    Work("Checking project access", async check =>
                    {
                        var project = await GitLabRegistry.Get(GitLabRegistry.Http, server, "projects/" + new Uri(feed.Address).Segments[4].TrimEnd('/'), await ApiToken(server, check), check);
                        check.ThrowIfCancellationRequested();
                        details.Children.Add(Label("Project access · " + GitLabRegistry.Access(project) + " · GitLab checks write access on upload.", 13, "Muted"));
                        if (GitLabRegistry.Disabled(project))
                        {
                            details.Children.Add(Label("This project has disabled its package registry.")); return;
                        }
                        Ready();
                    });
                };
                await GitLabRegistry.Discover(GitLabRegistry.Http, server, token, null, groups, query.Text ?? "", ct, feeds.Add);
                ct.ThrowIfCancellationRequested();
                if (feeds.Count == 0)
                {
                    output.Children.Clear();
                    output.Children.Add(Label("No matching registries."));
                }
            });
        }
        query.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Search(false); };
        var actions = Row(Button("Find projects", () => Search(false)));
        actions.Children.Add(Button("Find groups", () => Search(true)));
        return Stack(8, Columns("*,Auto", query, actions), output);
    }
}
