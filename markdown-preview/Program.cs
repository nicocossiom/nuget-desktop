using Avalonia;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using NuGetDesktop;
using NuGetDesktop.Markdown;

sealed class Preview : Application
{
    static string source = "";
    public override void Initialize() => Styles.Add(new FluentTheme());

    [STAThread]
    public static void Main(string[] args)
    {
        var compare = args.FirstOrDefault() is "--compare" or "--compare-editor";
        var capture = compare || args.FirstOrDefault() == "--png";
        source = File.ReadAllText(args.ElementAtOrDefault(capture ? 4 : 0) ?? Path.Combine(AppContext.BaseDirectory, "Sample.md"));
        var builder = AppBuilder.Configure<Preview>();
        if (!capture)
        {
            builder.UsePlatformDetect().StartWithClassicDesktopLifetime(args);
            return;
        }

        builder.UseSkia().UseHeadless(new() { UseHeadlessDrawing = false }).SetupWithoutStarting();
        var window = new Window { Width = int.Parse(args[3]), Height = 1080 };
        window.Content = compare ? Playground(window, args[2]) : Render(window, args[2], source);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var wait = System.Diagnostics.Stopwatch.StartNew();
        while (wait.Elapsed < TimeSpan.FromSeconds(9) && window.GetVisualDescendants().Any(b => b is Grid { Tag: "LoadingVideoPreview" } or HyperlinkButton { Tag: "LoadingMarkdownImage" } or TextBlock { Text: "Drawing diagram…" }))
        {
            Thread.Sleep(20);
            Dispatcher.UIThread.RunJobs();
        }
        using var bitmap = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered");
        bitmap.Save(args[1], new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
        window.Close();
    }

    static Control Render(Window window, string theme, string text)
    {
        Themes.Apply(Current!, theme);
        IBrush Brush(string key) => (IBrush)Current!.Resources[key]!;
        window.Background = Brush("Canvas");
        return new MarkdownView(text, Brush, async value =>
        {
            if (window.Clipboard is { } clipboard) await clipboard.SetTextAsync(value);
        }, readImage: name => name == "demo.jpg" ? File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name)) : null,
            readVideo: name => name == "demo.mp4" ? File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, name)) : null)
        { Margin = new(20) };
    }

    static Control Playground(Window window, string theme)
    {
        var editor = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Text = source,
            FontFamily = new("Consolas,Menlo,monospace"), FontSize = 14, Padding = new(14),
            BorderThickness = new(0), CornerRadius = new(0)
        };
        var themes = new ComboBox { ItemsSource = Themes.All.Select(t => t.Id).ToArray(), SelectedItem = theme, Width = 172 };
        var edit = new CheckBox { Content = "Show source", IsChecked = true };
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 18, Margin = new(16, 10),
            Children = { themes, edit }
        };
        var native = new ScrollViewer();
        var body = new Grid { ColumnDefinitions = new("0,*") };
        Border Pane(int index, string title, Control control)
        {
            var heading = new TextBlock { Text = title, FontSize = 14, FontWeight = FontWeight.SemiBold, Margin = new(16, 10) };
            heading.Bind(TextBlock.ForegroundProperty, window.GetResourceObservable("Ink"));
            var header = new Border { Child = heading, BorderThickness = new(0, 1) };
            header.Bind(Border.BackgroundProperty, window.GetResourceObservable("Panel"));
            header.Bind(Border.BorderBrushProperty, window.GetResourceObservable("Line"));
            DockPanel.SetDock(header, Dock.Top);
            var pane = new Border
            {
                BorderThickness = new(index == 0 ? 0 : 1, 0, 0, 0),
                Child = new DockPanel { Children = { header, control } }
            };
            pane.Bind(Border.BorderBrushProperty, window.GetResourceObservable("Line"));
            Grid.SetColumn(pane, index);
            body.Children.Add(pane);
            return pane;
        }
        var input = Pane(0, "Markdown", editor);
        Pane(1, "NuGet Desktop", native);
        void Layout()
        {
            input.IsVisible = edit.IsChecked == true;
            body.ColumnDefinitions[0].Width = input.IsVisible ? new GridLength(0.75, GridUnitType.Star) : new GridLength(0);
        }
        Layout();
        edit.IsCheckedChanged += (_, _) => Layout();

        void Refresh()
        {
            var id = (string?)themes.SelectedItem ?? "dark";
            var text = editor.Text ?? "";
            source = text;
            native.Content = Render(window, id, text);
        }
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
        timer.Tick += (_, _) => { timer.Stop(); Refresh(); };
        editor.TextChanged += (_, _) =>
        {
            timer.Stop();
            if (editor.Text != source) timer.Start();
        };
        themes.SelectionChanged += (_, _) => Refresh();
        window.Closed += (_, _) => timer.Stop();
        Refresh();
        DockPanel.SetDock(toolbar, Dock.Top);
        return new DockPanel { Children = { toolbar, body } };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new Window { Title = "Markdown playground", Width = 1360, Height = 880, MinWidth = 720 };
            window.Content = Playground(window, "dark");
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }
}
