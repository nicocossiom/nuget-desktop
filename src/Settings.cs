using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace NuGetDesktop;

public sealed partial class Shell
{
    void SettingsPage() => OpenSettings("Appearance");

    void OpenSettings(string selected)
    {
        Start("Settings");
        var search = new TextBox { Name = "SearchSettings", PlaceholderText = "Search settings", Width = 205 };
        var tabs = new WrapPanel { Name = "SettingsSections" };
        var body = Stack(16);
        page.Children.Clear();
        Add(Columns("*,Auto", Label("Settings", 26), search), tabs, body);

        var sections = new (string Id, string Title, string Keywords, Func<Control> View)[]
        {
            ("Appearance", "Appearance", "theme system dark light colors accent logo selection", AppearanceSettings),
            ("Sources", "Package sources", "remote local feeds group registry folder cache disk storage", SourceSettings),
            ("Integrations","Integrations","gitlab sign in projects groups repositories token OAuth permissions",GitLabSettings),
            ("Shortcuts", "Keyboard shortcuts", "commands keys palette", ShortcutSettings),
            ("About", "About", "version credits attribution icon logo license licence", AboutSettings)
        };

        void Filter()
        {
            var query = search.Text?.Trim() ?? "";
            var matches = sections.Where(s => (s.Title + " " + s.Keywords).Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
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
                    Content = Row(Glyph(section.Id switch
                    {
                        "Sources" => Globe,
                        "About" => "M10,1 A9,9 0 1 1 9.99,1 M10,9 V15 M10,5 V6",
                        "Integrations" => "M6,2 V7 M14,2 V7 M3,7 H17 M5,7 V11 A5,5 0 0 0 15,11 V7 M10,16 V19",
                        "Shortcuts" => "M1,4 H19 V16 H1 Z M5,12 H15 M4,8 H6 M9,8 H11 M14,8 H16",
                        _ => "M10,2 A8,8 0 1 1 9.99,2 M10,2 V18 M10,6 H16 M10,10 H18 M10,14 H16"
                    }), new TextBlock { Text = section.Title }),
                    Classes = { "tab" }
                };
                AutomationProperties.SetName(tab, section.Title);
                tab.IsCheckedChanged += (_, _) =>
                {
                    if (tab.IsChecked != true) return;
                    selected = section.Id;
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
        var icon = new Image { Name = "AboutIcon", Source = appIcon, Width = 76, Height = 76 };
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
            Card(Stack(10, Label("App icon", 17),
                Label("Adapted from the NuGet logo by the NuGet team. The white symbol was incorporated into a blue folder."),
                Row(source, license))),
            Label("NuGet Desktop is an independent project. Neither Microsoft nor the NuGet team is affiliated with or endorses it.", 13, "Muted"));
    }

    Control AppearanceSettings()
    {
        var grid = new UniformGrid { Name = "ThemeChoices", Columns = 3, Margin = new(-6) };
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
                Content = Stack(6, ThemePreview(Themes.Resolve(id, state.Accent)), new TextBlock { Text = name, Margin = new(4, 0, 0, 2) }),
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
        return Stack(16, Card(Stack(12, Label("Theme", 17), grid)), accents);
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
        panel.Children.Add(Card(Columns("*,Auto", Stack(4, Label("Remote README images", 17),
            Label("Load images from public HTTPS sites. These sites can see your IP address.", 13, "Muted")), images)));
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
        panel.Children.Add(Card(Stack(12, Columns("*,Auto", Stack(4, Label("Package cache", 17), cacheMessage), cacheToggle),
            Columns("*,Auto", Stack(4, Label("Cache other remote packages", 15),
                Label("Store opened packages, including private ones, unencrypted on this device for reuse for one hour. Feed access is checked first.", 13, "Muted")), otherFeeds),
            Button("Clear cache", async () => await ClearCache()))));
        var group = Switch("GroupSources", state.GroupSources, value => state.GroupSources = value);
        panel.Children.Add(Card(Columns("*,Auto", Stack(4, Label("Group sources", 17),
            Label("Separate local folders and remote feeds in the sidebar.", 13, "Muted")), group)));
        var list = Stack(0);
        list.Children.Add(Columns("*,Auto", Label("Package sources", 17),
            ActionButton("Add source", "M2,10 H18 M10,2 V18", () => Edit(null), true)));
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
            var actions = Row(ActionButton("Test", Connection, () => Test(current)), ActionButton("Edit", Pencil, () => Edit(current)), toggle);
            actions.VerticalAlignment = VerticalAlignment.Center;
            list.Children.Add(SettingRow(Columns("30,*,Auto", FeedIcon(feed), details, actions)));
        }
        panel.Children.Add(Card(list));
        return panel;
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

    static Control ShortcutSettings()
    {
        var rows = Stack(0, Label("Keyboard shortcuts", 17));
        foreach (var (keys, action) in new[] { (OperatingSystem.IsMacOS() ? "⌘ K" : "Ctrl K", "Search packages and commands"),
            (OperatingSystem.IsMacOS() ? "⌘ F" : "Ctrl F", "Focus package search"), (">", "Filter commands"), ("↑ ↓", "Navigate results"), ("Enter", "Select result"),
            ("Esc", "Clear search or dismiss the palette"), ("Esc", "Cancel the current operation") })
        {
            var caps = Row();
            foreach (var key in keys.Split(' '))
                caps.Children.Add(new Border
                {
                    Background = Brush("Raised"),
                    BorderBrush = Brush("Line"),
                    BorderThickness = new(1),
                    CornerRadius = new(4),
                    Padding = new(8, 3),
                    Child = Label(key, 13)
                });
            rows.Children.Add(SettingRow(Columns("*,Auto", Label(action), caps)));
        }
        return Card(rows);
    }

    void Edit(Feed? old, bool manage = false)
    {
        Start(old == null ? "Add source" : "Edit source", "Settings");
        var name = new TextBox { Name = "SourceName", Text = old?.Name, PlaceholderText = "Source name" };
        var address = new TextBox { Name = "SourceAddress", Text = old?.Address, PlaceholderText = "HTTPS v2 feed, v3 index or absolute folder path" };
        var user = new TextBox { Name = "FeedUser", PlaceholderText = "Username" };
        var password = new TextBox { Name = "FeedSecret", PasswordChar = '•' };
        var remember = new CheckBox { Name = "RememberFeed", Content = "Remember in " + CredentialVault.Name };
        var hint = Label("", 13, "Muted");
        var fields = Stack(8);
        var change = Button("Manage access", null);
        change.Name = "ManageAccess";
        var auth = Card(Stack(10, Columns("*,Auto", Label("Authentication", 17), change), hint, fields));
        string Url() => address.Text?.Trim() ?? "";
        FeedAuth selection = FeedAuth.Automatic;
        bool replacing = false;
        bool forget = false;
        void Render()
        {
            fields.Children.Clear();
            password.Text = "";
            var current = new Feed("", Url()) { Authentication = selection };
            var server = GitLabRegistry.Server(current);
            var account = server == null ? null : accounts.GetValueOrDefault(server);
            hint.Text = forget ? "Saved login will be removed when you save. " + AuthSource(current) : AuthSource(current);
            change.Content = manage ? "Done" : "Manage access";
            change.IsVisible = !replacing;
            if (replacing)
            {
                hint.Text = "Use the username and password or personal access token required by this feed.";
                user.Text = sessions.GetValueOrDefault(Url())?.User ?? "";
                password.PlaceholderText = "Password or personal access token";
                remember.IsChecked = true;
                fields.Children.Add(user); fields.Children.Add(password); fields.Children.Add(remember);
                fields.Children.Add(Button("Cancel change", () => { replacing = false; Render(); }));
                return;
            }
            if (server != null && account == null)
            {
                fields.Children.Add(ActionButton("Connect GitLab", Globe, () =>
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
            if (account != null && selection != FeedAuth.GitLab)
                options.Children.Add(Button("Use GitLab @" + account.User, () => Select(FeedAuth.GitLab)));
            if (state.CredentialsFor(current) != null && selection != FeedAuth.Config)
                options.Children.Add(Button("Use NuGet.Config", () => Select(FeedAuth.Config)));
            if (selection != FeedAuth.Anonymous) options.Children.Add(Button("Use anonymously", () => Select(FeedAuth.Anonymous)));
            fields.Children.Add(options);
            if (account != null) fields.Children.Add(Button("Manage GitLab account", () => OpenSettings("Integrations")));
            fields.Children.Add(Label("Automatic access uses a connected GitLab account, then matching NuGet.Config credentials, then anonymous access. Changes apply when you save. Publishing keys are separate.", 12, "Muted"));
        }
        change.Click += (_, _) => { manage = !manage; Render(); };
        void UpdateFields()
        {
            var url = Url();
            auth.IsVisible = !Path.IsPathFullyQualified(url);
            replacing = forget = false;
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
                feed = feed with { Authentication = mode };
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
                    if (old.Authentication is (FeedAuth.Basic or FeedAuth.Token) && old.RememberLogin != false && !await Task.Run(() => vault.Forget("feed", old.Address))) throw new InvalidOperationException("Could not remove the saved feed credential.");
                    remembered.Remove(old.Address);
                }
                bool failed = false;
                if (login != null && replacing && remember.IsChecked == true)
                {
                    if (await Task.Run(() => vault.Store("feed", feed.Address, login))) remembered.Add(feed.Address);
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
        Add(Card(Stack(8, Label("Source name", 14), name, Label("Service index or local folder", 14), address)),
            auth, Columns("*,Auto", ActionButton("Test connection", Connection, () => Apply(false)), actions));
        name.Focus();
    }
}
