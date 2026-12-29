using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace NuGetDesktop;

public sealed partial class Shell
{
    const string PlugIcon = "M6,2 V7 M14,2 V7 M3,7 H17 M5,7 V11 A5,5 0 0 0 15,11 V7 M10,16 V19";
    void SettingsPage() => OpenSettings("Appearance");

    void OpenSettings(string selected)
    {
        RememberSettings(selected);
        Start("Settings");
        var search = new TextBox { Name = "SearchSettings", PlaceholderText = L("Search settings"), Width = 205 };
        var tabs = new WrapPanel { Name = "SettingsSections" };
        var body = Stack(16);
        page.Children.Clear();
        Add(ResponsivePair(PageHeading("Settings"), search), tabs, body);

        var sections = new (string Id, string Title, string Keywords, Func<Control> View)[]
        {
            ("Appearance", "Appearance", "tabs browser theme system dark light colors accent logo selection hardware acceleration graphics memory gpu adapter", AppearanceSettings),
            ("Sources", "Package sources", "remote local feeds group registry folder cache disk storage", SourceSettings),
            ("Integrations","Integrations","github gitlab sign in projects groups repositories token OAuth permissions",GitLabSettings),
            ("Shortcuts", "Keyboard shortcuts", "commands keys palette", ShortcutSettings),
            ("About", "About", "version credits attribution icon logo license licence", AboutSettings)
        };

        void Filter()
        {
            var query = search.Text?.Trim() ?? "";
            var matches = sections.Where(s => (L(s.Title) + " " + s.Title + " " + s.Keywords).Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            tabs.Children.Clear();
            body.Children.Clear();
            if (matches.Count == 0) { body.Children.Add(Label("No matching settings.", 14, "Muted")); return; }
            var active = matches.Any(s => s.Id == selected) ? selected : matches[0].Id;
            foreach (var section in matches)
            {
                var tab = new RadioButton
                {
                    Name = "Settings" + section.Id,
                    GroupName = "settings",
                    Content = Row(section.Id == "Sources" ? NuGetMark("Muted", 20) : Glyph(section.Id switch
                    {
                        "About" => "M10,1 A9,9 0 1 1 9.99,1 M10,9 V15 M10,5 V6",
                        "Integrations" => PlugIcon,
                        "Shortcuts" => "M1,4 H19 V16 H1 Z M5,12 H15 M4,8 H6 M9,8 H11 M14,8 H16",
                        _ => "M10,2 A8,8 0 1 1 9.99,2 M10,2 V18 M10,6 H16 M10,10 H18 M10,14 H16"
                    }, size: 20), new TextBlock { Text = L(section.Title), VerticalAlignment = VerticalAlignment.Center }),
                    Classes = { "tab" }
                };
                AutomationProperties.SetName(tab, L(section.Title));
                tab.IsCheckedChanged += (_, _) =>
                {
                    if (tab.IsChecked != true) return;
                    selected = section.Id;
                    RememberSettings(selected, true);
                    body.Children.Clear();
                    body.Children.Add(section.View());
                };
                tabs.Children.Add(tab);
                tab.IsChecked = section.Id == active;
            }
        }
        search.TextChanged += (_, _) => Filter();
        Filter();
    }

    Control AboutSettings()
    {
        var version = typeof(App).Assembly.GetName().Version?.ToString(3);
        var icon = new Image { Name = "AboutIcon", Width = 76, Height = 76 };
        icon.Bind(Image.SourceProperty, titleIcon!.GetObservable(Image.SourceProperty));
        var product = Stack(4, Label("NuGet Desktop", 22), Label($"Version {version}", 14, "Muted"));
        product.VerticalAlignment = VerticalAlignment.Center;
        var source = new HyperlinkButton
        {
            Name = "IconSource",
            Content = "Original NuGet logo",
            NavigateUri = new Uri("https://github.com/NuGet/Media/blob/main/Images/MainLogo/256x256/nuget_256_mono_w.png")
        };
        var license = new HyperlinkButton
        {
            Name = "IconLicense",
            Content = "CC BY 2.0",
            NavigateUri = new Uri("https://creativecommons.org/licenses/by/2.0/")
        };
        return Stack(18, Row(icon, product),
            Label(OperatingSystem.IsBrowser() ? "Browse NuGet feeds, compare versions and dependencies, and inspect package files." : "Browse NuGet feeds, compare versions and dependencies, inspect package files, and publish packages and symbols to your registries."),
            OperatingSystem.IsBrowser() ? Label("Web preview · Browser settings are stored on this device. Uncheck Remember on this device for a tab-only session.") : SystemSettings(),
            Label(L("Attributions"), 18),
            Card(Stack(10, Label(L("App icon"), 16),
                Label("Adapted from the NuGet logo by the NuGet team. The white symbol was incorporated into a blue folder."),
                Row(source, license))),
            Label("NuGet Desktop is an independent project. Neither Microsoft nor the NuGet team is affiliated with or endorses it.", 13, "Muted"));
    }

    Control AppearanceSettings()
    {
        var grid = new UniformGrid { Name = "ThemeChoices", Columns = 3, Margin = new(-6) };
        grid.SizeChanged += (_, e) => grid.Columns = e.NewSize.Width < 420 ? 2 : 3;
        var accents = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch };
        foreach (var (id, name) in Themes.All.Select(p => (p.Id, p.Name)).Prepend((Themes.System, "System")))
        {
            var choice = new RadioButton
            {
                Name = "SettingTheme_" + id,
                GroupName = "theme",
                Classes = { "swatch" },
                Margin = new(6),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Content = Stack(6, ThemePreview(Themes.Resolve(id, state.Accent)), new TextBlock { Text = name, TextWrapping = TextWrapping.Wrap, Margin = new(4, 0, 0, 2) }),
                IsChecked = state.Theme == id
            };
            AutomationProperties.SetName(choice, name);
            choice.IsCheckedChanged += (_, _) =>
            {
                if (choice.IsChecked != true || state.Theme == id) return;
                state.Theme = id;
                ApplyAppearance();
                accents.Content = AccentSettings(grid);
                Save();
            };
            grid.Children.Add(choice);
        }
        accents.Content = AccentSettings(grid);
        var panel = Stack(16, LanguagePicker(), Card(Stack(12, Label(L("Theme"), 17), grid)), accents);
#if BROWSER
        var browserTabs = Switch("UseBrowserTabs", state.UseBrowserTabs, value =>
        {
            state.UseBrowserTabs = value;
            Tabs();
        });
        AutomationProperties.SetName(browserTabs, L("Use browser tabs"));
        panel.Children.Insert(1, Card(Columns("*,Auto", Stack(4, Label(L("Use browser tabs"), 17),
            Label(L("Middle-click or choose Open in new tab to open a separate browser tab. App tabs share sign-ins. Existing tabs stay open."), 13, "Muted")), browserTabs)));
#endif
        if (!OperatingSystem.IsBrowser())
        {
            var acceleration = Switch("HardwareAcceleration", state.HardwareAcceleration, value => state.HardwareAcceleration = value);
            AutomationProperties.SetName(acceleration, L("Hardware acceleration"));
            var rendering = Stack(12, Columns("*,Auto", Stack(4, Label(L("Hardware acceleration"), 17),
                Label(L("May improve scrolling and video playback at the cost of more memory. Restart the app to apply."), 13, "Muted")), acceleration));
            var gpu = new ComboBox { Name = "PreferredGpu", HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(gpu, L("Preferred GPU"));
            var picker = Stack(6, Label(L("Preferred GPU")), gpu);
            void UpdatePicker()
            {
                picker.IsVisible = state.HardwareAcceleration && (gpu.ItemsSource == null || gpu.ItemCount > 1);
                if (!picker.IsVisible || gpu.ItemsSource != null) return;
                var names = GraphicsAdapters.Names();
                if (names.Count == 0) { picker.IsVisible = false; return; }
                names.Insert(0, L("Automatic"));
                gpu.ItemsSource = names;
                gpu.SelectedIndex = Math.Max(0, names.FindIndex(n => n == state.PreferredGpu));
                gpu.SelectionChanged += (_, _) =>
                {
                    state.PreferredGpu = gpu.SelectedIndex > 0 ? gpu.SelectedItem as string : null;
                    Save();
                };
            }
            UpdatePicker();
            acceleration.IsCheckedChanged += (_, _) => UpdatePicker();
            rendering.Children.Add(picker);
            panel.Children.Add(Card(rendering));
        }
        return panel;
    }

    // The theme preview, with NuGet Desktop's search field and two package rows.
    static Border ThemePreview(Palette p)
    {
        Border Bar(string color, double width, double height = 5) => new()
        {
            Background = SolidColorBrush.Parse(color),
            Height = height,
            Width = width,
            CornerRadius = new(2),
            HorizontalAlignment = double.IsNaN(width) ? HorizontalAlignment.Stretch : HorizontalAlignment.Left
        };
        var nav = new Border
        {
            Background = SolidColorBrush.Parse(p.Canvas),
            Padding = new(8, 12),
            Child = Stack(6, Bar(p.Accent, double.NaN), Bar(p.Muted, 18), Bar(p.Muted, 14), Bar(p.Muted, 20))
        };
        Control Result(double width) => Columns("21,*", Bar(p.Raised, 15, 15),
            Stack(4, Bar(p.Ink, width), Bar(p.Muted, width * .7, 3)));
        var list = Stack(9, Columns("*,5,28", Bar(p.Raised, double.NaN, 10), new Border(), Bar(p.Accent, 28, 10)),
            Result(60), Result(45));
        list.Margin = new(10);
        return new Border
        {
            Background = SolidColorBrush.Parse(p.Panel),
            Height = 84,
            ClipToBounds = true,
            CornerRadius = new(5),
            BorderThickness = new(1),
            BorderBrush = SolidColorBrush.Parse(p.Line),
            Child = Columns("42,*", nav, list)
        };
    }

    Control SourceSettings()
    {
        var panel = Stack(16);
        var images = Switch("LoadRemoteImages", state.LoadRemoteImages, value => state.LoadRemoteImages = value);
        panel.Children.Add(Card(Columns("*,Auto", Stack(4, Label(OperatingSystem.IsBrowser() ? "External package icons and README images" : L("Remote package icons and README images"), 17),
            Label(L("Load images from public HTTPS sites. These sites can see your IP address."), 13, "Muted")), images)));
        var cacheMessage = Label("Keep nuget.org packages for seven days and show recent results while refreshing. Up to 256 MiB.", 13, "Muted");
        async Task ClearCache()
        {
            var clearing = disk.Clear();
            ResetReads();
            try { await clearing; cacheMessage.Text = "Package cache cleared."; }
            catch (Exception ex) { cacheMessage.Text = Error(ex); }
        }
        var otherFeeds = Switch("CacheOtherFeeds", state.CacheOtherFeeds, value =>
        {
            state.CacheOtherFeeds = value;
            if (!value) _ = ClearCache(); else ResetReads();
        });
        otherFeeds.IsEnabled = state.DiskCache;
        var cacheToggle = Switch("DiskCache", state.DiskCache, value =>
        {
            state.DiskCache = otherFeeds.IsEnabled = value;
            if (!value) _ = ClearCache(); else ResetReads();
        });
        if (!OperatingSystem.IsBrowser()) panel.Children.Add(Card(Stack(12, Columns("*,Auto", Stack(4, Label(L("Package cache"), 17), cacheMessage), cacheToggle),
            Columns("*,Auto", Stack(4, Label(L("Cache other remote packages"), 15),
                Label("Store opened packages, including private ones, unencrypted on this device for reuse for one hour. Feed access is checked first.", 13, "Muted")), otherFeeds),
            ActionButton("Clear cache", "M3,5 H17 M7,5 V2 H13 V5 M5,5 L6,18 H14 L15,5 M8,8 V15 M12,8 V15", async () => await ClearCache()))));
        var group = Switch("GroupSources", state.GroupSources, value => state.GroupSources = value);
        panel.Children.Add(Card(Columns("*,Auto", Stack(4, Label(L("Group sources"), 17),
            Label(L("Separate local folders and remote feeds in the sidebar."), 13, "Muted")), group)));
        var list = Stack(0);
        list.Children.Add(ResponsivePair(Label(L("Package sources"), 17),
            ActionButton("Add source", "M2,10 H18 M10,2 V18", () => Edit(null), true)));
        list.Children.Add(new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children =
            { Button("Import sources…", () => Transfer(false)), Button("Export sources…", () => Transfer(true)) } });
        foreach (var feed in state.Sources.ToArray())
        {
            var current = feed;
            var toggle = Switch("SourceEnabled", feed.Enabled, value =>
            {
                var index = state.Sources.IndexOf(current);
                ResetReads();
                current = current with { Enabled = value };
                state.Sources[index] = current;
            });
            AutomationProperties.SetName(toggle, "Enable " + feed.Name);
            var details = Stack(3, Label(feed.Name, 15), Label(feed.Address, 13, "Muted"));
            if (!feed.Local)
            {
                var manage = Button(AuthSource(feed) + "   ·   Manage", () => Edit(current, true));
                manage.Name = "ManageAccess";
                manage.Padding = new(8, 4);
                details.Children.Add(manage);
            }
            details.Margin = new(0, 0, 14, 0);
            var edit = ActionButton("Edit", Pencil, () => Edit(current));
            AutomationProperties.SetName(edit, "Edit " + feed.Name);
            Button primary;
            var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
            if (feed.Local)
            {
                var error = Label("", 13, "Fail");
                error.Name = "FolderError";
                error.IsVisible = false;
                details.Children.Add(error);
                var open = ActionButton("Open folder", Folder, null);
                ToolTip.SetTip(open, feed.Address);
                open.Click += async (_, _) =>
                {
                    open.IsEnabled = false;
                    error.IsVisible = false;
                    try
                    {
                        using var folder = await StorageProvider.TryGetFolderFromPathAsync(feed.Address);
                        if (folder != null && await Launcher.LaunchFileAsync(folder)) return;
                        error.Text = folder == null ? "Folder unavailable. Check the path and permissions." : "Could not open the file manager.";
                    }
                    catch { error.Text = "Could not open this folder. Check the path and permissions."; }
                    finally { open.IsEnabled = true; }
                    error.IsVisible = true;
                };
                primary = open;
            }
            else
            {
                primary = SourceTest(feed, () => current, out var result);
                actions.Children.Add(result);
            }
            actions.Children.Add(primary);
            actions.Children.Add(edit);
            actions.Children.Add(toggle);
            actions.VerticalAlignment = VerticalAlignment.Center;
            var row = SettingRow(ResponsivePair(Columns("30,*", FeedIcon(feed), details), actions, 520));
            row.Background = Brushes.Transparent;
            // Reserve both buttons’ space and keep them in the tab order.
            void RevealActions()
            {
                var show = row.Bounds.Width is > 0 and < 520 || row.IsPointerOver || row.IsKeyboardFocusWithin;
                primary.IsHitTestVisible = edit.IsHitTestVisible = show;
                primary.Opacity = edit.Opacity = show ? 1 : 0;
            }
            row.SizeChanged += (_, _) => RevealActions();
            row.PropertyChanged += (_, e) =>
            {
                if (e.Property == IsPointerOverProperty || e.Property == IsKeyboardFocusWithinProperty) RevealActions();
            };
            details.PointerPressed += (_, e) =>
            {
                if (e.Pointer.Type == PointerType.Touch) edit.Focus();
            };
            RevealActions();
            list.Children.Add(row);
        }
        panel.Children.Add(Card(list));
        return panel;
    }

