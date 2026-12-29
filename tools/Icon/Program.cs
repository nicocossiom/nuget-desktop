using SkiaSharp;
using Svg.Skia;

// Run from the repository root. All containers share the same vector master.
const string stem = "src/Assets/NuGetDesktop";
using var svg = new SKSvg();
var picture = svg.Load(stem + ".svg");
// Reuse the master silhouette and antialiasing. The white mark becomes deep blue,
// while the folder face fades from pearl white to silver below its raised rim.
SKBitmap PearlFolder()
{
    using var folder = SKBitmap.Decode(stem + ".png");
    var result = folder.Resize(new SKImageInfo(336, 336), new SKSamplingOptions(SKFilterMode.Linear));
    var pixels = result.Pixels;
    for (int i = 0; i < pixels.Length; i++)
    {
        var c = pixels[i];
        if (c.Alpha == 0) continue;
        var depth = Math.Clamp((i / result.Width - 55) / 260d, 0, 1);
        var rim = Math.Clamp((c.Green - (143 - 75 * depth)) / 57, 0, 1);
        var mark = Math.Max(0, (c.Red - 10) / 245d);
        byte Channel(int bottom, int edge, int ink)
        {
            var face = 255 + (bottom - 255) * depth;
            var surface = face + (edge - face) * rim;
            return (byte)Math.Round(surface + (ink - surface) * mark);
        }
        pixels[i] = new SKColor(Channel(206, 213, 0), Channel(217, 225, 76), Channel(230, 238, 144), c.Alpha);
    }
    result.Pixels = pixels;
    return result;
}

byte[] Render(int size, bool mac = false, bool dark = false)
{
    // Supersample small taskbar frames so the white dot and the folder rim stay distinct.
    int renderSize = size < 64 ? size * 4 : size;
    using var bitmap = new SKBitmap(renderSize, renderSize);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    canvas.Scale(renderSize / 256f);
    if (mac)
    {
        // Keep the rounded tile inside the Dock's optical bounds.
        var tile = new SKRect(25, 25, 231, 231);
        using var fill = SKShader.CreateLinearGradient(new(128, 25), new(128, 231),
            dark ? [new SKColor(23, 25, 28), SKColors.Black]
                 : [SKColors.White, new SKColor(208, 228, 249)], SKShaderTileMode.Clamp);
        using var shadow = SKImageFilter.CreateDropShadow(0, 3, 4, 4, new SKColor(8, 33, 64, 72));
        using var paint = new SKPaint { IsAntialias = true, Shader = fill, ImageFilter = shadow };
        canvas.DrawRoundRect(tile, 46, 46, paint);
        canvas.Translate(44, 44);
        canvas.Scale(168f / 256);
    }
    if (dark)
    {
        using var pearl = PearlFolder();
        canvas.DrawBitmap(pearl, new SKRect(0, 0, 256, 256));
    }
    else canvas.DrawPicture(picture);
    using var small = renderSize == size ? null : bitmap.Resize(new SKImageInfo(size, size),
        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    using var png = (small ?? bitmap).Encode(SKEncodedImageFormat.Png, 100);
    return png.ToArray();
}

File.WriteAllBytes(stem + ".png", Render(512));
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
var frames = sizes.Select(size => Render(size)).ToArray();
using (var ico = new BinaryWriter(File.Create(stem + ".ico")))
{
    ico.Write((ushort)0);
    ico.Write((ushort)1);
    ico.Write((ushort)sizes.Length);
    int offset = 6 + 16 * sizes.Length;
    for (int i = 0; i < sizes.Length; i++)
    {
        ico.Write((byte)sizes[i]);
        ico.Write((byte)sizes[i]);
        ico.Write((ushort)0);
        ico.Write((ushort)1);
        ico.Write((ushort)32);
        ico.Write(frames[i].Length);
        ico.Write(offset);
        offset += frames[i].Length;
    }
    foreach (var frame in frames) ico.Write(frame);
}

File.WriteAllBytes(stem + ".mac.png", Render(512, mac: true));
File.WriteAllBytes(stem + ".mac.dark.png", Render(512, mac: true, dark: true));
using var icns = new BinaryWriter(File.Create(stem + ".icns"));
void Length(int n) => icns.Write(System.Net.IPAddress.HostToNetworkOrder(n));
icns.Write("icns"u8);
Length(0);
foreach (var (tag, size) in new[] { ("icp4",16), ("icp5",32), ("icp6",64), ("ic07",128),
    ("ic08",256), ("ic09",512), ("ic10",1024), ("ic11",32), ("ic12",64), ("ic13",256), ("ic14",512) })
{
    var frame = Render(size, mac: true);
    icns.Write(System.Text.Encoding.ASCII.GetBytes(tag));
    Length(frame.Length + 8);
    icns.Write(frame);
}
var length = (int)icns.BaseStream.Position;
icns.BaseStream.Position = 4;
Length(length);
