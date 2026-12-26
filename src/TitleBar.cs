using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;

namespace NuGetDesktop;

public sealed partial class Shell
{
    internal enum Frame { Windows, Mac, Linux }
    Image? titleIcon;
    TextBlock? searchCaption;

    // Leave non-client hit testing to the platform.
    Control WithTitleBar(Control workspace, Frame frame)
    {
        bool mac = frame == Frame.Mac;
        ExtendClientAreaToDecorationsHint = true;
        WindowDecorations = WindowDecorations.BorderOnly;
        ExtendClientAreaTitleBarHeightHint = 44;
        titleIcon = new Image { Width = 28, Height = 28, Source = appIcon };
        var identity = Row(titleIcon, sidebarToggle);
        identity.Margin = new(mac ? 8 : 14, 0, 10, 0);
        identity.VerticalAlignment = VerticalAlignment.Center;
        titleIcon.IsHitTestVisible = false;
        Avalonia.Automation.AutomationProperties.SetName(titleIcon, "NuGet Desktop");
        WindowDecorationProperties.SetElementRole(sidebarToggle, WindowDecorationsElementRole.User);
        var tabs = TitleTabs();
        shortcutHint = Label(state.Shortcuts.ContainsKey("Palette") ? ShortcutText("Palette") : mac ? "⌘ K" : "Ctrl K", 11, "Ink");
        var key = new Border
        {
            Padding = new(5, 1), CornerRadius = new(4), BorderThickness = new(1,1,1,2), Child = shortcutHint,
            VerticalAlignment = VerticalAlignment.Center
        };
        key.Bind(Border.BorderBrushProperty, key.GetResourceObservable("PanelEdge"));
        key.Bind(Border.BackgroundProperty, key.GetResourceObservable("Raised"));
        var content = Row(Glyph(SearchIcon, "Ink", 15), searchCaption = Label(L("Search"), 13), key);
        content.Spacing = 7;
        var search = new Button
        {
            Name = "TitleSearch", Classes = { "titleSearch" }, VerticalAlignment = VerticalAlignment.Center,
            Content = content
        };
        var actions = Row(search, inbox);
        actions.Spacing = 6;
        actions.Margin = new(0, 0, mac ? 12 : 6, 0);
        WindowDecorationProperties.SetElementRole(actions, WindowDecorationsElementRole.User);
        shortcutHint.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetName(search, "Search packages and commands");
        WindowDecorationProperties.SetElementRole(search, WindowDecorationsElementRole.User);
        search.Click += (_, _) =>
        {
            if (dismissPalette != null) dismissPalette();
            else Palette();
        };

        Button Caption(WindowDecorationsElementRole role, string label, Action action)
        {
            var button = new Button { Name = role.ToString(), Classes = { "caption" }, Focusable = false };
            if (mac) button.Classes.Add("traffic");
            if (frame == Frame.Linux) button.Classes.Add("linux");
            AutomationProperties.SetName(button, label);
            ToolTip.SetTip(button, label);
            WindowDecorationProperties.SetElementRole(button, role);
            button.Click += (_, _) => action();
            return button;
        }

        var minimize = Caption(WindowDecorationsElementRole.MinimizeButton, "Minimize",
            () => WindowState = WindowState.Minimized);
        var maximize = Caption(WindowDecorationsElementRole.MaximizeButton, "Maximize",
            () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized);
        var close = Caption(WindowDecorationsElementRole.CloseButton, "Close", Close);
        if (!mac) close.Classes.Add("close");
        minimize.Content = CaptionIcon(frame, "\uE921", "M0,5 H12 V6.5 H0 Z", "#FFBD44");
        close.Content = CaptionIcon(frame, "\uE8BB", "M0,1.2 L1.2,0 6,4.8 10.8,0 12,1.2 7.2,6 12,10.8 10.8,12 6,7.2 1.2,12 0,10.8 4.8,6 Z", "#FF605C");
        var controls = mac ? Row(close, minimize, maximize) : Row(minimize, maximize, close);
        controls.Spacing = 0;
        controls.HorizontalAlignment = mac ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        if (mac) controls.Margin = new(12, 0, 0, 0);
        if (frame == Frame.Linux) controls.Margin = new(0, 0, 8, 0);
        var bar = new Border
        {
            Name = "TitleBar",
            Height = 45,
            BorderThickness = new(0, 0, 0, 1),
            Child = mac
                ? Columns("Auto,Auto,*,42,Auto", controls, identity, tabs, new Border(), actions)
                : Columns("Auto,*,42,Auto,Auto", identity, tabs, new Border(), actions, controls)
        };
        bar.Bind(Border.BackgroundProperty, bar.GetResourceObservable("Canvas"));
        bar.Bind(Border.BorderBrushProperty, bar.GetResourceObservable("Line"));
        WindowDecorationProperties.SetElementRole(bar, WindowDecorationsElementRole.TitleBar);
        bar.AddHandler(PointerPressedEvent, (_, _) =>
        {
            if (!search.IsPointerOver) dismissPalette?.Invoke();
        }, RoutingStrategies.Tunnel);
        if (frame == Frame.Windows && OperatingSystem.IsWindows())
            InstallWindowsHitTest(bar, sidebarToggle, tabs.Child!, actions, controls);

        void SyncState()
        {
            bar.IsVisible = WindowState != WindowState.FullScreen;
            var expanded = WindowState == WindowState.Maximized;
            maximize.Content = CaptionIcon(frame, expanded ? "\uE923" : "\uE922",
                mac ? (expanded ? "M0,0 L5,5 H0 Z M10,10 L5,5 H10 Z" : "M0,0 H8 L0,8 Z M10,10 H2 L10,2 Z") :
                expanded ? "M3,0 H12 V9 H10 V2 H3 Z M0,3 H9 V12 H0 Z M1.5,4.5 V10.5 H7.5 V4.5 Z" :
                "M0,0 H12 V12 H0 Z M1.5,1.5 V10.5 H10.5 V1.5 Z", "#28C840");
            var label = expanded ? "Restore" : "Maximize";
            AutomationProperties.SetName(maximize, label);
            ToolTip.SetTip(maximize, label);
        }
        PropertyChanged += (_, e) => { if (e.Property == WindowStateProperty) SyncState(); };
        SyncState();
        Grid.SetRow(workspace, 1);
        return new Grid { RowDefinitions = new("Auto,*"), Children = { bar, workspace } };
    }

