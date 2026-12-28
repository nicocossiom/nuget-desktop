using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Markdig;
using Markdig.Extensions.Tables;
using Markdig.Extensions.TaskLists;
using Markdig.Syntax;
using Markdig.Syntax.Inlines;
using TextMateSharp.Grammars;

namespace NuGetDesktop.Markdown;

/// <summary>A native Markdown document. Relative images use the archive reader. Public HTTPS images load on attachment.</summary>
public sealed partial class MarkdownView : ContentControl
{
    public static InlineCollection? HighlightFile(string path, string text, Color background)
    {
        if (OperatingSystem.IsBrowser()) return null;
        var extension = System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
        var language = extension switch
        {
            "nuspec" or "psmdcp" or "rels" or "props" or "targets" or "config" or "csproj" or "fsproj" or "vbproj" or "axaml" or "xaml" => "xml",
            "dll" or "exe" or "pdb" or "p7s" => null,
            _ => extension
        };
        var dark = background.R * 299 + background.G * 587 + background.B * 114 < 128000;
        return CodeHighlight.TryCreateInlines(text, language, dark ? ThemeName.DarkPlus : ThemeName.LightPlus);
    }
    [GeneratedRegex("""<(?:video|source)\b[^>]*?\ssrc\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex VideoSrcRegex();

    [GeneratedRegex("""<video\b[^>]*?\sposter\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex VideoPosterRegex();

    [GeneratedRegex("""<source\b[^>]*>""", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex SourceTagRegex();

    [GeneratedRegex("""\sheight\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex HeightAttrRegex();

    [GeneratedRegex("""\ssrc\s*=\s*["']([^"']+)["']""", RegexOptions.IgnoreCase | RegexOptions.NonBacktracking)]
    private static partial Regex SrcAttrRegex();

    public MarkdownView(string markdown, Func<string, IBrush> brush, Action<string> copyCode,
        Func<string, byte[]?>? readImage = null, string path = "README.md",
        bool loadRemoteImages = true, Func<Uri, CancellationToken, Task<byte[]?>>? fetchImage = null,
        Func<string, byte[]?>? readVideo = null, HttpClient? videoTransport = null)
    {
        Background = Brushes.Transparent;
        EnableSelection(copyCode);
        EnableMenu(brush, copyCode);
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Top;
        Content = new Renderer(brush, copyCode, readImage, path, loadRemoteImages ? fetchImage ?? RemoteImages.Fetch : null, readVideo, videoTransport).Render(markdown);
    }

    sealed class InlineLink : HyperlinkButton
    {
        protected override Type StyleKeyOverride => typeof(HyperlinkButton);

        protected override Size MeasureOverride(Size availableSize)
        {
            var size = base.MeasureOverride(availableSize);
            if (Content is TextBlock label && label.TextLayout.TextLines.Count > 0)
            {
                var baseline = label.TextLayout.TextLines[0].Baseline;
                if (TextBlock.GetBaselineOffset(this) != baseline)
                    TextBlock.SetBaselineOffset(this, baseline);
            }
            return size;
        }
    }

    // Avalonia measures inline controls with infinite width. Constrain them to the
    // paragraph so a long link or a diagram cannot widen the whole document.
    sealed class Paragraph : DocumentText
    {
        List<(Control Child, double Limit)>? embedded;

        public void AddEmbedded(Control child, double limit) => (embedded ??= []).Add((child, limit));

        protected override Size MeasureOverride(Size availableSize)
        {
            if (embedded != null)
            {
                for (int i = 0; i < embedded.Count; i++)
                {
                    var (child, limit) = embedded[i];
                    var maxWidth = Math.Min(availableSize.Width, limit);
                    if (child.MaxWidth != maxWidth) child.MaxWidth = maxWidth;
                    // Place short badges on the cap-height centre of the surrounding text.
                    if (child is Image or InlineLink { Content: Image })
                    {
                        child.Measure(new Size(maxWidth, double.PositiveInfinity));
                        var height = child.DesiredSize.Height;
                        var baseline = height <= 2 * FontSize ? height / 2 + FontSize * .35 : height;
                        if (TextBlock.GetBaselineOffset(child) != baseline)
                            TextBlock.SetBaselineOffset(child, baseline);
                    }
                }
            }
            return base.MeasureOverride(availableSize);
        }
    }

    // A horizontal ScrollViewer normally measures its content unbounded. Give
    // star columns a viewport to share before falling back to horizontal scroll.
    sealed class TableViewport(Grid grid) : ScrollViewer
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            var width = double.IsFinite(availableSize.Width) ? Math.Max(grid.MinWidth, availableSize.Width) : double.NaN;
            if (!width.Equals(grid.Width)) grid.Width = width;
            return base.MeasureOverride(availableSize);
        }
    }

    sealed class Renderer(Func<string, IBrush> brush, Action<string> copyCode, Func<string, byte[]?>? readImage, string path, Func<Uri, CancellationToken, Task<byte[]?>>? fetch, Func<string, byte[]?>? readVideo, HttpClient? videoTransport)
    {
        static StackPanel Stack(double spacing) => new() { Spacing = spacing };

        static StackPanel Stack(double spacing, Control first)
        {
            var panel = new StackPanel { Spacing = spacing };
            panel.Children.Add(first);
            return panel;
        }

        static StackPanel Stack(double spacing, Control first, Control second)
        {
            var panel = new StackPanel { Spacing = spacing };
            panel.Children.Add(first);
            panel.Children.Add(second);
            return panel;
        }

        static Grid Columns(GridLength leftWidth, GridLength rightWidth, Control left, Control right)
        {
            Grid.SetColumn(right, 1);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition(leftWidth));
            grid.ColumnDefinitions.Add(new ColumnDefinition(rightWidth));
            grid.Children.Add(left);
            grid.Children.Add(right);
            return grid;
        }

        readonly Dictionary<string, IBrush> brushCache = new(12, StringComparer.Ordinal);
        IBrush Brush(string key)
        {
            if (!brushCache.TryGetValue(key, out var cached))
                brushCache[key] = cached = brush(key);
            return cached;
        }

        TextBlock Label(string value, double size, string color) => new()
        {
            Text = value, FontSize = size, Foreground = Brush(color), TextTrimming = TextTrimming.CharacterEllipsis
        };

        static readonly MarkdownPipeline Pipeline = new MarkdownPipelineBuilder()
            .UseTaskLists().UsePipeTables().UseAutoLinks().UseEmphasisExtras().Build();
        static readonly FontFamily Mono = new("Cascadia Mono,Consolas,Menlo,monospace");
        readonly Avalonia.Input.Cursor textCursor = new(Avalonia.Input.StandardCursorType.Ibeam);
        readonly Avalonia.Input.Cursor linkCursor = new(Avalonia.Input.StandardCursorType.Hand);
        readonly Uri archiveOrigin = new("https://archive.invalid/" + path.TrimStart('/'));
        ThemeName? codeTheme;
        Geometry? checkGeometry;
        Geometry? missingImageGeometry;
        TextDecorationCollection? underlineDecoration;
        TextDecorationCollection? strikethroughDecoration;
        int budget = 3000;
        int diagramCount;
        int imagePixels = 6_000_000;

        ThemeName CodeTheme
        {
            get
            {
                if (codeTheme is { } cached) return cached;
                var panel = (Brush("Panel") as ISolidColorBrush)?.Color ?? Colors.White;
                var resolved = panel.R * 299 + panel.G * 587 + panel.B * 114 < 128000 ? ThemeName.DarkPlus : ThemeName.LightPlus;
                codeTheme = resolved;
                return resolved;
            }
        }

        bool TryReservePixels(int pixels)
        {
            if (pixels <= 0) return false;
            while (true)
            {
                int current = Volatile.Read(ref imagePixels);
                if (pixels > current) return false;
                if (Interlocked.CompareExchange(ref imagePixels, current - pixels, current) == current)
                    return true;
            }
        }

        void RefundPixels(int pixels)
        {
            if (pixels > 0) Interlocked.Add(ref imagePixels, pixels);
        }

        public Control Render(string markdown)
        {
            var document = Markdig.Markdown.Parse(markdown, Pipeline);
            var view = Blocks(document);
            if (budget <= 0) view.Children.Add(Label("Preview shortened.", 13, "Muted"));
            return view;
        }

        Control? RenderBlock(Block block, bool afterContent) => block switch
        {
            HeadingBlock h => Heading(h, afterContent),
            ParagraphBlock p when p.Inline?.FirstChild is LinkInline { NextSibling: null } link => Video(link.Url) ?? Text(p),
            ParagraphBlock p when p.Inline?.FirstChild is HtmlInline tag && tag.Tag.StartsWith("<video", StringComparison.OrdinalIgnoreCase)
                => HtmlVideo(p.Lines.ToString()) ?? HtmlVideo(ConcatHtmlInlines(p.Inline)) ?? Text(p),
            ParagraphBlock p => Text(p),
            HtmlBlock html => HtmlVideo(html.Lines.ToString()),
            CodeBlock c => Code(c),
            QuoteBlock q => new Border { BorderBrush = Brush("Accent"), BorderThickness = new(3, 0, 0, 0), Padding = new(14, 8), Background = Brush("AccentSoft"), Child = Blocks(q) },
            ThematicBreakBlock => new Border { Height = 1, Background = Brush("Line") },
            ListBlock l => List(l),
            Table t => GridTable(t),
            ContainerBlock nested => Blocks(nested),
            _ => null
        };

        static string ConcatHtmlInlines(ContainerInline inline)
        {
            var sb = new StringBuilder();
            foreach (var item in inline)
                if (item is HtmlInline h) sb.Append(h.Tag);
            return sb.ToString();
        }

        StackPanel Blocks(ContainerBlock blocks)
        {
            var view = Stack(blocks is ListItemBlock ? 5 : 12);
            foreach (var block in blocks)
            {
                if (--budget <= 0) break;
                if (RenderBlock(block, view.Children.Count > 0) is { } child)
                    view.Children.Add(child);
            }
            return view;
        }

        Control? SingleOrBlocks(ContainerBlock container)
        {
            if (container.Count == 1)
            {
                if (--budget <= 0) return null;
                return RenderBlock(container[0], false);
            }
            return Blocks(container);
        }

        Control? HtmlVideo(string html)
        {
            if (OperatingSystem.IsBrowser()) return null;
            if (!html.AsSpan().TrimStart().StartsWith("<video", StringComparison.OrdinalIgnoreCase)) return null;
            var match = VideoSrcRegex().Match(html);
            if (!match.Success) return null;
            var poster = VideoPosterRegex().Match(html);
            var cover = poster.Success ? Image(System.Net.WebUtility.HtmlDecode(poster.Groups[1].Value)) : null;
            Dictionary<int, VideoSource>? options = null;
            foreach (Match tag in SourceTagRegex().Matches(html))
            {
                var heightMatch = HeightAttrRegex().Match(tag.Value);
                if (!heightMatch.Success) continue;
                var srcMatch = SrcAttrRegex().Match(tag.Value);
                if (!srcMatch.Success) continue;
                if (!int.TryParse(System.Net.WebUtility.HtmlDecode(heightMatch.Groups[1].Value), out int height) || height is <= 0 or > 1080 ||
                    !Uri.TryCreate(System.Net.WebUtility.HtmlDecode(srcMatch.Groups[1].Value), UriKind.Absolute, out var address) || !RemoteImages.Allowed(address)) continue;
                if (VideoFormat(address) is { } format)
                {
                    options ??= [];
                    options.TryAdd(height, new(height, address, format));
                }
            }
            if (options is { Count: > 1 })
            {
                var sources = options.Values.OrderByDescending(x => x.Height).ToArray();
                return new VideoViewer("Video from " + sources[0].Url.Host, sources[0].Format, sources[0].Url,
                    null, Brush, videoTransport, cover, sources);
            }
            return Video(System.Net.WebUtility.HtmlDecode(match.Groups[1].Value), cover);
        }

        static string? VideoFormat(Uri uri)
        {
            var ext = Path.GetExtension(uri.AbsolutePath.AsSpan());
            if (ext.Equals(".mp4", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".m4v", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".mov", StringComparison.OrdinalIgnoreCase))
                return "mov";
            if (ext.Equals(".webm", StringComparison.OrdinalIgnoreCase)
                || ext.Equals(".mkv", StringComparison.OrdinalIgnoreCase))
                return "matroska";
            return null;
        }

        static bool HasInvalidArchivePath(string name)
        {
            if (name.Contains('\\') || name.Contains(':')) return true;
            var span = name.AsSpan();
            while (true)
            {
                int slash = span.IndexOf('/');
                var segment = slash < 0 ? span : span[..slash];
                if (segment.IsEmpty || segment.SequenceEqual(".") || segment.SequenceEqual("..")) return true;
                if (slash < 0) return false;
                span = span[(slash + 1)..];
            }
        }

        Control? Video(string? url, Control? poster = null)
        {
            if (OperatingSystem.IsBrowser()) return null;
            if (string.IsNullOrEmpty(url)) return null;
            if (!Uri.TryCreate(archiveOrigin, url, out var uri)) return null;
            if (HostedVideo.Provider(uri) is { } provider)
                return new VideoViewer(provider, "hosted", uri, null, Brush, videoTransport, poster,
                    previewFetch: provider == "YouTube" && fetch != null && remoteCount++ < 24 ? fetch : null,
                    decode: Decode);
            var format = VideoFormat(uri);
            if (format == null) return null;
            if (Uri.TryCreate(url, UriKind.Absolute, out _))
                return RemoteImages.Allowed(uri) ? new VideoViewer($"Video from {uri.Host}", format, uri, null, Brush, videoTransport, poster) : null;
            if (readVideo == null || uri.Host != archiveOrigin.Host || url.StartsWith('/') || url.Contains(':')) return null;
            var name = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
            if (HasInvalidArchivePath(name)) return null;
            return new VideoViewer(Path.GetFileName(name), format, null, () => readVideo(name), Brush, poster: poster);
        }

        Control Heading(HeadingBlock heading, bool afterContent)
        {
            var size = heading.Level switch { 1 => 25, 2 => 21, 3 => 18, 4 => 16, _ => 15 };
            var title = Text(heading, size, true);
            title.Margin = new(0, afterContent ? 9 : 0, 0, 0);
            if (heading.Level > 2) return title;
            return new Border
            {
                BorderBrush = Brush("Line"), BorderThickness = new(0, 0, 0, 1),
                Padding = new(0, 0, 0, 7), Child = title
            };
        }

        Control List(ListBlock list)
        {
            var rows = Stack(6);
            int index = int.TryParse(list.OrderedStart, out var start) ? start : 1;
            foreach (var block in list)
            {
                if (block is not ListItemBlock item) continue;
                if (--budget <= 0) break;
                var task = (item.Count > 0 ? item[0] as ParagraphBlock : null)?.Inline?.FirstChild as TaskList;
                Control marker;
                if (task == null)
                {
                    var prefix = Label(list.IsOrdered ? $"{index++}." : "•", 15, "Muted");
                    prefix.TextAlignment = TextAlignment.Right;
                    marker = prefix;
                }
                else
                {
                    marker = new Border
                    {
                        Width = 14, Height = 14, CornerRadius = new(3),
                        BorderBrush = Brush(task.Checked ? "Accent" : "Muted"), BorderThickness = new(1),
                        Background = task.Checked ? Brush("Accent") : null,
                        Child = task.Checked ? new Avalonia.Controls.Shapes.Path
                        {
                            Data = checkGeometry ??= Geometry.Parse("M1,6 L5,10 L11,2"),
                            Stroke = Brush("OnAccent"), StrokeThickness = 1.7
                        } : null
                    };
                    Avalonia.Automation.AutomationProperties.SetName(marker, task.Checked ? "Completed" : "Incomplete");
                }
                marker.Margin = new(5, task == null ? 0 : 3, 9, 0);
                marker.MinWidth = 10;
                marker.VerticalAlignment = VerticalAlignment.Top;
                var content = SingleOrBlocks(item) ?? Stack(5);
                rows.Children.Add(Columns(GridLength.Auto, GridLength.Star, marker, content));
            }
            return rows;
        }

        Control GridTable(Table table)
        {
            int width = Math.Clamp(table.ColumnDefinitions.Count, 1, 24);
            var columns = new ColumnDefinitions();
            for (int c = 0; c < width; c++) columns.Add(new ColumnDefinition(1, GridUnitType.Star));
            var grid = new Grid { Name = "ReadmeTable", ColumnDefinitions = columns, MinWidth = width * 80 };
            int rowIndex = 0;
            foreach (var block in table)
            {
                if (block is not TableRow row) continue;
                if (--budget <= 0) break;
                int column = 0;
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                var rowBg = Brush(row.IsHeader ? "Raised" : "Canvas");
                var lineBrush = Brush("Line");
                foreach (var cellBlock in row)
                {
                    if (cellBlock is not TableCell cell) continue;
                    if (column >= width) break;
                    if (--budget <= 0) break;
                    var alignment = column < table.ColumnDefinitions.Count ? table.ColumnDefinitions[column].Alignment : null;
                    var textAlign = alignment switch
                    {
                        TableColumnAlign.Center => TextAlignment.Center,
                        TableColumnAlign.Right => TextAlignment.Right,
                        _ => TextAlignment.Left
                    };
                    Control? content = SingleOrBlocks(cell);
                    if (content is TextBlock singleLabel)
                    {
                        singleLabel.HorizontalAlignment = HorizontalAlignment.Stretch;
                        singleLabel.FontSize = 14;
                        if (row.IsHeader) singleLabel.FontWeight = FontWeight.SemiBold;
                        singleLabel.TextAlignment = textAlign;
                    }
                    else if (content is StackPanel panel)
                    {
                        panel.HorizontalAlignment = HorizontalAlignment.Stretch;
                        for (int i = 0; i < panel.Children.Count; i++)
                        {
                            if (panel.Children[i] is TextBlock label)
                            {
                                label.FontSize = 14;
                                if (row.IsHeader) label.FontWeight = FontWeight.SemiBold;
                                label.TextAlignment = textAlign;
                            }
                        }
                    }
                    var box = new Border
                    {
                        Child = content, Padding = new(6, 8),
                        Background = rowBg,
                        BorderBrush = lineBrush,
                        BorderThickness = new(column == 0 ? 1 : 0, rowIndex == 0 ? 1 : 0, 1, 1)
                    };
                    Grid.SetRow(box, rowIndex); Grid.SetColumn(box, column++);
                    grid.Children.Add(box);
                }
                rowIndex++;
            }
            return new TableViewport(grid)
            {
                Content = grid, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        static ScrollViewer CodeViewport(Control child) => new()
        {
            Content = new Border { Padding = new(0, 0, 0, 8), Child = child },
            AllowAutoHide = false,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        Control Code(CodeBlock block)
        {
            string value = block.Lines.ToString();
            var text = new DocumentText { Cursor = textCursor, FontFamily = Mono, FontSize = 13, Foreground = Brush("Ink"), SelectionBrush = Brush("TextSelection") };
            text.LineSpacing = 3;
            var fence = block as FencedCodeBlock;
            var info = fence?.Info;
            bool diagram = string.Equals(info, "mermaid", StringComparison.OrdinalIgnoreCase);
            if (!OperatingSystem.IsBrowser() && !diagram && CodeHighlight.TryCreateInlines(value, info, CodeTheme) is { } highlighted)
                text.Inlines = highlighted;
            else
                text.Text = value;
            var copy = new Button
            {
                Name = "CopyCode", Content = "Copy code", FontSize = 12,
                MinHeight = 0, Padding = new(9, 4), Foreground = Brush("Ink"),
                Background = Brush("Canvas"), BorderBrush = Brush("Line"), BorderThickness = new(1)
            };
            var viewport = CodeViewport(text);
            var wrap = new CheckBox
            {
                Name = "WrapCode", Content = "Wrap", FontSize = 12, MinHeight = 0,
                VerticalAlignment = VerticalAlignment.Center, Foreground = Brush("Ink")
            };
            ToolTip.SetTip(wrap, "Wrap long lines");
            wrap.IsCheckedChanged += (_, _) =>
            {
                bool on = wrap.IsChecked == true;
                viewport.HorizontalScrollBarVisibility = on ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
                viewport.Offset = default;
                text.TextWrapping = on ? TextWrapping.Wrap : TextWrapping.NoWrap;
            };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { wrap, copy } };
            var copyAction = copyCode;
            copy.Click += (_, _) => copyAction(value);
            var body = Stack(8, viewport);
            if (diagram && diagramCount++ < 12) AddDiagram(body, viewport, wrap, actions, value, fence!.Arguments);
            var language = Label(string.IsNullOrWhiteSpace(info) ? "Code" : info, 12, "Muted");
            language.VerticalAlignment = VerticalAlignment.Center;
            var header = new Border
            {
                Child = Columns(GridLength.Star, GridLength.Auto, language, actions), Padding = new(13, 6, 8, 6),
                Background = Brush("Raised"), BorderBrush = Brush("Line"), BorderThickness = new(0, 0, 0, 1)
            };
            return new Border
            {
                Background = Brush("Panel"), BorderBrush = Brush("Line"), BorderThickness = new(1),
                CornerRadius = new(7), ClipToBounds = true,
                Child = Stack(0, header, new Border { Padding = new(13, 12, 13, 4), Child = body })
            };
        }

        void AddDiagram(StackPanel body, Control source, CheckBox wrap, StackPanel actions, string value, string? caption)
        {
            var status = Label("Drawing diagram…", 12, "Muted");
            body.Children.Insert(0, status);
            var show = new CheckBox { Content = "Source", Name = "DiagramSource", FontSize = 12, Foreground = Brush("Ink"), VerticalAlignment = VerticalAlignment.Center, MinHeight = 0 };
            actions.Children.Insert(0, show);
            show.IsVisible = false;
            var background = (Brush("Panel") as ISolidColorBrush)?.Color ?? Colors.White;
            var foreground = (Brush("Ink") as ISolidColorBrush)?.Color ?? Colors.Black;
            bool started = false;
            body.AttachedToVisualTree += async (_, _) =>
            {
                if (started) return;
                started = true;
                try
                {
                    var raster = await Task.Run(() => VectorImages.DiagramBitmap(value, background, foreground));
                    int pixels = raster.Width * raster.Height;
                    if (!TryReservePixels(pixels))
                    {
                        raster.Bitmap.Dispose();
                        throw new InvalidDataException();
                    }
                    var image = CreateImageControl(raster.Bitmap, raster.Width, raster.Height, raster.Scale);
                    image.Name = "MermaidDiagram";
                    image.HorizontalAlignment = HorizontalAlignment.Center;
                    var preview = Stack(6, image);
                    if (!string.IsNullOrWhiteSpace(caption)) preview.Children.Add(Label(caption, 13, "Muted"));
                    body.Children[0] = preview;
                    show.IsVisible = true;
                    wrap.IsVisible = source.IsVisible = false;
                    show.IsCheckedChanged += (_, _) =>
                    {
                        wrap.IsVisible = source.IsVisible = show.IsChecked == true;
                        preview.IsVisible = !source.IsVisible;
                    };
                }
                catch { status.Text = "Diagram unavailable. Showing Mermaid source."; }
            };
        }

        static bool IsBreakTag(string tag)
        {
            var span = tag.AsSpan().TrimEnd();
            if (span.Length < 3 || span[0] != '<') return false;
            int end = span.Length;
            while (end > 0 && (span[end - 1] == '>' || span[end - 1] == ' ')) end--;
            while (end > 0 && (span[end - 1] == '/' || span[end - 1] == ' ')) end--;
            span = span[1..end].Trim();
            return span.Equals("br", StringComparison.OrdinalIgnoreCase);
        }

        static string ExtractCaption(LinkInline link)
        {
            if (link.FirstChild is LiteralInline { NextSibling: null } single)
                return single.Content.ToString();
            var sb = new StringBuilder();
            void Walk(ContainerInline container)
            {
                foreach (var child in container)
                {
                    switch (child)
                    {
                        case LiteralInline t: sb.Append(t.Content.Text, t.Content.Start, t.Content.Length); break;
                        case CodeInline c: sb.Append(c.Content); break;
                        case HtmlEntityInline e: sb.Append(e.Transcoded.Text, e.Transcoded.Start, e.Transcoded.Length); break;
                        case ContainerInline nested: Walk(nested); break;
                    }
                }
            }
            Walk(link);
            return sb.ToString();
        }

        Control Text(LeafBlock leaf, double size = 15, bool heading = false)
        {
            var text = new Paragraph
            {
                Cursor = textCursor,
                TextWrapping = TextWrapping.Wrap,
                FontSize = size,
                Foreground = Brush("Ink"),
                FontWeight = heading ? FontWeight.SemiBold : FontWeight.Normal,
                SelectionBrush = Brush("TextSelection"),
                LineSpacing = heading ? 2 : 4
            };
            if (leaf.Inline is { } inline)
            {
                StringBuilder? plain = null;
                InlineCollection? inlines = null;
                AppendRoot(text, ref inlines, ref plain, inline);
                if (inlines != null)
                {
                    if (plain is { Length: > 0 }) inlines.Add(new Run(plain.ToString()));
                    text.Inlines = inlines;
                }
                else if (plain is { Length: > 0 })
                {
                    text.Text = plain.ToString();
                }
            }
            return text;
        }

        void AppendRoot(Paragraph text, ref InlineCollection? output, ref StringBuilder? plain, ContainerInline content)
        {
            foreach (var inline in content)
            {
                if (--budget <= 0) return;
                switch (inline)
                {
                    case HtmlInline html when IsBreakTag(html.Tag):
                        (plain ??= new StringBuilder()).Append('\n'); break;
                    case LiteralInline literal:
                        if (literal.Content.Length > 0)
                            (plain ??= new StringBuilder()).Append(literal.Content.Text, literal.Content.Start, literal.Content.Length);
                        break;
                    case HtmlEntityInline entity:
                        if (entity.Transcoded.Length > 0)
                            (plain ??= new StringBuilder()).Append(entity.Transcoded.Text, entity.Transcoded.Start, entity.Transcoded.Length);
                        break;
                    case LineBreakInline br:
                        (plain ??= new StringBuilder()).Append(br.IsHard ? '\n' : ' '); break;
                    case CodeInline code:
                        EnsureOutput(ref output, ref plain).Add(new Run(code.Content) { FontFamily = Mono, Background = Brush("AccentSoft") }); break;
                    case EmphasisInline em:
                        var span = BuildEmphasis(text, em);
                        EnsureOutput(ref output, ref plain).Add(span); break;
                    case LinkInline link:
                        HandleLink(text, EnsureOutput(ref output, ref plain), link); break;
                    case AutolinkInline auto:
                        var target = EnsureOutput(ref output, ref plain);
                        if (!Link(text, target, auto.Url, auto.Url, false)) target.Add(new Run(auto.Url));
                        break;
                    case ContainerInline nested:
                        AppendRoot(text, ref output, ref plain, nested); break;
                }
            }

            static InlineCollection EnsureOutput(ref InlineCollection? output, ref StringBuilder? plain)
            {
                output ??= new InlineCollection();
                if (plain is { Length: > 0 })
                {
                    output.Add(new Run(plain.ToString()));
                    plain.Clear();
                }
                return output;
            }
        }

        Span BuildEmphasis(Paragraph text, EmphasisInline em)
        {
            var span = new Span();
            if (em.DelimiterChar == '~') span.TextDecorations = strikethroughDecoration ??= [new TextDecoration { Location = TextDecorationLocation.Strikethrough }];
            else if (em.DelimiterCount >= 2) span.FontWeight = FontWeight.Bold;
            else span.FontStyle = FontStyle.Italic;
            StringBuilder? plain = null;
            AppendInto(text, span.Inlines, ref plain, em);
            if (plain is { Length: > 0 }) span.Inlines.Add(new Run(plain.ToString()));
            return span;
        }

        void HandleLink(Paragraph text, InlineCollection output, LinkInline link)
        {
            var caption = ExtractCaption(link);
            if (!link.IsImage && link.FirstChild is LinkInline { IsImage: true, NextSibling: null } linked &&
                Link(text, output, link.Url, caption, true, linked.Url)) return;
            if (link.IsImage && Image(link.Url) is { } picture)
            {
                ToolTip.SetTip(picture, caption);
                text.AddEmbedded(picture, picture.MaxWidth);
                output.Add(picture);
            }
            else if (!Link(text, output, link.Url, caption, link.IsImage))
            {
                if (link.IsImage) output.Add(MissingImage(caption));
                else
                {
                    StringBuilder? plain = null;
                    AppendInto(text, output, ref plain, link);
                    if (plain is { Length: > 0 }) output.Add(new Run(plain.ToString()));
                }
            }
        }

        void AppendInto(Paragraph text, InlineCollection output, ref StringBuilder? plain, ContainerInline content)
        {
            foreach (var inline in content)
            {
                if (--budget <= 0) return;
                switch (inline)
                {
                    case HtmlInline html when IsBreakTag(html.Tag):
                        (plain ??= new StringBuilder()).Append('\n'); break;
                    case LiteralInline literal:
                        if (literal.Content.Length > 0)
                            (plain ??= new StringBuilder()).Append(literal.Content.Text, literal.Content.Start, literal.Content.Length);
                        break;
                    case HtmlEntityInline entity:
                        if (entity.Transcoded.Length > 0)
                            (plain ??= new StringBuilder()).Append(entity.Transcoded.Text, entity.Transcoded.Start, entity.Transcoded.Length);
                        break;
                    case LineBreakInline br:
                        (plain ??= new StringBuilder()).Append(br.IsHard ? '\n' : ' '); break;
                    case CodeInline code:
                        Flush(output, ref plain);
                        output.Add(new Run(code.Content) { FontFamily = Mono, Background = Brush("AccentSoft") }); break;
                    case EmphasisInline em:
                        Flush(output, ref plain);
                        output.Add(BuildEmphasis(text, em)); break;
                    case LinkInline link:
                        Flush(output, ref plain);
                        HandleLink(text, output, link); break;
                    case AutolinkInline auto:
                        Flush(output, ref plain);
                        if (!Link(text, output, auto.Url, auto.Url, false)) output.Add(new Run(auto.Url));
                        break;
                    case ContainerInline nested:
                        AppendInto(text, output, ref plain, nested); break;
                }
            }

            static void Flush(InlineCollection output, ref StringBuilder? plain)
            {
                if (plain is { Length: > 0 })
                {
                    output.Add(new Run(plain.ToString()));
                    plain.Clear();
                }
            }
        }

        bool Link(Paragraph text, InlineCollection output, string? url, string caption, bool image, string? linkedSource = null)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http") || uri.UserInfo != "") return false;
            if (string.IsNullOrWhiteSpace(caption)) caption = uri.Host;
            var label = Label(image ? $"View image · {caption}" : caption, text.FontSize, "Link");
            label.FontWeight = text.FontWeight;
            label.TextTrimming = TextTrimming.None;
            label.TextWrapping = TextWrapping.Wrap;
            label.TextDecorations = underlineDecoration ??= [new TextDecoration { Location = TextDecorationLocation.Underline }];
            var button = new InlineLink
            {
                Cursor = linkCursor,
                Content = label, NavigateUri = uri, Padding = new(0), BorderThickness = new(0), MinHeight = 0,
                MinWidth = 0, Foreground = Brush("Link"),
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            if (linkedSource != null && Image(linkedSource) is { } local)
                button.Content = local;
            else if (image && fetch != null && Uri.TryCreate(linkedSource ?? url, UriKind.Absolute, out var source)
                && RemoteImages.Allowed(source) && remoteCount++ < 24)
                LoadRemote(text, button, label, source, caption, fetch);
            text.AddEmbedded(button, image ? 800 : 680);

            ToolTip.SetTip(button, uri.AbsoluteUri);
            output.Add(button); return true;
        }

        int remoteCount;

        void LoadRemote(Paragraph text, HyperlinkButton button, TextBlock label, Uri uri, string caption,
            Func<Uri, CancellationToken, Task<byte[]?>> load)
        {
            void Failure()
            {
                button.Content = MissingImage(caption);
                ToolTip.SetTip(button, $"Image unavailable · {caption}\n{uri.Host}");
                text.InvalidateMeasure();
            }
            CancellationTokenSource? active = null;
            bool finished = false;
            text.DetachedFromVisualTree += (_, _) => active?.Cancel();
            text.AttachedToVisualTree += async (_, _) =>
            {
                if (finished || active is { IsCancellationRequested: false }) return;
                using var request = new CancellationTokenSource();
                active = request;
                button.Tag = "LoadingMarkdownImage";
                label.Text = $"Loading · {caption}";
                try
                {
                    var pending = load(uri, request.Token);
                    DecodedImage? decoded;
                    if (pending.IsCompleted)
                    {
                        var bytes = await pending;
                        if (request.IsCancellationRequested) return;
                        decoded = DecodeBitmap(bytes);
                    }
                    else
                    {
                        decoded = await Task.Run(async () =>
                        {
                            var bytes = await pending.ConfigureAwait(false);
                            return request.IsCancellationRequested ? null : DecodeBitmap(bytes);
                        });
                        if (request.IsCancellationRequested)
                        {
                            if (decoded is { } stale)
                            {
                                stale.Bitmap.Dispose();
                                RefundPixels(stale.Pixels);
                            }
                            return;
                        }
                    }
                    if (decoded is { } ready)
                    {
                        button.Content = CreateImageControl(ready.Bitmap, ready.Width, ready.Height, ready.Density);
                        Avalonia.Automation.AutomationProperties.SetName(button, caption);
                        text.InvalidateMeasure();
                    }
                    else Failure();
                }
                catch (Exception)
                {
                    if (!request.IsCancellationRequested) Failure();
                }
                finally
                {
                    if (active == request)
                    {
                        button.Tag = null;
                        finished = !request.IsCancellationRequested;
                        active = null;
                    }
                }
            };
        }

        Control MissingImage(string caption)
        {
            var icon = new Border
            {
                Name = "MissingImage", Width = 32, Height = 26, CornerRadius = new(4),
                BorderBrush = Brush("Line"), BorderThickness = new(1), Background = Brush("Raised"),
                Child = new Avalonia.Controls.Shapes.Path
                {
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    Width = 18, Height = 16, Stroke = Brush("Muted"), StrokeThickness = 1.4,
                    Data = missingImageGeometry ??= Geometry.Parse("M2,11 V2 H16 V5 M16,9 V14 H6 M3,10 L6,7 8,9 M10,11 L12,9 16,13 M1,16 L17,0")
                }
            };
            var description = string.IsNullOrWhiteSpace(caption) ? "Image unavailable" : $"Image unavailable · {caption}";
            ToolTip.SetTip(icon, description);
            Avalonia.Automation.AutomationProperties.SetName(icon, description);
            return icon;
        }

        Control? Image(string? url)
        {
            if (readImage == null || string.IsNullOrEmpty(url) || url.StartsWith('/') || url.Contains(':') || Volatile.Read(ref imagePixels) <= 0) return null;
            try
            {
                // Resolve only within the package. Never read a path from the host file system.
                var uri = new Uri(archiveOrigin, url);
                if (uri.Host != archiveOrigin.Host) return null;
                var name = Uri.UnescapeDataString(uri.AbsolutePath.TrimStart('/'));
                if (HasInvalidArchivePath(name)) return null;
                return Decode(readImage(name));
            }
            catch { return null; }
        }

        readonly record struct DecodedImage(Bitmap Bitmap, int Width, int Height, float Density, int Pixels);

        static Image CreateImageControl(Bitmap bitmap, int width, int height, float density)
        {
            var image = new Image
            {
                Source = bitmap,
                MaxWidth = Math.Min(width / density, 800),
                MaxHeight = Math.Min(height / density, 460),
                Stretch = Stretch.Uniform
            };
            RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
            return image;
        }

        DecodedImage? DecodeBitmap(byte[]? bytes)
        {
            try
            {
                if (bytes == null || bytes.Length > 2 * 1024 * 1024) return null;
                if (VectorImages.IsSvg(bytes))
                {
                    var raster = VectorImages.BadgeBitmap(bytes);
                    int svgPixels = raster.Width * raster.Height;
                    if (!TryReservePixels(svgPixels))
                    {
                        raster.Bitmap.Dispose();
                        return null;
                    }
                    return new DecodedImage(raster.Bitmap, raster.Width, raster.Height, raster.Scale, svgPixels);
                }
                int width, height;
                using (var probe = new MemoryStream(bytes, writable: false))
                using (var codec = SkiaSharp.SKCodec.Create(probe))
                {
                    if (codec == null || codec.Info.Width <= 0 || codec.Info.Height <= 0 || codec.Info.Width > 4096 || codec.Info.Height > 4096) return null;
                    width = codec.Info.Width;
                    height = codec.Info.Height;
                }
                int pixels = width * height;
                if (!TryReservePixels(pixels)) return null;
                try
                {
                    using var stream = new MemoryStream(bytes, writable: false);
                    var bitmap = width <= 2400 ? new Bitmap(stream) : Bitmap.DecodeToWidth(stream, 2400);
                    return new DecodedImage(bitmap, width, height, 1f, pixels);
                }
                catch
                {
                    RefundPixels(pixels);
                    return null;
                }
            }
            catch { return null; }
        }

        Image? Decode(byte[]? bytes) => DecodeBitmap(bytes) is { } ready
            ? CreateImageControl(ready.Bitmap, ready.Width, ready.Height, ready.Density)
            : null;
    }
}
