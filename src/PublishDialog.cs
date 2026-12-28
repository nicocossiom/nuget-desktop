using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.VisualTree;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace NuGetDesktop;

public sealed partial class Shell
{
    internal static bool CrossOrigin(string source, string destination) =>
        !new Uri(source).GetLeftPart(UriPartial.Authority).Equals(
            new Uri(destination).GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase);

    readonly Border publishLayer = new()
    {
        Name = "PublishDialog", IsVisible = false, Padding = new(24),
        Background = new SolidColorBrush(Color.FromArgb(155, 0, 0, 0))
    };
    Action? dismissPublish;
    Action<string[]>? publishDrop;

    internal static Uri? RegistryLink(Feed feed, string path) =>
        RepositoryLink(feed, path) is { } repo ? new Uri(repo, "-/packages") : null;

    internal static Uri? RepositoryLink(Feed feed, string path)
    {
        if (GitLabRegistry.Server(feed) is not { } server || feed.GitLabGroup) return null;
        var parts = path.Split('/');
        if (parts.Length < 2 || parts.Any(x => x is "" or "." or "..")) return null;
        return new Uri(server, "/" + string.Join("/", parts.Select(Uri.EscapeDataString)) + "/");
    }

    static Control PackageGlyph(bool symbols, string color)
    {
        if (symbols)
            return Glyph("M6,5 L1,10 6,15 M14,5 L19,10 14,15 M12,2 L8,18", color, 19);
        return NuGetMark(color, 18);
    }

    static Border UploadBadge(string text)
    {
        var chip = Chip(text);
        if (text is "Package" or "Symbols" or "New package")
        {
            var icon = text == "New package" ? Glyph("M10,3 V17 M3,10 H17", "Ink", 13) :
                new Viewbox { Width = 13, Height = 13, Child = PackageGlyph(text == "Symbols", "Ink") };
            chip.Child = Row(icon, Label(text, 12));
        }
        return chip;
    }