    Button SourceTest(Feed feed, Func<Feed> source, out TextBlock statusLabel)
    {
        var result = Label("", 13);
        result.Name = "SourceTestResult";
        result.IsVisible = false;
        result.VerticalAlignment = VerticalAlignment.Center;
        var test = ActionButton("Test", Connection, null);
        CancellationTokenSource? pending = null;
        void ShowResult(string text, string color, string? detail = null)
        {
            result.Text = text;
            result.Foreground = Brush(color);
            result.IsVisible = true;
            ToolTip.SetTip(result, detail);
            AutomationProperties.SetName(result, $"{feed.Name} · {detail ?? text}");
        }
        test.DetachedFromVisualTree += (_, _) => pending?.Cancel();
        test.Click += async (_, _) =>
        {
            if (!test.IsEnabled) return;
            pending?.Cancel();
            using var lifetime = pending = new CancellationTokenSource();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            test.IsEnabled = false;
            ShowResult("Testing…", "Busy");
            try
            {
                await ProbeSource(source(), null, timeout.Token);
                if (lifetime.IsCancellationRequested) return;
                SetHealth(feed,true);
                ShowResult("Connected", "Pass");
                test.IsEnabled = true;
                await Task.Delay(TimeSpan.FromSeconds(5), lifetime.Token);
                result.IsVisible = false;
            }
            catch (Exception) when (lifetime.IsCancellationRequested) { }
            catch (Exception ex)
            {
                SetHealth(feed,false);
                var denied = AuthenticationError(ex);
                ShowResult(denied != null ? "Access denied" : timeout.IsCancellationRequested ? "Timed out" : "Failed",
                    "Fail", timeout.IsCancellationRequested ? "No response within 30 seconds." : denied ?? Error(ex));
            }
            finally
            {
                if (pending == lifetime) { pending = null; test.IsEnabled = true; }
            }
        };
        statusLabel = result;
        return test;
    }

