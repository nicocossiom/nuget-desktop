using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using NuGetDesktop.Markdown;
using System.Text;

namespace NuGetDesktop;

public sealed partial class Shell
{
    static ContentControl PreviewHost() => new()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch,
        VerticalContentAlignment = VerticalAlignment.Stretch
    };
    Control TextPreview(string name, string text) => CodePreview(new SelectableTextBlock
    { FontFamily = new FontFamily("Cascadia Mono,Consolas,Menlo,monospace"), FontSize = 13 }, name, text);

    Control FileChooser<T>(string title, IEnumerable<T> entries, Func<T, string> path, Action<T> select) where T : class
    {
        var button = Button(title, null);
        button.HorizontalAlignment = HorizontalAlignment.Stretch;
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        void Caption(string name)
        {
            var label = Label(name);
            label.MaxLines = 1;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            var caption = Columns("Auto,*,Auto", Glyph(Folder, "Link"), label, Glyph("M8,4 L14,10 8,16"));
            caption.ColumnSpacing = 10;
            button.Content = caption;
        }
        Caption(L(title));
#if BROWSER
        var menu = new MenuFlyout();
        foreach (var entry in entries)
        {
            var item = new MenuItem { Header = path(entry) };
            item.Click += (_, _) => { Caption(Path.GetFileName(path(entry))); select(entry); };
            menu.Items.Add(item);
        }
        button.Flyout = menu;
#else
        button.Click += async (_, _) =>
        {
            var dialog = new Window
            {
                Title = L(title),
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(620, Bounds.Width * .86),
                Height = Math.Min(530, Bounds.Height * .82),
                MinHeight = 270,
                MinWidth = 330,
                ShowInTaskbar = false,
                Background = Brush("Panel"),
                Foreground = Brush("Ink")
            };
            var search = new TextBox { PlaceholderText = L("Filter files by name or path") };
            var list = new ListBox { Classes = { "inspectorPicker" } };
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
            list.ItemTemplate = new FuncDataTemplate<T>((entry, _) =>
            {
                var name = path(entry).Replace('\\', '/');
                var slash = name.LastIndexOf('/');
                var folder = Label(slash < 0 ? "" : name[..slash], 12, "Muted");
                folder.MaxLines = 2;
                folder.TextTrimming = TextTrimming.CharacterEllipsis;
                folder.IsVisible = slash >= 0;
                var row = Columns("Auto,*", Glyph("M4,1 H12 L17,6 V19 H4 Z M12,1 V6 H17", "Link", 16),
                    Stack(3, Label(name[(slash + 1)..], 14), folder));
                row.ColumnSpacing = 12;
                row.Margin = new(6, 5);
                ToolTip.SetTip(row, name);
                return row;
            });
            var count = Label("", 13, "Muted");
            void Filter()
            {
                var files = entries.Where(x => path(x).Contains(search.Text?.Trim() ?? "", StringComparison.OrdinalIgnoreCase)).ToArray();
                list.ItemsSource = files;
                list.SelectedIndex = files.Length == 0 ? -1 : 0;
                count.Text = $"{files.Length} {L("files")}";
            }
            void Open() { if (list.SelectedItem is T item) dialog.Close(item); }
            var open = Button("Open", Open, true);
            list.SelectionChanged += (_, _) => open.IsEnabled = list.SelectedItem != null;
            list.DoubleTapped += (_, _) => Open();
            dialog.KeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.Close(); else if (e.Key == Key.Enter) Open(); };
            search.TextChanged += (_, _) => Filter();
            Filter();
            var content = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 14 };
            content.Children.Add(search);
            Grid.SetRow(list, 1);
            content.Children.Add(list);
            var actions = Columns("*,Auto", count, Row(Button("Cancel", () => dialog.Close()), open));
            Grid.SetRow(actions, 2);
            content.Children.Add(actions);
            dialog.Content = new Border { Padding = new(18), BorderBrush = Brush("PanelEdge"), BorderThickness = new(1), Child = content };
            dialog.Opened += (_, _) => search.Focus();
            if (await dialog.ShowDialog<T?>(this) is { } chosen)
            {
                Caption(path(chosen).Replace('\\', '/').Split('/').Last());
                ToolTip.SetTip(button, path(chosen));
                select(chosen);
            }
        };
