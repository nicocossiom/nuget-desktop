using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Markup.Xaml.MarkupExtensions;

namespace NuGetDesktop;

public sealed partial class Shell : Window
{
    bool appClosed;
    readonly Preferences state;
    readonly CredentialVault vault;
    readonly HashSet<string> remembered = [];
    async Task RestoreLogins()
    {
        foreach (var feed in state.Sources.Where(f => !f.Local && f.RememberLogin != false && f.Authentication is FeedAuth.Basic or FeedAuth.Token))
        {
            if (await Task.Run(() => vault.Load<SessionLogin>("feed", feed.Address)) is { } login)
            {
                sessions[feed.Address] = login; remembered.Add(feed.Address);
            }
        }
        foreach (var address in state.RememberedGitLab)
        {
            if (Uri.TryCreate(address, UriKind.Absolute, out var server) && server.Scheme == "https" && await Task.Run(() => vault.Load<SavedGit>("gitlab", server.AbsoluteUri)) is { } saved)
                accounts[server] = new(saved.User, saved.Session?.Access ?? saved.Token, saved.Session, saved.Client);
        }
    }
    FeedAuth Effective(Feed feed)
    {
        if (feed.Authentication != FeedAuth.Automatic) return feed.Authentication;
        if (GitLabRegistry.Server(feed) is { } server && accounts.ContainsKey(server)) return FeedAuth.GitLab;
        return state.CredentialsFor(feed) != null ? FeedAuth.Config : FeedAuth.Anonymous;
    }
    string AuthSource(Feed feed)
    {
        var mode = Effective(feed);
        if (mode == FeedAuth.GitLab) return GitLabRegistry.Server(feed) is { } server && accounts.TryGetValue(server, out var account) ?
            $"GitLab · @{account.User} · " + (account.Session == null ? "Access token" : "OAuth") : "GitLab · Sign in required";
        if (mode == FeedAuth.Config) return state.CredentialsFor(feed) is { } config ? $"NuGet.Config · {config.Username}" : "NuGet.Config · Credentials unavailable";
        if (mode == FeedAuth.Anonymous) return feed.Authentication == FeedAuth.Anonymous ? "Anonymous · Overrides automatic access" : "Anonymous · No matching credentials";
        return sessions.TryGetValue(feed.Address, out var login) ? $"{login.User} · " + (remembered.Contains(feed.Address) ? CredentialVault.Name : "This session") : "Sign in required";
    }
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
    Action? nestedBack;
    string pageTitle = "";
    string section = "All packages";
    readonly Dictionary<string, string> commandIcons = [];
    readonly List<(string Name, Action Run)> commands = [];
    public static KeyModifiers Primary => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    public Shell(Preferences preferences, string warning = "")
        : this(preferences, warning, OperatingSystem.IsMacOS() ? Frame.Mac :
            OperatingSystem.IsWindows() ? Frame.Windows : Frame.Linux)
    { }

