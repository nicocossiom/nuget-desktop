using Avalonia;
using Avalonia.Controls.Templates;
using System.Collections.ObjectModel;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace NuGetDesktop;

public sealed partial class Shell
{
    static readonly string[] Frameworks = ["Any framework", "net10.0", "net9.0", "net8.0", "net7.0", "net6.0", "net5.0", "netcoreapp3.1", "netcoreapp3.0", "netcoreapp2.2", "netcoreapp2.1", "netcoreapp2.0", "netcoreapp1.1", "netcoreapp1.0", "netstandard2.1", "netstandard2.0", "netstandard1.6", "netstandard1.5", "netstandard1.4", "netstandard1.3", "netstandard1.2", "netstandard1.1", "netstandard1.0", "net481", "net48", "net472", "net471", "net47", "net462", "net461", "net46", "net452", "net451", "net45", "net40", "net35", "net30", "net20", "net11", "net10"];
    static readonly int[] PageSizes = [10, 25, 50, 100];

    sealed record PackageQuery(Feed[]? Scope, string Text, int Offset = 0, bool Prerelease = false,
        FrameworkFilter? Framework = null, bool Exact = false, int Type = 0, int Sort = 0, bool Landing = false, Criteria? Advanced = null);

    sealed class Result(Feed feed, PackageCard metadata, string origin, PackageQuery request, Catalog catalog)
    {
        public PackageCard Meta => metadata;
        public Catalog Source => catalog;
        public DateTimeOffset? Date = metadata.Published;
        public bool CheckedDate = metadata.Published != null;
        public Button Create(Shell shell) => shell.PackageRow(feed, metadata, origin, request);
    }

    TextBox? searchInput;
    Func<PackageQuery>? currentQuery;

    void Browse(Feed? source, string query = "") =>
        ShowSearch(new PackageQuery(source == null ? null : [source], query));

    void FocusSearch()
    {
        if (searchInput == null) Browse(null);
        scroll.Offset = default;
        searchInput!.Focus();
        searchInput.SelectAll();
    }

