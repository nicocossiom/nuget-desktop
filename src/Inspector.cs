using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using NuGet.Frameworks;
using NuGetDesktop.Markdown;

namespace NuGetDesktop;

public sealed partial class Shell
{
    static string FileSize(long size) => size switch
    {
        >= 1048576 => $"{size / 1048576d:N1} MiB",
        >= 1024 => $"{size / 1024d:N1} KiB",
        _ => $"{size} B"
    };

    static Grid Above(Control header, Control body)
    {
        var grid = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 9 };
        Grid.SetRow(body, 1);
        grid.Children.Add(header);
        grid.Children.Add(body);
        return grid;
    }

    void Inspect(Archive package, Feed? origin = null, string? localPath = null)
    {
        Dictionary<string, long> sizes;
        try { sizes = PackageFiles.Sizes(package); }
        catch (InvalidDataException ex) { status.Text = Error(ex); return; }
        Nested("Inspect files", origin?.Name ?? L("Local file"));
        var companionPath = origin == null && !package.Symbols ? localPaths.FirstOrDefault(p =>
            p.Equals(Path.ChangeExtension(localPath, ".snupkg"), StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(p).Equals(Path.ChangeExtension(package.FileName, ".snupkg"), StringComparison.OrdinalIgnoreCase)) : null;
        if (origin?.Local == true) companionPath = Path.Combine(origin.Address, Path.ChangeExtension(package.FileName, ".snupkg"));
        Archive? companion = null;
        bool attempted = false;
        string? symbolNote = null;
        async Task<Archive?> Symbols(CancellationToken ct)
        {
            if (package.Symbols || attempted || OperatingSystem.IsBrowser() && companionPath == null) return companion;
            bool remote = origin?.Address.Equals("https://api.nuget.org/v3/index.json", StringComparison.OrdinalIgnoreCase) == true;
            if (!OperatingSystem.IsBrowser() && !remote && !File.Exists(companionPath)) return null;
            try
            {
                companion = companionPath == null ? await Task.Run(() => LoadSymbols(package, null, ct), ct)
                    : await ReadSelectedFile(companionPath, ct);
                if (!companion.Identity.Equals(package.Identity)) { companion = null; throw new InvalidDataException(); }
                symbolNote = null;
                attempted = true;
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                symbolNote = L("Companion symbols unavailable");
            }
            return companion;
        }

        var preview = new SelectableTextBlock
        {
            Name = "FilePreview",
            Text = L("Select a file"),
            FontSize = 13,
            FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace"),
            Cursor = new Cursor(StandardCursorType.Ibeam)
        };
        var body = new ContentControl
        {
            Content = preview,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        var title = Label(L("Preview"), 16);
        title.MaxLines = 1;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        void Show(string name, Control content)
        {
            title.Text = name;
            ToolTip.SetTip(title, name);
            body.Content = content;
        }

        void Extract(string path) => Work(L("Extracting"), async ct =>
        {
            if (path.Length == 0 || path.EndsWith('/'))
            {
                var folders = await StorageProvider.OpenFolderPickerAsync(new() { Title = L("Extract to a new folder") });
                if (folders.FirstOrDefault()?.TryGetLocalPath() is not { } target) return;
                var saved = await Task.Run(() => PackageFiles.ExtractFolder(package, path, target, ct), ct);
                ct.ThrowIfCancellationRequested();
                status.Text = "Saved to " + saved;
                return;
            }
            var output = await StorageProvider.SaveFilePickerAsync(new() { Title = L("Extract file"), SuggestedFileName = Path.GetFileName(path) });
            if (output == null) return;
            var bytes = await Task.Run(() => package.Read(path, Archive.MaxBytes), ct);
            await SaveFile(output, stream => stream.WriteAsync(bytes, ct).AsTask(), ct);
            status.Text = "Saved " + output.Name;
        });

        ContextMenu Menu(string path)
        {
            var copy = new MenuItem { Header = L("Copy path") };
            copy.Click += (_, _) => Work(L("Copying"), async _ => { if (Clipboard != null) await Clipboard.SetTextAsync(path); });
            var save = new MenuItem { Header = L(path.EndsWith('/') ? "Extract folder…" : "Extract file…") };
            save.IsVisible = !OperatingSystem.IsBrowser() || !path.EndsWith('/');
            save.Click += (_, _) => Extract(path);
            return new ContextMenu { Items = { copy, save } };
        }
        static StackPanel Entry(string name, bool directory)
        {
            var path = directory ? Folder : Path.GetExtension(name).ToLowerInvariant() switch
            {
                ".dll" or ".exe" => Cube,
                ".png" or ".svg" or ".jpg" or ".ico" => "M2,2 H18 V18 H2 Z M2,15 L8,9 12,13 15,10 18,13 M13,6 H14",
                ".xml" or ".psmdcp" or ".nuspec" or ".cs" or ".json" or ".props" or ".targets" or ".rels" => "M6,5 L1,10 6,15 M14,5 L19,10 14,15 M12,2 L8,18",
                _ => "M4,1 H12 L17,6 V19 H4 Z M12,1 V6 H17 M7,10 H14 M7,14 H12"
            };
            return Row(Glyph(path, directory ? "Ink" : "Muted", 15), Label(name));
        }
        var tree = new TreeView { Name = "PackageFiles" };
        tree.Tapped += (_, e) =>
        {
            if (e.Source is not Visual source) return;
            foreach (var visual in source.GetSelfAndVisualAncestors())
            {
                // Leave the built-in expander to handle its own click.
                if (visual is Avalonia.Controls.Primitives.ToggleButton) return;
                if (visual is not TreeViewItem node) continue;
                if (node.ItemCount > 0) node.IsExpanded = !node.IsExpanded;
                return;
            }
        };
        var folders = new Dictionary<string, TreeViewItem>();

        var nodesByPath = new Dictionary<TreeViewItem, string>();
        foreach (var (path, size) in sizes.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            var parts = path.Split('/');
            var nodes = tree.Items;
            var key = "";
            foreach (var part in parts.SkipLast(1))
            {
                var parent = key;
                key += part + "/";
                if (!folders.TryGetValue(key, out var folder))
                {
                    var header = Entry(part, true);
                    if (parent is "ref/" or "lib/" or "build/" or "buildTransitive/" || parent.EndsWith("/lib/"))
                    {
                        var framework = NuGetFramework.ParseFolder(part);
                        if (!framework.IsUnsupported)
                        {
                            header.Children.Add(Label(framework.DotNetFrameworkName, 11, "Muted"));
                            ToolTip.SetTip(header, framework.DotNetFrameworkName);
                        }
                    }
                    folder = new TreeViewItem { Header = header };
                    nodesByPath[folder] = key;
                    folders[key] = folder;
                    nodes.Add(folder);
                }
                nodes = folder.Items;
            }
            var fileRow = Entry(parts.Last(), false);
            fileRow.Children.Add(Label(FileSize(size), 12, "Muted"));
            var item = new TreeViewItem { Header = fileRow, Tag = path };
            nodesByPath[item] = path;
            nodes.Add(item);
        }
        tree.ContextRequested += (_, e) =>
        {
            if (e.Source is not Visual source) return;
            var node = source.GetSelfAndVisualAncestors().OfType<TreeViewItem>().FirstOrDefault();
            if (node == null || !nodesByPath.TryGetValue(node, out var path)) return;
            Menu(path).Open(node);
            e.Handled = true;
        };
        foreach (var folder in folders.Values)
        {
            void Follow(object? sender, Avalonia.Interactivity.RoutedEventArgs args)
            {
                if (args.Source != folder) return;
                var current = folder;
                while (current.ItemCount == 1 && current.Items[0] is TreeViewItem child && child.ItemCount > 0)
                {
                    if (child.IsExpanded != folder.IsExpanded) { child.IsExpanded = folder.IsExpanded; break; }
                    current = child;
                }
            }
            folder.Expanded += Follow;
            folder.Collapsed += Follow;
        }
        tree.SelectionChanged += (_, _) =>
        {
            if (tree.SelectedItem is not TreeViewItem { Tag: string file }) return;
            Work(L("Reading file"), async ct =>
            {
                Show(file, Label(L("Loading…"), 13, "Muted"));
                var ext = Path.GetExtension(file).ToLowerInvariant();
                try
                {
                    if (ext is ".dll" or ".exe" or ".pdb")
                    {
                        Archive? symbols = null;
                        var report = await Task.Run(() => AssemblyReport.Read(package, file, symbols), ct);
                        if (report.Managed && !report.Symbols && (symbols = await Symbols(ct)) != null)
                            report = await Task.Run(() => AssemblyReport.Read(package, file, symbols), ct);
                        ct.ThrowIfCancellationRequested();
                        if (symbolNote != null && !report.Symbols) report.Sections["Debug"] += "\n" + symbolNote;
                        var tabs = new TabControl
                        {
                            Name = "BinarySections",
                            HorizontalContentAlignment = HorizontalAlignment.Stretch,
                            VerticalContentAlignment = VerticalAlignment.Stretch
                        };
                        foreach (var (name, value) in report.Sections)
                            tabs.Items.Add(new TabItem { Header = L(name), FontSize = 14, Padding = new(8, 9), Tag = (name, value) });
                        void LoadSection()
                        {
                            if (tabs.SelectedItem is not TabItem { Content: null, Tag: ValueTuple<string, string> data } section) return;
                            var (key, text) = data;
                            if (key == "Sources") section.Content = SourceBrowser(report.Documents, text, origin);
                            else if (key is "Types" or "Resources")
                            {
                                section.Content = Label(L("Loading…"));
                                Work(L("Reading file"), async token =>
                                {
                                    try
                                    {
                                        var content = key == "Types"
                                            ? TypeBrowser(package, file, await Task.Run(() => BinaryBrowser.Types(package, file), token), await Task.Run(() => BinaryBrowser.Documentation(package, file), token))
                                            : ResourceBrowser(package, file, await Task.Run(() => BinaryBrowser.Resources(package, file), token), text);
                                        section.Content = token.IsCancellationRequested ? null : content;
                                    }
                                    catch (Exception) { section.Content = token.IsCancellationRequested ? null : Label(L("Preview unavailable")); }
                                });
                            }
                            else section.Content = SectionTable(key, text, package, file);
                        }
                        tabs.SelectionChanged += (_, _) => LoadSection();
                        tabs.SelectedIndex = 0;
                        LoadSection();
                        Show(file, tabs);
                    }
                    else if (ext is ".png" or ".jpg" or ".jpeg" or ".gif" or ".bmp" or ".ico" or ".webp" or ".svg")
                    {
                        var bitmap = await Task.Run(() => PreviewBitmap(package, file, ext), ct);
                        if (ct.IsCancellationRequested) { bitmap.Dispose(); return; }
                        Show(file, new Image { Source = bitmap, Stretch = Stretch.Uniform, StretchDirection = Avalonia.Media.StretchDirection.DownOnly });
                    }
                    else if (ext is ".md" or ".markdown")
                        Show(file, new ScrollViewer { Content = PackageReadme(package, file) });
                    else
                    {
                        var text = await Task.Run(() => package.Preview(file), ct);
                        ct.ThrowIfCancellationRequested();
                        Show(file, CodePreview(preview, file, text));
                    }
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    Show(file, Label(L("Preview unavailable") + ". " + Error(ex) + " " + L("You can still extract the file."), 14, "Muted"));
                }
            });
        };
        var search = new TextBox { Name = "SearchFiles", PlaceholderText = L("Filter files by name or path") };
        var expanded = new HashSet<TreeViewItem>();
        bool filtering = false;
        search.TextChanged += (_, _) =>
        {
            var query = search.Text?.Trim() ?? "";
            if (!filtering && query.Length > 0) expanded = folders.Values.Where(i => i.IsExpanded).ToHashSet();
            filtering = query.Length > 0;
            foreach (var (node, path) in nodesByPath.Reverse())
            {
                node.IsVisible = !filtering || path.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                    node.Items.OfType<TreeViewItem>().Any(item => item.IsVisible);
                if (node.ItemCount > 0) node.IsExpanded = filtering ? node.IsVisible : expanded.Contains(node);
            }
        };
        void Expand(bool open)
        {
            foreach (var folder in folders.Values) folder.IsExpanded = open;
        }
        Button TreeAction(string label, string icon, bool open)
        {
            var action = Button(label, () => Expand(open));
            action.Content = Glyph(icon, "Ink", 16);
            action.Padding = new(8);
            ToolTip.SetTip(action, L(label));
            Avalonia.Automation.AutomationProperties.SetName(action, L(label));
            return action;
        }
        var treeTools = Columns("*,Auto,Auto", search, TreeAction("Expand all", "M4,3 L10,8 16,3 M4,11 L10,16 16,11", true),
            TreeAction("Collapse all", "M4,9 L10,4 16,9 M4,17 L10,12 16,17", false));
        treeTools.ColumnSpacing = 7;
        var split = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 6, HorizontalAlignment = HorizontalAlignment.Center };
        var files = Above(treeTools, tree);
        var viewer = Card(Above(title, body));
        var grid = Columns("2*,12,3*", files, split, viewer);
        grid.SizeChanged += (_, e) =>
        {
            bool stack = e.NewSize.Width < 510;
            if (grid.RowDefinitions.Count == (stack ? 2 : 1)) return;
            grid.RowDefinitions = new(stack ? "2*,3*" : "*");
            grid.RowSpacing = stack ? 12 : 0;
            grid.MinHeight = stack ? 450 : 240;
            grid.ColumnDefinitions[0].MinWidth = stack ? 0 : 216;
            grid.ColumnDefinitions[2].MinWidth = stack ? 0 : 220;
            split.IsVisible = !stack;
            Grid.SetColumnSpan(files, stack ? 3 : 1);
            Grid.SetColumn(viewer, stack ? 0 : 2);
            Grid.SetColumnSpan(viewer, stack ? 3 : 1);
            Grid.SetRow(viewer, stack ? 1 : 0);
        };

        var metadata = new Expander { Header = L("Package metadata"), HorizontalAlignment = HorizontalAlignment.Stretch };
        metadata.Expanded += (_, _) =>
        {
            if (metadata.Content != null) return;
            try { PopulateMetadata(); }
            catch (Exception ex) { metadata.Content = Label("Metadata unavailable. " + Error(ex)); }
        };
        void PopulateMetadata()
        {
            var m = package.Manifest;
            var repo = m.GetRepositoryMetadata();
            var fields = Stack(6);
            void Field(string name, string? value)
            {
                if (!string.IsNullOrWhiteSpace(value)) fields.Children.Add(Columns("130,*", Label(L(name), 13, "Muted"),
                    new SelectableTextBlock { Text = value, TextWrapping = TextWrapping.Wrap }));
            }
            Field("Package", package.Identity.ToString());
            Field("Authors", m.GetAuthors());
            Field("Owners", m.GetOwners());
            Field("License", m.GetLicenseMetadata()?.License ?? m.GetLicenseUrl());
            Field("Repository", repo?.Url);
            Field("Branch", repo?.Branch);
            Field("Commit", repo?.Commit);
            Field("Frameworks", string.Join(", ", package.Targets.Select(f => f.GetShortFolderName())));
            foreach (var group in m.GetDependencyGroups())
                Field(group.TargetFramework.GetShortFolderName(), string.Join(", ", group.Packages.Select(d => d.Id + " " + DependencyRange(d.VersionRange))));
            metadata.Content = new ScrollViewer { MaxHeight = 210, Content = fields };
        }
        var analyze = ActionButton("Check health", "M10,1 L18,4 V9 Q18,15 10,19 Q2,15 2,9 V4 Z M6,10 L9,13 14,7", () => Work(L("Checking package health"), async ct =>
        {
            Show(L("Package health"), Label(L("Checking package and symbols…")));
            var symbols = await Symbols(ct);
            var results = await Task.Run(() => PackageHealth.Analyze(package, symbols, ct), ct);
            ct.ThrowIfCancellationRequested();
            if (symbolNote != null) results.Add(new("Symbols", symbolNote, null));
            var checks = HealthPanel(results);
            tree.SelectedItem = null;
            Show(L("Package health"), new ScrollViewer { Content = checks });
        }));
        analyze.Name = "CheckHealth";
        ToolTip.SetTip(analyze, L("Check the package signature, metadata and build information."));
        var extractAll = ActionButton("Extract all…", Down, () => Extract(""));
        extractAll.IsVisible = !OperatingSystem.IsBrowser();
        ToolTip.SetTip(extractAll, L("Select a folder for the extracted package files."));
        Add(ResponsivePair(Label($"{package.FileName}   ·   {FileSize(package.Length)}   ·   {sizes.Count} {L("files")}", 14, "Muted"),
            Row(extractAll, analyze)), metadata);
        grid.MinHeight = 240;
        var inspector = page;
        void FitFiles(object? sender, SizeChangedEventArgs args)
        {
            var height = scroll.Bounds.Height - inspector.Margin.Top - inspector.Margin.Bottom - grid.Bounds.Top;
            grid.Height = Math.Max(grid.MinHeight, height);
        }
        grid.SizeChanged += FitFiles;
        grid.AttachedToVisualTree += (_, _) => scroll.SizeChanged += FitFiles;
        grid.DetachedFromVisualTree += (_, _) => scroll.SizeChanged -= FitFiles;
        Add(grid);
    }

    static string HealthDetail(string detail)
    {
        if (!spanish) return detail;
        var line = detail.Split('\n', 2);
        var translated = L(line[0]);
        if (line[0].Contains(" managed assemblies.") || line[0].Contains(" assemblies with symbols."))
            translated = translated.Replace(" of ", " de ").Replace(" managed assemblies.", " ensamblados administrados.")
                .Replace(" assemblies with symbols.", " ensamblados con símbolos.")
                .Replace("Enable deterministic builds. The marker alone does not prove reproducibility.", "Activa las compilaciones deterministas. El marcador por sí solo no demuestra la reproducibilidad.")
                .Replace("Embed portable symbols or include the matching .snupkg in this selection.", "Incrusta los símbolos portátiles o incluye el .snupkg correspondiente.")
                .Replace("Use a recent compiler and include portable PDBs.", "Usa un compilador reciente e incluye PDB portátiles.")
                .Replace("Check HTTPS mappings for all document paths. URLs are not fetched.", "Revisa las asignaciones HTTPS de todos los archivos. No se descargan las fuentes.");
        return translated + (line.Length == 2 ? "\n" + line[1] : "");
    }

    static StackPanel HealthPanel(IEnumerable<Finding> findings)
    {
        var panel = Stack(12);
        var items = findings.ToArray();
        static string Category(Finding check) => check.Check switch
        {
            "README" or "embedded icon" or "license" or "description" or "repository" => "Package metadata",
            "Deterministic marker" => "Build reproducibility",
            "Source Link · local checks" => "Source Link",
            "SHA-256" or "Timestamp" or "Signature" or "Signature unavailable" or "NuGet signature verification"
                or "Author certificate" or "Repository certificate" => "Signatures and certificates",
            _ => "Debug symbols"
        };
        var summary = new WrapPanel { ItemSpacing = 12, LineSpacing = 6 };
        foreach (var (state, title, color) in new (bool?, string, string)[] { (true, "Passed", "Pass"), (false, "Needs attention", "Busy"), (null, "Information", "Muted") })
            summary.Children.Add(Label($"{items.Count(i => i.Passed == state)}  {L(title)}", 14, color));
        panel.Children.Add(summary);
        foreach (var group in items.GroupBy(Category).OrderByDescending(g => g.Count(f => f.Passed == false)))
        {
            var rows = Stack(10);
            foreach (var check in group.OrderByDescending(c => c.Passed == false))
            {
                var (icon, color) = check.Passed switch { true => ("✓", "Pass"), false => ("⚠", "Busy"), _ => ("ⓘ", "Muted") };
                rows.Children.Add(Columns("26,*", Label(icon, 16, color), Stack(3, Label(L(check.Check), 15),
                    new SelectableTextBlock { Text = HealthDetail(check.Detail), TextWrapping = TextWrapping.Wrap, FontSize = 13 })));
            }
            var warnings = group.Count(i => i.Passed == false);
            panel.Children.Add(new Expander
            {
                Header = Row(Label(L(group.Key), 15), Label(warnings > 0 ? $"⚠ {warnings}" : group.Count().ToString(), 13, warnings > 0 ? "Busy" : "Muted")),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsExpanded = warnings > 0 || group.Key == "Signatures and certificates",
                Content = rows
            });
        }
        return panel;
    }

    static Bitmap PreviewBitmap(Archive package, string file, string ext)
    {
        return PreviewBitmap(package.Read(file, 8 << 20), ext);
    }

    static Bitmap PreviewBitmap(byte[] bytes, string ext)
    {
        if (bytes.Length > 8 << 20) throw new InvalidDataException();
        if (ext == ".svg") return VectorImages.PreviewSvg(bytes);
        using var codec = SkiaSharp.SKCodec.Create(new MemoryStream(bytes));
        if (codec == null || codec.Info.Width is <= 0 or > 4096 || codec.Info.Height is <= 0 or > 4096)
            throw new InvalidDataException("Invalid or oversized image.");
        using var stream = new MemoryStream(bytes);
        return new Bitmap(stream);
    }

    Control CodePreview(SelectableTextBlock text, string file, string value)
    {
        if (text.Parent is Grid previous) previous.Children.Remove(text);
        text.SelectionStart = text.SelectionEnd = 0;
        text.Inlines = null;
        text.Text = "";
        text.TextWrapping = TextWrapping.NoWrap;
        var background = ((ISolidColorBrush)Brush("Panel")).Color;
        if (MarkdownView.HighlightFile(file, value, background) is { } runs) text.Inlines = runs;
        else text.Text = value;
        var gutter = Label(string.Join("\n", Enumerable.Range(1, 1 + value.Count(c => c == '\n'))), 13, "Muted");
        gutter.VerticalAlignment = VerticalAlignment.Top;
        gutter.FontFamily = text.FontFamily;
        gutter.TextAlignment = TextAlignment.Right;
        gutter.TextWrapping = TextWrapping.NoWrap;
        gutter.Margin = new(0, 0, 14, 0);
        var content = Columns("Auto,*", gutter, text);
        var viewport = new ScrollViewer { Content = content, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto };
        var wrap = new CheckBox { Content = L("Wrap") };
        wrap.IsCheckedChanged += (_, _) =>
        {
            var enabled = wrap.IsChecked == true;
            gutter.IsVisible = !enabled;
            text.TextWrapping = enabled ? TextWrapping.Wrap : TextWrapping.NoWrap;
            viewport.HorizontalScrollBarVisibility = enabled ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        };
        var find = new TextBox { Name = "FindInFile", PlaceholderText = L("Find in file") };
        var result = Label("", 12, "Muted");
        int start = 0;
        void Next()
        {
            string query = find.Text ?? "";
            int index = query.Length == 0 ? -1 : value.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
            if (index < 0 && start > 0 && query.Length > 0) index = value.IndexOf(query, StringComparison.OrdinalIgnoreCase);
            text.SelectionStart = Math.Max(0, index);
            text.SelectionEnd = index < 0 ? 0 : index + query.Length;
            start = text.SelectionEnd;
            result.Text = query.Length == 0 ? "" : index < 0 ? L("No match") : $"{L("Line")} {1 + value[..index].Count(c => c == '\n')}";
            if (index >= 0) text.BringIntoView(text.TextLayout.HitTestTextPosition(index));
        }
        find.TextChanged += (_, _) => { start = 0; Next(); };
        find.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Next(); e.Handled = true; } };
        return Above(Columns("*,Auto", find, Row(Button("Next", Next), result, wrap)), viewport);
    }
}
