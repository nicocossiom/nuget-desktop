using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Mermaider;
using Mermaider.Models;
using SkiaSharp;
using Svg.Skia;

namespace NuGetDesktop.Markdown;

public static partial class VectorImages
{
    internal readonly record struct RasterizedBitmap(Bitmap Bitmap, int Width, int Height, float Scale);

    static readonly SemaphoreSlim Layout = new(2);
    static readonly XmlReaderSettings SafeXml = new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = 1_000_000
    };

    [GeneratedRegex(@"^url\(#[\w-]+\)$")]
    private static partial Regex LocalUrlRefRegex();

    internal static bool IsSvg(byte[] data)
    {
        var slice = data.AsSpan(0, Math.Min(data.Length, 1024));
        int offset = 0;
        while (offset <= slice.Length - 4)
        {
            int lt = slice[offset..].IndexOf((byte)'<');
            if (lt < 0) return false;
            int idx = offset + lt;
            if (idx > slice.Length - 4) return false;
            if ((slice[idx + 1] | 0x20) == 's'
                && (slice[idx + 2] | 0x20) == 'v'
                && (slice[idx + 3] | 0x20) == 'g')
                return true;
            offset = idx + 1;
        }
        return false;
    }

    internal static async Task<RasterizedBitmap> DiagramBitmap(string code, Color bg, Color fg)
    {
        if (code.Length > 16000) throw new InvalidDataException();
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        await Layout.WaitAsync().ConfigureAwait(false);
        try
        {
            var svg = MermaidRenderer.RenderSvg(code, new Mermaider.Models.RenderOptions
            {
                Font = "Segoe UI", Bg = Hex(bg), Fg = Hex(fg), Line = Hex(fg), Elevation = 0,
                Limits = ResourceLimits.Default with { RenderDeadline = TimeSpan.FromSeconds(3) }
            });
            return RasterizeToBitmap(DiagramColors.Flatten(svg), 1);
        }
        finally { Layout.Release(); }
    }

    public static Bitmap PreviewSvg(byte[] data) => BadgeBitmap(data).Bitmap;

    internal static RasterizedBitmap BadgeBitmap(byte[] data)
    {
        if (data.Length > 256 * 1024) throw new InvalidDataException();
        return RasterizeToBitmap(Encoding.UTF8.GetString(data), 3);
    }

    static bool IsAllowedElement(string localName) => localName is "svg" or "g" or "defs" or "rect" or "path"
        or "circle" or "ellipse" or "line" or "polyline" or "polygon" or "text" or "tspan"
        or "linearGradient" or "radialGradient" or "stop" or "clipPath" or "marker" or "title" or "desc" or "a";

    static bool IsPaintOrRefContainer(string localName) => localName is "marker" or "clipPath" or "linearGradient" or "radialGradient";

    static void CountRemovedSubtree(XElement element, int depth, ref int remaining)
    {
        for (var node = element.FirstNode; node != null; node = node.NextNode)
        {
            if (node is not XElement child) continue;
            int childDepth = depth + 1;
            if (--remaining < 0 || childDepth >= 32) throw new InvalidDataException();
            CountRemovedSubtree(child, childDepth, ref remaining);
        }
    }

    static void Sanitize(XElement element, int depth, ref int remaining, bool inPaintOrRef)
    {
        if (--remaining < 0 || depth >= 32) throw new InvalidDataException();
        var localName = element.Name.LocalName;
        if (!IsAllowedElement(localName))
        {
            CountRemovedSubtree(element, depth, ref remaining);
            element.Remove();
            return;
        }
        bool nextInPaintOrRef = inPaintOrRef || IsPaintOrRefContainer(localName);
        for (var attr = element.FirstAttribute; attr != null;)
        {
            var next = attr.NextAttribute;
            if (!attr.IsNamespaceDeclaration)
            {
                var name = attr.Name.LocalName;
                if (name is "href" or "src" or "style" or "base" or "filter"
                    || name.StartsWith("on", StringComparison.OrdinalIgnoreCase)
                    || (attr.Value.Contains("url", StringComparison.OrdinalIgnoreCase)
                        && (nextInPaintOrRef || !LocalUrlRefRegex().IsMatch(attr.Value))))
                {
                    attr.Remove();
                }
            }
            attr = next;
        }
        for (var node = element.FirstNode; node != null;)
        {
            var next = node.NextNode;
            if (node is XElement child)
                Sanitize(child, depth + 1, ref remaining, nextInPaintOrRef);
            node = next;
        }
    }

    // Only static drawing primitives. No external resources, CSS, scripts or nested documents.
    static RasterizedBitmap RasterizeToBitmap(string svg, float density)
    {
        using var reader = XmlReader.Create(new StringReader(svg.TrimStart('\uFEFF')), SafeXml);
        var root = XElement.Load(reader);
        if (root.Name.LocalName != "svg") throw new InvalidDataException();
        int remaining = 4000;
        Sanitize(root, 0, ref remaining, false);

        using var vector = new SKSvg();
        using var sanitizedReader = root.CreateReader();
        var picture = vector.Load(sanitizedReader) ?? throw new InvalidDataException();
        var rect = picture.CullRect;
        if (!(rect.Width > 0 && rect.Height > 0 && rect.Width <= 8192 && rect.Height <= 8192)) throw new InvalidDataException();
        float scale = Math.Min(density, Math.Min(2400 / rect.Width, 1800 / rect.Height));
        int width = (int)Math.Ceiling(rect.Width * scale);
        int height = (int)Math.Ceiling(rect.Height * scale);
        if (width <= 0 || height <= 0 || width > 4096 || height > 4096) throw new InvalidDataException();

        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var skBitmap = new SKBitmap(info);
        using (var canvas = new SKCanvas(skBitmap))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(scale);
            canvas.Translate(-rect.Left, -rect.Top);
            canvas.DrawPicture(picture);
        }
        var bitmap = new Bitmap(
            PixelFormat.Bgra8888,
            AlphaFormat.Premul,
            skBitmap.GetPixels(),
            new PixelSize(width, height),
            new Vector(96, 96),
            skBitmap.RowBytes);
        return new RasterizedBitmap(bitmap, width, height, scale);
    }
}
