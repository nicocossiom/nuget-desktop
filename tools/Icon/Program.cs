using SkiaSharp;
using Svg.Skia;

// Run from the repository root. All containers share the same vector master.
const string stem = "src/Assets/NuGetDesktop";
using var svg = new SKSvg();
var picture = svg.Load(stem + ".svg");
byte[] Render(int size)
{
    // Supersample small taskbar frames so the white dot and the folder rim stay distinct.
    int renderSize = size < 64 ? size * 4 : size;
    using var bitmap = new SKBitmap(renderSize, renderSize);
    using var canvas = new SKCanvas(bitmap);
    canvas.Clear(SKColors.Transparent);
    canvas.Scale(renderSize / 256f);
    canvas.DrawPicture(picture);
    using var small = renderSize == size ? null : bitmap.Resize(new SKImageInfo(size, size),
        new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
    using var png = (small ?? bitmap).Encode(SKEncodedImageFormat.Png, 100);
    return png.ToArray();
}

File.WriteAllBytes(stem + ".png", Render(512));
int[] sizes = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256];
var frames = sizes.Select(Render).ToArray();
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

using var icns = new BinaryWriter(File.Create(stem + ".icns"));
void Length(int n) => icns.Write(System.Net.IPAddress.HostToNetworkOrder(n));
icns.Write("icns"u8);
Length(0);
foreach (var (tag, size) in new[] { ("icp4",16), ("icp5",32), ("icp6",64), ("ic07",128),
    ("ic08",256), ("ic09",512), ("ic10",1024), ("ic11",32), ("ic12",64), ("ic13",256), ("ic14",512) })
{
    var frame = Render(size);
    icns.Write(System.Text.Encoding.ASCII.GetBytes(tag));
    Length(frame.Length + 8);
    icns.Write(frame);
}
var length = (int)icns.BaseStream.Position;
icns.BaseStream.Position = 4;
Length(length);
