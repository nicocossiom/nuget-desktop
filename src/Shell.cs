using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace NuGetDesktop;

#if BROWSER
public sealed partial class Shell : UserControl
#else
public sealed partial class Shell : Window
#endif
{
    bool appClosed;
    readonly Preferences state;
    readonly CredentialVault vault;
    readonly HashSet<string> remembered = [];
    static string RememberLabel => OperatingSystem.IsBrowser() ? L("Remember on this device") : L("Remember in ") + CredentialVault.Name;

    Task<bool> StoreLogin(string kind, string address, SessionLogin login, GitHubProfile? profile = null)
    {
#if BROWSER
        var item = new BrowserLogin(kind, address, login.User, login.Password, profile);
        return BrowserVault.Save(BrowserVault.Id(kind, address), System.Text.Json.JsonSerializer.Serialize(item, VaultJson.Default.BrowserLogin));
#else
        return Task.Run(() => vault.Store(kind, address, login));
#endif
    }

    Task<bool> ForgetLogin(string kind, string address)
    {
#if BROWSER
        return BrowserVault.Forget(BrowserVault.Id(kind, address));
#else
        return Task.Run(() => vault.Forget(kind, address));
#endif
    }

    async Task RestoreLogins()
    {
        foreach (var feed in state.Sources.Where(f => !f.Local && f.RememberLogin != false && f.Authentication is FeedAuth.Basic or FeedAuth.Token))
        {
            if (await Task.Run(() => vault.Load<SessionLogin>("feed", feed.Address)) is { } login)
            {
                sessions[feed.Address] = login; remembered.Add(feed.Address);
            }
        }
        foreach (var profile in state.RememberedGitHub.ToArray())
            if (GitHubPackages.Valid(profile.User) && await Task.Run(() => vault.Load<SessionLogin>("github", profile.User)) is { } savedLogin &&
                savedLogin.User.Equals(profile.User, StringComparison.OrdinalIgnoreCase))
                github[profile.User] = (profile, savedLogin);
        foreach (var address in state.RememberedGitLab)
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var server) && server.Scheme == "https" && await Task.Run(() => vault.Load<SavedGit>("gitlab", server.AbsoluteUri)) is { } saved)
                accounts[server] = new(saved.User, saved.Session?.Access ?? saved.Token, saved.Session, saved.Client) { Plan = saved.Session == null ? saved.Plan : null, Info = saved.Info ?? saved.Plan, LastRotation = saved.LastRotation, Reconnect = saved.Reconnect, RotationWarning = saved.Reconnect ? "Reconnect GitLab to verify your token." : null };
        }
    }
    FeedAuth Effective(Feed feed)
    {
        if (feed.Authentication != FeedAuth.Automatic) return feed.Authentication;
        if (GitLabRegistry.Server(feed) is { } server && accounts.TryGetValue(server, out var account))
            return GitLabRegistry.RegistryAuth(account.Session != null, state.CredentialsFor(feed) != null);
        return state.CredentialsFor(feed) != null ? FeedAuth.Config : FeedAuth.Anonymous;
    }
    string AuthSource(Feed feed)
    {
        var mode = Effective(feed);
        if (mode == FeedAuth.GitHub) return $"GitHub · @{feed.GitHubUser}" + (github.ContainsKey(feed.GitHubUser ?? "") ? "" : " · Reconnect in Integrations");
        if (mode == FeedAuth.GitLab) return GitLabRegistry.Server(feed) is { } server && accounts.TryGetValue(server, out var account) ?
            $"GitLab · @{account.User} · " + (account.Session == null ? "Access token" : "OAuth") : "GitLab · Sign in required";
        if (mode == FeedAuth.Config) return state.CredentialsFor(feed) is { } config ? $"NuGet.Config · {config.Username}" : "NuGet.Config · Credentials unavailable";
        if (mode == FeedAuth.Anonymous) return feed.Authentication == FeedAuth.Anonymous ? "Anonymous · Overrides automatic access" : "Anonymous · No matching credentials";
        return sessions.TryGetValue(feed.Address, out var login) ? $"{login.User} · " + (remembered.Contains(feed.Address) ? CredentialVault.Name : "This session") : "Sign in required";
    }
    readonly bool macIcon;
    Avalonia.Media.Imaging.Bitmap appIcon;
    readonly Dictionary<string, SessionLogin> sessions = [];
    readonly StackPanel footer = Stack(3);
    readonly StackPanel sidebar = Stack(3);
    StackPanel page = Stack(14);
    readonly ScrollViewer scroll = new();
    readonly ContentControl rail = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch };
    readonly TextBlock status = Label("", 13, "Muted");
    readonly ProgressBar busy = new() { Height = 3, IsIndeterminate = true, IsVisible = false };
    CancellationTokenSource? active;
    Feed? uploadTarget;
    Action? nestedBack
    {
        get;
        set { field = value; UpdateArrows(); }
    }
    string pageTitle = "";
    string section = "All packages";
    readonly Dictionary<string, string> commandIcons = [];
    readonly List<(string Name, Action Run)> commands = [];
    public static KeyModifiers Primary => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public Shell(Preferences preferences, string warning = "", string[]? files = null)
        : this(preferences, warning, OperatingSystem.IsMacOS() ? Frame.Mac :
            OperatingSystem.IsWindows() ? Frame.Windows : Frame.Linux, files)
    { }

    internal Shell(Preferences preferences, string warning, Frame frame, string[]? files = null)
    {
        macIcon = frame == Frame.Mac && !OperatingSystem.IsBrowser();
        Name = "MainWindow";
        status.Name = "Status";
        status.IsVisible = false;
        var dismiss = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        dismiss.Tick += (_, _) => { dismiss.Stop(); status.Text = ""; };
        status.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBlock.TextProperty) return;
            dismiss.Stop();
            status.IsVisible = !string.IsNullOrEmpty(status.Text);
            if (!status.IsVisible) return;
            if (!status.Text!.Contains("Esc to cancel") && !status.Text.EndsWith('…')) Notify(status.Text);
            dismiss.Start();
        };
        page.Name = "Page";
        sidebar.Name = "Sidebar";
        state = preferences; spanish = state.Language == "es"; LoadShortcuts(); vault = new(state.FileName); disk = new(state.FileName);