    static Control CaptionIcon(Frame frame, string windowsGlyph, string path, string light)
    {
        if (frame == Frame.Windows)
            return new TextBlock { Classes = { "caption" }, Text = windowsGlyph };
        var symbol = new PathIcon { Data = Geometry.Parse(path), Width = 12, Height = 12 };
        if (frame == Frame.Linux) return symbol;
        symbol.Width = 7;
        symbol.Height = 7;
        symbol.Foreground = Brushes.Black;
        return new Border
        {
            Width = 13,
            Height = 13,
            CornerRadius = new(7),
            Background = SolidColorBrush.Parse(light),
            Child = symbol
        };
    }

    void InstallWindowsHitTest(Border bar, params Control[] interactive)
    {
        // BorderOnly can report HTCLIENT over custom decorations. Let Windows
        // handle caption drags, double clicks and the system menu on empty space.
        Win32Properties.AddWndProcHookCallback(this, (nint _, uint message, nint _, nint position, ref bool handled) =>
        {
            const uint hitTest = 0x84;
            const int caption = 2;
            if (message != hitTest || !bar.IsVisible || paletteLayer.IsVisible) return 0;
            var point = bar.PointToClient(new PixelPoint((short)position, (short)(position >> 16)));
            var edge = WindowState == WindowState.Maximized ? 0 : 8;
            if (point.Y < edge || point.Y >= bar.Bounds.Height || point.X < edge || point.X >= bar.Bounds.Width - edge)
                return 0;
            foreach (var control in interactive)
                if (bar.TranslatePoint(point, control) is { } local && new Rect(control.Bounds.Size).Contains(local))
                    return 0;
            handled = true;
            return caption;
        });
    }
}