    ToggleSwitch Switch(string name, bool enabled, Action<bool> update)
    {
        var toggle = new ToggleSwitch
        {
            Name = name,
            OnContent = "",
            OffContent = "",
            IsChecked = enabled,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0
        };
        toggle.IsCheckedChanged += (_, _) => { update(toggle.IsChecked == true); Save(); Navigation(); };
        return toggle;
    }

    static Border SettingRow(Control child) => new()
    {
        BorderBrush = Brush("Line"),
        BorderThickness = new(0, 1, 0, 0),
        Padding = new(0, 12, 0, 0),
        Margin = new(0, 12, 0, 0),
        Child = child
    };

    static readonly (string Id, string Title, KeyGesture Default)[] bindings =
    [
        ("Palette", "Search packages and commands", new(Key.K, Primary)),
        ("Find", "Focus package search", new(Key.F, Primary)),
        ("Back", "Go back", new(Key.Left, KeyModifiers.Alt)),
        ("Commands", "Show commands only", new(Key.P, Primary | KeyModifiers.Shift)),
        ("Previous", "Previous result", new(Key.Up)),
        ("Next", "Next result", new(Key.Down)),
        ("Accept", "Select result", new(Key.Enter)),
        ("Dismiss", "Clear search or close the palette", new(Key.Escape)),
        ("Cancel", "Cancel the current operation", new(Key.Escape))
    ];
    readonly Dictionary<string, KeyGesture> gestures = bindings.ToDictionary(b => b.Id, b => b.Default);
    Action<KeyEventArgs>? recording;
    TextBlock shortcutHint = null!;
    string ShortcutText(string id) => gestures[id].ToString().Replace("Meta", "⌘").Replace("Control", "Ctrl")
        .Replace("Return", "Enter").Replace("Escape", "Esc");
    void LoadShortcuts()
    {
        foreach (var b in bindings)
        {
            gestures[b.Id] = b.Default;
            if (state.Shortcuts.TryGetValue(b.Id, out var saved))
                try { gestures[b.Id] = KeyGesture.Parse(saved); }
                catch (Exception) { state.Shortcuts.Remove(b.Id); }
        }
    }

