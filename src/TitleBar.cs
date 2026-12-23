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

    // Leave non-client hit testing to the platform.
    Control WithTitleBar(Control workspace, Frame frame)
    {
        bool mac = frame == Frame.Mac;
        ExtendClientAreaToDecorationsHint = true;
        WindowDecorations = WindowDecorations.BorderOnly;
        ExtendClientAreaTitleBarHeightHint = 44;
        titleIcon = new Image { Width = 28, Height = 28, Source = appIcon };
        var title = Label("NuGet Desktop", 14);
        title.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        var identity = Row(titleIcon, title);
        identity.Margin = new(mac ? 10 : 18, 0, 0, 0);
        identity.VerticalAlignment = VerticalAlignment.Center;
        identity.IsHitTestVisible = false;

        var search = new Button
        {
            Name = "TitleSearch",
            Classes = { "titleSearch" },
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 240,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = Columns("46,*,46", new Border { HorizontalAlignment = HorizontalAlignment.Left, Child = Glyph(SearchIcon, size: 15) },
                new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = Label("Search", 13, "Muted") },
                new Border { HorizontalAlignment = HorizontalAlignment.Right, Child = Label(mac ? "⌘ K" : "Ctrl K", 12, "Muted") })
        };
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
                ? Columns("260,*,260", Row(controls, identity), search, new Border())
                : Columns("210,*,210", identity, search, controls)
        };
        bar.Bind(Border.BackgroundProperty, bar.GetResourceObservable("Canvas"));
        bar.Bind(Border.BorderBrushProperty, bar.GetResourceObservable("Line"));
        WindowDecorationProperties.SetElementRole(bar, WindowDecorationsElementRole.TitleBar);
        bar.AddHandler(PointerPressedEvent, (_, _) =>
        {
            if (!search.IsPointerOver) dismissPalette?.Invoke();
        }, RoutingStrategies.Tunnel);
        if (frame == Frame.Windows && OperatingSystem.IsWindows())
            InstallWindowsHitTest(bar, search, controls);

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

    void InstallWindowsHitTest(Border bar, Button search, StackPanel controls)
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
            if (search.Bounds.Contains(point) || controls.Bounds.Contains(point)) return 0;
            handled = true;
            return caption;
        });
    }
}
