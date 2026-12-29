#if !BROWSER
using Avalonia.Controls;
using Avalonia.Input;

namespace NuGetDesktop;

public sealed partial class Shell
{
    void InstallMacMenu()
    {
        NativeMenuItem Item(string title, Action run, Key? key = null)
        {
            var item = new NativeMenuItem(L(title));
            if (key.HasValue) item.Gesture = new KeyGesture(key.Value, KeyModifiers.Meta);
            item.Click += (_, _) =>
            {
                if (!IsEnabled || recording != null || publishLayer.IsVisible || paletteLayer.IsVisible) return;
                if (tabLayer.IsVisible) HideTabs();
                if (feedLayer.IsVisible) CloseFeeds();
                if (drawer.IsVisible) CloseDrawer();
                run();
            };
            return item;
        }

        var menu = new NativeMenu();
        void Section(string title, params NativeMenuItemBase[] entries)
        {
            var section = new NativeMenu();
            foreach (var entry in entries) section.Items.Add(entry);
            menu.Items.Add(new NativeMenuItem(L(title)) { Menu = section });
        }

        Section("File",
            Item("New tab", () => NewTab(), Key.T),
            Item("Open local package…", Choose, Key.O),
            new NativeMenuItemSeparator(),
            Item("Close tab", () => { if (documents.Count > 1) CloseTab(selectedDocument); else Close(); }, Key.W));
        Section("View",
            Item("Search packages and commands", Palette),
            new NativeMenuItemSeparator(),
            Item("All packages", () => ShowSearch(new(null, "", Landing: true))),
            Item("Favorites", () => Saved(true)),
            Item("Recent", () => Saved(false)),
            Item("Inspect packages", LocalPackages),
            new NativeMenuItemSeparator(),
            Item("Settings", SettingsPage, Key.OemComma));
        Section("Help",
            Item("NuGet Desktop Help", () => Work("Opening help", async _ =>
                await Launcher.LaunchUriAsync(new Uri("https://github.com/nicocossiom/nuget-desktop#readme")))),
            Item("Keyboard shortcuts", () => OpenSettings("Shortcuts")),
            Item("About", () => OpenSettings("About")));
        NativeMenu.SetMenu(this, menu);
    }
}
#endif