    internal Shell(Preferences preferences, string warning, Frame frame)
    {
        Name = "MainWindow";
        status.Name = "Status";
        status.IsVisible = false;
        status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) status.IsVisible = !string.IsNullOrEmpty(status.Text); };
        page.Name = "Page";
        sidebar.Name = "Sidebar";
        state = preferences; vault = new(state.FileName); disk = new(state.FileName);
        _ = Task.Run(disk.Cleanup);
        Title = "NuGet Desktop";
        appIcon = ProductIcon();
        Icon = new WindowIcon(appIcon);
        Width = 1160;
        Height = 780;
        MinWidth = 900;
        MinHeight = 620;
        this.Bind(BackgroundProperty, new DynamicResourceExtension("Panel"));
        var root = new Grid { ColumnDefinitions = new("226,*") };
        var nav = new Border
        {
            Padding = new(14, 4, 14, 18),
            Child = SidebarContent(),
            BorderThickness = new(0, 0, 1, 0)
        };
        nav.Bind(Border.BackgroundProperty, new DynamicResourceExtension("Canvas"));
        nav.Bind(Border.BorderBrushProperty, new DynamicResourceExtension("Line"));
        root.Children.Add(nav);
        var main = new Grid { RowDefinitions = new("Auto,*,Auto"), Margin = new(30, 0) };
        Grid.SetColumn(main, 1);
        root.Children.Add(main);
        main.Children.Add(busy);
        scroll.Content = page;
        page.Margin = new(0, 26, 12, 24);
        var browseBody = Columns("Auto,*", rail, scroll);
        Grid.SetRow(browseBody, 1);
        main.Children.Add(browseBody);
        Grid.SetRow(status, 2);
        status.Margin = new(0, 10, 0, 14);
        main.Children.Add(status);
        feedLayer.PointerPressed += (_, e) => { if (e.Source == feedLayer) { CloseFeeds(); e.Handled = true; } };
        var workspace = new Grid { Children = { root, feedLayer, paletteLayer } };
        Content = WithTitleBar(workspace, frame);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (feedLayer.IsVisible)
            {
                if (e.Key == Key.Escape) { CloseFeeds(); e.Handled = true; }
                return;
            }
            if (e.Key == Key.K && e.KeyModifiers == Primary) { e.Handled = true; Palette(); }
            if (paletteLayer.IsVisible) return;
            if (e.Key == Key.F && e.KeyModifiers == Primary) { e.Handled = true; FocusSearch(); }
            if (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt && nestedBack != null)
            {
                e.Handled = true;
                nestedBack();
            }
            if (e.Key == Key.Escape) active?.Cancel();
        }, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, (_, e) => e.DragEffects = DragDropEffects.Copy);
        AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            OpenDroppedPackages(e.DataTransfer.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray() ?? []);
        });
        Closed += (_, _) =>
        {
            active?.Cancel();
            appClosed = true; appIcon.Dispose();
        };
        InitializeSources(warning);
    }
    async void InitializeSources(string warning)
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
        Browse(null);
        if (warning.Length > 0) status.Text = warning;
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
        var button = new Button { Content = name, CornerRadius = new(8), Padding = new(13, 8) };
        button.Background = Brush("Raised");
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
        Add(Label(title, 26));
    }

    Control SidebarContent()
    {
        DockPanel.SetDock(footer, Dock.Bottom);
        return new DockPanel { Children = { footer, new ScrollViewer { Content = sidebar } } };
    }

    void Navigation()
    {
        sidebar.Children.Clear(); footer.Children.Clear();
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
            Avalonia.Automation.AutomationProperties.SetName(button, name);
            var icon = new Avalonia.Controls.Shapes.Path
            {
                Data = Geometry.Parse(geometry),
                Stroke = Brush(selected ? "Accent" : "Muted"),
                StrokeThickness = 1.6,
                Width = 20,
                Height = 20
            };
            button.Content = Row(feed == null ? icon : FeedIcon(feed), new TextBlock { Text = name, MaxWidth = 137, TextTrimming = TextTrimming.CharacterEllipsis });
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.Background = selected ? Brush("AccentSoft") : Brushes.Transparent;
            button.BorderThickness = new(0);
            button.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            ToolTip.SetTip(button, id ?? name);
            (group ?? sidebar).Children.Add(button);
        }
        void Group(string name)
        {
            var heading = Label(name, 11, "Muted");
            heading.Margin = new(12, 18, 0, 5);
            sidebar.Children.Add(heading);
        }
        Group("LIBRARY");
        Item("All packages", "M2,5 L10,1 18,5 18,15 10,19 2,15 Z M2,5 L10,9 18,5 M10,9 V19", () => ShowSearch(new(null, "", Landing: true)));
        Item("Favorites", "M10,1 L13,7 19,8 14,13 15,19 10,16 5,19 6,13 1,8 7,7 Z", () => Saved(true));
        Item("Recent", "M10,2 A8,8 0 1 1 9.99,2 M10,5 V10 L14,12", () => Saved(false));
        Item("Inspect packages", "M9,18 H2 V2 H11 L16,7 V9 M11,2 V7 H16 M12,10 A3.5,3.5 0 1 1 11.99,10 M15,16 L19,20", LocalPackages);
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
                    Label(heading, 11, "Muted"), Label(feeds.Count.ToString(), 12, "Muted"));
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
        Item("Add source", "M2,10 H18 M10,2 V18", () => Edit(null));
        commands.Add(("Open local package…", () => Choose(null)));
        if (uploadTarget is { } target) commands.Add(($"Publish to {target.Name}…", () => Choose(target)));
        footer.Children.Add(new Border { Height = 1, Margin = new(10, 12), Background = Brush("Line") });
        Item("Settings", "M2,6 H7 M11,6 H18 M2,14 H11 M15,14 H18 M7,4 H11 V8 H7 Z M11,12 H15 V16 H11 Z", SettingsPage, group: footer);
    }

    readonly Dictionary<string, (SessionLogin? Login, Catalog Client)> clients = new(StringComparer.Ordinal);
    readonly PackageDisk disk;
    ReadCache reads = new();
    async Task ForgetPrivateCache()
    {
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
        try { state.Save(); }
        catch { status.Text = "Could not save preferences. Check access to local app data."; }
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
        OperationCanceledException => "Cancelled or timed out. Check the destination before retrying a publish.",
        DirectoryNotFoundException => "Source folder unavailable. Check its path and permissions.",
        UnauthorizedAccessException => "Access denied. Check file permissions.",
        InvalidDataException or InvalidOperationException or NotSupportedException or ArgumentException => ex.Message,
        HttpRequestException http => $"Request failed ({http.StatusCode}). Check credentials and feed permissions.",
        _ => "Could not complete the operation. Check package format, connectivity and source credentials."
    };
}