    Control ShortcutSettings()
    {
        var reset = Button("Restore defaults", null);
        var rows = Stack(0, Columns("*,Auto", Label(L("Keyboard shortcuts"), 17), reset));
        var help = Label("Choose a shortcut and press the new keys. Press Esc to cancel.", 13, "Muted");
        rows.Children.Add(help);
        var editors = new Dictionary<string, Button>();
        void Refresh()
        {
            foreach (var (id, editor) in editors) editor.Content = ShortcutText(id);
            shortcutHint.Text = ShortcutText("Palette");
            Save();
        }
        reset.Click += (_, _) => { state.Shortcuts.Clear(); LoadShortcuts(); Refresh(); };
        foreach (var b in bindings)
        {
            var editor = Button(ShortcutText(b.Id), null);
            editor.Name = "Shortcut" + b.Id;
            editors.Add(b.Id, editor);
            editor.MinWidth = 100;
            AutomationProperties.SetName(editor, b.Title);
            void Stop()
            {
                recording = null;
                editor.Content = ShortcutText(b.Id);
                help.Text = "Choose a shortcut and press the new keys. Press Esc to cancel.";
            }
            editor.LostFocus += (_, _) => Stop();
            editor.DetachedFromVisualTree += (_, _) => Stop();
            editor.Click += (_, _) =>
            {
                editor.Focus();
                editor.Content = "Press keys…";
                recording = e =>
                {
                    if (e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None) { Stop(); return; }
                    if (e.Key is Key.None or Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
                        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
                    if ((e.KeyModifiers & (KeyModifiers.Meta | KeyModifiers.Control | KeyModifiers.Alt)) == 0 &&
                        e.Key is not (>= Key.F1 and <= Key.F24) &&
                        !(b.Id is "Previous" or "Next" or "Accept" && e.Key is Key.Up or Key.Down or Key.Enter))
                    {
                        help.Text = "Use Ctrl, Command or Alt with a key, or choose a function key.";
                        return;
                    }
                    var conflict = bindings.FirstOrDefault(other => other.Id != b.Id && gestures[other.Id].Matches(e));
                    if (conflict.Id != null) { help.Text = $"Already assigned to {conflict.Title}."; return; }
                    gestures[b.Id] = new KeyGesture(e.Key, e.KeyModifiers);
                    state.Shortcuts[b.Id] = gestures[b.Id].ToString();
                    Stop();
                    Refresh();
                };
            };
            rows.Children.Add(SettingRow(Columns("*,Auto", Label(b.Title), editor)));
        }
        return Card(rows);
    }

    void Edit(Feed? old, bool manage = false)
    {
        Start(old == null ? "Add source" : "Edit source", "Settings");
        var name = new TextBox { Name = "SourceName", Text = old?.Name, PlaceholderText = "Source name" };
        var address = new TextBox { Name = "SourceAddress", Text = old?.Address, PlaceholderText = OperatingSystem.IsBrowser() ? "HTTPS NuGet v3 service index" : "HTTPS v2 feed, v3 index or absolute folder path" };
        var user = new TextBox { Name = "FeedUser", PlaceholderText = "Username" };
        var password = new TextBox { Name = "FeedSecret", PasswordChar = '•' };
        var remember = new CheckBox { Name = "RememberFeed", Content = RememberLabel };
        var hint = Label("", 13, "Muted");
        var fields = Stack(8);
        var change = Button("Manage access", null);
        change.Name = "ManageAccess";
        var auth = Card(Stack(10, Columns("*,Auto", Label("Authentication", 17), change), hint, fields));
        string Url() => address.Text?.Trim() ?? "";
        string? githubUser = null;
        FeedAuth selection = FeedAuth.Automatic;
        bool replacing = false;
        bool forget = false;
        void Render()
        {
            fields.Children.Clear();
            password.Text = "";
            var current = new Feed("", Url()) { Authentication = selection, GitHubUser = githubUser };
            var server = GitLabRegistry.Server(current);
            var account = server == null ? null : accounts.GetValueOrDefault(server);
            hint.Text = forget ? "Saved login will be removed when you save. " + AuthSource(current) : AuthSource(current);
            change.Content = manage ? "Done" : "Manage access";
            change.IsVisible = !replacing;
            if (replacing)
            {
                hint.Text = OperatingSystem.IsBrowser() ? "Use a password or access token. Uncheck Remember on a shared device." : "Use the username and password or personal access token required by this feed.";
                user.Text = sessions.GetValueOrDefault(Url())?.User ?? "";
                password.PlaceholderText = "Password or personal access token";
                remember.IsChecked = true;
                fields.Children.Add(user); fields.Children.Add(password); fields.Children.Add(remember);
                fields.Children.Add(Button("Cancel change", () => { replacing = false; Render(); }));
                return;
            }
            if (server != null && account == null)
            {
                fields.Children.Add(ActionButton(L("Connect GitLab"), PlugIcon, () =>
                {
                    fields.Children.Clear();
                    fields.Children.Add(GitLabSettings(server, () => { Select(FeedAuth.GitLab); }));
                }));
            }
            if (!manage) return;
            void Select(FeedAuth mode)
            {
                selection = mode;
                forget = old?.Address == Url() && old.Authentication is FeedAuth.Basic or FeedAuth.Token;
                Render();
            }
            var options = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
            var enter = Button(sessions.ContainsKey(Url()) ? "Replace credentials" : "Enter credentials", () => { replacing = true; Render(); });
            enter.Name = "EnterCredentials";
            options.Children.Add(enter);
            if (selection is FeedAuth.Basic or FeedAuth.Token)
                options.Children.Add(Button("Forget credentials", () => Select(FeedAuth.Automatic)));
            else if (selection != FeedAuth.Automatic) options.Children.Add(Button("Use automatic access", () => Select(FeedAuth.Automatic)));
            if (GitHubPackages.Owner(current.Address) != null)
            {
                foreach (var userName in github.Keys)
                    options.Children.Add(Button("Use GitHub @" + userName, () => { githubUser = userName; Select(FeedAuth.GitHub); }));
                options.Children.Add(Button("Manage GitHub accounts", () => OpenSettings("Integrations")));
            }
            if (account != null && selection != FeedAuth.GitLab)
                options.Children.Add(Button("Use GitLab @" + account.User, () => Select(FeedAuth.GitLab)));
            if (state.CredentialsFor(current) != null && selection != FeedAuth.Config)
                options.Children.Add(Button("Use NuGet.Config", () => Select(FeedAuth.Config)));
            if (selection != FeedAuth.Anonymous) options.Children.Add(Button("Use anonymously", () => Select(FeedAuth.Anonymous)));
            fields.Children.Add(options);
            if (account != null) fields.Children.Add(Button("Manage GitLab account", () => OpenSettings("Integrations")));
            fields.Children.Add(Label(OperatingSystem.IsBrowser() ? "Automatic access uses a connected GitLab account or anonymous access. Saved connections are shared by tabs on this site." : "Automatic access uses a connected GitLab account, then matching NuGet.Config credentials, then anonymous access. Changes apply when you save. Publishing keys are separate.", 12, "Muted"));
        }
        change.Click += (_, _) => { manage = !manage; Render(); };
        var testConnection = ActionButton("Test connection", Connection, () => Apply(false));
        void UpdateFields()
        {
            var url = Url();
            testConnection.IsVisible = auth.IsVisible = !Path.IsPathFullyQualified(url);
            replacing = forget = false;
            githubUser = old?.Address == url ? old.GitHubUser : null;
#if BROWSER
            if (BrowserVault.PublicPreview)
            {
                selection = FeedAuth.Anonymous;
                change.IsVisible = false;
                hint.Text = BrowserVault.PreviewNotice;
                return;
            }
#endif
            selection = old?.Address == url ? old.Authentication : FeedAuth.Automatic;
            Render();
        }
        address.TextChanging += (_, _) => { active?.Cancel(); UpdateFields(); };
        UpdateFields();
        async void Apply(bool save)
        {
            try
            {
                var feed = Feed.Create(name.Text ?? "", address.Text ?? "", old?.Enabled ?? true);
                if (state.Sources.Any(s => s != old && (s.Address == feed.Address || s.Name.Equals(feed.Name, StringComparison.OrdinalIgnoreCase))))
                    throw new ArgumentException("Choose a unique source name and address.");
                var mode = feed.Local ? FeedAuth.Automatic : replacing ? FeedAuth.Basic : selection;
                feed = feed with { Authentication = mode, GitHubUser = mode == FeedAuth.GitHub ? githubUser : null };
                SessionLogin? login = null;
                if (mode is FeedAuth.Basic or FeedAuth.Token)
                {
                    if (!replacing) login = sessions.GetValueOrDefault(feed.Address);
                    else
                    {
                        var username = user.Text?.Trim() ?? "";
                        if (username == "" || username.Contains(':')) throw new ArgumentException("Enter a username without a colon.");
                        if (!string.IsNullOrEmpty(password.Text)) login = new SessionLogin(username, password.Text);
                    }
                    if (login == null) throw new ArgumentException("Use Manage access to enter your credentials.");
                }
                if (mode == FeedAuth.Config && state.CredentialsFor(feed) == null) throw new ArgumentException("No NuGet.Config credentials match this URL.");
                if (mode == FeedAuth.GitLab && (GitLabRegistry.Server(feed) is not { } server || !accounts.ContainsKey(server))) throw new ArgumentException("Connect a GitLab account for this feed first.");
                if (!save) { Test(feed, login, () => { manage = true; if (!replacing) Render(); }); return; }
                IsEnabled = false;
                if (old != null && (old.Address != feed.Address || forget || replacing && remember.IsChecked != true))
                {
                    if (old.Authentication is (FeedAuth.Basic or FeedAuth.Token) && old.RememberLogin != false && !await ForgetLogin("feed", old.Address)) throw new InvalidOperationException("Could not remove the saved feed credential.");
                    remembered.Remove(old.Address);
                }
                bool failed = false;
                if (login != null && replacing && remember.IsChecked == true)
                {
                    if (await StoreLogin("feed", feed.Address, login)) remembered.Add(feed.Address);
                    else if (remembered.Contains(feed.Address) || old?.Address == feed.Address && old.RememberLogin == true) throw new InvalidOperationException("Unable to replace the saved credential. The previous login is unchanged.");
                    else failed = true;
                }
                feed = feed with { RememberLogin = login == null ? null : remembered.Contains(feed.Address) };
                if (old != null)
                {
                    if (old.Address != feed.Address && !state.Hidden.Contains(old.Address)) state.Hidden.Add(old.Address);
                    sessions.Remove(old.Address);
                    state.Sources[state.Sources.IndexOf(old)] = feed;
                }
                else state.Sources.Add(feed);
                if (old != null) await ForgetPrivateCache(); else ResetReads();
                if (login != null) sessions[feed.Address] = login;
                Save();
                OpenSettings("Sources");
                if (failed) status.Text = CredentialVault.Name + " unavailable. Using this session only.";
            }
            catch (Exception ex) { status.Text = Error(ex); }
            finally { IsEnabled = true; }
        }

        var actions = Row(Button("Cancel", () => OpenSettings("Sources")),
            ActionButton("Save source", CheckMark, () => Apply(true), true));
        Add(Card(Stack(8, Label("Source name", 14), name, Label(OperatingSystem.IsBrowser() ? "HTTPS v3 index · The feed must allow cross-origin requests (CORS)." : "Service index or local folder", 14), address)),
            auth, ResponsivePair(testConnection, actions));
        name.Focus();
    }
}
