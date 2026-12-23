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
    const string Cube = "M2,5 L10,1 18,5 18,15 10,19 2,15 Z M2,5 L10,9 18,5 M10,9 V19 M6,3 L14,7 V11";
    const string Folder = "M1,5 Q1,3 3,3 H8 L10,6 H17 Q19,6 19,8 V15 Q19,17 17,17 H3 Q1,17 1,15 Z M1,9 H19";
    const string Globe = "M10,1 A9,9 0 1 1 9.99,1 M1,10 H19 M10,1 C4,6 4,14 10,19 C16,14 16,6 10,1";
    const string Down = "M10,1 V13 M5,8 L10,13 15,8 M2,13 V18 H18 V13";
    const string Calendar = "M2,4 H18 V18 H2 Z M6,1 V7 M14,1 V7 M2,9 H18";
    const string Star = "M10,1 L13,7 19,8 14,13 15,19 10,16 5,19 6,13 1,8 7,7 Z";
    const string SearchIcon = "M8,2 A6,6 0 1 1 7.99,2 M12,12 L19,19";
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

    static Grid Columns(string widths, params Control[] children)
    {
        var grid = new Grid { ColumnDefinitions = new(widths) };
        for (int i = 0; i < children.Length; i++) { Grid.SetColumn(children[i], i); grid.Children.Add(children[i]); }
        return grid;
    }

    static Border Chip(string value) => new()
    {
        Background = Brush("AccentSoft"),
        CornerRadius = new(8),
        Padding = new(9, 4),
        Child = Label(value, 12),
        VerticalAlignment = VerticalAlignment.Center
    };

    static Button ActionButton(string text, string path, Action? run, bool primary = false)
    {
        var button = Button(text, run, primary);
        button.Name = string.Concat(text.TrimEnd('…').Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => char.ToUpperInvariant(word[0]) + word[1..]));
        Avalonia.Automation.AutomationProperties.SetName(button, text);
        button.Content = Row(Glyph(path, primary ? "OnAccent" : "Ink"), Label(text, 14, primary ? "OnAccent" : "Ink"));
        return button;
    }

    static readonly HttpClient icons = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 524288 };
    readonly Dictionary<Uri, Task<Bitmap?>> favicons = [];
    static async Task<Bitmap?> FetchIcon(Uri uri)
    {
        try
        {
            var bytes = await icons.GetByteArrayAsync(uri).ConfigureAwait(false);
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
        await iconSlots.WaitAsync();
        try { return await FetchIcon(uri); }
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
        if (iconUrl is { IsAbsoluteUri: true, Scheme: "https", UserInfo: "" } uri)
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