#if BROWSER
        appIcon = ProductIcon();
#else
        _ = Task.Run(disk.Cleanup);

        Title = "NuGet Desktop";
        appIcon = ProductIcon();
        SetDesktopIcon();
        Width = state.WindowWidth;
        Height = state.WindowHeight;
        if (state.WindowX is int x && Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint(x + 80,state.WindowY + 20))))
            Position = new(x,state.WindowY);
        Closing += (_, _) =>
        {
            if (WindowState != WindowState.Normal) return;
            state.WindowWidth = Bounds.Width; state.WindowHeight = Bounds.Height;
            state.WindowX = Position.X; state.WindowY = Position.Y; Save();
        };
        MinWidth = 320;
        MinHeight = 300;
#endif
        this.Bind(BackgroundProperty, new DynamicResourceExtension("Panel"));
        var root = new Grid { ColumnDefinitions = new("226,Auto,*") };
        var nav = new Border
        {
            Padding = new(14, 4, 14, 18),
            Child = SidebarContent(frame),
            BorderThickness = new(0, 0, 1, 0)
        };
        nav.Bind(Border.BackgroundProperty, new DynamicResourceExtension("Canvas"));
        nav.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("Line"));
        root.Children.Add(nav);
        var main = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new(30, 0) };
        Grid.SetColumn(main, 2);
        root.Children.Add(main);
        ConfigureWorkspace(root, nav, main);
        main.Children.Add(Stack(4, busy, tokenNotices));
        scroll.Content = page;
        page.Margin = new(0, 26, 12, 24);
        var browseBody = Columns("Auto,*", rail, scroll);
        Grid.SetRow(browseBody, 1);
        main.Children.Add(browseBody);
        Grid.SetRow(status, 2);
        status.Margin = new(0, 10, 0, 14);
        main.Children.Add(status);
        feedLayer.PointerPressed += (_, e) => { if (e.Source == feedLayer) { CloseFeeds(); e.Handled = true; } };
        tabLayer.Bind(Border.BackgroundProperty, new DynamicResourceExtension("Scrim"));
        tabLayer.PointerPressed += (_, e) => { if (e.Source == tabLayer) { HideTabs(); e.Handled = true; } };
        var workspace = new Grid { Children = { root, tabLayer, feedLayer, paletteLayer } };
        Content = new Grid { Children = { WithTitleBar(workspace, frame), publishLayer } };
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (publishLayer.IsVisible)
            {
                if (e.Key == Key.Escape) { e.Handled = true; dismissPublish?.Invoke(); }
                return;
            }
            if (tabLayer.IsVisible && e.Key == Key.Escape)
            {
                HideTabs();
                e.Handled = true;
                return;
            }
            if (feedLayer.IsVisible)
            {
                if (e.Key == Key.Escape) { CloseFeeds(); e.Handled = true; }
                return;
            }
            if (e.Key == Key.Escape && drawer.IsVisible && !paletteLayer.IsVisible)
            {
                CloseDrawer();
                sidebarToggle.Focus();
                e.Handled = true;
                return;
            }
            if (recording != null) { e.Handled = true; recording(e); return; }
            if (gestures["Palette"].Matches(e)) { e.Handled = true; Palette(); return; }
            if (gestures["Commands"].Matches(e)) { e.Handled = true; Palette(true); return; }
            if (paletteLayer.IsVisible) return;
            if (!OperatingSystem.IsBrowser() && e.KeyModifiers == Primary && e.Key == Key.T) { e.Handled = true; NewTab(); return; }
            if (e.KeyModifiers == Primary && e.Key == Key.W && documents.Count > 1) { e.Handled = true; CloseTab(selectedDocument); return; }
            if (e.Key == Key.Tab && documents.Count > 1 && (e.KeyModifiers & ~KeyModifiers.Shift) == Primary)
            {
                selectedDocument = (selectedDocument + (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? -1 : 1) + documents.Count) % documents.Count;
                e.Handled = true;
                Travel(0);
                return;
            }
            if (e.KeyModifiers == KeyModifiers.Alt && e.Key == Key.Right) { e.Handled = true; Travel(1); return; }
            if (gestures["Find"].Matches(e)) { e.Handled = true; FocusSearch(); }
            if (gestures["Back"].Matches(e))
            {
                e.Handled = true;
                Travel(-1);
            }
            if (gestures["Cancel"].Matches(e)) active?.Cancel();
        }, RoutingStrategies.Tunnel);
