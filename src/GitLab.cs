using Avalonia.Controls;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NuGetDesktop;

internal static class GitLabRegistry
{
    internal static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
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
    internal static async Task<List<Feed>> Discover(HttpClient http, Uri server, string token, Feed? group, bool groups, string query, CancellationToken ct, Action<Feed>? discovered = null)
    {
        var path = groups ? "groups?all_available=false" : "projects?membership=true&archived=false";
        if (group != null)
        {
            if (Server(group) != server || !group.GitLabGroup) throw new ArgumentException("Invalid GitLab group address.");
            path = "groups/" + new Uri(group.Address).Segments[4].TrimEnd('/') + "/projects?include_subgroups=true&with_shared=false&archived=false";
        }
        var result = new Dictionary<long, Feed>();
        for (int page = 1; ; page++)
        {
            var items = await Get(http, server, path + $"&search={Uri.EscapeDataString(query)}&per_page=100&page={page}", token, ct);
            int before = result.Count;
            foreach (var item in items.EnumerateArray())
            {
                long id = item.GetProperty("id").GetInt64();
                var name = item.GetProperty(groups ? "full_path" : "path_with_namespace").GetString()!;
                var registry = Feed.Create(name, new Uri(server, $"/api/v4/{(groups ? $"groups/{id}/-" : $"projects/{id}")}/packages/nuget/index.json").AbsoluteUri);
                ct.ThrowIfCancellationRequested();
                if (result.TryAdd(id, registry)) discovered?.Invoke(registry);
            }
            if (items.GetArrayLength() < 100 || result.Count == before) break;
        }
        return result.Values.OrderBy(f => f.Name).ToList();
    }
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
    internal sealed record SavedGit(string User, string Token, OAuthSession? Session, string Client);
    async Task StoreGit(Uri server, GitAccount account, bool remember)
    {
        var address = server.AbsoluteUri;
        if (remember && await Task.Run(() => vault.Store("gitlab", address, new SavedGit(account.User, account.Session == null ? account.Token : "", account.Session, account.Client))))
        {
            if (!state.RememberedGitLab.Contains(address)) state.RememberedGitLab.Add(address);
        }
        else
        {
            if (state.RememberedGitLab.Contains(address) && !await Task.Run(() => vault.Forget("gitlab", address))) throw new InvalidOperationException("Could not remove the previous GitLab credential.");
            state.RememberedGitLab.Remove(address);
            if (remember) status.Text = CredentialVault.Name + " unavailable. Using this session only.";
        }
        Save();
    }
    sealed class GitAccount(string user, string token, OAuthSession? session, string client)
    {
        public string User = user, Token = token, Client = client;
        public OAuthSession? Session = session;
        public SemaphoreSlim Refresh = new(1, 1);
    }
    readonly Dictionary<Uri, GitAccount> accounts = [];
    const int CallbackPort = 51789;
    async Task<string> ApiToken(Uri server, CancellationToken ct)
    {
        if (!accounts.TryGetValue(server, out var account)) throw new InvalidOperationException($"Connect to {server.Authority} in Settings → Integrations first.");
        await account.Refresh.WaitAsync(ct);
        try
        {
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
        var url = new TextBox { Name = "GitLabServer", IsReadOnly = target != null, Text = target?.AbsoluteUri ?? accounts.Keys.FirstOrDefault()?.AbsoluteUri ?? state.Sources.Select(GitLabRegistry.Server).FirstOrDefault(s => s != null)?.AbsoluteUri ?? "https://gitlab.com" };
        var pat = new TextBox { Name = "GitLabToken", PasswordChar = '•', PlaceholderText = "Personal access token" };
        var client = new TextBox { Name = "GitLabClient", PlaceholderText = "OAuth application ID" };
        var list = Stack(10);
        var remember = new CheckBox { Name = "RememberGitLab", Content = "Remember in " + CredentialVault.Name, IsChecked = true };
        Uri? Origin()
        {
            if (Uri.TryCreate(url.Text, UriKind.Absolute, out var origin) && origin.Scheme == "https" && origin.UserInfo + origin.Query + origin.Fragment == "" && origin.AbsolutePath == "/") return origin;
            return null;
        }
        void Restore() => client.Text = Origin() is { } origin ? state.OAuthClients.GetValueOrDefault(origin.AbsoluteUri) : null;
        Restore();
        url.TextChanging += (_, _) => { pat.Text = ""; Restore(); };
        void Open(bool token)
        {
            if (Origin() is not { } server) { status.Text = "Enter an HTTPS GitLab server origin."; return; }
            var uri = token ? TokenForm(server) : new Uri(server, "/-/user_settings/applications");
            Work("Opening GitLab", async _ => await Launcher.LaunchUriAsync(uri));
        }
        void Connect(bool oauth)
        {
            if (Origin() is not { } server)
            {
                status.Text = "Enter an HTTPS GitLab server origin."; return;
            }
            var id = client.Text?.Trim() ?? "";
            var token = pat.Text?.Trim() ?? "";
            pat.Text = "";
            if ((oauth ? id : token).Length == 0) { status.Text = oauth ? "Enter an OAuth application ID." : "Enter a personal access token."; return; }
            Work("Connecting to GitLab", async ct =>
            {
                OAuthSession? session = null;
                if (oauth)
                {
                    session = await GitLabOAuth.SignIn(server, id, CallbackPort, address => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(address) { UseShellExecute = true }), ct);
                    token = session.Access;
                }
                var user = await GitLabRegistry.Get(GitLabRegistry.Http, server, "user", token, ct);
                ct.ThrowIfCancellationRequested();
                if (oauth) { state.OAuthClients[server.AbsoluteUri] = id; Save(); }
                var next = new GitAccount(user.GetProperty("username").GetString()!, token, session, id);
                IsEnabled = false;
                try
                {
                    var prior = accounts.GetValueOrDefault(server);
                    if (prior != null) await prior.Refresh.WaitAsync(ct);
                    try
                    {
                        await StoreGit(server, next, remember.IsChecked == true);
                        accounts[server] = next;
                        if (prior != null) await ForgetPrivateCache(); else ResetReads();
                    }
                    finally { prior?.Refresh.Release(); }
                }
                finally { IsEnabled = true; }
                ct.ThrowIfCancellationRequested();
                if (connected != null) connected(); else Draw();
            });
        }
        void Draw()
        {
            list.Children.Clear();
            foreach (var (server, account) in accounts)
            {
                list.Children.Add(Card(Stack(10, Columns("*,Auto", Stack(3, Label($"@{account.User} · {server.Authority}", 17), Label(state.RememberedGitLab.Contains(server.AbsoluteUri) ? CredentialVault.Name : "This session", 12, "Muted")), Button("Sign out", async () =>
                {
                    active?.Cancel();
                    IsEnabled = false;
                    await account.Refresh.WaitAsync();
                    try
                    {
                        if (state.RememberedGitLab.Contains(server.AbsoluteUri) && !await Task.Run(() => vault.Forget("gitlab", server.AbsoluteUri))) { status.Text = "Could not remove the saved GitLab credential."; return; }
                        state.RememberedGitLab.Remove(server.AbsoluteUri); accounts.Remove(server); Save(); Draw();
                        await ForgetPrivateCache();
                    }
                    finally { account.Refresh.Release(); IsEnabled = true; }
                })), RegistryBrowser(server, null, null))));
            }
        }
        if (target == null) Draw();
        var methods = new TabControl { Name = "GitLabAuth", HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var callback = new TextBox { Text = GitLabOAuth.Redirect(CallbackPort), IsReadOnly = true };
        methods.Items.Add(new TabItem
        {
            Header = "Browser sign-in",
            Content = Stack(10,
            Label("Use an existing personal, group or instance OAuth application. For a new one, turn off Confidential, select api and paste this redirect URI.", 13, "Muted"),
            callback, ActionButton("Register application", Globe, () => Open(false)), client,
            ActionButton("Sign in with GitLab", Globe, () => Connect(true), true))
        });
        methods.Items.Add(new TabItem
        {
            Header = "Access token",
            Content = Stack(10,
            Label("Create token opens GitLab in your browser with the name, description and api scope filled in. Choose a legacy token and the latest expiration date your server allows. Review access before creating it, then paste the token here.", 13, "Muted"),
            Label("The api scope grants broad read and write access, including publishing to your projects.", 13, "Muted"),
            ActionButton("Create token", Globe, () => Open(true)), pat, ActionButton("Connect", Connection, () => Connect(false), true))
        });
        methods.SelectedIndex = 0;
        return Stack(14, Card(Stack(12, Row(GitLabMark(), Label("GitLab", 20)), Label("Server", 13, "Muted"), url, remember, methods,
            Label("Sign out to remove this account from NuGet Desktop. Unremembered sessions end when you close the app.", 12, "Muted"))), list);
    }
    Control ProjectChooser(Feed group, Action<Feed?> choose)
    {
        var server = GitLabRegistry.Server(group);
        if (server == null) return Label("Unsupported GitLab group URL.");
        if (accounts.ContainsKey(server)) return RegistryBrowser(server, group, choose);
        var host = new ContentControl();
        host.Content = GitLabSettings(server, () => host.Content = RegistryBrowser(server, group, choose));
        return host;
    }
    Control RegistryBrowser(Uri server, Feed? group, Action<Feed?>? choose)
    {
        var query = new TextBox { Name = "GitLabRegistrySearch", PlaceholderText = group == null ? "Search by name" : "Search projects in " + group.Name };
        var output = Stack(8);
        void Search(bool groups)
        {
            choose?.Invoke(null); output.Children.Clear();
            Work("Finding GitLab registries", async ct =>
            {
                var token = await ApiToken(server, ct);
                var feeds = new System.Collections.ObjectModel.ObservableCollection<Feed>();
                var combo = new ComboBox { Name = "GitLabRegistry", ItemsSource = feeds, PlaceholderText = groups ? "Choose group" : "Choose project", HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
                var details = Stack(8);
                output.Children.Add(combo); output.Children.Add(details);
                combo.SelectionChanged += (_, _) =>
                {
                    active?.Cancel(); choose?.Invoke(null); details.Children.Clear();
                    if (combo.SelectedItem is not Feed feed) return;
                    void Ready()
                    {
                        if (choose != null) { choose(feed); return; }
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
                await GitLabRegistry.Discover(GitLabRegistry.Http, server, token, group, groups, query.Text ?? "", ct, feeds.Add);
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
        if (group == null) actions.Children.Add(Button("Find groups", () => Search(true)));
        return Stack(8, Columns("*,Auto", query, actions), output);
    }
}
