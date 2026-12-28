using Avalonia.Controls;

namespace NuGetDesktop;

public sealed partial class Shell
{
    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.nugetOpen")]
    private static partial void OpenPackageTab(string id, string version);

    [System.Runtime.InteropServices.JavaScript.JSImport("globalThis.nugetRoute")]
    private static partial string PackageRoute();

    void OpenRoute()
    {
        var parts = PackageRoute().Split('/');
        if (parts is [var id, var version] && id.Length <= 100 && NuGet.Packaging.PackageIdValidator.IsValidPackageId(id)
            && NuGet.Versioning.NuGetVersion.TryParse(version, out var parsed))
            Details(state.Sources[0], id, parsed.ToNormalizedString(), "All packages", () => Browse(null));
        else Browse(null);
    }

    internal enum Frame { Windows, Mac, Linux }
    Image? titleIcon;
    TextBlock? searchCaption;
    Avalonia.Platform.Storage.ILauncher Launcher => Host.Launcher;
    Avalonia.Input.IFocusManager? FocusManager => Host.FocusManager;

    Control WithTitleBar(Control workspace, Frame frame)
    {
        titleIcon = new Image { Width = 28, Height = 28, Source = appIcon };
        var search = Button("Search", () => Palette());
        search.Content = Row(Glyph(SearchIcon, "Ink", 15), searchCaption = Label(L("Search"), 13));
        search.Classes.Add("titleSearch");
        var tools = Columns("Auto,*,Auto", Row(titleIcon, sidebarToggle), new Border(), Row(search, inbox));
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