#if !BROWSER
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DragDropEffects.Copy);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            OpenDroppedPackages(e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? []);
        });
        Closed += (_, _) =>
        {
            active?.Cancel();
            dismiss.Stop(); watch.Stop(); lifetime.Cancel();
            appClosed = true; appIcon.Dispose();
        };
#endif
#if BROWSER
        StartBrowser();
#else
        if (frame == Frame.Mac) InstallMacMenu();
        InitializeSources(warning, files);
#endif
    }
    async void InitializeSources(string warning, string[]? files)
    {
        IsEnabled = false;
        try
        {
            status.Text = "Restoring saved accounts…";
            await RestoreLogins();
        }
        catch (Exception) { warning = "Could not restore all saved credentials. Check " + CredentialVault.Name + "."; }
        finally { IsEnabled = true; }
        if (appClosed) return;
        OpenExternalFiles([.. pendingFiles, .. files ?? []], true);
        pendingFiles.Clear();
        if (state.AutoUpdate && files != null) _ = UpdateOnExit();
        StartRenewals();
        watch.Tick += (_, _) => CheckFavorites(false);
        watch.Start();
        CheckFavorites(false);
        if (warning.Length > 0) status.Text = warning;
    }

    readonly List<string> pendingFiles = [];
    internal void OpenExternalFiles(string[] files, bool startup = false)
    {
        if (!IsEnabled && !startup) { pendingFiles.AddRange(files); return; }
        var paths = files.Where(p => Path.IsPathFullyQualified(p) && File.Exists(p)).ToArray();
        if (paths.Length == 1 && Path.GetExtension(paths[0]).Equals(".nuspec", StringComparison.OrdinalIgnoreCase))
            OpenManifest(paths[0]);
        else if (paths.Length > 0) AddLocalPackages(paths);
        else if (startup) Browse(null);
    }

    static IBrush Brush(string key) => (IBrush)Application.Current!.Resources[key]!;
    static StackPanel Stack(double spacing, params Control[] children)
    {
        var panel = new StackPanel { Spacing = spacing };
        foreach (var child in children) panel.Children.Add(child);
        return panel;
    }
    static StackPanel Row(params Control[] children)
    {
        var row = Stack(9, children);
        row.Orientation = Orientation.Horizontal;
        return row;
    }
    static TextBlock Label(string? text, double size = 14, string color = "Ink")
    {
        var label = new TextBlock
        {
            Text = text,
            FontSize = size,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = size >= 17 ? FontWeight.SemiBold : FontWeight.Normal,
            VerticalAlignment = VerticalAlignment.Center
        };
        label.Bind(TextBlock.ForegroundProperty, new DynamicResourceExtension(color));
        return label;
    }
    static Button Button(string name, Action? action, bool primary = false)
    {
        var button = new Button { Content = L(name), CornerRadius = new(8), Padding = new(13, 8) };
        if (!primary) button.Bind(BackgroundProperty, button.GetResourceObservable("Raised"), Avalonia.Data.BindingPriority.Style);
        button.BorderThickness = new(0);
        button.FontWeight = FontWeight.Medium;
        if (primary)
        {
            button.Classes.Add("primary");
            button.Bind(BackgroundProperty, new DynamicResourceExtension("Accent"));
            button.Bind(ForegroundProperty, new DynamicResourceExtension("OnAccent"));
        }
        if (action != null) button.Click += (_, _) => action();
        return button;
    }
    static Border Card(Control body)
    {
        var card = new Border { Child = body, BorderThickness = new(1), CornerRadius = new(8), Padding = new(16) };
        card.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("Line"));
        card.Bind(Border.BackgroundProperty, new DynamicResourceExtension("Panel"));
        return card;
    }
    void Add(params Control[] controls)
    {
        foreach (var control in controls) page.Children.Add(control);
    }
    void Start(string title, string? area = null, Feed? target = null)
    {
        active?.Cancel();
        active = null;
        busy.IsVisible = false;
        status.Text = "";
        searchInput = null;
        currentQuery = null;
        uploadTarget = target;
        nestedBack = null;
        pageTitle = title;
        section = area ?? title;
        Navigation();
        page.Children.Clear();
        scroll.Offset = default;
        Add(PageHeading(title));
    }

    TextBlock? searchCaption;
    Control SidebarContent(Frame frame)
    {
        shortcutHint = Label(state.Shortcuts.ContainsKey("Palette") ? ShortcutText("Palette") : frame == Frame.Mac ? "⌘ K" : "Ctrl K", 11, "Ink");
        var key = new Border
        {
            Padding = new(5, 1), CornerRadius = new(4), BorderThickness = new(1,1,1,2), Child = shortcutHint,
            VerticalAlignment = VerticalAlignment.Center
        };
        key.Bind(Border.BorderBrushProperty, key.GetResourceObservable("PanelEdge"));
        key.Bind(Border.BackgroundProperty, key.GetResourceObservable("Raised"));
        var content = Columns("Auto,*,Auto", Glyph(SearchIcon, "Ink", 15), searchCaption = Label(L("Search"), 13), key);
        content.ColumnSpacing = 7;
        var search = new Button
        {
            Name = "SidebarSearch", Classes = { "sidebarSearch" }, VerticalAlignment = VerticalAlignment.Center,
            Content = content
        };
        search.HorizontalAlignment = HorizontalAlignment.Stretch;
        searchCaption.VerticalAlignment = VerticalAlignment.Center;
        shortcutHint.TextWrapping = TextWrapping.NoWrap;
        Avalonia.Automation.AutomationProperties.SetName(search, "Search packages and commands");
        search.Click += (_, _) => Palette();
        var header = Stack(8, navigationTools, search);
        header.Margin = new(0, 0, 0, 8);
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        return new DockPanel { Children = { header, footer, new ScrollViewer { Content = sidebar } } };
    }

    void Navigation()
    {
        indicators.Clear(); sidebar.Children.Clear(); footer.Children.Clear();
        commands.Clear(); commandIcons.Clear();
        void Item(string name, string geometry, Action run, string? id = null, Feed? feed = null, StackPanel? group = null)
        {
            commands.Add((name, run)); commandIcons[name] = geometry;
            var selected = section == (id ?? name);
            var button = Button(name, run);
            button.Name = id != null ? "NavSource" : name switch
            {
                "All packages" => "NavAllPackages",
                "Add source" => "NavAddSource",
                "Inspect packages" => "NavLocalPackages",
                _ => "Nav" + name
            };
            var caption = feed == null ? L(name) : name;
            if (feed != null && GitLabRegistry.Server(feed) is { } server &&
                Effective(feed) == FeedAuth.GitLab && accounts.TryGetValue(server, out var account))
                caption += $" · @{account.User}";
            Avalonia.Automation.AutomationProperties.SetName(button, caption);
            var icon = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(geometry),
                Stroke = Brush(selected ? "Accent" : "Muted"),
                StrokeThickness = 1.6,
                Width = 20,
                Height = 20
            };
            var row = Columns("Auto,*,Auto", feed == null ? icon : FeedIcon(feed),
                new TextBlock { Text = caption, Margin = new(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            button.Content = row;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Background = selected ? Brush("AccentSoft") : Brushes.Transparent;
            button.BorderThickness = new(0);
            button.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            if (feed != null)
            {
                FeedActions(button, feed);
                if (!feed.Local)
                {
                    var dot = new Border { Name = "FeedHealth", Width = 7, Height = 7, Margin = new(9, 0, 0, 0), CornerRadius = new(4), Background = Brush("Line") };
                    indicators[feed.Address] = dot;
                    if (health.TryGetValue(feed.Address, out var ok)) SetHealth(feed, ok);
                    Grid.SetColumn(dot, 2);
                    row.Children.Add(dot);
                }
            }
            ToolTip.SetTip(button, caption != name && feed != null ? $"{caption}\n{id}" : id ?? name);
            (group ?? sidebar).Children.Add(button);
        }
        void Group(string name)
        {
            var heading = Label(L(name), 11, "Muted");
            heading.Margin = new(12, 18, 0, 5);
            sidebar.Children.Add(heading);
        }
        Group("LIBRARY");
        Item("All packages", PageSymbol("All packages"), () => ShowSearch(new(null, "", Landing: true)));
        Item("Favorites", PageSymbol("Favorites"), () => Saved(true));
        Item("Recent", PageSymbol("Recent"), () => Saved(false));
        Item("Inspect packages", PageSymbol("Inspect packages"), LocalPackages);
        if (!OperatingSystem.IsBrowser()) Item("Publishing history", PageSymbol("Publishing history"), PublishHistory);
        void Sources(string heading, IEnumerable<Feed> items, bool collapsed, Action<bool> set)
        {
            var feeds = items.Where(f => f.Enabled).ToList();
            if (feeds.Count == 0) return;
            var links = Stack(2);
            foreach (var feed in feeds)
                Item(feed.Name, Cube, () => Browse(feed), feed.Address, feed, links);
            if (state.GroupSources)
            {
                links.IsVisible = !collapsed;
                Control Caption() => Columns("22,*,Auto",
                    Glyph(links.IsVisible ? "M4,7 L10,13 16,7" : "M7,4 L13,10 7,16", size: 15),
                    Label(L(heading), 11, "Muted"), Label(feeds.Count.ToString(), 12, "Muted"));
                var toggle = new Button
                {
                    Name = "Toggle" + heading,
                    Content = Caption(),
                    HorizontalContentAlignment = HorizontalAlignment.Stretch,
                    Background = Brushes.Transparent,
                    BorderThickness = new(0),
                    FontSize = 12,
                    Foreground = Brush("Muted"),
                    Margin = new(2, 10, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Stretch
                };
                Avalonia.Automation.AutomationProperties.SetName(toggle, heading + " feeds");
                toggle.Click += (_, _) => { links.IsVisible = !links.IsVisible; toggle.Content = Caption(); set(!links.IsVisible); Save(); };
                sidebar.Children.Add(toggle);
            }
            else Group(heading);
            sidebar.Children.Add(links);
        }
        if (state.GroupSources)
        {
            Sources("REMOTE", state.Sources.Where(f => !f.Local), state.RemoteCollapsed, x => state.RemoteCollapsed = x);
            Sources("LOCAL", state.Sources.Where(f => f.Local), state.LocalCollapsed, x => state.LocalCollapsed = x);
        }
        else Sources("SOURCES", state.Sources, false, _ => { });
        Item("Add source", PageSymbol("Add source"), () => Edit(null));
        commands.Add(("Open local package…", () => Choose()));
        if (!OperatingSystem.IsBrowser() && uploadTarget is { } target) commands.Add(($"Publish to {target.Name}…", () => ShowPublish(target)));
        footer.Children.Add(new Border { Height = 1, Margin = new(10, 12), Background = Brush("Line") });
        Item("Settings", PageSymbol("Settings"), SettingsPage, group: footer);
    }

    readonly Dictionary<string, (SessionLogin? Login, Catalog Client)> clients = new(StringComparer.Ordinal);
    readonly PackageDisk disk;
    ReadCache reads = new();
    async Task ForgetPrivateCache()
    {
        if (OperatingSystem.IsBrowser()) { ResetReads(); return; }
        var clearing = disk.Clear(otherOnly: true);
        ResetReads();
        try { await clearing; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            status.Text = "Could not remove cached packages. Use Clear cache in Package sources.";
        }
    }

    void ResetReads()
    {
        clients.Clear();
        packageIcons.Clear();
        reads = new();
    }

    async Task<Catalog> Client(Feed feed, CancellationToken token, bool fresh = false)
    {
        var mode = Effective(feed);
        SessionLogin? login = mode is FeedAuth.Basic or FeedAuth.Token ? sessions.GetValueOrDefault(feed.Address) : null;
        if (mode == FeedAuth.GitHub && github.TryGetValue(feed.GitHubUser ?? "", out var gh))
        {
            if (gh.Profile.Expires <= DateTimeOffset.UtcNow) throw new InvalidOperationException("GitHub token expired. Reconnect in Settings → Integrations.");
            login = gh.Login;
        }
        if (mode == FeedAuth.GitLab && GitLabRegistry.Server(feed) is { } server && accounts.TryGetValue(server, out var account))
            login = new SessionLogin(account.User, await ApiToken(server, token));
        token.ThrowIfCancellationRequested();
        if (fresh || feed.Local) return state.OpenCatalog(feed, login);
        if (clients.TryGetValue(feed.Address, out var prior) && prior.Client.Feed == feed &&
            prior.Login?.User == login?.User && prior.Login?.Password == login?.Password)
            return prior.Client;
        var client = state.OpenCatalog(feed, login);
        client.Cache = reads;
        if (state.DiskCache && (PackageDisk.Public(feed) || state.CacheOtherFeeds))
        {
            var user = login?.User ?? (mode == FeedAuth.Config ? state.CredentialsFor(feed)?.Username : null);
            client.Persistence = (disk, $"{feed.Address}\n{mode}\n{user}", disk.Generation);
        }
        clients[feed.Address] = (login, client);
        return client;
    }

    void Save()
    {
#if BROWSER
        if (!BrowserPreferences.Save(state)) status.Text = "Browser storage unavailable. Changes apply in this tab only.";
#else
        try { state.Save(); }
        catch { status.Text = "Could not save preferences. Check access to local app data."; }
#endif
    }

    async void Work(string message, Func<CancellationToken, Task> action)
    {
        active?.Cancel();
#if AUTOMATION
        using var work = DesktopAutomation.Current?.Busy(message);
#endif
        using var operation = active = new CancellationTokenSource();
        busy.IsVisible = true;
        status.Text = message == "Searching" ? "" : message + "    ·    Esc to cancel";
        try
        {
            await action(operation.Token);
            if (active == operation && status.Text?.StartsWith(message) == true) status.Text = "";
        }
        catch (Exception ex)
        {
#if STARTUP_PROBE
            if (Environment.GetCommandLineArgs().Contains("--startup-probe")) Console.Error.WriteLine(ex);
#endif
            if (active == operation) status.Text = Error(ex);
#if AUTOMATION
            if (ex is not OperationCanceledException)
                DesktopAutomation.Current?.ReportError(message, ex.GetType().Name);
#endif
        }
        finally { if (active == operation) { active = null; busy.IsVisible = false; } }
    }

    // NuGet wraps HTTP failures in protocol exceptions. Never display server response bodies.
    internal static string? AuthenticationError(Exception ex)
    {
        for (Exception? cause = ex; cause != null; cause = cause.InnerException)
        {
            if (cause is not HttpRequestException http) continue;
            if (http.StatusCode == System.Net.HttpStatusCode.Unauthorized)
                return "Authentication required (401). Check the authentication method in Edit source.";
            if (http.StatusCode == System.Net.HttpStatusCode.Forbidden)
                return "Access denied (403). Check feed permissions and token scope.";
        }
        return null;
    }

    static string Error(Exception ex) => AuthenticationError(ex) ?? ex switch
    {
        OperationCanceledException when OperatingSystem.IsBrowser() => "Cancelled or timed out.",
        HttpRequestException { StatusCode: null } when OperatingSystem.IsBrowser() =>
            "Could not reach the server. Check your connection and whether the server allows requests from this site (CORS).",
        OperationCanceledException => "Cancelled or timed out. Check the destination before retrying a publish.",
        DirectoryNotFoundException => "Source folder unavailable. Check its path and permissions.",
        UnauthorizedAccessException => "Access denied. Check file permissions.",
        InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException => ex.Message,
        HttpRequestException http => $"Request failed ({http.StatusCode}). Check credentials and feed permissions.",
        _ => "Could not complete the operation. Check package format, connectivity and source credentials."
    };
}
