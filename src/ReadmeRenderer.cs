using Avalonia.Input.Platform;
using NuGetDesktop.Markdown;

namespace NuGetDesktop;

public sealed partial class Shell
{
    internal MarkdownView PackageReadme(Archive package, string path) =>
        new(package.Preview(path), Brush, value => Work("Copying", async _ =>
        {
            if (Clipboard == null) return;
            await Clipboard.SetTextAsync(value);
            status.Text = "Copied";
        }), name => package.Files.Contains(name) ? package.Read(name, 2 * 1024 * 1024) : null, path, state.LoadRemoteImages,
            fetchImage: state.DiskCache && state.CacheOtherFeeds ? (uri, ct) => disk.Image(uri, () => RemoteImages.Fetch(uri, ct), 2 * 1024 * 1024, ct) : null,
            readVideo: name => package.Files.Contains(name) ? package.Read(name, Archive.MaxBytes) : null)
        { Name = "PackageReadme" };
}
