using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace NuGetDesktop;

public sealed partial class Shell
{
    const string Connection = "M1,10 H5 L8,3 12,17 15,10 H19";
    const string Pencil = "M2,18 L3,13 14,2 18,6 7,17 Z M11,5 L15,9";
    const string CheckMark = "M2,10 L8,16 18,4";
    const string Upload = "M10,14 V2 M4,8 L10,2 16,8 M2,13 V18 H18 V13";
    static Control NuGetMark(string color, int size)
    {
        var mark = new Avalonia.Controls.Shapes.Path
        {
            Width = 20, Height = 20,
            Data = Geometry.Parse("F0 M0,2 A2,2 0 1 0 4,2 A2,2 0 1 0 0,2 Z " +
                "M10,4 H14 Q20,4 20,10 V14 Q20,20 14,20 H10 Q4,20 4,14 V10 Q4,4 10,4 Z " +
                "M7,9 A2,2 0 1 0 11,9 A2,2 0 1 0 7,9 Z M10,14 A3.5,3.5 0 1 0 17,14 A3.5,3.5 0 1 0 10,14 Z")
        };
        mark.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, mark.GetResourceObservable(color));
        return new Viewbox { Width = size, Height = size, Child = mark };
    }

    const string Cube = "M2,5 L10,1 18,5 18,15 10,19 2,15 Z M2,5 L10,9 18,5 M10,9 V19 M6,3 L14,7 V11";
    const string Folder = "M1,5 Q1,3 3,3 H8 L10,6 H17 Q19,6 19,8 V15 Q19,17 17,17 H3 Q1,17 1,15 Z M1,9 H19";
    const string Globe = "M10,1 A9,9 0 1 1 9.99,1 M1,10 H19 M10,1 C4,6 4,14 10,19 C16,14 16,6 10,1";
    const string Down = "M10,1 V13 M5,8 L10,13 15,8 M2,13 V18 H18 V13";
    const string Calendar = "M2,4 H18 V18 H2 Z M6,1 V7 M14,1 V7 M2,9 H18";
    const string Star = "M10,1 L13,7 19,8 14,13 15,19 10,16 5,19 6,13 1,8 7,7 Z";
    const string SearchIcon = "M8,2 A6,6 0 1 1 7.99,2 M12,12 L19,19";
    static string PageSymbol(string title) => title switch
    {
        "All packages" => "M2,5 L10,1 18,5 18,15 10,19 2,15 Z M2,5 L10,9 18,5 M10,9 V19",
        "Favorites" => Star,
        "Recent" => "M10,2 A8,8 0 1 1 9.99,2 M10,5 V10 L14,12",
        "Inspect packages" or "Inspect files" => "M9,18 H2 V2 H11 L16,7 V9 M11,2 V7 H16 M12,10 A3.5,3.5 0 1 1 11.99,10 M15,16 L19,20",
        "Settings" => "M2,6 H7 M11,6 H18 M2,14 H11 M15,14 H18 M7,4 H11 V8 H7 Z M11,12 H15 V16 H11 Z",
        "Add source" => "M2,10 H18 M10,2 V18",
        "Publishing history" => Upload,
        "Selected feeds" => SearchIcon,
        "Edit source" => Pencil,
        "License" => "M4,2 H12 L16,6 V18 H4 Z M7,9 H13 M7,13 H13",
        "Compare versions" => "M2,3 H8 V17 H2 Z M12,3 H18 V17 H12 Z",
        _ => Cube
    };

    Control PageHeading(string title, Feed? feed = null)
    {
        var icon = feed == null ? Glyph(PageSymbol(title), "Accent", 25) : ScaledFeedIcon(feed, 25);
        icon.Name = "PageIcon";
        icon.VerticalAlignment = VerticalAlignment.Center;
        var heading = Columns("Auto,*", icon, Label(feed?.Name ?? L(title), 26));
        heading.ColumnSpacing = 11;
        return heading;
    }

    Control ScaledFeedIcon(Feed feed, int size) =>
        new Viewbox { Width = size, Height = size, Child = FeedIcon(feed) };

    static Control Glyph(string data, string color = "Muted", int size = 17)
    {
        var box = new Viewbox
        {
            Width = size,
            Height = size,
            Child = new Avalonia.Controls.Shapes.Path
            {
                Width = 20,
                Height = 20,
                Data = Geometry.Parse(data),

                StrokeThickness = 1.65,
                StrokeLineCap = PenLineCap.Round,
                StrokeJoin = PenLineJoin.Round
            }
        };

        box.Child!.Bind(Avalonia.Controls.Shapes.Shape.StrokeProperty, box.GetResourceObservable(color));
        return box;
    }

    static Grid ResponsivePair(Control first, Control second, double breakpoint = 480)
    {
        var grid = Columns("*,Auto", first, second);
        grid.RowDefinitions = new("Auto,Auto");
        grid.SizeChanged += (_, e) =>
        {
            bool stack = e.NewSize.Width < breakpoint;
            Grid.SetColumn(second, stack ? 0 : 1);
            Grid.SetRow(second, stack ? 1 : 0);
            grid.RowSpacing = stack ? 8 : 0;
        };
        return grid;
    }

    static Grid Columns(string widths, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new(widths) };
        for (int i = 0; i < children.Length; i++) { Grid.SetColumn(children[i], i); grid.Children.Add(children[i]); }
        return grid;
    }

    static Border Chip(string value) => Chip(value, false);

    static Border Chip(string value, bool highlighted)
    {
        var chip = new Border
        {
            CornerRadius = new(8),
            Padding = new(9, 4),
            Child = Label(value, 12, highlighted ? "OnAccent" : "Ink"),
            VerticalAlignment = VerticalAlignment.Center
        };
        chip.Bind(Border.BackgroundProperty, chip.GetResourceObservable(highlighted ? "Accent" : "AccentSoft"));
        return chip;
    }

    static Button ActionButton(string text, string path, Action? run, bool primary = false)
    {
        var button = Button(text, run, primary);
        button.Name = string.Concat(text.TrimEnd('…').Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        Avalonia.Automation.AutomationProperties.SetName(button, L(text));
        button.Content = Row(Glyph(path, primary ? "OnAccent" : "Ink"), Label(L(text), 14, primary ? "OnAccent" : "Ink"));
        return button;
    }

    static readonly HttpClient icons = new(OperatingSystem.IsBrowser() ? new HttpClientHandler() : new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 524288 };
    readonly Dictionary<Uri, Task<Bitmap?>> favicons = [];
    static async Task<Bitmap?> FetchIcon(Uri uri, string? bearer = null, CancellationToken ct = default, PackageDisk? cache = null, bool publicOnly = false)
    {
        try
        {
            async Task<byte[]?> Download()
            {
                if (publicOnly)
                {
                    return await Markdown.RemoteImages.Fetch(uri, ct).ConfigureAwait(false);
                }
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                if (bearer != null) request.Headers.Authorization = new("Bearer", bearer);
                using var response = await icons.SendAsync(request, ct).ConfigureAwait(false);
                return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false) : null;
            }
            var bytes = await (cache == null || bearer != null ? Download() : cache.Image(uri, Download, 524288, ct)).ConfigureAwait(false);
            if (bytes == null) return null;
            using var stream = new MemoryStream(bytes);
            using var codec = SkiaSharp.SKCodec.Create(stream);
            if (codec == null || codec.Info.Width > 1024 || codec.Info.Height > 1024) return null;
            using var input = new MemoryStream(bytes);
            if (Math.Max(codec.Info.Width, codec.Info.Height) <= 104) return new Bitmap(input);
            return codec.Info.Width >= codec.Info.Height
                ? Bitmap.DecodeToWidth(input, 104) : Bitmap.DecodeToHeight(input, 104);
        }
        catch { return null; }
    }

    Control FeedIcon(Feed feed)
    {
        var symbol = state.FeedSymbols.GetValueOrDefault(feed.Address);
        if (symbol == "GitLab" || (symbol is null or "Default" &&
            string.IsNullOrEmpty(state.FeedTints.GetValueOrDefault(feed.Address)) && GitLabRegistry.Server(feed) != null))
            return new Viewbox { Name = "GitLabFeedIcon", Width = 19, Height = 19, Child = GitLabMark() };
        if (symbol == "GitHub") return GitHubMark(19);
        var tinted = Color.TryParse(state.FeedTints.GetValueOrDefault(feed.Address) ?? "", out var color);
        if (tinted || symbol is "Package" or "Folder" or "Globe" or "Star")
        {
            var icon = (Viewbox)Glyph(symbol switch { "Package" => Cube, "Folder" => Folder, "Star" => Star, "Globe" => Globe, _ => feed.Local ? Folder : Globe }, "Muted", 19);
            if (tinted) ((Avalonia.Controls.Shapes.Path)icon.Child!).Stroke = new SolidColorBrush(color);
            return icon;
        }
        if (GitHubPackages.Owner(feed.Address) != null) return GitHubMark(19);
        if (feed.Local) return Glyph(Folder, "Ink", 19);
        var host = new Border { Width = 19, Height = 19, Child = Glyph(Globe) };
        if (feed.Enabled && Uri.TryCreate(feed.Address, UriKind.Absolute, out var address) && address.Scheme == "https")
        {
            var url = new Uri(address, "/favicon.ico");
            if (!favicons.TryGetValue(url, out var task)) favicons[url] = task = FetchIcon(url);
            _ = ShowIcon(host, task);
        }
        return host;
    }

    static async Task ShowIcon(Border host, Task<Bitmap?> task)
    {
        if (await task is { } icon) host.Child = new Image { Source = icon };
    }

    readonly Dictionary<Uri, Task<Bitmap?>> packageIcons = [];
    static readonly SemaphoreSlim iconSlots = new(6);

    async Task<Bitmap?> LoadIcon(Uri uri)
    {
        var ct = lifetime.Token;
        try { await iconSlots.WaitAsync(ct); } catch (OperationCanceledException) { return null; }
        try { return await FetchIcon(uri, ct: ct, cache: state.DiskCache && state.CacheOtherFeeds ? disk : null, publicOnly: !OperatingSystem.IsBrowser() || uri.Host != "api.nuget.org" || !uri.IsDefaultPort); }
        finally { iconSlots.Release(); }
    }

    Border PackageMark(Uri? iconUrl)
    {
        var mark = new Border
        {
            Name = "PackageMark",
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = 52,
            Height = 52,
            Child = Glyph(Cube, "Accent", 32),
            VerticalAlignment = VerticalAlignment.Top
        };
        if (iconUrl is { IsAbsoluteUri: true, Scheme: "https", UserInfo: "" } uri &&
            (state.LoadRemoteImages || OperatingSystem.IsBrowser() && uri.Host == "api.nuget.org" && uri.IsDefaultPort))
        {
            mark.AttachedToVisualTree += (_, _) =>
            {
                if (mark.Child is Image) return;
                if (!packageIcons.TryGetValue(uri, out var task) || task.IsCompletedSuccessfully && task.Result == null)
                {
                    if (packageIcons.Count >= 128) packageIcons.Remove(packageIcons.Keys.First());
                    packageIcons[uri] = task = LoadIcon(uri);
                }
                _ = ShowIcon(mark, task);
            };
        }
        return mark;
    }
}