    internal static Flyout RegistryMenu(Button anchor, IReadOnlyList<Feed> items, Func<Feed, Control> icon,
        Func<Feed?> current, Action<Feed> choose)
    {
        var find = new TextBox { Name = "GitLabRegistrySearch", PlaceholderText = "Filter projects by name or namespace" };
        var hint = Label("", 12, "Muted");
        var list = new ListBox { Name = "ProjectResults", BorderThickness = new(0), Background = Brushes.Transparent };
        list.ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<Feed>((feed, _) =>
        {
            if (feed == null) return null;
            var split = feed.Name.LastIndexOf('/');
            var name = Label(feed.Name[(split + 1)..], 14);
            var group = Label(feed.Name[..Math.Max(0, split)], 12, "Muted");
            name.MaxLines = group.MaxLines = 1;
            name.TextTrimming = group.TextTrimming = TextTrimming.CharacterEllipsis;
            var row = Columns("Auto,*,Auto", icon(feed), Stack(2, name, group),
                feed == current() ? Glyph("M3,10 L8,15 17,5", "Ink") : new Border());
            ToolTip.SetTip(row, feed.Name);
            return row;
        });
        var content = Stack(7, find, hint, list);
        var popup = new Flyout { Content = content, Placement = PlacementMode.BottomEdgeAlignedLeft };
        void Filter()
        {
            var query = find.Text?.Trim() ?? "";
            var matches = items.Where(f => f.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
            hint.Text = matches.Count == 0 ? "No matching projects" : $"{matches.Count} of {items.Count} projects";
            list.ItemsSource = matches;
            list.SelectedItem = matches.FirstOrDefault(f => f == current()) ?? matches.FirstOrDefault();
            if (list.SelectedIndex >= 0) list.ScrollIntoView(list.SelectedIndex);
        }
        void Select(Feed feed)
        {
            popup.Hide();
            if (feed != current()) choose(feed);
        }
        popup.Opening += (_, _) =>
        {
            content.Width = Math.Clamp(anchor.Bounds.Width - 36, 280, 660);
            list.MaxHeight = Math.Clamp((TopLevel.GetTopLevel(anchor)?.Bounds.Height ?? 800) * .48, 180, 420);
            find.Text = "";
            Filter();
        };
        popup.Opened += (_, _) => find.Focus();
        find.TextChanged += (_, _) => Filter();
        list.Tapped += (_, e) =>
        {
            if (e.Source is Control source && source.GetSelfAndVisualAncestors().OfType<ListBoxItem>().FirstOrDefault() is ListBoxItem { DataContext: Feed feed })
                Select(feed);
        };
        content.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape) popup.Hide();
            else if (e.Key == Key.Enter && list.SelectedItem is Feed selected) Select(selected);
            else if (e.Key is Key.Down or Key.Up && list.ItemCount > 0)
            {
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, list.ItemCount - 1);
                list.ScrollIntoView(list.SelectedIndex);
            }
            else return;
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        return popup;
    }

    sealed class UploadItem(Archive archive)
    {
        public readonly Archive Package = archive;
        public string? Endpoint, Message;
        public bool Done;
        public ContentControl Preview = new();
        public Catalog.VersionReview? Version;
    }

    void ShowPublish(Feed initial, string[]? paths = null)
    {
        if (publishLayer.IsVisible) return;
        var shell = ((Grid)Content!).Children[0];
        var feeds = state.Sources.Where(f => f.Enabled).ToList();
        if (!feeds.Contains(initial)) feeds.Add(initial);
        var picker = new ComboBox { Name = "Destination", ItemsSource = feeds, PlaceholderText = "Choose a feed", HorizontalAlignment = HorizontalAlignment.Stretch };
        var address = Label("", 13, "Muted");
        address.Name = "PublishAddress";
        var key = new TextBox { Name = "PublishApiKey", PasswordChar = '•', PlaceholderText = "Optional API key for this upload", IsVisible = false };
        Flyout? projectPopup = null;
        var projects = Stack(8);
        var gitLabLogo = GitLabMark();
        gitLabLogo.IsVisible = false;
        gitLabLogo.Name = "GitLabDestination";
        var avatarUrls = new Dictionary<Feed, Uri>();
        var avatarCache = new Dictionary<Uri, Task<Avalonia.Media.Imaging.Bitmap?>>();
        CancellationTokenSource? previewCheck = null;
        var queue = new List<UploadItem>();
        var previews = Stack(8);
        var extra = new Dictionary<Feed,(CheckBox Check, TextBox Key)>();
        var destinations = Stack(5);
        var more = new Expander { Header = L("Additional destinations"), Content = destinations,
            HorizontalAlignment = HorizontalAlignment.Stretch };
        var batches = new List<(Feed Destination, List<UploadItem> Items, TextBox Key)>();
        var report = Stack(4);
        var note = Label("", 13);
        note.Margin = new Thickness(0, 0, 12, 0);
        note.Name = "PublishStatus";
        var progress = new ProgressBar { Height = 3, IsIndeterminate = true, IsVisible = false };
        var actions = Stack(6);
        var buttons = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
        var inputs = Stack(10);
        var scroller = new ScrollViewer { Content = inputs };

        var life = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        var ct = life.Token;
        CancellationTokenSource? discovery = null;
        Feed? target = null;
        Uri? registry = null;
        bool working = false, finished = false;

        var cancel = Button("Cancel", Close);
        cancel.Name = "ClosePublish";
        var consent = new CheckBox { Name = "AcceptVersionWarning", Content = L("Publish despite version warnings"), IsVisible = false };
        var review = ActionButton("Review", SearchIcon, null);
        review.Name = "ReviewDestination";
        var publish = ActionButton("Publish package", Upload, null, true);
        publish.Name = "ConfirmPublish";
        var publishText = "Publish package";
        var results = Stack(6);
        actions.Children.Add(Row(review, publish));
        int revision = 0, approved = -1;
        bool Ready() => !working && !finished && target != null && queue.Count > 0;
        bool CanPublish() => Ready() && approved == revision && (!consent.IsVisible || consent.IsChecked == true);
        void UpdateActions()
        {
            review.IsEnabled = Ready() && approved != revision;
            publish.IsEnabled = CanPublish();
            var reviewColor = review.IsEnabled ? "Ink" : "Muted";
            var publishColor = publish.IsEnabled ? "OnAccent" : "Muted";
            review.Content = Row(Glyph(SearchIcon, reviewColor), Label(L("Review"), 14, reviewColor));
            publish.Content = Row(Glyph(Upload, publishColor), Label(publishText, 14, publishColor));
        }
        review.Click += (_, _) => Review();
        publish.Click += (_, _) => { if (CanPublish() && target != null) Send(target); };
        consent.IsCheckedChanged += (_, _) => UpdateActions();
        key.TextChanging += (_, _) =>
        {
            if (!finished && !ct.IsCancellationRequested && (working || approved == revision || queue.Any(i => i.Message != null)))
                Reset();
        };

        void Close()
        {
            if (working) return;
            projectPopup?.Hide();
            life.Cancel();
            previewCheck?.Dispose();
            discovery?.Dispose();
            key.Text = "";
            foreach (var fields in extra.Values) fields.Key.Text = "";
            publishLayer.Child = null;
            publishLayer.IsVisible = false;
            shell.IsEnabled = true;
            dismissPublish = null;
            publishDrop = null;
            life.Dispose();
        }
        void Busy(bool on, string message)
        {
            working = progress.IsVisible = on;
            inputs.IsEnabled = actions.IsEnabled = cancel.IsEnabled = !on;
            note.Text = message;
            UpdateActions();
        }
        void Reset(bool preview = true)
        {
            batches.Clear(); report.Children.Clear();
            previewCheck?.Cancel();
            previewCheck?.Dispose();
            previewCheck = null;
            foreach (var item in queue) { item.Endpoint = item.Message = null; item.Version = null; }
            note.Text = "";
            revision++;
            consent.IsVisible = false;
            consent.IsChecked = false;
            var packages = queue.Count(i => !i.Package.Symbols);
            var symbols = queue.Count - packages;
            var label = packages == 0 && symbols > 0 ? "Publish symbols" :
                packages > 1 ? "Publish packages" : "Publish package";
            label = L(label);
            if (packages > 0 && symbols > 0) label += spanish ? " y símbolos" : " and symbols";
            if (queue.Count > 1) label += $" ({queue.Count})";
            publishText = label;
            Avalonia.Automation.AutomationProperties.SetName(publish, label);
            UpdateActions();
            Draw();
            if (preview && target is { } feed && queue.Count > 0)
            {
                previewCheck = CancellationTokenSource.CreateLinkedTokenSource(ct);
                CheckPreviews(feed, previewCheck.Token);
            }
        }

        async void CheckPreviews(Feed feed, CancellationToken token)
        {
            try
            {
                await Task.Delay(180, token);
                var catalog = await Client(feed, token, fresh: true);
                foreach (var item in queue.Where(i => !i.Package.Symbols).ToArray())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        Catalog.VersionReview? comparison = null;
                        var exists = await Task.Run(() => catalog.Exists(item.Package.Identity, token, v => comparison = v), token);
                        if (token.IsCancellationRequested) return;
                        item.Preview.Content = UploadBadge(exists ? "Version already exists" : comparison?.Description ?? "Review required");
                    }
                    catch (Exception) when (!token.IsCancellationRequested) { item.Preview.Content = Chip("Review required"); }
                }
            }
            catch (Exception)
            {
                if (!token.IsCancellationRequested)
                    foreach (var item in queue) item.Preview.Content = null;
            }
        }
        async void Pick()
        {
            try
            {
                var files = await StorageProvider.OpenFilePickerAsync(new()
                {
                    Title = "Add packages and symbols",
                    AllowMultiple = true,
                    FileTypeFilter = [new("NuGet packages and symbols") { Patterns = ["*.nupkg", "*.snupkg"] }]
                });
                if (!ct.IsCancellationRequested && files.Count > 0) AddFiles(files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray());
            }
            catch { note.Text = "Could not open the file picker. Drop files here instead."; }
        }
        async void AddFiles(string[] files)
        {
            if (working || finished) return;
            Busy(true, "Reading packages…");
            var failures = new List<string>();
            foreach (var path in files.Distinct())
            {
                try
                {
                    var remaining = 256L * 1024 * 1024 - queue.Sum(i => (long)i.Package.Capacity);
                    if (new FileInfo(path).Length > remaining)
                        throw new InvalidDataException("This batch exceeds 256 MiB. Publish in smaller batches.");
                    var package = await Task.Run(() => Archive.Load(path, ct), ct);
                    if (package.Capacity > remaining)
                        throw new InvalidDataException("The file changed. Review the batch size.");
                    if (queue.Any(i => i.Package.Symbols == package.Symbols && i.Package.Identity.Equals(package.Identity)))
                        failures.Add(Path.GetFileName(path) + " is already selected.");
                    else queue.Add(new(package));
                }
                catch (Exception ex) { failures.Add(Path.GetFileName(path) + " · " + Error(ex)); }
            }
            queue.Sort((a,b) =>
            {
                var kind = a.Package.Symbols.CompareTo(b.Package.Symbols);
                if (kind != 0) return kind;
                var name = StringComparer.OrdinalIgnoreCase.Compare(a.Package.Identity.Id, b.Package.Identity.Id);
                return name != 0 ? name : a.Package.Identity.Version.CompareTo(b.Package.Identity.Version);
            });
            Reset();
            Busy(false, string.Join("\n", failures));
        }
        void Draw()
        {
            previews.Children.Clear();
            foreach (var item in queue)
            {
                var package = item.Package;
                var id = package.Identity;
                var title = Label(id.Id, 16);
                title.FontWeight = FontWeight.SemiBold;
                var caption = Label(package.Manifest.GetDescription(), 13, "Muted");
                caption.MaxLines = 2;
                caption.TextTrimming = TextTrimming.CharacterEllipsis;
                var facts = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
                facts.Children.Add(Chip(id.Version.ToNormalizedString()));
                facts.Children.Add(UploadBadge(package.Symbols ? "Symbols" : "Package"));
                if (!finished && !package.Symbols)
                {
                    item.Preview = new ContentControl { Name = "PackageVersionPreview" };
                    if (item.Version is { Latest: null, Unknown: false }) item.Preview.Content = UploadBadge("New package");
                    else if (item.Version == null && item.Message == null && target != null) item.Preview.Content = Label("Checking version…", 12, "Muted");
                    facts.Children.Add(item.Preview);
                }
                var author = package.Manifest.GetAuthors();
                facts.Children.Add(Label($"{package.Length / 1024d:N1} KB" + (string.IsNullOrWhiteSpace(author) ? "" : "  ·  " + author), 13, "Muted"));
                var data = Stack(5, title, facts, caption);
                data.Margin = new(12, 0);
                var tools = Stack(6);
                if (!finished)
                {
                    var remove = Button("Remove from publish", () => { queue.Remove(item); Reset(); });
                    remove.Name = "RemovePackage";
                    tools.Children.Add(remove);
                }
                if (!finished && item.Version is { } version && (version.Latest != null || version.Unknown))
                    data.Children.Add(Label(version.Description, 14, version.Older || version.Unknown ? "Fail" : "Ink"));
                if (!finished && StandaloneSymbols(item) && item.Message == null)
                    data.Children.Add(Label(item.Endpoint == null ? "Review will check for a matching package version." : "Matching package version found at destination.", 13, "Muted"));
                if (item.Message != null) data.Children.Add(Label(item.Message, 13, item.Done ? "Ink" : "Fail"));
                else if (item.Endpoint != null) data.Children.Add(Label(item.Endpoint, 12, "Muted"));
                if (item.Done && !package.Symbols && target is { } feed)
                    tools.Children.Add(Button("View package", () =>
                    {
                        Close();
                        Details(feed, id.Id, id.Version.ToNormalizedString(), feed.Name, () => Browse(feed));
                    }));
                var contents = new ListBox { Name = "UploadFiles", ItemsSource = package.Files, MaxHeight = 150, BorderThickness = new(0) };
                contents.Bind(BackgroundProperty, contents.GetResourceObservable("Panel"));
                contents.Bind(ForegroundProperty, contents.GetResourceObservable("Ink"));
                var files = new Expander { Header = $"Files ({package.Files.Length})", HorizontalAlignment = HorizontalAlignment.Stretch,
                    Content = contents };
                previews.Children.Add(Card(Stack(8, Columns("Auto,*,Auto", PackageGlyph(package.Symbols, "Accent"), data, tools), files)));
            }
        }

        async Task<Avalonia.Media.Imaging.Bitmap?> LoadAvatar(Uri server, Uri uri)
        {
            await iconSlots.WaitAsync();
            try
            {
                ct.ThrowIfCancellationRequested();
                return await FetchIcon(uri, await ApiToken(server, ct), ct);
            }
            catch { return null; }
            finally { iconSlots.Release(); }
        }

        Control ProjectIcon(Uri server, Feed project, string path)
        {
            var name = path.Split('/').Last();
            var initial = Label(name.Length == 0 ? "?" : name[..1].ToUpperInvariant(), 16);
            initial.HorizontalAlignment = HorizontalAlignment.Center;
            initial.VerticalAlignment = VerticalAlignment.Center;
            var icon = new Border { Width = 34, Height = 34, Background = Brush("AccentSoft"),
                CornerRadius = new(7), ClipToBounds = true, Child = initial, Margin = new(0, 0, 10, 0) };
            if (state.LoadRemoteImages && avatarUrls.TryGetValue(project, out var uri))
            {
                if (!avatarCache.TryGetValue(uri, out var task)) avatarCache[uri] = task = LoadAvatar(server, uri);
                _ = ShowIcon(icon, task);
            }
            return icon;
        }

        Control ProjectCard(Uri server, Feed project, string path, string role, Button? selector = null)
        {
            var links = Row();
            if (RepositoryLink(project, path) is { } repo)
            {
                var open = ActionButton("Open repo", "M11,2 H18 V9 M18,2 L8,12 M8,4 H3 V17 H16 V12", async () =>
                {
                    try
                    {
                        if (!await Launcher.LaunchUriAsync(repo)) note.Text = "Could not open the repository in a browser.";
                    }
                    catch { note.Text = "Could not open the repository in a browser."; }
                });
                ToolTip.SetTip(open, repo.AbsoluteUri);
                links.Children.Add(open);
            }
            var details = Stack(4, Label(path, 16), Label(role + " · GitLab verifies write access on upload.", 13, "Muted"));
            details.Margin = new(0, 0, 10, 0);
            if (selector == null) return Card(Columns("Auto,*,Auto", ProjectIcon(server, project, path), details, links));
            selector.Content = Columns("Auto,*,Auto", ProjectIcon(server, project, path), details, Glyph("M4,7 L10,13 16,7"));
            links.Margin = new(10, 0, 0, 0);
            links.VerticalAlignment = VerticalAlignment.Center;
            return links;
        }

        async void SelectFeed()
        {
            projectPopup?.Hide();
            projectPopup = null;
            discovery?.Cancel();
            discovery?.Dispose();
            discovery = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var token = discovery.Token;
            projects.Children.Clear();
            target = null;
            registry = null;
            key.Text = "";
            Reset();
            if (picker.SelectedItem is not Feed feed) return;
            address.Text = feed.Address;
            foreach (var (candidate, fields) in extra)
            {
                fields.Check.IsChecked = false;
                fields.Check.IsVisible = candidate.Address != feed.Address;
                fields.Key.Text = "";
            }
            more.IsVisible = extra.Values.Any(x => x.Check.IsVisible);
            key.IsVisible = !feed.Local && !feed.GitLabGroup && feed.Authentication != FeedAuth.GitHub;
            if (feed.Authentication == FeedAuth.GitHub)
                projects.Children.Add(Row(GitHubMark(), Label($"GitHub Packages · @{feed.GitHubUser}")));
            var server = GitLabRegistry.Server(feed);
            gitLabLogo.IsVisible = server != null;
            if (!feed.GitLabGroup || server == null)
            {
                target = feed;
                Reset();
                if (server != null && accounts.ContainsKey(server))
                {
                    try
                    {
                        var project = await GitLabRegistry.Get(GitLabRegistry.Http, server, "projects/" + new Uri(feed.Address).Segments[4].TrimEnd('/'), await ApiToken(server, token), token);
                        token.ThrowIfCancellationRequested();
                        var path = project.GetProperty("path_with_namespace").GetString()!;
                        registry = RegistryLink(feed, path);
                        if (GitLabRegistry.Avatar(server, project) is { } avatar) avatarUrls[feed] = avatar;
                        projects.Children.Add(ProjectCard(server, feed, path, GitLabRegistry.Access(project)));
                    }
                    catch { /* Optional link. Publishing also works with NuGet.Config alone. */ }
                }
                return;
            }
            if (!accounts.ContainsKey(server))
            {
                projects.Children.Add(GitLabSettings(server, SelectFeed));
                return;
            }
            var selector = Button("", null);
            selector.Name = "ProjectRegistry";
            selector.HorizontalAlignment = selector.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            selector.IsEnabled = false;
            void Prompt(string text) => selector.Content = Columns("*,Auto", Label(text), Glyph("M4,7 L10,13 16,7"));
            Prompt("Loading project registries…");
            var hint = Label("", 13, "Fail");
            hint.IsVisible = false;
            var loading = new ProgressBar { Height = 2, IsIndeterminate = true };
            var repoLink = new Border();
            var field = Columns("*,Auto", selector, repoLink);
            projects.Children.Add(Stack(7, Label(L("Project registry"), 15), field, loading, hint));
            try
            {
                var all = await GitLabRegistry.Discover(GitLabRegistry.Http, server, await ApiToken(server, token), feed, false, "", token, avatar: (project, uri) => avatarUrls[project] = uri);
                token.ThrowIfCancellationRequested();
                loading.IsVisible = false;
                selector.IsEnabled = all.Count > 0;
                void Choose() => Prompt(all.Count == 0 ? "No project registries available" : $"Choose a project ({all.Count})");
                Choose();
                selector.Flyout = projectPopup = RegistryMenu(selector, all, f => ProjectIcon(server, f, f.Name), () => target, async choice =>
                {
                    if (token.IsCancellationRequested || working || finished) return;
                    target = null;
                    registry = null;
                    address.Text = feed.Address;
                    Reset();
                    repoLink.Child = null;
                    selector.IsEnabled = hint.IsVisible = false;
                    loading.IsVisible = true;
                    Prompt($"Checking access to {choice.Name}…");
                    try
                    {
                        var path = "projects/" + new Uri(choice.Address).Segments[4].TrimEnd('/');
                        var project = await GitLabRegistry.Get(GitLabRegistry.Http, server, path, await ApiToken(server, token), token);
                        token.ThrowIfCancellationRequested();
                        if (GitLabRegistry.Disabled(project)) { Choose(); hint.Text = "Package registry disabled."; hint.IsVisible = true; return; }
                        repoLink.Child = ProjectCard(server, choice, choice.Name, GitLabRegistry.Access(project), selector);
                        target = choice;
                        registry = RegistryLink(choice, choice.Name);
                        address.Text = choice.Address;
                        Reset();
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        Choose();
                        hint.Text = Error(ex);
                        hint.IsVisible = true;
                    }
                    catch (Exception) when (token.IsCancellationRequested) { }
                    finally { selector.IsEnabled = true; loading.IsVisible = false; }
                });
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                loading.IsVisible = false;
                field.IsVisible = false;
                hint.IsVisible = true;
                hint.Text = Error(ex);
                projects.Children.Add(Button("Retry", SelectFeed));
            }
            catch (Exception) when (token.IsCancellationRequested) { }
        }

        bool StandaloneSymbols(UploadItem item) => item.Package.Symbols &&
            !queue.Any(other => !other.Package.Symbols && other.Package.Identity.Equals(item.Package.Identity));

        async Task CheckSymbols(Catalog catalog, UploadItem item)
        {
            if (StandaloneSymbols(item) && !await catalog.Exists(item.Package.Identity, ct))
                throw new InvalidOperationException("No matching package version at this destination. Add the matching .nupkg before publishing symbols.");
        }

        async void Review()
        {
            if (working || finished || approved == revision) return;
            if (target is not { } feed) { note.Text = "Choose a feed and, for GitLab groups, a project."; return; }
            if (queue.Count == 0) { note.Text = "Add at least one package or symbol file."; return; }
            Reset(preview: false);
            var reviewing = revision;
            Busy(true, "Checking packages and upload destinations…");
            try
            {
                batches.Add((feed,queue,key));
                foreach (var (destination, fields) in extra)
                    if (fields.Check.IsChecked == true)
                        batches.Add((destination,queue.Select(x => new UploadItem(x.Package)).ToList(),fields.Key));
                if (batches.Select(b => b.Destination.Address).Distinct().Count() != batches.Count)
                    throw new InvalidOperationException("Remove the duplicate destination.");
                var selection = queue.Select(x => x.Package).ToArray();
                foreach (var package in selection)
                {
                    var symbols = selection.FirstOrDefault(x => x.Symbols && x.Identity.Equals(package.Identity));
                    var checks = await Task.Run(() => PackageHealth.Analyze(package,symbols,ct),ct);
                    if (reviewing != revision || ct.IsCancellationRequested) return;
                    var warningsCount = checks.Count(c => c.Passed == false);
                    var findings = HealthPanel(checks);
                    report.Children.Add(new Expander { Header = $"{package.FileName} · {L("Package health")} · {warningsCount} {L("warnings")}",
                        Content = findings, HorizontalAlignment = HorizontalAlignment.Stretch });
                }
                foreach (var (destination, items, _) in batches)
                {
                if (destination.Authentication == FeedAuth.GitHub && github.TryGetValue(destination.GitHubUser ?? "", out var gh) && !gh.Profile.Write)
                    throw new InvalidOperationException("This GitHub account is read-only. Reconnect with write:packages.");
                var catalog = await Client(destination, ct, fresh: true);
                foreach (var item in items)
                {
                    item.Message = item.Endpoint = null;
                    try
                    {
                        await CheckSymbols(catalog, item);
                        item.Endpoint = await Task.Run(() => catalog.CheckDestination(item.Package, ct, v => item.Version = v), ct);
                        var warnings = await PublishWarnings(item.Package, catalog, items.Select(x => x.Package), ct);
                        if (warnings.Count > 0) report.Children.Add(Label($"{destination.Name} · {item.Package.Identity.Id} · {string.Join(" · ",warnings)}",13,"Busy"));
                    }
                    catch (Exception ex) { item.Endpoint = null; item.Message = Error(ex); }
                }
                if (destination != feed)
                    foreach (var x in items)
                        report.Children.Add(Label($"{destination.Name} · {x.Package.FileName} · {x.Message ?? x.Version?.Description}\n{x.Endpoint}",13,x.Message == null ? "Ink" : "Fail"));
                }
                Draw();
                if (batches.Any(b => b.Items.Any(i => i.Endpoint == null)))
                {
                    Busy(false, "Resolve the issues below or remove the affected files.");
                    return;
                }
                if (revision != reviewing || feed != target)
                {
                    Busy(false, "Selection changed. Review again.");
                    return;
                }
                approved = reviewing;
                var otherHosts = batches.Where(b => !b.Destination.Local)
                    .SelectMany(b => b.Items.Where(i => CrossOrigin(b.Destination.Address, i.Endpoint!))
                        .Select(i => new Uri(i.Endpoint!).Authority)).Distinct().ToArray();
                var versionWarning = batches.SelectMany(b => b.Items).Any(i => i.Version is { Older: true } or { Unknown: true });
                consent.Content = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                    Text = otherHosts.Length == 0 ? L("Publish despite version warnings") :
                        (versionWarning ? L("Accept version warnings and ") : "") +
                        L("Send files and any supplied API key to a different host — ") + string.Join(", ", otherHosts) };
                consent.IsVisible = versionWarning || otherHosts.Length > 0;
                scroller.ScrollToHome();
                Busy(false, consent.IsVisible ? L("Review the warnings before publishing.") : $"Reviewed for {string.Join(", ", batches.Select(b => b.Destination.Name))}.");
            }
            catch (Exception ex) { Busy(false, Error(ex)); }
        }
        async void Send(Feed feed)
        {
            if (!CanPublish() || target != feed || queue.Any(i => i.Endpoint == null)) return;
            finished = true;
            consent.IsVisible = false;
            more.IsVisible = false;
            report.Children.Clear();
            int current = 0, count = 0, total = batches.Sum(b => b.Items.Count);
            void PreventClose(object? sender, WindowClosingEventArgs args)
            {
                args.Cancel = true;
                note.Text = "Publishing is in progress. Wait for the upload result before closing.";
            }
#if !BROWSER
            Closing += PreventClose;
#endif
            Busy(true, "Publishing…");
            picker.IsEnabled = projects.IsEnabled = false;
            buttons.IsVisible = key.IsVisible = false;
            foreach (var (destination, items, credential) in batches)
            {
            var secret = credential.Text ?? "";
            credential.Text = "";
            foreach (var item in items)
            {
                note.Text = $"{destination.Name} · Publishing {++current} of {total} · {item.Package.FileName}";
                if (item.Package.Symbols && items.Any(i => !i.Package.Symbols && !i.Done && i.Package.Identity.Equals(item.Package.Identity)))
                    item.Message = "Skipped because the matching package failed.";
                else
                {
                    try
                    {
                        var client = await Client(destination, ct, fresh: true);
                        await CheckSymbols(client, item);
                        await client.Publish(item.Package, item.Endpoint!, secret, ct, item.Version);
                        item.Done = true;
                        count++;
                        item.Message = "Published";
                    }
                    catch (Exception ex) { item.Message = Error(ex); }
                }
                state.Publications.Insert(0, $"{DateTimeOffset.Now:g} · {destination.Name} · {item.Package.FileName} · {(item.Done ? "Published" : "Failed")}");
                state.Publications = state.Publications.Take(200).ToList();
                Save();
                if (destination != feed) report.Children.Add(Label($"{destination.Name} · {item.Package.FileName} · {item.Message}",13,item.Done ? "Pass" : "Fail"));
            }
            }
            ResetReads();
            Draw();
#if !BROWSER
            Closing -= PreventClose;
#endif
            var outcome = $"Published {count} of {total} uploads across {batches.Count} destination(s).";
            Busy(false, outcome);
            status.Text = outcome;
            cancel.Content = "Done";
            results.Children.Clear();
            if (count > 0)
            {
                var links = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
                links.Children.Add(ActionButton("View feed", feed.Local ? Folder : Globe, () => { Close(); Browse(feed); }));
                if (registry != null) links.Children.Add(Button("GitLab registry  ↗", async () =>
                {
                    try { await Launcher.LaunchUriAsync(registry); }
                    catch { note.Text = "Could not open GitLab in the browser."; }
                }));
                results.Children.Add(links);
            }
            scroller.ScrollToHome();
        }


        const string addLabel = "Add packages and symbols…";
        var add = ActionButton(addLabel, Cube, Pick);
        add.Content = Row(PackageGlyph(false, "Ink"), Label(L(addLabel)));
        buttons.Children.Add(add);
        buttons.Children.Add(Label("or drop .nupkg and .snupkg files here", 13, "Muted"));
        inputs.Children.Add(Stack(7, Label(L("Destination"), 15), picker, address, projects, key));
        foreach (var destination in feeds.Where(f => !f.GitLabGroup))
        {
            var check = new CheckBox { Content = destination.Name, Name = "AdditionalDestination" };
            var secret = new TextBox { PlaceholderText = "Optional API key for " + destination.Name, PasswordChar = '•', IsVisible = false };
            extra[destination] = (check,secret);
            check.IsCheckedChanged += (_,_) =>
            {
                secret.IsVisible = check.IsChecked == true && !destination.Local && destination.Authentication != FeedAuth.GitHub;
                if (!secret.IsVisible) secret.Text = "";
                if (!finished) Reset();
            };
            secret.TextChanging += (_,_) => { if (!finished) Reset(); };
            destinations.Children.Add(Stack(3,check,secret));
        }
        inputs.Children.Add(more);
        inputs.Children.Add(buttons);
        inputs.Children.Add(report);
        inputs.Children.Add(previews);
        var body = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14 };
        body.Children.Add(Columns("*,Auto", Row(gitLabLogo, Label(L("Publish packages"), 22)), cancel));
        Grid.SetRow(scroller, 1);
        body.Children.Add(scroller);
        var bottom = Stack(8, progress, consent, results, Columns("*,Auto", note, actions));
        Grid.SetRow(bottom, 2);
        body.Children.Add(bottom);
        var panel = Card(body);
        panel.BorderBrush = Brush("PopupEdge");
        panel.VerticalAlignment = VerticalAlignment.Center;
        panel.MaxWidth = 740;
        panel.MaxHeight = 760;
        panel.Padding = new Thickness(22);
        publishLayer.Child = panel;
        publishLayer.IsVisible = true;
        shell.IsEnabled = false;
        dismissPublish = () => { if (projectPopup?.IsOpen == true) projectPopup.Hide(); else Close(); };
        publishDrop = AddFiles;
        picker.SelectionChanged += (_, _) => SelectFeed();
        Reset();
        picker.SelectedItem = initial;
        if (paths != null) AddFiles(paths);
        picker.Focus();
    }
}