    void ShowSearch(PackageQuery initial)
    {
        var enabled = state.Sources.Where(f => f.Enabled).ToArray();
        var feeds = initial.Scope ?? enabled;
        var source = initial.Scope is [var single] ? single : null;
        var title = source?.Name ?? (initial.Scope == null ? "All packages" : "Selected feeds");
        var destination = source;
        RememberSearch(title, initial);
        Start(title, source?.Address ?? "All packages", destination);
        page.Children.Clear();
        Button Mode(bool pages, string path, string tip)
        {
            var b = Button(tip, () => { if (state.Paginated == pages) return; state.Paginated = pages; Save(); ShowSearch(currentQuery!()); }, state.Paginated == pages);
            b.Name = pages ? "PagedMode" : "ScrollMode";
            b.Content = Glyph(path, state.Paginated == pages ? "OnAccent" : "Ink");
            b.Padding = new(10, 8);
            ToolTip.SetTip(b, tip);
            Avalonia.Automation.AutomationProperties.SetName(b, tip);
            return b;
        }
        var modes = Row(Mode(false, "M2,3 H13 M2,9 H13 M2,15 H10 M17,4 V17 M13,13 L17,17 21,13", "Infinite scroll"), Mode(true, "M1,3 H13 V17 H1 Z M16,5 H19 V15 H16 M4,7 H10 M4,11 H10", "Pages"));
        modes.Spacing = 2;
        int pageSize = state.Paginated && PageSizes.Contains(state.PageSize) ? state.PageSize : 25;
        if (state.Paginated)
        {
            var pages = (Button)modes.Children[1];
            pages.CornerRadius = new(8, 0, 0, 8);
            var menu = new MenuFlyout();
            foreach (var size in PageSizes)
            {
                var item = new MenuItem { Header = $"{size} per feed", Name = $"PageSize{size}" };
                if (size == pageSize) item.Icon = Glyph(CheckMark);
                item.Click += (_, _) =>
                {
                    if (size == pageSize) return;
                    state.PageSize = size;
                    Save();
                    ShowSearch(currentQuery!() with { Offset = 0 });
                };
                menu.Items.Add(item);
            }
            var drop = Button("Page size", null, true);
            drop.Name = "PageSize";
            drop.CornerRadius = new(0, 8, 8, 0);
            drop.Padding = new(7, 8);
            drop.Content = Row(Label(pageSize.ToString(), 13, "OnAccent"), Glyph("M5,7 L10,12 15,7", "OnAccent"));
            drop.Flyout = menu;
            ToolTip.SetTip(drop, "Packages per page per feed");
            Avalonia.Automation.AutomationProperties.SetName(drop, "Packages per page");
            modes.Children.Add(drop);
        }
        if (!OperatingSystem.IsBrowser() && destination != null)
        {
            var publish = ActionButton("Publish package", Upload, () => ShowPublish(destination));
            ToolTip.SetTip(publish, $"Choose or drop a .nupkg to review before publishing to {destination.Name}");
            Add(ResponsivePair(PageHeading(title, source), Row(modes, publish), 610));
        }
        else Add(ResponsivePair(PageHeading(title, source), modes, 360));
        if (source != null)
        {
            var address = Label(source.Address, 13, "Muted");
            if (!source.Local && state.Sources.Contains(source))
            {
                var access = Button("Manage access", () => Edit(source, true));
                access.Name = "FeedAccess";
                access.Padding = new(8, 4);
                ToolTip.SetTip(access, AuthSource(source));
                Add(Columns("*,Auto", Stack(3, address, Label(AuthSource(source), 12, "Muted")), access));
            }
            else Add(address);
            if (source.GitLabGroup) Add(Label("GitLab group feed · Choose a project when publishing.", 13, "Muted"));
        }
        else if (initial.Scope != null) Add(Label(string.Join("  ·  ", feeds.Select(f => f.Name)), 13, "Muted"));
        var search = searchInput = new TextBox
        {
            PlaceholderText = L("Search packages or Tags:\"serilog\""),
            Text = initial.Text,
            Name = "PackageSearch"
        };
        var selectedFrameworks = initial.Framework;
        var preview = new CheckBox { Name = "Prerelease", Content = L("Prerelease"), IsChecked = initial.Prerelease };
        var exact = new CheckBox { Name = "ExactId", Content = L("Exact ID"), IsChecked = initial.Exact };
        var ordered = new ObservableCollection<Result>();
        var errors = Stack(6);
        var list = new ItemsControl
        {
            Name = "PackageResults",
            ItemsSource = ordered,
            ItemsPanel = new FuncTemplate<Panel?>(() => new VirtualizingStackPanel()),
            ItemTemplate = new FuncDataTemplate<Result>((result, _) =>
                new Border { Margin = new(0, 0, 0, 9), Child = result?.Create(this) })
        };
        var count = Label("", 13, "Muted");
        var reset = Button("Reset", () => ShowSearch(new(initial.Scope, "")));
        reset.Name = "ResetFilters";
        var results = Stack(10);
        string[] types = ["", "Dependency", "DotnetTool", "Template", "MSBuildSdk", "McpServer"];
        string[] labels = ["All types", "Dependency", ".NET tool", "Template", "MSBuild SDK", "MCP server"];
        var sort = new ComboBox { Name = "SortPackages", ItemsSource = new[] { L("Relevance"), L("Downloads"), L("Recently updated") }, SelectedIndex = initial.Sort, Width = 164 };
        ToolTip.SetTip(sort, "Order loaded results. In pages mode, order the current page.");
        int type = initial.Type;
        var author = new TextBox { PlaceholderText = L("Author"), Text = initial.Advanced?.Author };
        var tag = new TextBox { PlaceholderText = L("Tag"), Text = initial.Advanced?.Tag };
        var license = new TextBox { PlaceholderText = L("License (e.g. MIT)"), Text = initial.Advanced?.License };
        var vulnerable = new CheckBox { Content = L("Vulnerable"), IsChecked = initial.Advanced?.Vulnerable == true };
        var deprecated = new CheckBox { Content = L("Deprecated"), IsChecked = initial.Advanced?.Deprecated == true };
        PackageQuery Read() => new(initial.Scope, search.Text?.Trim() ?? "", 0,
            preview.IsChecked == true, selectedFrameworks, exact.IsChecked == true, type, sort.SelectedIndex, Advanced: Criteria.Create(author.Text, tag.Text, license.Text, vulnerable.IsChecked == true, deprecated.IsChecked == true));
        currentQuery = Read;
        var scope = FeedPicker(enabled, initial.Scope, selected => ShowSearch(Read() with { Scope = selected }));
        int found = 0; var footer = Stack(4);
        Action? more = null;
        var relevance = new List<Result>();
        var exhausted = new HashSet<Feed>();
        CancellationTokenSource? dateLookup = null;
        void CancelDates() { dateLookup?.Cancel(); dateLookup = null; }
        results.DetachedFromVisualTree += (_, _) => CancelDates();
        async void ResolveDates()
        {
            CancelDates();
            if (sort.SelectedIndex != 2) return;
            using var run = dateLookup = new CancellationTokenSource();
            var token = run.Token;
            var missing = relevance.Where(x => !x.CheckedDate).ToArray();
            try
            {
                // SearchQueryService frequently omits publication dates. Resolve only on demand.
                using var slots = new SemaphoreSlim(4);
                await Task.WhenAll(missing.Select(async item =>
                {
                    await slots.WaitAsync(token);
                    try
                    {
                        var catalog = item.Source;
                        var identity = item.Meta.Identity;
                        var versions = await Task.Run(() => catalog.Versions(identity.Id, token), token);
                        if (!token.IsCancellationRequested) { item.Date = versions.FirstOrDefault(v => v.Identity.Equals(identity))?.Published; item.CheckedDate = true; }
                    }
                    catch (Exception) when (!token.IsCancellationRequested) { item.CheckedDate = true; }
                    finally { slots.Release(); }
                }));
                if (missing.Length > 0 && !token.IsCancellationRequested) Reorder();
            }
            catch (OperationCanceledException) { }
            finally { if (dateLookup == run) dateLookup = null; }
        }
        bool home = initial.Landing;
        Panel choices = home ? new WrapPanel { ItemSpacing = 14, LineSpacing = 5 } : Stack(1);
        for (int i = 0; i < types.Length; i++)
        {
            int index = i;
            var option = new RadioButton { Name = "Type" + types[i], Content = L(labels[i]), GroupName = "PackageType", IsChecked = type == i };
            option.IsCheckedChanged += (_, _) => { if (option.IsChecked == true && searchInput == search) { type = index; if (!home) Run(Read()); } };
            choices.Children.Add(option);
        }
        void Submit() => Run(Read());
        var advanced = new Expander { Header = L("Advanced"), HorizontalAlignment = HorizontalAlignment.Stretch,
            IsExpanded = initial.Advanced != null,
            Content = Stack(5, author, tag, license, vulnerable, deprecated, Button("Apply filters", () => Submit())) };
        var targets = FrameworkPicker(initial.Framework, value =>
        {
            selectedFrameworks = value;
            if (!initial.Landing && searchInput == search) Submit();
        });
        var submit = ActionButton("Search", SearchIcon, () => { ResetReads(); Submit(); }, true);
        submit.Margin = new(8, 0, 0, 0);
        var help = Button("?", null);
        help.Name = "SearchSyntax";
        help.Margin = new(8, 0, 0, 0);
        Avalonia.Automation.AutomationProperties.SetName(help, "Search fields");
        ToolTip.SetTip(help, source?.Local == true ? "Search by tag" : "Search fields supported by nuget.org");
        var examples = new MenuFlyout();
        string[] fields = source?.Local == true ? ["Tags"] : ["Tags", "PackageId", "Id", "Author", "Owner", "Title", "Description", "Summary", "Version"];
        foreach (var field in fields)
        {
            var example = new MenuItem { Header = field + (field == "Tags" ? "  ·  Tags:\"serilog\"" : "") };
            example.Click += (_, _) =>
            {
                exact.IsChecked = false;
                var term = search.Text?.Trim() ?? "";
                int colon = term.IndexOf(':');
                if (colon > 0 && fields.Contains(term[..colon], StringComparer.OrdinalIgnoreCase))
                    term = term[(colon + 1)..].Trim();
                term = term.Replace("\"", "");
                search.Text = $"{field}:\"{term}\"";
                search.Focus();
                search.SelectionStart = field.Length + 2;
                search.SelectionEnd = search.SelectionStart + term.Length;
            };
            examples.Items.Add(example);
        }
        help.Flyout = examples;
        var bar = Columns("*,Auto,Auto", search, help, submit);
        var ordering = Row(Label(L("Sort loaded by"), 13, "Muted"), sort);
        var top = ResponsivePair(count, ordering);
        if (home)
        {
            var options = new WrapPanel { ItemSpacing = 14, LineSpacing = 6 };
            foreach (var c in new Control[] { scope, preview, exact }) options.Children.Add(c);
            var center = Stack(14, bar, options, targets, Label(L("Package type"), 16), choices, advanced, Button("Browse all packages", Submit));
            center.MaxWidth = 550;
            center.HorizontalAlignment = HorizontalAlignment.Center;
            center.Margin = new(0, 40);
            Add(center);
        }
        else
        {
            var filters = Stack(8, Label(L("Feeds"), 16), scope, targets, Label(L("Package type"), 16), choices, preview, exact, advanced, reset);
            var fixedFilters = new ScrollViewer { Name = "Filters", Width = 212, Margin = new(0, 26, 16, 20), Content = filters };
            var inline = new Expander { Name = "BrowseFilters", Header = L("Filters"), HorizontalAlignment = HorizontalAlignment.Stretch };
            var body = (Grid)rail.Parent!;
            void ArrangeFilters(object? sender, SizeChangedEventArgs? args)
            {
                bool narrow = body.Bounds.Width < 600;
                inline.IsVisible = narrow;
                if (narrow && inline.Content == null)
                {
                    rail.Content = null;
                    fixedFilters.Content = null;
                    inline.Content = filters;
                }
                else if (!narrow && rail.Content != fixedFilters)
                {
                    inline.Content = null;
                    fixedFilters.Content = filters;
                    rail.Content = fixedFilters;
                }
            }
            bar.AttachedToVisualTree += (_, _) =>
            {
                body.SizeChanged += ArrangeFilters;
                ArrangeFilters(null, null);
            };
            bar.DetachedFromVisualTree += (_, _) =>
            {
                body.SizeChanged -= ArrangeFilters;
                if (rail.Content == fixedFilters) rail.Content = null;
            };
            Add(bar, inline);
        }
        if (enabled.Length == 0)
        {
            Add(Label("Enable a source in Settings or add one to start browsing."), Button("Add source", () => Edit(null)));
            return;
        }



        void Prefetch()
        {
            if (more == null || searchInput != search || scroll.Viewport.Height <= 0) return;
            var remaining = scroll.Extent.Height - scroll.Offset.Y - scroll.Viewport.Height;
            if (remaining <= scroll.Viewport.Height) more();
        }
        void OnScroll(object? sender, ScrollChangedEventArgs e)
        {
            Prefetch();
        }
        results.AttachedToVisualTree += (_, _) => scroll.ScrollChanged += OnScroll;
        results.DetachedFromVisualTree += (_, _) => scroll.ScrollChanged -= OnScroll;
        results.Children.Add(top);
        results.IsVisible = !home;
        results.Children.Add(list);
        results.Children.Add(errors);

        results.Children.Add(footer);
        // Adding to an open window attaches immediately. Register both handlers first.
        Add(results);
        void Run(PackageQuery request, bool debounce = false, bool append = false)
        {
            if (home)
            {
                void Begin()
                {
                    if (searchInput != search) return;
                    ShowSearch(request);
                    searchInput?.Focus();
                    if (searchInput != null) searchInput.CaretIndex = request.Text.Length;
                }
                if (debounce) Work("Searching", async ct => { await Task.Delay(350, ct); Begin(); });
                else Begin();
                return;
            }
            if (!append) RememberSearch(title, request, true);
            more = null;
            var before = append ? found : 0;
            var query = request.Text;
            var offset = request.Offset;
            reset.IsVisible = request.Advanced != null || query.Length > 0 || request.Prerelease || request.Framework != null || request.Exact || request.Type != 0 || request.Sort != 0;
            var origin = reset.IsVisible ? "search results" : title;
            search.PlaceholderText = request.Exact ? L("Enter the full package ID") : L("Search packages or Tags:\"serilog\"");
            if (!append) { CancelDates(); errors.Children.Clear(); exhausted.Clear(); ordered.Clear(); relevance.Clear(); count.Text = ""; found = 0; }
            footer.Children.Clear();
            bool next = false;
            long total = 0, max = 0;
            bool known = true;
            var paged = state.Paginated;
            Work("Searching", async token =>
            {
                if (request.Exact && query.Length == 0) { count.Text = "Enter a package ID."; return; }
                if (debounce) await Task.Delay(350, token);
                await Task.WhenAll(feeds.Where(f => !exhausted.Contains(f)).ToArray().Select(async feed =>
                {
                    var cachedRows = new List<Result>();
                    try
                    {
                        var catalog = await Client(feed, token);

                        bool landing = request.Advanced == null && state.DiskCache && PackageDisk.Public(feed) && Effective(feed) == FeedAuth.Anonymous &&
                            offset == 0 && query.Length == 0 && !request.Prerelease && !request.Exact && request.Framework == null && request.Type == 0;
                        var epoch = disk.Generation;
                        var searchTask = Task.Run(() => catalog.Search(query, request.Prerelease, request.Framework,
                            offset, pageSize, token, request.Exact, paged && feed.Local, request.Type == 0 ? null : types[request.Type]), token);
                        if (landing && !searchTask.IsCompleted)
                        {
                            var snapshot = Task.Run(() => disk.Landing(pageSize, token), token);
                            if (await Task.WhenAny(searchTask, snapshot) == snapshot && snapshot.IsCompletedSuccessfully)
                            {
                                token.ThrowIfCancellationRequested();
                                foreach (var card in snapshot.Result)
                                {
                                    var row = new Result(feed, card, origin, request, catalog);
                                    cachedRows.Add(row);
                                    relevance.Add(row);
                                    ordered.Add(row);
                                }
                                if (cachedRows.Count > 0) count.Text = "Cached results · Checking for updates…";
                            }
                        }
                        var page = await searchTask;
                        token.ThrowIfCancellationRequested();
                        var cards = request.Advanced == null ? page.Items.Select(PackageCard.From).ToArray()
                            : await request.Advanced.Filter(page.Items, catalog, token);
                        token.ThrowIfCancellationRequested();
                        SetHealth(feed, true);
                        if (landing) _ = Task.Run(() => disk.SaveLanding(pageSize, cards, epoch, CancellationToken.None));
                        foreach (var old in cachedRows) { relevance.Remove(old); ordered.Remove(old); }
                        next |= page.HasNext;
                        if (page.Unavailable > 0)
                            errors.Children.Add(Label($"{feed.Name} · Could not inspect {page.Unavailable} packages for filtering.", 13, "Fail"));
                        if (!page.HasNext) exhausted.Add(feed);
                        foreach (var metadata in cards)
                        {
                            var result = new Result(feed, metadata, origin, request, catalog);
                            relevance.Add(result);
                            if (sort.SelectedIndex == 0) ordered.Add(result);
                            found++;
                        }
                        if (sort.SelectedIndex != 0) Reorder();
                        count.Text = $"{found} shown  ·  {feeds.Length} feed{(feeds.Length == 1 ? "" : "s")}";
                        if (paged)
                        {
                            var size = page.Total;
                            if (request.Exact) size = page.Items.Count;
                            else if (size == null && !feed.Local)
                                size = await catalog.PageCount(query, request.Prerelease, token, request.Type == 0 ? null : types[request.Type]);
                            token.ThrowIfCancellationRequested();
                            if (size is long n) { total += n; max = Math.Max(max, n); }
                            else known = false;
                        }
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested)
                    {
                        if (cachedRows.Count > 0)
                        {
                            found += cachedRows.Count;
                            errors.Children.Add(Label("Showing cached nuget.org results. Refresh failed.", 13, "Muted"));
                            count.Text = $"{found} shown";
                        }
#if STARTUP_PROBE
                        if (Environment.GetCommandLineArgs().Contains("--startup-probe")) Console.Error.WriteLine(ex);
#endif
                        SetHealth(feed, false);
                        known = false;
                        var reason = Error(ex);
                        if (AuthenticationError(ex) != null && Effective(feed) == FeedAuth.GitLab &&
                            GitLabRegistry.Server(feed) is { } server && accounts.TryGetValue(server, out var git))
                        {
                            if (git.Session == null) CheckRenewals(server);
                            else
                                reason = "The registry rejected browser sign-in. Check package permissions or use a personal access token in Settings → Integrations → GitLab.";
                        }
                        var message = Label($"{feed.Name}   ·   {reason}", 14, "Fail");
                        errors.Children.Add(AuthenticationError(ex) == null && ex is not InvalidOperationException ? message :
                            Columns("*,Auto", message, ActionButton("Manage access", Pencil, () => Edit(feed, true))));
                    }
                }));
                token.ThrowIfCancellationRequested();
                if (ordered.Count == 0 && errors.Children.Count == 0 && (paged || !next)) footer.Children.Add(Label(next ? "No compatible packages on this page." : "No matches. Try another query or include prerelease versions."));
                ResolveDates();
                var forward = request with { Offset = offset + pageSize };
                if (paged)
                {
                    var prev = Button("Previous", () => ShowSearch(request with { Offset = offset - pageSize, Sort = sort.SelectedIndex }));
                    prev.IsEnabled = offset > 0;
                    var following = Button("Next page", () => ShowSearch(forward with { Sort = sort.SelectedIndex }));
                    following.IsEnabled = next;
                    following.Name = "NextPage";
                    var pages = Math.Max(1, (max + pageSize - 1) / pageSize);
                    var number = offset / pageSize + 1;
                    var caption = known ? $"Page {number:N0} of {pages:N0}" : $"Page {number:N0} · total unavailable";
                    if (known) count.Text = $"{total:N0} packages" + (request.Advanced != null || request.Framework != null || request.Type != 0 ? " before local filters" : "") + $"  ·  {found} shown";
                    var pager = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Children = { prev, Label(caption), following } };
                    pager.HorizontalAlignment = HorizontalAlignment.Center;
                    footer.Children.Add(pager);
                }
                else if (next && found == before)
                {
                    footer.Children.Add(Button("No matches in this batch · Check next batch", () => Run(forward, append: true)));
                }
                else if (next)
                {
                    more = () => Run(forward, append: true);
                    // The user can reach the end while a slower feed is still returning.
                    Avalonia.Threading.Dispatcher.UIThread.Post(Prefetch, Avalonia.Threading.DispatcherPriority.Loaded);
                }
            });
        }
        void Reorder()
        {
            if (sort.SelectedIndex < 0 || searchInput != search) return;
            ordered.Clear();
            IEnumerable<Result> sorted = sort.SelectedIndex switch
            {
                1 => relevance.OrderByDescending(x => x.Meta.DownloadCount),
                2 => relevance.OrderByDescending(x => x.Date),
                _ => relevance.AsEnumerable()
            };
            foreach (var item in sorted) ordered.Add(item);
        }
        sort.SelectionChanged += (_, _) => { Reorder(); ResolveDates(); };
        search.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; ResetReads(); Run(Read()); } };
        search.TextChanging += (_, _) =>
        {
            if (searchInput == search && search.Text?.EndsWith(":\"\"", StringComparison.Ordinal) != true) Run(Read(), true);
        };

        preview.IsCheckedChanged += (_, _) => { if (!home) Run(Read()); };
        exact.IsCheckedChanged += (_, _) => { if (!home) Run(Read()); };
        if (!home) Run(initial);
    }

    Button PackageRow(Feed feed, PackageCard m, string origin, PackageQuery request)
    {
        var id = m.Identity;
        var row = Button(id.Id, () =>
        {
            var parent = page;
            var input = searchInput;
            var query = currentQuery;
            var title = pageTitle;
            var area = section;
            var target = uploadTarget;
            var offset = scroll.Offset;
            var loading = active != null;
            page = Stack(14);
            page.Name = "Page"; page.Margin = parent.Margin; scroll.Content = page;
            Details(feed, id.Id, id.Version.ToNormalizedString(), origin, () =>
            {
                if (loading) { ShowSearch(request); return; }
                Start(title, area, target);
                page = parent;
                scroll.Content = parent;
                searchInput = input;
                currentQuery = query;
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (page == parent) scroll.Offset = offset; }, Avalonia.Threading.DispatcherPriority.Loaded);
            });
        });
        row.Name = "PackageResult";
        PackageTabActions(row, feed, id.Id, id.Version.ToNormalizedString());
        Avalonia.Automation.AutomationProperties.SetName(row, $"{feed.Name} {id.Id} {id.Version}");
        row.HorizontalAlignment = HorizontalAlignment.Stretch;
        row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        row.Background = Brush("Canvas");
        row.Padding = new(16, 14);
        var facts = new WrapPanel { ItemSpacing = 10, LineSpacing = 5, Children = { Row(FeedIcon(feed), Label(feed.Name, 13, "Muted")) } };
        if (m.DownloadCount is long downloads)
        {
            facts.Children.Add(Row(Glyph(Down), Label($"{downloads:N0}", 13, "Muted")));
        }
        var title = Label(id.Id, 18);
        if (m.Published is { } date) { facts.Children.Add(Updated(date)); }
        var description = Label(m.Description, 14);
        description.MaxLines = 2;
        description.TextTrimming = TextTrimming.CharacterEllipsis;
        var version = Chip(id.Version.ToNormalizedString());
        version.HorizontalAlignment = HorizontalAlignment.Left;
        var info = Stack(6, ResponsivePair(title, version, 320), description, facts);
        if (!string.IsNullOrWhiteSpace(m.Authors) && m.Authors != "--")
            info.Children.Insert(1, Label(m.Authors, 13, "Muted"));
        var badges = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
        foreach (var tfm in m.Frameworks) badges.Children.Add(Chip(tfm));
        if (badges.Children.Count > 0) info.Children.Insert(info.Children.Count - 2, badges);
        var tags = PackageTags.Split(m.Tags);
        if (tags.Length > 0) info.Children.Add(TagButtons(feed, tags.Take(8)));
        row.Content = Columns("72,*", PackageMark(m.IconUrl), info);
        return row;
    }

    void Saved(bool favorites)
    {
        var origin = favorites ? "Favorites" : "Recent";
        RememberSaved(origin, favorites);
        Start(origin);
        var items = favorites ? state.Favorites : state.Recent;
        var filter = new TextBox { PlaceholderText = L("Filter by package, version or feed"), Name = "HistoryFilter" };
        var results = Stack(8);
        var action = favorites ? Button("Check for updates", () => CheckFavorites(true)) :
            Button("Clear history", () => { state.Recent.Clear(); state.Visits.Clear(); Save(); Saved(false); });
        Add(Columns("*,Auto", filter, action), results);
        void Draw()
        {
            results.Children.Clear();
            foreach (var item in items)
            {
                var feed = state.Sources.Find(f => f.Enabled && f.Address == item.Address);
                var title = $"{item.Id}   {item.Version}    ·    {feed?.Name ?? "Source unavailable"}";
                if (!title.Contains(filter.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)) continue;
                if (!favorites && state.Visits.TryGetValue(VisitKey(item), out var visited)) title += $"    ·    {visited.LocalDateTime:g}";
                var button = Button(title, () => Details(feed!, item.Id, item.Version, origin, () => Saved(favorites)));
                button.Name = "SavedPackage";
                if (feed != null) PackageTabActions(button, feed, item.Id, item.Version);
                button.IsEnabled = feed != null;
                results.Children.Add(button);
            }
            if (results.Children.Count == 0) results.Children.Add(Label(L("No matching packages."), 13, "Muted"));
        }
        filter.TextChanged += (_, _) => Draw();
        Draw();
    }

    readonly Border paletteLayer = new() { IsVisible = false, Name = "CommandOverlay" };
    Action? dismissPalette;

    void Palette() => Palette(false);
    void Palette(bool commandsOnly)
    {
        if (paletteLayer.IsVisible) return;
        CloseDrawer();
        HideTabs();
        var previous = FocusManager?.GetFocusedElement();
        var scoped = currentQuery?.Invoke();
        var box = new TextBox { Name = "PaletteSearch", PlaceholderText = "Search packages or type > for commands" };
        var results = new ListBox
        {
            Name = "PaletteResults",
            MaxHeight = 278,
            Background = Brushes.Transparent,
            Classes = { "commands" },
            ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((name, _) =>
            {
                if (name == null) return null; var feed = state.Sources.Find(f => f.Name == name);
                return Row(feed == null ? Glyph(commandIcons.GetValueOrDefault(name, name.StartsWith("Publish") ? Upload : name.StartsWith("Open") ? Folder : SearchIcon)) : FeedIcon(feed), Label(name));
            })
        };
        var hint = Label($"{ShortcutText("Previous")} / {ShortcutText("Next")}  Navigate      {ShortcutText("Accept")}  Select      {ShortcutText("Dismiss")}  Clear or close", 12, "Muted");
        var content = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 10, Children = { box, results, hint } };
        Grid.SetRow(results, 1);
        Grid.SetRow(hint, 2);
        var surface = Card(content);
        surface.BorderBrush = Brush("PopupEdge");
        surface.MaxWidth = 560;
        surface.Margin = new(8, 6);
        surface.VerticalAlignment = VerticalAlignment.Top;
        paletteLayer.Background = Brush("Scrim");
        paletteLayer.Child = surface;
        paletteLayer.IsVisible = true;
        void Outside(object? sender, PointerPressedEventArgs e)
        {
            if (e.Source == paletteLayer) { e.Handled = true; ClosePanel(); }
        }
        void ClosePanel()
        {
            dismissPalette = null;
            paletteLayer.PointerPressed -= Outside;
            paletteLayer.IsVisible = false;
            paletteLayer.Child = null;
            previous?.Focus();
        }
        dismissPalette = ClosePanel;
        paletteLayer.PointerPressed += Outside;
        KeyboardNavigation.SetTabNavigation(surface, KeyboardNavigationMode.Cycle);
        List<(string Name, Action Run)> matches = [];
        void Filter()
        {
            var text = box.Text?.Trim() ?? "";
            var term = text.TrimStart('>').Trim();
            matches = commands.Where(c => c.Name.Contains(term, StringComparison.OrdinalIgnoreCase)).ToList();
            if (!text.StartsWith('>'))
            {
                matches.Insert(0, ($"Search all packages    {text}", () => Browse(null, text)));
                if (scoped?.Scope is { } selected)
                {
                    var names = string.Join(", ", selected.Select(f => f.Name));
                    matches.Insert(0, ($"Search in {names}    {text}", () => ShowSearch(scoped with { Text = text })));
                }
            }
            results.ItemsSource = matches.Select(m => m.Name).ToList();
            results.SelectedIndex = matches.Count > 0 ? 0 : -1;
        }
        void Accept()
        {
            if (results.SelectedIndex < 0) return;
            var run = matches[results.SelectedIndex].Run;
            ClosePanel();
            run();
        }
        box.TextChanged += (_, _) => Filter();
        results.Tapped += (_, e) =>
        {
            if (e.Source is Visual target && target.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { } item)
            {
                results.SelectedIndex = results.IndexFromContainer(item);
                Accept();
            }
        };
        surface.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (gestures["Dismiss"].Matches(e))
            {
                if (string.IsNullOrEmpty(box.Text)) ClosePanel();
                else { box.Text = ""; box.Focus(); }
            }
            else if (gestures["Accept"].Matches(e)) Accept();
            else if ((gestures["Previous"].Matches(e) || gestures["Next"].Matches(e)) && matches.Count > 0)
            {
                results.SelectedIndex = Math.Clamp(results.SelectedIndex + (gestures["Previous"].Matches(e) ? -1 : 1), 0, matches.Count - 1);
                results.ScrollIntoView(results.SelectedIndex);
            }
            else return;
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        if (commandsOnly) { box.Text = "> "; box.CaretIndex = 2; }
        Filter();
        box.Focus();
    }

    async Task ProbeSource(Feed feed, SessionLogin? login, CancellationToken token)
    {
        var catalog = login == null ? await Client(feed, token, fresh: true) : state.OpenCatalog(feed, login);
        await Task.Run(() => catalog.Search("", true, null, 0, 1, token), token);
        token.ThrowIfCancellationRequested();
    }

    void Test(Feed feed, SessionLogin? login, Action onDenied) => Work("Testing connection", async token =>
    {
        try { await ProbeSource(feed, login, token); }
        catch (Exception ex) when (!token.IsCancellationRequested && AuthenticationError(ex) != null)
        {
            onDenied();
            status.Text = AuthenticationError(ex);
            return;
        }
        token.ThrowIfCancellationRequested();
        status.Text = "Connected to " + feed.Name;
    });

}
