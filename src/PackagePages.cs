using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using NuGet.Protocol.Core.Types;
using NuGet.Versioning;

namespace NuGetDesktop;

public sealed partial class Shell
{
    void Details(Feed feed, string id, string? version, string origin, Action back, VersionRange? requirement = null)
    {
        Start(id, feed.Address);
        nestedBack = back;
        page.Children.Clear();
        var returnLabel = $"Back to {origin}";
        var previous = Button(returnLabel, back);
        previous.Name = "PackageBack";
        ToolTip.SetTip(previous, returnLabel);
        var caption = Label(returnLabel);
        caption.MaxWidth = 218;
        caption.MaxLines = 1;
        caption.TextTrimming = TextTrimming.CharacterEllipsis;

        previous.Content = Row(Glyph("M18,10 H2 M9,3 L2,10 9,17", "Ink"), caption);
        Avalonia.Automation.AutomationProperties.SetName(previous, returnLabel);
        var source = Button(feed.Name, () => Browse(feed));
        source.Name = "PackageFeed";
        source.Background = Brushes.Transparent;
        source.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
        var name = Label(feed.Name);
        name.TextDecorations = TextDecorations.Underline;
        name.MaxLines = 1;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        source.Content = Columns("28,*", FeedIcon(feed), name);
        Avalonia.Automation.AutomationProperties.SetName(source, $"Browse {feed.Name}");
        ToolTip.SetTip(source, feed.Address);
        Add(Columns("Auto,*", previous, source));
        var pending = Stack(6, Label(id, 25), Label(version ?? "Resolving dependency", 14, "Muted"));
        Add(pending);
        Work("Loading versions", async token =>
        {
            var catalog = await Client(feed, token);
            var versions = await Task.Run(() => catalog.Versions(id, token), token);
            token.ThrowIfCancellationRequested();
            var current = version != null
                ? versions.Find(m => m.Identity.Version.ToNormalizedString() == version)
                : versions.Where(m => requirement!.Satisfies(m.Identity.Version))
                    .OrderBy(m => m.Identity.Version.IsPrerelease).FirstOrDefault();
            if (current == null)
            {
                if (requirement == null) Add(Label("This version is unavailable."));
                else
                {
                    Add(Label($"No version of {id} matching {DependencyRange(requirement)} was found in {feed.Name}."));
                    ChooseDependencyFeed(id, requirement, origin, back, feed);
                }
                return;
            }
            version = current.Identity.Version.ToNormalizedString();
            var release = await PackageRelease.Read(current, token);
            token.ThrowIfCancellationRequested();
            page.Children.Remove(pending);
            var item = new Bookmark(feed.Address, id, version);
            state.Recent.Remove(item);
            state.Recent.Insert(0, item);
            state.Recent = state.Recent.Take(30).ToList();
            Save();
            var picker = new ComboBox
            {
                Name = "PackageVersion",
                ItemsSource = versions.Select(m => m.Identity.Version.ToNormalizedString()).ToList(),
                SelectedIndex = versions.IndexOf(current),
                MinWidth = 135, MaxWidth = 230, VerticalAlignment = VerticalAlignment.Center
            };
            picker.SelectionChanged += (_, _) =>
            {
                if (picker.SelectedItem is string value && value != version) Details(feed, id, value, origin, back);
            };
            string FavoriteName() => state.Favorites.Contains(item) ? "Remove favorite" : "Favorite";
            var favorite = ActionButton(FavoriteName(), Star, null);
            favorite.Name = "ToggleFavorite";
            favorite.Click += (_, _) =>
            {
                if (!state.Favorites.Remove(item)) state.Favorites.Add(item);
                favorite.Content = Row(Glyph(Star, state.Favorites.Contains(item) ? "Accent" : "Muted"), Label(FavoriteName()));
                Save();
            };
            var mark = PackageMark(current.IconUrl);
            var heading = Stack(5, Label(id, 25));
            if (!string.IsNullOrWhiteSpace(current.Authors) && current.Authors != "--")
                heading.Children.Add(Label(current.Authors, 14, "Muted"));
            heading.Name = "PackageHeading";
            heading.VerticalAlignment = VerticalAlignment.Center;
            Avalonia.Automation.AutomationProperties.SetName(picker, "Version");
            var versionField = Row(Label("Version", 14, "Muted"), picker);
            versionField.Margin = new(24, 0, 0, 0);
            versionField.VerticalAlignment = VerticalAlignment.Center;
            var header = Columns("76,*,Auto", mark, heading, versionField);
            header.HorizontalAlignment = HorizontalAlignment.Left;
            Add(header);
            var targets = new WrapPanel { Name = "PackageTargets", ItemSpacing = 6, LineSpacing = 6, IsVisible = false };
            Add(targets);
            var about = Stack(10, Label("About", 18));
            if (current.Published is { } date) about.Children.Add(Updated(date));
            if (current.DownloadCount is long downloads) about.Children.Add(Row(Glyph(Down), Label($"{downloads:N0} downloads", 13)));
            var actions = new WrapPanel { ItemSpacing = 8, LineSpacing = 8, Children = { favorite } };
            var extra = Stack(10);
            var side = Columns("*", actions, about, extra);
            var panelBody = Stack(12);
            bool? compact = null;
            void ArrangeDetails(bool narrow)
            {
                // Keep the same controls (and their state) when crossing the breakpoint.
                side.ColumnDefinitions = new(narrow ? "Auto,*" : "*");
                side.RowDefinitions = new(narrow ? "Auto,Auto" : "Auto,Auto,Auto");
                side.ColumnSpacing = narrow ? 32 : 0;
                actions.ItemWidth = narrow ? double.NaN : 210;
                Grid.SetColumnSpan(actions, narrow ? 2 : 1);
                Grid.SetRow(about, 1);
                Grid.SetColumn(about, 0);
                Grid.SetColumn(extra, narrow ? 1 : 0);
                Grid.SetRow(extra, narrow ? 1 : 2);
                about.Margin = new(0, 14, 0, 0);
                extra.Margin = new(0, narrow ? 14 : 10, 0, 0);
                about.Spacing = extra.Spacing = narrow ? 6 : 10;
                foreach (var action in actions.Children.OfType<Button>())
                {
                    action.HorizontalAlignment = narrow ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
                    action.HorizontalContentAlignment = HorizontalAlignment.Left;
                }
            }
            var main = Stack(14);
            bool expanded = false;
            var toggle = Button("", null);
            toggle.Name = "PackageActionsToggle";
            toggle.Background = Brushes.Transparent;
            toggle.Padding = new(14, 10);
            toggle.CornerRadius = new(7);
            toggle.HorizontalAlignment = HorizontalAlignment.Stretch;
            toggle.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            void UpdatePanel()
            {
                side.IsVisible = !toggle.IsVisible || expanded;
                toggle.Content = Columns("*,Auto", Label("Package actions and details", 14),
                    Glyph(expanded ? "M5,12 L10,7 15,12" : "M5,7 L10,12 15,7"));
            }
            toggle.Click += (_, _) => { expanded = !expanded; UpdatePanel(); };
            panelBody.Children.Add(toggle);
            panelBody.Children.Add(side);
            var panel = Card(panelBody);
            panel.Name = "PackageDetails";
            panel.VerticalAlignment = VerticalAlignment.Top;
            var layout = Columns("*,264", main, panel);
            layout.RowDefinitions = new("Auto,Auto");
            layout.SizeChanged += (_, e) =>
            {
                bool narrow = e.NewSize.Width < 790;
                if (compact == narrow) return;
                compact = narrow;
                layout.ColumnDefinitions[1].Width = new GridLength(narrow ? 0 : 264);
                Grid.SetColumn(panel, narrow ? 0 : 1);
                Grid.SetRow(main, narrow ? 1 : 0);
                panel.Margin = narrow ? new(0, 0, 0, 14) : new(20, 0, 0, 0);
                panel.Padding = narrow ? default : new(16);
                panelBody.Spacing = narrow ? 4 : 12;
                side.Margin = narrow ? new(14, 0, 14, 14) : default;
                ArrangeDetails(narrow);
                toggle.IsVisible = narrow;
                UpdatePanel();
            };
            Add(layout);
            if (current.Identity.Version.IsPrerelease) main.Children.Add(Chip("Prerelease"));
            if (release.Vulnerable || release.Deprecated) main.Children.Add(ReleaseWarnings(release));
            main.Children.Add(Label(current.Description));
            main.Children.Add(Install(id, version));
            var overview = Stack(12);
            var frameworks = Stack(10);
            var dependencies = Stack(10);
            var history = Stack(4);
            var loadedHistory = false;
            CancellationTokenSource? loadingHistory = null;
            var tabs = new TabControl { Name = "PackageSections", HorizontalContentAlignment = HorizontalAlignment.Stretch };
            foreach (var (title, body) in new[] { ("README", overview), ("Frameworks", frameworks), ("Dependencies", dependencies), ($"Versions ({versions.Count})", history) })
                tabs.Items.Add(new TabItem { Header = title, FontSize = 14, Padding = new(8, 9), Content = body });
            tabs.SelectedIndex = 0;
            main.Children.Add(tabs);
            tabs.DetachedFromVisualTree += (_, _) => loadingHistory?.Cancel();
            tabs.SelectionChanged += async (_, _) =>
            {
                if (tabs.SelectedIndex != 3 || loadedHistory || loadingHistory != null) return;
                using var operation = loadingHistory = new CancellationTokenSource();
                var ct = operation.Token;
                history.Children.Clear();
                history.Children.Add(Label("Loading version history…"));
                try
                {
                    var rows = await Task.Run(async () =>
                    {
                        var rows = new List<PackageRelease>(versions.Count);
                        foreach (var m in versions)
                            rows.Add(m == current ? release : await PackageRelease.Read(m, ct));
                        return rows;
                    }, ct);
                    ct.ThrowIfCancellationRequested();
                    history.Children.Clear();
                    history.Children.Add(VersionHistory(rows, version, feed.Local, value => Details(feed, id, value, origin, back)));
                    loadedHistory = true;
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
                catch (Exception ex) { history.Children.Clear(); history.Children.Add(Label(Error(ex))); }
                finally { loadingHistory = null; }
            };
            status.Text = "Opening package for inspection    ·    Esc to cancel";
            var package = await Task.Run(() => catalog.OpenVersion(current.Identity, token), token);
            token.ThrowIfCancellationRequested();
            status.Text = "";
            foreach (var target in package.Targets.Where(f => !f.IsAny).OrderBy(f => f.Framework).ThenByDescending(f => f.Version))
            {
                var badge = FrameworkBadge(target.GetShortFolderName(), true);
                ToolTip.SetTip(badge, target.DotNetFrameworkName);
                targets.Children.Add(badge);
            }
            targets.IsVisible = targets.Children.Count > 0;
            actions.Children.Add(ActionButton("Inspect files", SearchIcon, () => Inspect(package, feed)));
            var download = ActionButton("Download package", Down, () => Download(package), true);
            ToolTip.SetTip(download, $"{package.Length:N0} bytes");
            actions.Children.Add(download);
            AddSymbols(actions, feed, package);
            Metadata(package, overview, mark, about, frameworks, dependencies, feed, extra);
            if (!string.IsNullOrWhiteSpace(current.Owners))
            {
                var owners = Stack(6, Label("Owners", 17), Label(current.Owners));
                owners.Margin = new(0, 4, 0, 0);
                extra.Children.Add(owners);
            }
            extra.IsVisible = extra.Children.Count > 0;
            ArrangeDetails(compact == true);
            if (overview.Children.Count == 0) overview.Children.Add(Label("No README included in this version.", 14, "Muted"));
        });
    }

    Control Install(string id, string version)
    {
        string[] snippets = [$"dotnet add package {id} --version {version}",
            $"<PackageReference Include=\"{id}\" Version=\"{version}\" />",
            $"Install-Package {id} -Version {version}",
            $"<PackageVersion Include=\"{id}\" Version=\"{version}\" />"];
        var snippet = new TextBox { Name = "InstallCommand", Text = snippets[0], IsReadOnly = true, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        snippet.FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace");
        snippet.VerticalAlignment = VerticalAlignment.Center;
        var kinds = new TabControl { Name = "InstallFormat" };
        foreach (var format in new[] { ".NET CLI", "PackageReference", "PMC", "Central management" })
            kinds.Items.Add(new TabItem { Header = format, FontSize = 14, Padding = new(9, 4) });
        ToolTip.SetTip((TabItem)kinds.Items[2]!, "Package Manager Console");
        kinds.SelectedIndex = 0;
        kinds.SelectionChanged += (_, _) => { if (kinds.SelectedIndex >= 0) snippet.Text = snippets[kinds.SelectedIndex]; };
        var copy = ActionButton("Copy", "M7,6 H18 V18 H7 Z M13,4 V2 H2 V14 H5", async () =>
        {
            try
            {
                if (Clipboard == null) return;
                await Clipboard.SetTextAsync(snippet.Text!);
                if (active == null && snippet.IsLoaded) status.Text = "Copied";
            }
            catch (Exception ex) { if (snippet.IsLoaded) status.Text = Error(ex); }
        });
        copy.Margin = new(10, 0, 0, 0);
        return Stack(3, kinds, Columns("*,Auto", snippet, copy));
    }

    void Metadata(Archive package, StackPanel? target = null, Border? mark = null, StackPanel? about = null, StackPanel? frameworks = null, StackPanel? dependencies = null, Feed? feed = null, StackPanel? extra = null)
    {
        void Add(params Control[] controls)
        {
            foreach (var control in controls) (target ?? page).Children.Add(control);
        }
        var manifest = package.Manifest;
        var repo = manifest.GetRepositoryMetadata();
        void Field(string name, string? text)
        {
            if (!string.IsNullOrWhiteSpace(text)) Add(Label(name, 17), Label(text));
        }
        void Link(string name, string? value)
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" && uri.UserInfo == "")
                Add(Button(name + "   ↗", () => Work("Opening link", async _ => await Launcher.LaunchUriAsync(uri))));
        }
        if (manifest.GetIcon() is { Length: > 0 } icon)
        {
            try
            {
                using var input = new MemoryStream(package.Read(icon, 1024 * 1024));
                var image = new Image
                {
                    Width = 56,
                    Height = 56,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                    Source = Bitmap.DecodeToWidth(input, 56)
                };
                if (mark == null) Add(image);
                else mark.Child = image;
            }
            catch { Add(Label("Icon unavailable", 13, "Muted")); }
        }
        var readme = target;
        target = about ?? target;
        Link("Project website", manifest.GetProjectUrl());
        Link("Source repository", repo?.Url);
        if (about == null) Field("Commit", repo?.Commit);
        target = extra ?? target;
        var license = manifest.GetLicenseMetadata();
        Field("License", license?.License);
        if (license?.Type == NuGet.Packaging.LicenseType.File)
        {
            Add(Button("Read license", () => { Nested("License"); try { Add(Label(package.Preview(license.License))); } catch { Add(Label("License file unavailable.")); } }));
        }
        else Link("License details", manifest.GetLicenseUrl());
        var tags = PackageTags.Split(manifest.GetTags());
        if (tags.Length > 0)
        {
            var group = Stack(6, Label("Tags", 17), TagButtons(feed, tags));
            if (extra != null) extra.Children.Insert(0, group);
            else Add(group);
        }
        if (!string.IsNullOrWhiteSpace(manifest.GetCopyright())) Add(Label(manifest.GetCopyright(), 12, "Muted"));
        target = frameworks ?? readme;
        Add(FrameworkTable(package));
        target = dependencies ?? readme;
        foreach (var group in manifest.GetDependencyGroups())
        {
            Add(Label("Dependencies · " + group.TargetFramework.GetShortFolderName(), 17));
            if (!group.Packages.Any()) Add(Label("None", 14, "Muted"));
            foreach (var dep in group.Packages)
            {
                var range = dep.VersionRange ?? VersionRange.All;
                var link = Button(dep.Id, () =>
                {
                    var parent = pageTitle;
                    var back = PushPage(dep.Id);
                    if (feed != null) Details(feed, dep.Id, null, parent, back, range);
                    else
                    {
                        Add(ActionButton($"Back to {parent}", "M18,10 H2 M9,3 L2,10 9,17", back));
                        ChooseDependencyFeed(dep.Id, range, parent, back);
                    }
                });
                link.Name = "PackageDependency";
                link.Background = Brushes.Transparent;
                link.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
                link.Padding = new(0, 4);
                var title = Label(dep.Id, 14, "Link");
                title.TextDecorations = [new TextDecoration { Location = TextDecorationLocation.Underline }];
                link.Content = title;
                var constraint = DependencyRange(range);
                Avalonia.Automation.AutomationProperties.SetName(link, $"{dep.Id} {constraint}");
                ToolTip.SetTip(link, $"Open {dep.Id} in NuGet Desktop");
                var bounds = Label(constraint, 13, "Muted");
                bounds.Margin = new(12, 0, 0, 0);
                bounds.VerticalAlignment = VerticalAlignment.Center;
                Add(Columns("*,Auto", link, bounds));
            }
        }
        if (dependencies?.Children.Count == 0) Add(Label("No dependencies."));
        target = readme;
        if (manifest.GetReadme() is { Length: > 0 } path)
        {
            if (readme == null) Add(Label("README", 20));
            try { Add(PackageReadme(package, path)); }
            catch { Add(Label("README unavailable. Check the file in Inspect.")); }
        }
        Field("Release notes", manifest.GetReleaseNotes());
    }

    internal static string DependencyRange(VersionRange range)
    {
        if (range.IsFloating) return range.ToNormalizedString();
        var min = range.MinVersion?.ToNormalizedString();
        var max = range.MaxVersion?.ToNormalizedString();
        if (min == null && max == null) return "Any version";
        if (min == max && range.IsMinInclusive && range.IsMaxInclusive) return "= " + min;
        var bounds = new List<string>();
        if (min != null) bounds.Add((range.IsMinInclusive ? ">= " : "> ") + min);
        if (max != null) bounds.Add((range.IsMaxInclusive ? "<= " : "< ") + max);
        return string.Join(" and ", bounds);
    }

    void ChooseDependencyFeed(string id, VersionRange range, string parent, Action back, Feed? exclude = null)
    {
        var feeds = state.Sources.Where(f => f.Enabled && f != exclude).ToList();
        if (feeds.Count == 0)
        {
            if (exclude == null) Add(Label("Enable a package source in Settings to open this dependency."));
            return;
        }
        Add(Label($"Choose a source for {id} ({DependencyRange(range)})", 16));
        foreach (var feed in feeds)
            Add(ActionButton(feed.Name, feed.Local ? Folder : Globe, () => Details(feed, id, null, parent, back, range)));
    }

    static Border FrameworkBadge(string text, bool actual)
    {
        var chip = Chip(text);
        if (actual) { chip.Background = Brush("Accent"); chip.Child = Label(text, 12, "OnAccent"); }
        return chip;
    }

    static Control FrameworkTable(Archive package)
    {
        var included = package.Targets.Select(f => f.GetShortFolderName()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var platforms = from version in Enumerable.Range(5, 6)
                        from os in new[] { "windows", "android", "ios", "macos", "maccatalyst", "tvos", "browser" }
                        where version >= 6 || os == "windows"
                        select $"net{version}.0-{os}";
        var names = Frameworks.Skip(1).Concat(platforms).Concat(included).Distinct().Where(x => included.Contains(x) || package.Compatible(x));
        var table = Stack(12);
        table.Children.Add(Row(FrameworkBadge("Included", true), FrameworkBadge("Computed compatible", false)));
        foreach (var group in names.GroupBy(x => x.StartsWith("netstandard") ? ".NET Standard" : x.StartsWith("netcoreapp") ? ".NET Core" : x.StartsWith("net") ? x.Contains('.') ? ".NET" : ".NET Framework" : "Other"))
        {
            var wrap = new WrapPanel { ItemSpacing = 5, LineSpacing = 6 };
            foreach (var name in group.OrderBy(x => NuGet.Frameworks.NuGetFramework.ParseFolder(x).Version).ThenBy(x => x))
                wrap.Children.Add(FrameworkBadge(name, included.Contains(name)));
            table.Children.Add(Columns("110,*", Label(group.Key, 13), wrap));
        }
        if (included.Count == 0) return Label("No framework-specific assets declared.");
        return table;
    }

    void AddSymbols(Panel actions, Feed feed, Archive package)
    {
        var file = Path.ChangeExtension(package.FileName, ".snupkg");
        string? path = feed.Local ? Path.Combine(feed.Address, file) : null;
        if (path != null ? !File.Exists(path) : !feed.Address.Equals("https://api.nuget.org/v3/index.json", StringComparison.OrdinalIgnoreCase)) return;
        actions.Children.Add(ActionButton("Download symbols", Down, () => Work("Getting symbols", async ct =>
        {
            Archive symbols;
            if (path != null) symbols = await Archive.Load(path, ct);
            else
            {
                using var http = new HttpClient(new HttpClientHandler { UseCookies = false });
                using var response = await http.GetAsync($"https://www.nuget.org/api/v2/symbolpackage/{Uri.EscapeDataString(package.Identity.Id)}/{Uri.EscapeDataString(package.Identity.Version.ToNormalizedString())}", HttpCompletionOption.ResponseHeadersRead, ct);
                if (response.StatusCode == System.Net.HttpStatusCode.NotFound) throw new InvalidDataException("No symbols published for this version.");
                response.EnsureSuccessStatusCode();
                using var data = new LimitedBuffer();
                await response.Content.CopyToAsync(data, ct);
                symbols = new Archive(data.ToArray(), true);
            }
            ct.ThrowIfCancellationRequested();
            if (!symbols.Identity.Equals(package.Identity)) throw new InvalidDataException("Symbol package identity mismatch.");
            Download(symbols);
        })));
    }

    void Download(Archive package) => Work("Saving", async token =>
    {
        var file = await StorageProvider.SaveFilePickerAsync(new() { Title = "Save package", SuggestedFileName = package.FileName });
        if (file == null) return;
        token.ThrowIfCancellationRequested();
        await using var output = await file.OpenWriteAsync();
        output.SetLength(0);
        await package.Open().CopyToAsync(output, token);
        status.Text = "Saved " + file.Name;
    });

    void Choose(Feed? destination) => Work("Choosing file", async token =>
    {
        var files = await StorageProvider.OpenFilePickerAsync(new() { AllowMultiple = destination == null, FileTypeFilter = [new("NuGet package") { Patterns = ["*.nupkg", "*.snupkg"] }] });
        token.ThrowIfCancellationRequested();
        var paths = files.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
        if (paths.Length == 0) return;
        if (destination != null) Load(paths[0], destination);
        else AddLocalPackages(paths);
    });

    internal void OpenDroppedPackages(params string[] paths)
    {
        if (paths.Length == 0) return;
        if (paths.Length == 1 && uploadTarget != null) Load(paths[0], uploadTarget);
        else AddLocalPackages(paths);
    }

    // Keep only paths. Read and validate the selected archive on demand.
    readonly HashSet<string> localPaths = new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    void AddLocalPackages(string[] paths)
    {
        var skipped = 0;
        foreach (var path in paths)
        {
            if (path.EndsWith(".nupkg", StringComparison.OrdinalIgnoreCase) ||
                path.EndsWith(".snupkg", StringComparison.OrdinalIgnoreCase))
                localPaths.Add(path);
            else skipped++;
        }
        LocalPackages();
        if (skipped > 0) Add(Label($"Skipped {skipped} unsupported file(s).", 13, "Muted"));
    }

    void LocalPackages()
    {
        Start("Inspect packages");
        var choose = ActionButton("Choose files…", Folder, () => Choose(null), true);
        choose.HorizontalAlignment = HorizontalAlignment.Center;
        var prompt = Stack(9, Label("Drop packages here", 19),
            Label("Select one or more .nupkg or .snupkg files to inspect.", 14, "Muted"), choose);
        foreach (var child in prompt.Children) child.HorizontalAlignment = HorizontalAlignment.Center;
        prompt.Margin = new(0, 20);
        var zone = Card(prompt);
        zone.Name = "PackageDropZone";
        Add(zone);
        if (localPaths.Count == 0) return;
        var clear = Button("Clear list", () => { localPaths.Clear(); LocalPackages(); });
        clear.Name = "ClearLocal";
        Add(Columns("*,Auto", Label($"Files ({localPaths.Count})", 17), clear));
        foreach (var path in localPaths)
        {
            var inspect = ActionButton("Inspect", SearchIcon, () => Load(path, null));
            inspect.Name = "InspectLocal";
            var remove = ActionButton("Remove", "M4,4 L16,16 M16,4 L4,16", () => { localPaths.Remove(path); LocalPackages(); });
            remove.Name = "RemoveLocal";
            remove.Content = Glyph("M4,4 L16,16 M16,4 L4,16", "Muted");
            ToolTip.SetTip(remove, "Remove from list");
            var info = Stack(4, Label(Path.GetFileName(path), 16), Label(Path.GetDirectoryName(path), 13, "Muted"));
            info.Margin = new(12, 0);
            Add(Card(Columns("Auto,*,Auto", Glyph(Cube, "Accent"), info, Row(inspect, remove))));
        }
    }

    void Load(string path, Feed? destination) => Work("Reading package", async token =>
    {
        var archive = await Task.Run(() => Archive.Load(path, token), token);
        token.ThrowIfCancellationRequested();
        if (destination != null) PublishPage(archive, destination);
        else Inspect(archive);
    });

    // Keep the actual parent controls so returning preserves tab, tree and version selection.
    Action PushPage(string title)
    {
        var parent = page;
        var parentTitle = pageTitle;
        var offset = scroll.Offset;
        var previous = nestedBack;
        var destination = uploadTarget;
        var query = currentQuery;
        var input = searchInput;
        var area = section;
        page = Stack(14);
        page.Name = "Page";
        page.Margin = parent.Margin;
        scroll.Content = page;
        Start(title, area);
        void Return()
        {
            active?.Cancel();
            active = null;
            busy.IsVisible = false;
            status.Text = "";
            nestedBack = previous;
            section = area;
            pageTitle = parentTitle;
            uploadTarget = destination;
            searchInput = input;
            currentQuery = query;
            page = parent;
            scroll.Content = parent;
            Navigation();
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (page == parent) scroll.Offset = offset;
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        }
        nestedBack = Return;
        return Return;
    }

    void Nested(string title, string? context = null)
    {
        var parentTitle = pageTitle;
        var back = ActionButton($"Back to {parentTitle}", "M18,10 H2 M9,3 L2,10 9,17", PushPage(title));
        back.Name = "NestedBack";
        back.MaxWidth = 390;
        ToolTip.SetTip(back, $"Back to {parentTitle}  ·  Alt+Left");
        page.Children.Insert(0, context == null ? back : Columns("Auto,*", back, Label("   " + context, 13, "Muted")));
    }

    void Inspect(Archive package, Feed? origin = null, bool reviewing = false)
    {
        Nested(package.Symbols ? "Debug symbols" : "Package files", origin?.Name ?? "Local file");
        Add(Label((package.Symbols ? "Symbols · " : "") + package.Identity.ToString(), 20), Label(package.Manifest.GetAuthors()), Label(package.Manifest.GetDescription()));
        if (!reviewing) Add(ActionButton("Publish…", Upload, () => PublishPage(package)));
        var preview = new TextBox
        {
            Name = "FilePreview",
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Height = 330,
            PlaceholderText = "Select a file"
        };
        var tree = new TreeView { Name = "PackageFiles", Height = 330 };
        var folders = new Dictionary<string, TreeViewItem>();
        foreach (var path in package.Files)
        {
            var parts = path.Split('/');
            var nodes = tree.Items;
            var key = "";
            foreach (var part in parts.SkipLast(1))
            {
                key += "/" + part;
                if (!folders.TryGetValue(key, out var folder))
                {
                    folder = new TreeViewItem { Header = part };
                    folders[key] = folder;
                    nodes.Add(folder);
                }
                nodes = folder.Items;
            }
            nodes.Add(new TreeViewItem { Header = parts.Last(), Tag = path });
        }
        tree.SelectionChanged += (_, _) =>
        {
            if (tree.SelectedItem is TreeViewItem { Tag: string file })
                Work("Reading file", async token =>
                {
                    preview.Text = "";
                    var text = await Task.Run(() => package.Preview(file), token);
                    token.ThrowIfCancellationRequested();
                    preview.Text = text;
                });
        };
        var grid = new Grid { ColumnDefinitions = new("2*,3*") };
        Grid.SetColumn(preview, 1);
        grid.Children.Add(tree);
        grid.Children.Add(preview);
        Add(grid);
        Metadata(package, feed: origin);
    }

    void PublishPage(Archive package, Feed? destination = null)
    {
        Nested(package.Symbols ? "Publish symbols" : "Publish package");
        var feeds = state.Sources.Where(f => f.Enabled).ToList();
        if (destination != null && !feeds.Contains(destination)) feeds.Add(destination);
        var picker = new ComboBox { Name = "Destination", ItemsSource = feeds, PlaceholderText = "Choose destination", MinWidth = 260 };
        var projectPanel = Stack(8);
        Feed? project = null;
        var address = Label("", 13, "Muted");
        address.Name = "PublishAddress";
        var key = new TextBox { Name = "PublishApiKey", PasswordChar = '•', PlaceholderText = "Optional API key for this upload", IsVisible = false };
        var review = Stack(10);
        picker.SelectionChanged += (_, _) =>
        {
            active?.Cancel();
            review.Children.Clear();
            if (picker.SelectedItem is Feed feed)
            {
                address.Text = feed.Address;
                key.Text = "";
                key.IsVisible = !feed.Local && !feed.GitLabGroup;
                project = null;
                projectPanel.Children.Clear();
                if (feed.GitLabGroup) projectPanel.Children.Add(ProjectChooser(feed, chosen =>
                {
                    project = chosen;
                    review.Children.Clear();
                    address.Text = chosen?.Address ?? feed.Address;
                }));
            }
        };
        if (destination != null) picker.SelectedItem = destination;
        var check = ActionButton("Review destination", SearchIcon, () =>
            {
                if (picker.SelectedItem is not Feed feed) { status.Text = "Choose a destination first."; return; }
                if (feed.GitLabGroup)
                {
                    if (project == null) { status.Text = "Choose a GitLab project first."; return; }
                    feed = project;
                }
                review.Children.Clear();
                Work(package.Symbols ? "Checking symbol destination" : "Checking for duplicates", async token =>
                    {
                        var catalog = await Client(feed, token, fresh: true);
                        var endpoint = await Task.Run(() => catalog.CheckDestination(package, token), token);
                        token.ThrowIfCancellationRequested();
                        var prompt = Label($"Publish {package.FileName} to {feed.Name}?", 17);
                        prompt.Name = "PublishSummary";
                        review.Children.Add(Card(Stack(10, prompt,
                            Label(endpoint),
                            Label(feed.Local ? "The folder must be writable. Existing versions are never overwritten." :
                                "Check the upload URL. The server checks your permissions when you upload.", 13, "Muted"),
                            ActionButton("Confirm publish", Upload, () =>
                            {
                                review.Children.Clear();
                                var secret = key.Text ?? "";
                                key.Text = "";
                                projectPanel.IsEnabled = picker.IsEnabled = false;
                                review.IsEnabled = false;
                                Work("Publishing", async ct =>
                                {
                                    try
                                    {
                                        await (await Client(feed, ct, fresh: true)).Publish(package, endpoint, secret, ct);
                                        ResetReads();
                                        ct.ThrowIfCancellationRequested();
                                        status.Text = $"Published {package.FileName} to {feed.Name}.";
                                        review.Children.Add(ActionButton("View feed", feed.Local ? Folder : Globe, () => Browse(feed)));
                                    }
                                    finally { projectPanel.IsEnabled = picker.IsEnabled = review.IsEnabled = true; }
                                });
                            }, true))));
                    });
            });
        check.Bind(IsEnabledProperty, picker.GetObservable(IsEnabledProperty));
        Add(Label((package.Symbols ? "Symbols · " : "") + package.Identity.ToString(), 20), Label(package.Manifest.GetAuthors()));
        if (destination != null) Add(ActionButton("Inspect files", SearchIcon, () => Inspect(package, reviewing: true)));
        if (feeds.Count == 0)
        {
            Add(Label("Add or enable a project feed or local folder to publish."), Button("Add source", () => Edit(null)));
            return;
        }
        Add(picker, projectPanel, address, key, check, review);
    }
}
