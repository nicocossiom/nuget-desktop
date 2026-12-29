using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace NuGetDesktop;

public sealed partial class Shell
{
    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.nugetOpen")]
    private static partial void OpenPackageTab(string address, string id, string version);

    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.nugetRoute")]
    private static partial string PackageRoute();

    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.nugetLoadRendering")]
    private static partial Task LoadRendering();

    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.nugetOfflineLaunch")]
    private static partial bool OfflineLaunch();

    void OpenRoute()
    {
        if (OfflineLaunch())
        {
            LocalPackages();
            status.Text = L("Offline. Reconnect to search feeds.");
            return;
        }
        var parts = PackageRoute().Split('/');
        var address = parts.Length == 3 ? Uri.UnescapeDataString(parts[2]) : BrowserPreferences.PublicFeed;
        var feed = state.Sources.Find(f => f.Enabled && f.Address == address);
        if (feed != null && parts is ["", "", _]) Browse(feed);
        else if (feed != null && parts is [var id, var version, ..] && id.Length <= 100 && NuGet.Packaging.PackageIdValidator.IsValidPackageId(id)
            && NuGet.Versioning.NuGetVersion.TryParse(version, out var parsed))
            Details(feed, id, parsed.ToNormalizedString(), "All packages", () => Browse(null));
        else Browse(null);
    }

    readonly Dictionary<string, IStorageFile> selectedFiles = new(StringComparer.Ordinal);

    static async Task<Archive> ReadBrowserFile(IStorageFile file, CancellationToken token)
    {
        await using var input = await file.OpenReadAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await input.ReadAsync(chunk, token)) > 0)
        {
            if (buffer.Length + read > Archive.MaxBytes) throw new InvalidDataException("Package exceeds 128 MiB.");
            buffer.Write(chunk, 0, read);
        }
        return new Archive(buffer.GetBuffer(), file.Name.EndsWith(".snupkg", StringComparison.OrdinalIgnoreCase), (int)buffer.Length);
    }

    internal enum Frame { Windows, Mac, Linux }
    Image? titleIcon;
    Avalonia.Platform.Storage.ILauncher Launcher => Host.Launcher;
    Avalonia.Input.IFocusManager? FocusManager => Host.FocusManager;

    Border tabHost = null!;

    Control WithTitleBar(Control workspace, Frame frame)
    {
        titleIcon = new Image { Width = 28, Height = 28, Source = appIcon };
        tabHost = TitleTabs();
        var tools = Columns("Auto,*,Auto", TitleIdentity(titleIcon), tabHost, inbox);
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < CompactWidth;
            tools.ColumnSpacing = compact ? 2 : 18;
            tools.Margin = new(compact ? 6 : 14, 4);
        };
        tools.Height = 40;
        tools.Margin = new(14, 4);
        var layout = new Grid { RowDefinitions = new("Auto,*") };
        layout.Children.Add(tools);
        Grid.SetRow(workspace, 1);
        layout.Children.Add(workspace);
        return layout;
    }
    TopLevel Host => TopLevel.GetTopLevel(this)!;
    Avalonia.Input.Platform.IClipboard? Clipboard => Host.Clipboard;
    Avalonia.Platform.Storage.IStorageProvider StorageProvider => Host.StorageProvider;
}