#endif
        return button;
    }

    Control ResourceBrowser(Archive archive, string path, ResourceEntry[] entries, string summary)
    {
        var help = Label(L("Resources are files stored inside this assembly, such as icons, translations or templates."), 13, "Muted");
        if (entries.Length == 0) return Stack(8, help, Label(L("No embedded resources.")), Label(summary, 13, "Muted"));
        ResourceEntry? selected = null;
        var body = PreviewHost();
        Task<byte[]> Read(ResourceEntry item, CancellationToken ct) => Task.Run(() => BinaryBrowser.Resource(archive, path, item), ct);
        var save = Button("Extract file…", () => Work(L("Extracting"), async ct =>
        {
            if (selected is not ResourceEntry item) return;
            var target = await StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = Path.GetFileName(item.Name.Replace('\\', '/')) });
            if (target == null) return;
            var bytes = await Read(item, ct);
            await SaveFile(target, s => s.WriteAsync(bytes, ct).AsTask(), ct);
        }));
        save.IsEnabled = false;
        var picker = FileChooser("Select a resource", entries, x => x.Name, item =>
        {
            selected = item;
            save.IsEnabled = true;
            body.Content = Label(L("Loading…"));
            Work(L("Reading file"), async ct =>
            {
                try
                {
                    var bytes = await Read(item, ct);
                    ct.ThrowIfCancellationRequested();
                    var ext = Path.GetExtension(item.Name).ToLowerInvariant();
                    if (ext is ".png" or ".jpeg" or ".jpg" or ".svg" or ".gif" or ".bmp" or ".webp" or ".ico")
                        body.Content = new Image { Source = PreviewBitmap(bytes, ext), Stretch = Stretch.Uniform };
                    else if (bytes.Take(4096).Contains((byte)0))
                        body.Content = TextPreview("hex", FileSize(bytes.Length) + "\n" + string.Join("\n", bytes.Take(4096).Chunk(16).Select(b => Convert.ToHexString(b))));
                    else body.Content = TextPreview(item.Name, Encoding.UTF8.GetString(bytes, 0, Math.Min(256 << 10, bytes.Length)) +
                        (bytes.Length > 256 << 10 ? "\n" + L("Preview truncated") : ""));
                }
                catch (Exception) when (!ct.IsCancellationRequested) { body.Content = Label(L("Preview unavailable")); }
            });
        });
        var actions = Columns("*,Auto", picker, save);
        actions.ColumnSpacing = 10;
        return Above(Stack(9, help, actions), body);
    }

    internal static Uri? SourceApi(Uri url, Uri server)
    {
        if (url.Scheme != "https" || url.UserInfo + url.Query + url.Fragment != "" || server.Scheme != "https") return null;
        var parts = url.AbsolutePath.TrimStart('/').Split('/').Select(Uri.UnescapeDataString).ToArray();
        if (parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(['/', '\\', '%']) >= 0)) return null;
        static bool Commit(string s) => s.Length is 40 or 64 && s.All(char.IsAsciiHexDigit);
        static string Escape(string value) => Uri.EscapeDataString(value);
        if (server.Authority == "api.github.com" && url.Authority == "raw.githubusercontent.com" &&
            parts.Length >= 4 && Commit(parts[2]))
            return new Uri(server, $"/repos/{Escape(parts[0])}/{Escape(parts[1])}/contents/{string.Join("/", parts.Skip(3).Select(Escape))}?ref={parts[2]}");
        if (server.Authority == "api.github.com") return null;
        int raw = Array.IndexOf(parts, "raw");
        if (url.Authority != server.Authority || raw < 2 || parts.Length <= raw + 2 || !Commit(parts[raw + 1])) return null;
        var project = string.Join("/", parts.Take(parts[raw - 1] == "-" ? raw - 1 : raw));
        return new Uri(server, $"/api/v4/projects/{Escape(project)}/repository/files/{Escape(string.Join("/", parts.Skip(raw + 2)))}/raw?ref={parts[raw + 1]}");
    }

    Control SourceBrowser(List<SourceDocument> docs, string summary, Feed? feed)
    {
        if (docs.Count == 0) return TextPreview("sources", summary);
        SourceDocument? selected = null;
        var body = PreviewHost();
        body.Content = TextPreview("sources", summary);
        var result = Label("", 13, "Muted");
        var auth = new CheckBox { Content = L("Use connected account") };
        var lab = feed == null ? null : GitLabRegistry.Server(feed);
        var hub = feed?.GitHubUser;
        var server = lab != null && accounts.ContainsKey(lab) ? lab :
            hub != null && github.ContainsKey(hub) && GitHubPackages.Owner(feed!.Address) != null ? new Uri("https://api.github.com") : null;
        auth.IsVisible = server != null;
        if (server != null) auth.Content += " · " + server.Authority;
        async Task<byte[]?> Read(SourceDocument doc, bool authenticated, CancellationToken ct)
        {
            if (doc.Embedded != null) return await Task.Run(doc.ReadEmbedded, ct);
            if (doc.Url is not { } url) return null;
            if (!authenticated) return await RemoteImages.Fetch(url, ct);
            if (server == null || SourceApi(url, server) is not { } api) return null;
            using var request = new HttpRequestMessage(HttpMethod.Get, api);
            request.Headers.UserAgent.ParseAdd("NuGetDesktop/1.0");
            if (lab == null) request.Headers.Accept.ParseAdd("application/vnd.github.raw+json");
            request.Headers.Authorization = new("Bearer", lab == null ? github[hub!].Login.Password : await ApiToken(lab, ct));
            using var response = await GitHubPackages.Http.SendAsync(request, ct);
            return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct) : null;
        }
        static string Status(SourceDocument doc, byte[] bytes, bool? matches) => matches switch
        {
            true => "Checksum verified",
            false when doc.MatchesWithOtherLineEndings(bytes) => "Line endings differ",
            false => "Checksum mismatch",
            _ => "Checksum unavailable"
        };
        void Load()
        {
            if (selected is not SourceDocument doc) return;
            body.Content = null;
            result.Text = L("Loading…");
            Work(L("Reading file"), async ct =>
            {
                try
                {
                    var bytes = await Read(doc, auth.IsChecked == true, ct);
                    ct.ThrowIfCancellationRequested();
                    if (bytes == null) { result.Text = L("Source unavailable"); return; }
                    var matches = doc.Matches(bytes);
                    result.Foreground = Brush(matches switch { true => "Pass", false => "Busy", _ => "Muted" });
                    result.Text = (doc.Embedded != null ? L("Embedded") : doc.Url!.Authority) + " · " +
                        L(Status(doc, bytes, matches));
                    body.Content = TextPreview(doc.Path, Encoding.UTF8.GetString(bytes));
                }
                catch (Exception) when (!ct.IsCancellationRequested) { result.Text = L("Source unavailable"); }
            });
        }
        var picker = FileChooser("Select a source file", docs, x => x.Path, doc => { selected = doc; Load(); });
        auth.IsCheckedChanged += (_, _) => Load();
        var verify = Button("Verify sources", () => Work(L("Verify sources"), async ct =>
        {
            var authenticated = auth.IsChecked == true;
            int checkedCount = 0, matched = 0;
            await Task.Yield();
            var failures = new StringBuilder();
            foreach (var doc in docs)
            {
                ct.ThrowIfCancellationRequested();
                if (checkedCount % 10 == 0) await Task.Delay(1, ct);
                result.Text = $"{++checkedCount} / {docs.Count}";
                bool? ok = null;
                string reason = "Source unavailable";
                try
                {
                    if (await Read(doc, authenticated, ct) is { } bytes)
                    {
                        ok = doc.Matches(bytes);
                        reason = Status(doc, bytes, ok);
                    }
                }
                catch (Exception) when (!ct.IsCancellationRequested) { }
                if (ok == true) matched++;
                else failures.AppendLine($"{L(reason)} · {doc.Path}");
            }
            ct.ThrowIfCancellationRequested();
            result.Text = $"{L("Verified")} · {matched} / {docs.Count}";
            body.Content = TextPreview("sources", failures.ToString() + "\n" + summary);
        }));
        var explanation = L("Verify sources downloads linked files and compares their contents with the checksums recorded by the compiler. Embedded files are checked locally.");
        ToolTip.SetTip(verify, explanation);
        return Above(Stack(9, Label(explanation, 13, "Muted"), picker, new WrapPanel { ItemSpacing = 12, Children = { verify, auth } }, result), body);
    }
}
