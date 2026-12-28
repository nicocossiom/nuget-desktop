using Avalonia.VisualTree;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Primitives;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;

namespace NuGetDesktop;

public sealed partial class Shell
{
    sealed record InspectorRow(string[] Fields);

    Control SectionTable(string key, string text, Archive package, string file)
    {
        bool refs = key == "References";
        var data = text.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => new InspectorRow(line.Split("   ", refs ? 3 : 2))).ToArray();
        var table = new DataGrid
        {
            Name = "AssemblyTable",
            AutoGenerateColumns = false,
            IsReadOnly = true,
            CanUserResizeColumns = true,
            CanUserSortColumns = true,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = Brush("PanelEdge"),
            Background = Brush("Panel"),
            Foreground = Brush("Ink"),
            ItemsSource = data
        };
        var headers = refs ? new[] { "Assembly", "Version", "Public key token" } :
            new[] { key == "Attributes" ? "Attribute" : "Property", "Value" };
        for (int i = 0; i < headers.Length; i++)
        {
            int index = i;
            string Field(InspectorRow row) => row.Fields.ElementAtOrDefault(index) ?? "";
            var caption = Label(L(headers[i]), 13);
            ToolTip.SetTip(caption, L("Click to sort. Drag the divider to resize."));
            table.Columns.Add(new DataGridTemplateColumn
            {
                Header = caption,
                MinWidth = 90,
                Width = new DataGridLength(refs ? (index == 0 ? 2 : 1.3) : (index == 0 ? 2 : 3), DataGridLengthUnitType.Star),
                CustomSortComparer = Comparer<InspectorRow>.Create((a, b) => refs && index == 1 && Version.TryParse(Field(a), out var av) && Version.TryParse(Field(b), out var bv)
                    ? av.CompareTo(bv) : StringComparer.OrdinalIgnoreCase.Compare(Field(a), Field(b))),
                CellTemplate = new FuncDataTemplate<InspectorRow>((row, _) =>
                {
                    var value = Field(row);
                    var cell = new SelectableTextBlock
                    {
                        Text = index == 0 ? L(value) : value,
                        FontSize = 13,
                        Margin = new(12, 9),
                        TextWrapping = TextWrapping.Wrap,
                        VerticalAlignment = VerticalAlignment.Center,
                        Foreground = Brush(index == 0 ? "Ink" : value.Equals("true", StringComparison.OrdinalIgnoreCase) ? "Pass" : "Link")
                    };
                    return cell;
                })
            });
        }
        var top = Stack(6);
        if (!OperatingSystem.IsBrowser() && key == "Signing")
        {
            var status = Label(L("Verifying Authenticode…"), 14, "Muted");
            ToolTip.SetTip(status, L("Authenticode checks file integrity and publisher trust. A strong name identifies an assembly and does not establish publisher trust."));
            top.Children.Add(status);
            async Task Verify()
            {
                try
                {
                    var result = await Task.Run(() => AssemblyTrust.Verify(package, file));
                    status.Text = "Authenticode · " + L(result);
                    status.Foreground = Brush(AssemblyTrust.IsVerified(result) ? "Pass" : result == "No Authenticode signature" ? "Muted" : "Busy");
                }
                catch (Exception) { status.Text = L("Verification unavailable"); }
            }
            _ = Verify();
        }
        if (refs || key == "Attributes")
        {
            var filter = new TextBox { PlaceholderText = L("Filter rows") };
            filter.TextChanged += (_, _) => table.ItemsSource = data.Where(r => r.Fields.Any(f => f.Contains(filter.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase))).ToArray();
            top.Children.Add(filter);
        }
        return top.Children.Count == 0 ? table : Above(top, table);
    }

    Control TypeBrowser(Archive archive, string path, TypeEntry[] types, Dictionary<string, string> docs)
    {
        var tree = new TreeView { Name = "AssemblyTypes" };
        var search = new TextBox { Name = "FindType", PlaceholderText = L("Find a type or namespace") };
        var filter = new CheckBox { Content = L("Public API only"), Name = "PublicApiOnly", IsChecked = true };
        filter.Margin = new(12, 0, 0, 0);
        ToolTip.SetTip(filter, L("Show public and protected members. Right-click a member to copy it."));
        var details = Stack(5);
        var detailScroll = new ScrollViewer { Content = details, MaxHeight = 180 };
        var grid = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 6 };
        grid.Children.Add(Columns("*,Auto", search, filter));
        Grid.SetRow(tree, 1); Grid.SetRow(detailScroll, 2);
        grid.Children.Add(tree); grid.Children.Add(detailScroll);
        static Control Heading(string kind, string title)
        {
            var (shape, color) = kind switch
            {
                "namespace" => (Folder, "Muted"),
                "interface" => ("M2,10 H10 M10,10 A4,4 0 1 1 18,10 A4,4 0 1 1 10,10", "Link"),
                "method" => ("M7,3 Q0,10 7,17 M13,3 Q20,10 13,17", "Link"),
                "property" => ("M2,3 H18 V17 H2 Z M2,8 H18 M7,8 V17", "Pass"),
                "enum" or "field" => ("M2,4 H5 M8,4 H18 M2,10 H5 M8,10 H18 M2,16 H5 M8,16 H18", "Busy"),
                _ => (Cube, "Accent")
            };
            var row = Row(Glyph(shape, color, 14), Label(title, 13));
            ToolTip.SetTip(row, kind);
            return row;
        }
        tree.ContextRequested += (_, e) =>
        {
            if (e.Source is not Visual source || source.GetSelfAndVisualAncestors().OfType<TreeViewItem>().FirstOrDefault() is not { Tag: ApiItem entry } node) return;
            MenuItem Copy(string title, string value)
            {
                var action = new MenuItem { Header = L(title) };
                action.Click += (_, _) => Work(L("Copying"), async _ => { if (Clipboard != null) await Clipboard.SetTextAsync(value); });
                return action;
            }
            new ContextMenu { Items = { Copy("Copy full name", entry.Name), Copy("Copy signature", entry.Signature) } }.Open(node);
            e.Handled = true;
        };
        void Show(ApiItem entry)
        {
            details.Children.Clear();
            var signature = new SelectableTextBlock { FontFamily = FontFamily.Parse("Cascadia Mono,Consolas,monospace"), TextWrapping = TextWrapping.Wrap };
            if (Markdown.MarkdownView.HighlightFile("member.cs", entry.Signature, ((ISolidColorBrush)Brush("Panel")).Color) is { } runs) signature.Inlines = runs;
            else signature.Text = entry.Signature;
            details.Children.Add(signature);
            if (docs.TryGetValue(entry.DocId, out var doc)) details.Children.Add(new SelectableTextBlock { Text = doc, TextWrapping = TextWrapping.Wrap, FontSize = 13 });
            detailScroll.ScrollToHome();
        }
        tree.SelectionChanged += (_, _) =>
        {
            if (tree.SelectedItem is TreeViewItem { Tag: ApiItem entry }) Show(entry);
            else details.Children.Clear();
        };
        void Refresh()
        {
            tree.Items.Clear(); details.Children.Clear();
            var query = search.Text?.Trim() ?? "";
            bool only = filter.IsChecked == true;
            foreach (var group in types.Where(t => (!only || t.Visible) && (t.Namespace + "." + t.Name).Contains(query, StringComparison.OrdinalIgnoreCase))
                .GroupBy(t => t.Namespace).OrderBy(g => g.Key))
            {
                var ns = new TreeViewItem { Header = Heading("namespace", group.Key == "" ? L("Global namespace") : group.Key), Tag = group.Key };
                ns.Items.Add("…");
                ns.Expanded += (_, e) =>
                {
                    if (e.Source != ns || ns.Items.Count == 0 || ns.Items[0] is not string) return;
                    ns.Items.Clear();
                    foreach (var type in group.OrderBy(t => t.Name))
                    {
                        var full = string.IsNullOrEmpty(type.Namespace) ? type.Name : type.Namespace + "." + type.Name;
                        var item = new TreeViewItem { Header = Heading(type.Kind, type.Name), Tag = new ApiItem(type.Kind, full, type.Kind + " " + full, "T:" + full, type.Visible, "") };
                        item.Items.Add("…");
                        item.Expanded += async (_, args) =>
                        {
                            if (args.Source != item || item.Items.Count == 0 || item.Items[0] is not string) return;
                            item.Items[0] = Label(L("Loading…"));
                            try
                            {
                                var members = await Task.Run(() => BinaryBrowser.Items(archive, path, type.Row, only));
                                item.Items.Clear();
                                item.Tag = members[0];
                                if (tree.SelectedItem == item) Show(members[0]);
                                foreach (var member in members.Skip(1).Take(1000))
                                    item.Items.Add(new TreeViewItem { Header = Heading(member.Kind, member.Signature), Tag = member });
                                if (members.Length > 1001) item.Items.Add(Label(L("Preview truncated")));
                            }
                            catch (Exception) { item.Items.Clear(); item.Items.Add(Label(L("Preview unavailable"))); }
                        };
                        ns.Items.Add(item);
                    }
                };
                tree.Items.Add(ns);
                if (query.Length > 0) ns.IsExpanded = true;
            }
        }
        search.TextChanged += (_, _) => Refresh();
        filter.IsCheckedChanged += (_, _) => Refresh();
        Refresh();
        return grid;
    }
}
