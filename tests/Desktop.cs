using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NuGetDesktop;
using Xunit;

[CollectionDefinition("Avalonia")]
public class AvaloniaCollection : ICollectionFixture<DesktopFixture> { }

public sealed class DesktopFixture : IDisposable
{
    public HeadlessUnitTestSession Session { get; } = HeadlessUnitTestSession.StartNew(typeof(Desktop));
    public DirectoryInfo Root { get; } = Directory.CreateTempSubdirectory("NuGetDesktop-tests-");
    public string Profile() => Path.Combine(Root.FullName, Guid.NewGuid().ToString("N"), "preferences.json");
    public void Dispose()
    {
        Session.Dispose();
        Root.Delete(true);
    }
}

[Collection("Avalonia")]
public class Desktop(DesktopFixture desktopFixture)
{
    [Fact]
    public async Task OnlyMacIconChangesBackgroundWithTheme()
    {
        await desktopFixture.Session.Dispatch<bool>(async () =>
        {
            foreach (var frame in new[] { Shell.Frame.Mac, Shell.Frame.Windows, Shell.Frame.Linux })
            {
                var prefs = new Preferences { FileName = desktopFixture.Profile(), Theme = "light" };
                var shell = new Shell(prefs, "", frame);
                shell.Show();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                var logo = shell.GetVisualDescendants().OfType<Image>().Single(image =>
                    Avalonia.Automation.AutomationProperties.GetName(image) == "NuGet Desktop");
                SkiaSharp.SKColor Pixel(int x, int y)
                {
                    using var png = new MemoryStream();
                    ((Avalonia.Media.Imaging.Bitmap)logo.Source!).Save(png, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                    using var bitmap = SkiaSharp.SKBitmap.Decode(png.ToArray());
                    return bitmap.GetPixel(x, y);
                }
                var light = Pixel(256, 75);
                prefs.Theme = "dark";
                shell.ApplyAppearance();
                if (frame == Shell.Frame.Mac)
                {
                    Assert.True(light.Red > 220);
                    Assert.True(Pixel(256, 75).Red < 30);
                    Assert.True(Pixel(125, 210).Red > 220);
                    Assert.Equal(new SkiaSharp.SKColor(0, 76, 144), Pixel(270, 245));
                }
                else Assert.Equal(light, Pixel(256, 75));
                shell.Close();
            }
            return true;
        }, default);
    }

    [Fact]
    public void AdapterSelectionUsesNameAndFallsBackToDefault()
    {
        Assert.Equal("pci-0000_02_00_0", GraphicsAdapters.MesaDevice("0000:02:00.0"));
        Assert.Null(GraphicsAdapters.MesaDevice("0000:02:00.x"));
        Avalonia.Platform.PlatformGraphicsDeviceAdapterDescription[] devices =
            [new() { Description = "Integrated" }, new() { Description = "Discrete" }];
        Assert.Equal(1, GraphicsAdapters.Select(devices, "Discrete"));
        Assert.Equal(0, GraphicsAdapters.Select(devices, "Unplugged"));
    }

    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });

    [Fact]
    public async Task ShortcutAndIntegrationSettings()
    {
        var session = desktopFixture.Session;
        await session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "black");
            var root = Directory.CreateTempSubdirectory();
            var file = Path.Combine(root.FullName, "settings.json");
            var shell = new Shell(new Preferences { FileName = file });
            shell.Show();
            void Click(string name) => shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name)
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            void Tab(string name)
            {
                shell.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Name == name).IsChecked = true;
                Dispatcher.UIThread.RunJobs();
            }
            try
            {
                await Task.Delay(80);
                Click("NavSettings");
                Tab("SettingsIntegrations");
                var add = shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "AddIntegration");
                var popup = (MenuFlyout)add.Flyout!;
                popup.ShowAt(add);
                popup.Items.OfType<MenuItem>().Single(b => b.Name == "AddGitLab").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(shell.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "GitLabServer" && t.IsEffectivelyVisible);
                popup.ShowAt(add);
                popup.Items.OfType<MenuItem>().Single(b => b.Name == "AddGitHub").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(shell.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "GitHubToken" && t.IsEffectivelyVisible && t.PasswordChar == '•');
                Assert.DoesNotContain(shell.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "GitLabServer" && t.IsEffectivelyVisible);
                Tab("SettingsShortcuts");
                Click("ShortcutPalette");
                shell.KeyPressQwerty(PhysicalKey.J, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                var prefs = Preferences.Load(out _, file);
                Assert.Contains("Palette", prefs.Shortcuts.Keys);
                shell.Close();
                shell = new Shell(prefs);
                shell.Show();
                await Task.Delay(80);
                shell.KeyPressQwerty(PhysicalKey.J, RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(shell.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "PaletteSearch");
            }
            finally { shell.Close(); root.Delete(true); }
            return true;
        }, default);
    }

    [Fact]
    public async Task RegistryPopupFiltersAndCommitsOnlyOnSelection()
    {
        var session = desktopFixture.Session;
        await session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "black");
            var feeds = Enumerable.Range(1, 24).Select(i => new Feed($"team/project-{i}", $"https://example.org/{i}")).ToArray();
            var anchor = new Button { Width = 540, Content = "Choose a project" };
            Feed? selected = null;
            int changes = 0;
            var popup = Shell.RegistryMenu(anchor, feeds, _ => new Border { Height = 34 }, () => selected,
                item => { changes++; selected = item; });
            anchor.Flyout = popup;
            var window = new Window { Width = 720, Height = 900, Content = anchor };
            window.Show();
            try
            {
                await Task.Delay(60);
                popup.ShowAt(anchor);
                await Task.Delay(100);
                var content = (Control)popup.Content!;
                var find = content.GetVisualDescendants().OfType<TextBox>().Single();
                var list = content.GetVisualDescendants().OfType<ListBox>().Single();
                Assert.Equal(24, list.ItemCount);
                Assert.True(list.Bounds.Height > 240);
                find.Text = "PROJECT-23";
                await Task.Delay(60);
                Assert.Equal(1, list.ItemCount);
                find.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Assert.Equal(feeds[22], selected);
                Assert.False(popup.IsOpen);
                popup.ShowAt(anchor);
                await Task.Delay(100);
                Assert.Equal(24, list.ItemCount);
                Assert.Equal(selected, list.SelectedItem);
                find.Text = "missing";
                await Task.Delay(60);
                Assert.Equal(0, list.ItemCount);
                find.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
                Assert.False(popup.IsOpen);
                Assert.Equal(1, changes);
                popup.ShowAt(anchor);
                await Task.Delay(100);
                find.Text = "project-15";
                await Task.Delay(100);
                var row = list.GetVisualDescendants().OfType<ListBoxItem>().Single(i => Equals(i.DataContext, feeds[14]));
                row.RaiseEvent(new TappedEventArgs(InputElement.TappedEvent, new PointerEventArgs(InputElement.PointerPressedEvent,
                    row, new Pointer(1, PointerType.Mouse, true), window, default, 0, new PointerPointProperties(), KeyModifiers.None)));
                Assert.False(popup.IsOpen);
                Assert.Equal(feeds[14], selected);
                Assert.Equal(2, changes);
            }
            finally { window.Close(); }
            return true;
        }, default);
    }

    [Fact]
    public async Task ExpiredGitLabAccountOffersReconnectAtStartup()
    {
        if (!OperatingSystem.IsWindows()) return;
        var session = desktopFixture.Session;
        await session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "black");
            var root = Directory.CreateTempSubdirectory();
            const string server = "https://git.invalid/";
            var prefs = new Preferences { FileName = Path.Combine(root.FullName, "preferences.json"), RememberedGitLab = [server] };
            var vault = new CredentialVault(prefs.FileName);
            try
            {
                var info = new RotationPlan(12, DateOnly.FromDateTime(DateTime.UtcNow), 14);
                Assert.True(vault.Store("gitlab", server, new Shell.SavedGit("tester", "fixture", null, "", null, info)));
                var window = new Shell(prefs);
                window.Show();
                try
                {
                    Button? Prompt() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content is "Reconnect GitLab");
                    for (int i = 0; i < 100 && Prompt() == null; i++) await Task.Delay(20);
                    Assert.NotNull(Prompt());
                    Assert.True(vault.Load<Shell.SavedGit>("gitlab", server)?.Reconnect);
                    // Add after startup so these fixture registries never receive a search.
                    prefs.Sources.Add(new("Team", server + "api/v4/groups/5/-/packages/nuget/index.json"));
                    prefs.Sources.Add(new("Project", server + "api/v4/projects/8/packages/nuget/index.json")
                        { Authentication = FeedAuth.Anonymous });
                    Prompt()!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Dispatcher.UIThread.RunJobs();
                    var sources = window.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "NavSource").ToArray();
                    Assert.Equal(2, sources.Length);
                    Assert.All(sources, b => Assert.Contains(b.GetVisualDescendants(), c => c.Name == "GitLabFeedIcon"));
                    Assert.Equal("Team · @tester", Avalonia.Automation.AutomationProperties.GetName(sources[0]));
                    Assert.Equal("Project", Avalonia.Automation.AutomationProperties.GetName(sources[1]));
                    window.UpdateLayout();
                    var dots = sources.Select(b => b.GetVisualDescendants().Single(c => c.Name == "FeedHealth")
                        .TranslatePoint(default, window)!.Value.X).ToArray();
                    Assert.True(dots[0] > 0);
                    Assert.Equal(dots[0], dots[1]);
                    var toggle = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleGitLab");
                    var signOut = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content is "Sign out");
                    Assert.True(signOut.IsEffectivelyVisible);
                    for (int i = 0; i < 10; i++)
                    {
                        toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Dispatcher.UIThread.RunJobs();
                        Assert.Equal(i % 2 == 1, signOut.IsEffectivelyVisible);
                    }
                    var fields = window.GetVisualDescendants().OfType<TextBox>();
                    Assert.Equal(server, fields.Single(t => t.Name == "GitLabServer").Text);
                    Assert.True(string.IsNullOrEmpty(fields.Single(t => t.Name == "GitLabToken").Text));
                    Assert.True(window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "AutomaticRotation").IsChecked);
                }
                finally { window.Close(); }
            }
            finally { vault.Forget("gitlab", server); root.Delete(true); }
            return true;
        }, default);
    }
    [Fact]
    public async Task VersionFiltersCombineAndRestore()
    {
        var session = desktopFixture.Session;
        await session.Dispatch(() =>
        {
            Themes.Apply(Application.Current!, "black");
            var risk = new Advisory(3, new Uri("https://example.org/advisory"));
            var example = new PackageRelease("3.0.0-beta", true, null, null, [risk], "Replaced");
            var warnings = Shell.ReleaseWarnings(example);
            var panel = Shell.VersionHistory([
                example,
                new("2.0.0", false, null, null, [], "Legacy"),
                new("1.0.0", false, null, null, [risk], null)
            ], "1.0.0", false, _ => { });
            var window = new Window
            {
                Width = 690, Height = 470, Background = Brushes.Black,
                Content = new StackPanel { Margin = new(18), Spacing = 16, Children = { warnings, panel } }
            };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var link = Assert.Single(warnings.GetVisualDescendants().OfType<HyperlinkButton>());
            Assert.Equal(risk.Url, link.NavigateUri);
            if (Environment.GetEnvironmentVariable("VERSIONS_CAPTURE") is { } output)
            {
                using var frame = window.CaptureRenderedFrame();
                frame!.Save(output, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            }
            var boxes = panel.GetVisualDescendants().OfType<CheckBox>().ToList();
            int Visible() => panel.Children.OfType<Button>().Count(b => b.IsVisible);
            Assert.Equal(3, Visible());
            Assert.Equal(3, boxes.Count);
            boxes[0].IsChecked = false;
            Assert.Equal(2, Visible());
            boxes[1].IsChecked = false;
            Assert.Equal(1, Visible());
            boxes[2].IsChecked = false;
            Assert.Equal(0, Visible());
            boxes[0].IsChecked = true;
            Assert.Equal(0, Visible());
            boxes[2].IsChecked = true;
            Assert.Equal(1, Visible());
            boxes[1].IsChecked = true;
            Assert.Equal(3, Visible());
            window.Close();
        }, default);
    }

    [Theory]
    [InlineData("1.0", ">= 1.0.0")]
    [InlineData("[1.2.3]", "= 1.2.3")]
    [InlineData("(,2.0]", "<= 2.0.0")]
    [InlineData("(1.2,3.0]", "> 1.2.0 and <= 3.0.0")]
    [InlineData("[1.0-beta,)", ">= 1.0.0-beta")]
    public void ReadableDependencyRanges(string input, string expected) =>
        Assert.Equal(expected, Shell.DependencyRange(NuGet.Versioning.VersionRange.Parse(input)));

    [Fact]
    public async Task NativeReadmeUsesThemeAndRestrictsLinks()
    {
        var session = desktopFixture.Session;
        await session.Dispatch(() =>
        {
            var package = Workflow.Fixture("1.0.0", markdown: """
                # Getting started

                **Strong** and *emphasis* with `inline code`.

                [Docs](https://example.org/docs) [Blocked](file:///tmp/no)
                ![Remote](https://example.org/badge.png)

                > A quote

                - One
                - Two

                |Key|Value|
                |---|---|
                |Platform|Linux|

                ```cs
                var answer = 42;
                ```
                """);
            foreach (var palette in Themes.All)
            {
                var theme = palette.Id;
                Themes.Apply(Application.Current!, theme, palette.Dark ? "#FFFFFF" : "#000000");
                var shell = new Shell(new Preferences { FileName = desktopFixture.Profile(), Theme = theme, LoadRemoteImages = false });
                var content = shell.PackageReadme(package, "README.md");
                shell.Content = content;
                shell.Show();
                Dispatcher.UIThread.RunJobs();
                var controls = content.GetVisualDescendants().ToList();
                Assert.Contains(controls, x => x is Grid { Name: "ReadmeTable" });
                var wrap = controls.OfType<CheckBox>().Single(b => b.Name == "WrapCode");
                wrap.IsChecked = true;
                var copy = controls.OfType<Button>().Single(b => b.Name == "CopyCode");
                shell.MouseMove(copy.TranslatePoint(new Point(8, 8), shell)!.Value);
                Dispatcher.UIThread.RunJobs();
                var presenter = copy.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First();
                Assert.Equal(Application.Current!.Resources["ButtonBackgroundPointerOver"], presenter.Background);
                Assert.Equal(Application.Current.Resources["Ink"], wrap.Foreground);
                if (theme == "black" && Environment.GetEnvironmentVariable("WRAP_CAPTURE") is { } output)
                {
                    using var frame = shell.CaptureRenderedFrame();
                    frame!.Save(output, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                }
                shell.MouseDown(copy.TranslatePoint(new Point(8, 8), shell)!.Value, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Application.Current.Resources["ButtonBackgroundPressed"], presenter.Background);
                shell.MouseUp(new Point(1, 1), MouseButton.Left);
                Assert.Contains(controls, x => x is SelectableTextBlock { Inlines.Text: "var answer = 42;" });
                var heading = controls.OfType<SelectableTextBlock>().First();
                Assert.Equal(25, heading.FontSize);
                Assert.Same(Application.Current!.Resources["Ink"], heading.Foreground);
                Assert.Equal(2, controls.OfType<HyperlinkButton>().Count());
                Assert.All(controls.OfType<HyperlinkButton>(), b => Assert.Equal("https", b.NavigateUri!.Scheme));
                Assert.Empty(controls.OfType<Image>());
                shell.Close();
            }
            return Task.CompletedTask;
        }, default);
    }

    [Fact]
    public async Task ThemesPaletteAndLocalPublish()
    {
        var session = desktopFixture.Session;
        await session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "dark");
            foreach (var frame in new[] { Shell.Frame.Mac, Shell.Frame.Linux })
            {
                var demo = new Shell(new Preferences { FileName = desktopFixture.Profile() }, "", frame) { Width = 900, Height = 620 };
                if (frame == Shell.Frame.Mac)
                {
                    var menu = Assert.IsType<NativeMenu>(NativeMenu.GetMenu(demo));
                    Assert.Equal(new[] { "File", "View", "Help" }, menu.Items.Cast<NativeMenuItem>().Select(item => item.Header));
                    Assert.All(menu.Items.Cast<NativeMenuItem>(), item => Assert.NotEmpty(item.Menu!.Items));
                }
                else Assert.Null(NativeMenu.GetMenu(demo));
                demo.Show();
                Dispatcher.UIThread.RunJobs();
                Button Get(string id) => demo.GetVisualDescendants().OfType<Button>().Single(b => b.Name == id);
                double Left(Button b) => b.TranslatePoint(default, demo)!.Value.X;
                var buttons = new[] { Get("CloseButton"), Get("MinimizeButton"), Get("MaximizeButton") };
                var searchButton = Get("SidebarSearch");
                Assert.Contains(searchButton.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.Text == "Search");
                Assert.Contains(searchButton.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == (frame == Shell.Frame.Mac ? "⌘ K" : "Ctrl K"));
                foreach (var button in buttons)
                {
                    Assert.Single(button.GetVisualDescendants().OfType<PathIcon>());
                    Assert.True(button.TranslatePoint(default, demo)!.Value.Y + button.Bounds.Height
                        <= searchButton.TranslatePoint(default, demo)!.Value.Y);
                }
                Assert.True(frame == Shell.Frame.Mac ? Left(buttons[0]) < Left(buttons[1]) : Left(buttons[0]) > Left(buttons[1]));
                searchButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(demo.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "PaletteSearch");
                demo.Close();
            }

            foreach (var theme in Themes.All)
            {
                Themes.Apply(Application.Current!, theme.Id);
                var shell = new Shell(new Preferences { FileName = desktopFixture.Profile(), Theme = theme.Id, Sources = [new Feed("Local", AppContext.BaseDirectory)] });
                Assert.NotNull(shell.Icon);
                shell.Show();
                Dispatcher.UIThread.RunJobs();
                var search = shell.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "PackageSearch");
                var combo = shell.GetVisualDescendants().OfType<ComboBox>().Single(t => t.Name == "SortPackages");
                var field = Color.Parse(theme.Dark && theme.Id != "black" ? theme.Raised : theme.Panel);
                void CheckField(Control control, string name)
                {
                    var border = control.GetVisualDescendants().OfType<Border>().Single(b => b.Name == name);
                    Assert.Equal(field, Assert.IsAssignableFrom<ISolidColorBrush>(border.Background).Color);
                }
                var selected = shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ScrollMode");
                var presenter = selected.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First();
                var point = selected.TranslatePoint(new Point(8, 8), shell)!.Value;
                void CheckAccent(string resource)
                {
                    Assert.Equal(Application.Current!.Resources[resource], presenter.Background);
                    Assert.Equal(Application.Current.Resources["OnAccent"], presenter.Foreground);
                }
                shell.MouseMove(point);
                Dispatcher.UIThread.RunJobs();
                CheckAccent("AccentHover");
                shell.MouseDown(point, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                CheckAccent("AccentPressed");
                shell.MouseUp(point, MouseButton.Left);
                shell.MouseMove(new Point(1, 1));
                Dispatcher.UIThread.RunJobs();
                CheckAccent("Accent");
                var other = shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PagedMode");
                shell.MouseMove(other.TranslatePoint(new Point(8, 8), shell)!.Value);
                Dispatcher.UIThread.RunJobs();
                var hover = other.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First().Background;
                Assert.Equal(Application.Current!.Resources["ButtonBackgroundPointerOver"], hover);
                var resting = Assert.IsAssignableFrom<ISolidColorBrush>(other.Background).Color;
                var over = Assert.IsAssignableFrom<ISolidColorBrush>(hover).Color;
                Assert.True(Math.Abs(resting.G - over.G) >= 20, theme.Name);
                CheckField(search, "PART_BorderElement");
                CheckField(combo, "Background");
                search.Focus();
                CheckField(search, "PART_BorderElement");
                combo.Focus();
                CheckField(combo, "Background");
                shell.KeyPressQwerty(PhysicalKey.K, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.Empty(shell.OwnedWindows);
                var input = shell.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "PaletteSearch");
                input.Text = "query";
                shell.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Assert.True(string.IsNullOrEmpty(input.Text));
                Assert.True(input.IsEffectivelyVisible);
                shell.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                Assert.DoesNotContain(shell.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "PaletteSearch");
                shell.KeyPressQwerty(PhysicalKey.K, OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(shell.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "PaletteSearch");
                shell.MouseDown(new Point(18, 105), MouseButton.Left);
                shell.MouseUp(new Point(18, 105), MouseButton.Left);
                Assert.DoesNotContain(shell.GetVisualDescendants().OfType<TextBox>(), t => t.Name == "PaletteSearch");
                shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "NavSettings")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                shell.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Name == "SettingsAbout").IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                var links = shell.GetVisualDescendants().OfType<HyperlinkButton>().ToDictionary(b => b.Name!, b => b.NavigateUri?.AbsoluteUri);
                Assert.Equal("https://github.com/NuGet/Media/blob/main/Images/MainLogo/256x256/nuget_256_mono_w.png", links["IconSource"]);
                Assert.Equal("https://creativecommons.org/licenses/by/2.0/", links["IconLicense"]);
                shell.Close();
            }

            foreach (var (theme, accent) in new[] { ("black", "#FFFFFF"), ("dark", "#FFFFFF"), ("light", "#000000") })
            {
                Themes.Apply(Application.Current!, theme, accent);
                var shell = new Shell(new Preferences { FileName = desktopFixture.Profile(), Theme = theme, Accent = accent, Paginated = true });
                shell.Show();
                Dispatcher.UIThread.RunJobs();
                foreach (string name in new[] { "PagedMode", "PageSize" })
                {
                    var button = shell.GetVisualDescendants().OfType<Button>().Single(b => b.Name == name);
                    shell.MouseMove(button.TranslatePoint(new Point(8, 8), shell)!.Value);
                    Dispatcher.UIThread.RunJobs();
                    var presenter = button.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().First();
                    var fill = Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background);
                    var icon = button.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single();
                    Assert.Equal(1d, fill.Opacity);
                    Assert.NotEqual(Color.Parse(accent), fill.Color);
                    Assert.Equal(Color.Parse(Themes.Foreground(fill.Color)), Assert.IsAssignableFrom<ISolidColorBrush>(icon.Stroke).Color);
                }
                shell.Close();
            }

            var root = Directory.CreateTempSubdirectory("NuGetDesktop-UI-");
            try
            {
                var fixture = Workflow.Fixture("3.4.5", dependencies:
                    """<projectUrl>https://example.org</projectUrl><repository type="git" url="https://example.org/repo"/><license type="expression">Apache-2.0</license><tags>logging semantic structured</tags><dependencies><dependency id="Example.Core" version="[1.0.0,2.0.0)" /></dependencies>""");
                await fixture.Save(Path.Combine(root.FullName, fixture.FileName), default);
                var target = root.CreateSubdirectory("destination").FullName;
                var state = new Preferences
                {
                    FileName = Path.Combine(root.FullName, "settings.json"),
                    Sources = [new Feed("Local", root.FullName), new Feed("Destination", target)]
                };
                var window = new Shell(state);
                window.Show();
                IEnumerable<Button> Buttons() => window.GetVisualDescendants().OfType<Button>();
                void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                async Task Until(Func<bool> done)
                {
                    for (int i = 0; i < 200 && !done(); i++) await Task.Delay(20);
                    Assert.True(done(), string.Join(" | ", window.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
                }
                await Until(() => Buttons().Any(b => b.Name == "PackageResult"));
                Assert.DoesNotContain(Buttons(), b => b.Name is "NavPublish" or "NavInspect");
                Click(Buttons().Single(b => b.Name == "NavSettings"));
                var acceleration = window.GetVisualDescendants().OfType<ToggleSwitch>().Single(t => t.Name == "HardwareAcceleration");
                acceleration.IsChecked = false;
                Assert.False(Preferences.Load(out _, state.FileName).HardwareAcceleration);
                acceleration.IsChecked = true;
                Assert.True(Preferences.Load(out _, state.FileName).HardwareAcceleration);
                if (OperatingSystem.IsWindows())
                {
                    var gpu = window.GetVisualDescendants().OfType<ComboBox>().Single(t => t.Name == "PreferredGpu");
                    if (gpu.ItemCount > 0) Assert.Equal(0, gpu.SelectedIndex);
                    if (gpu.ItemCount > 1)
                    {
                        gpu.SelectedIndex = 1;
                        Assert.Equal(gpu.SelectedItem, Preferences.Load(out _, state.FileName).PreferredGpu);
                        gpu.SelectedIndex = 0;
                        Assert.Null(Preferences.Load(out _, state.FileName).PreferredGpu);
                    }
                    acceleration.IsChecked = false;
                    Assert.False(gpu.IsEffectivelyVisible);
                }
                window.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Name == "SettingsSources").IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.DoesNotContain(Buttons(), b => b.Name == "Test");
                Assert.Equal(2, Buttons().Count(b => b.Name == "OpenFolder"));
                var openFolder = Buttons().First(b => b.Name == "OpenFolder");
                var edit = Buttons().First(b => b.Name == "Edit");
                Assert.Equal(0, edit.Opacity);
                Assert.Equal(0, openFolder.Opacity);
                edit.BringIntoView();
                await Task.Delay(150);
                window.MouseMove(edit.TranslatePoint(new Point(10, 10), window)!.Value);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, edit.Opacity);
                Assert.Equal(1, openFolder.Opacity);
                window.MouseMove(new Point(5, 5));
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(0, edit.Opacity);
                Assert.Equal(0, openFolder.Opacity);
                edit.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, edit.Opacity);
                Assert.Equal(1, openFolder.Opacity);
                var remote = GitHubPackages.Source("team", "unconnected");
                state.Sources.Add(remote);
                var missing = new Feed("Missing", Path.Combine(root.FullName, "not-present"), false);
                state.Sources.Add(missing);
                Click(Buttons().Single(b => b.Name == "NavSettings"));
                window.GetVisualDescendants().OfType<RadioButton>().Single(b => b.Name == "SettingsSources").IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                var folders = Buttons().Where(b => b.Name == "OpenFolder").ToArray();
                Assert.Equal(3, folders.Length);
                Click(folders.Last());
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Name == "FolderError" && t.IsVisible));
                Assert.True(folders.Last().IsEnabled);
                state.Sources.Remove(missing);
                var testSource = Buttons().Single(b => b.Name == "Test");
                var result = window.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "SourceTestResult");
                var footer = window.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "Status");
                Assert.Equal(0, testSource.Opacity);
                Assert.False(testSource.IsHitTestVisible);
                testSource.Focus();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, testSource.Opacity);
                Assert.True(testSource.IsHitTestVisible);
                Assert.Equal(0, folders.First().Opacity);
                Click(testSource);
                await Until(() => result.Text == "Failed");
                Assert.False(footer.IsVisible);
                state.Sources.Remove(remote);
                Click(Buttons().Single(b => b.Name == "NavLocalPackages"));
                var first = Path.Combine(root.FullName, fixture.FileName);
                var second = Path.Combine(root.FullName, "copy.nupkg");
                File.Copy(first, second);
                window.OpenDroppedPackages(first, second, first, "notes.txt");
                await Until(() => Buttons().Count(b => b.Name == "InspectLocal") == 2);
                async Task CheckInspector()
                {
                    await Until(() => window.GetVisualDescendants().OfType<TreeView>().Any(t => t.Name == "PackageFiles" && t.Bounds.Height > 330));
                    Assert.DoesNotContain(Buttons(), b => b.Name is "Publish" or "PublishPackage" or "PackageTag" or "PackageDependency");
                    Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Inspect files");
                    var tree = window.GetVisualDescendants().OfType<TreeView>().Single(t => t.Name == "PackageFiles");
                    var preview = window.GetVisualDescendants().OfType<SelectableTextBlock>().Single(t => t.Name == "FilePreview");
                    Assert.Equal("Select a file", preview.Text);
                    var folder = tree.Items.OfType<TreeViewItem>().First(i => i.ItemCount > 0);
                    void TapFolder(TreeViewItem item)
                    {
                        var label = ((Control)item.Header!).GetVisualDescendants().OfType<TextBlock>().First();
                        var point = label.TranslatePoint(new Point(5, 6), window)!.Value;
                        window.MouseDown(point, MouseButton.Left);
                        window.MouseUp(point, MouseButton.Left);
                        Dispatcher.UIThread.RunJobs();
                    }
                    TapFolder(folder);
                    await Until(() => folder.IsExpanded);
                    var nested = folder.Items.OfType<TreeViewItem>().First();
                    await Until(() => nested.Bounds.Height > 0);
                    Assert.True(nested.IsExpanded);
                    TapFolder(nested);
                    Assert.False(nested.IsExpanded);
                    TapFolder(nested);
                    Assert.True(folder.IsExpanded);
                    TapFolder(folder);
                    Assert.False(folder.IsExpanded);
                    Assert.False(nested.IsExpanded);
                    var chevron = folder.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First();
                    var center = chevron.TranslatePoint(new Point(chevron.Bounds.Width / 2, chevron.Bounds.Height / 2), window)!.Value;
                    window.MouseDown(center, MouseButton.Left);
                    window.MouseUp(center, MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(folder.IsExpanded);
                    var space = folder.TranslatePoint(new Point(folder.Bounds.Width - 40, 14), window)!.Value;
                    window.MouseDown(space, MouseButton.Left);
                    window.MouseUp(space, MouseButton.Left);
                    Dispatcher.UIThread.RunJobs();
                    Assert.False(folder.IsExpanded);
                    Assert.True(NuGetDesktop.Markdown.MarkdownView.HighlightFile("metadata.psmdcp", "<metadata>example</metadata>", Colors.Black)?.Count > 1);
                    tree.SelectedItem = tree.Items.OfType<TreeViewItem>().First(i => i.Tag is string path && path.EndsWith(".nuspec"));
                    await Until(() => preview.Inlines?.Count > 1);
                    Assert.Contains("Example.Engine", string.Concat(preview.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)));
                    var find = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "FindInFile");
                    find.Text = "Example.Engine";
                    await Until(() => preview.SelectionEnd - preview.SelectionStart == find.Text.Length);
                    tree.SelectedItem = tree.Items.OfType<TreeViewItem>().First(i => i.Tag as string == "README.md");
                    await Until(() => window.GetVisualDescendants().OfType<NuGetDesktop.Markdown.MarkdownView>().Any());
                    var filter = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "SearchFiles");
                    filter.Text = ".dll";
                    await Until(() => folder.IsExpanded && nested.IsExpanded);
                    tree.SelectedItem = nested.Items.OfType<TreeViewItem>().First(i => i.Tag is string path && path.EndsWith(".dll"));
                    await Until(() => window.GetVisualDescendants().OfType<TabControl>().Any(t => t.Name == "BinarySections"));
                    var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Name == "BinarySections");
                    tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => t.Header as string == "References");
                    await Until(()=>window.GetVisualDescendants().OfType<DataGrid>().Any(g=>g.Columns.Count==3 && g.Bounds.Height>0));
                    var references=window.GetVisualDescendants().OfType<DataGrid>().Single();
                    Assert.True(references.CanUserSortColumns);
                    references.Columns[0].Sort(System.ComponentModel.ListSortDirection.Descending);
                    Dispatcher.UIThread.RunJobs();
                    var selectedNode=Assert.IsType<TreeViewItem>(tree.SelectedItem);
                    var selectedBackground=selectedNode.GetVisualDescendants().OfType<Border>().First(b=>b.Name=="PART_LayoutRoot");
                    Assert.Same(Application.Current!.Resources["AccentSoft"], selectedBackground.Background);
                    Assert.All(references.Columns,c=>Assert.NotNull(c.CustomSortComparer));
                    tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => t.Header as string == "Types");
                    await Until(() => window.GetVisualDescendants().OfType<TreeView>().Any(t => t.Name == "AssemblyTypes"));
                    var types = window.GetVisualDescendants().OfType<TreeView>().Single(t => t.Name == "AssemblyTypes");
                    var ns = types.Items.OfType<TreeViewItem>().First(t => t.Tag as string == "NuGetDesktop");
                    ns.IsExpanded = true;
                    await Until(() => ns.Items.OfType<TreeViewItem>().Any());
                    var archive = ns.Items.OfType<TreeViewItem>().First(t => t.Tag is ApiItem { Name: "NuGetDesktop.Archive" });
                    archive.IsExpanded = true;
                    await Until(() => archive.Items.OfType<TreeViewItem>().Any(t => t.Tag is ApiItem entry && entry.Signature.Contains("Preview(")));
                    filter.Text = "";
                    await Until(() => !folder.IsExpanded);
                    Click(Buttons().Single(b => b.Name == "CheckHealth"));
                    await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Unsigned.") == true));
                    tree.SelectedItem = tree.Items.OfType<TreeViewItem>().First(i => i.Tag is string path && path.EndsWith(".nuspec"));
                    await Until(() => window.GetVisualDescendants().Contains(preview));
                    Assert.Equal(0,preview.SelectionEnd);
                }
                Click(Buttons().Last(b => b.Name == "InspectLocal"));
                await Until(() => Buttons().Any(b => b.Name == "NestedBack"));
                await CheckInspector();
                Click(Buttons().Single(b => b.Name == "NestedBack"));
                await Until(() => Buttons().Count(b => b.Name == "InspectLocal") == 2);
                Click(Buttons().Last(b => b.Name == "RemoveLocal"));
                await Until(() => Buttons().Count(b => b.Name == "InspectLocal") == 1);
                Click(Buttons().Single(b => b.Name == "ClearLocal"));
                Assert.True(File.Exists(second));
                File.Delete(second);
                Click(Buttons().Last(b => b.Name == "NavSource"));
                await Until(() => Buttons().Any(b => b.Name == "PublishPackage"));

                Click(Buttons().Single(b => b.Name == "PublishPackage"));
                await Until(() => Buttons().Any(b => b.Name == "AddPackagesAndSymbols"));
                Assert.Equal(state.Sources[1], window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "Destination").SelectedItem);
                var reviewButton = Buttons().Single(b => b.Name == "ReviewDestination");
                Assert.False(reviewButton.IsEnabled);
                Assert.False(PublishButton().IsEnabled);
                Themes.Apply(Application.Current!, "black", "#FFFFFF");
                if (Environment.GetEnvironmentVariable("PUBLISH_CAPTURE") is { } emptyCapture)
                {
                    await Task.Delay(150);
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(emptyCapture + "-empty.png", new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                }
                Assert.Empty(Directory.GetFiles(target));
                var another = Workflow.Fixture("1.0.0", "Another");
                var extraPath = Path.Combine(root.FullName, another.FileName);
                await another.Save(extraPath, default);
                window.OpenDroppedPackages(first, extraPath, first);
                await Until(() => Buttons().Count(b => b.Name == "RemovePackage") == 2);
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text == "New package") == 2);
                Button PublishButton() => Buttons().Single(b => b.Name == "ConfirmPublish");
                void ReviewFiles() => Click(Buttons().Single(b => b.Name == "ReviewDestination"));
                Assert.False(PublishButton().IsEnabled);
                Assert.Equal("Publish packages (2)", Avalonia.Automation.AutomationProperties.GetName(PublishButton()));
                ReviewFiles();
                await Until(() => PublishButton().IsEnabled);
                Assert.False(reviewButton.IsEnabled);
                var uploadKey = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "PublishApiKey");
                uploadKey.Text = "fixture";
                await Until(() => !PublishButton().IsEnabled);
                uploadKey.Text = "";
                ReviewFiles();
                await Until(() => PublishButton().IsEnabled);
                var expander = window.GetVisualDescendants().OfType<Expander>().First(e => e.Content is ListBox { Name: "UploadFiles" });
                expander.IsExpanded = true;
                foreach (var theme in new[] { "black", "light" })
                {
                    Themes.Apply(Application.Current!, theme);
                    await Task.Delay(350);
                    var list = (ListBox)expander.Content!;
                    Assert.Equal(((ISolidColorBrush)Application.Current!.Resources["Panel"]!).Color, ((ISolidColorBrush)list.Background!).Color);
                    if (Environment.GetEnvironmentVariable("PUBLISH_CAPTURE") is { } publishCapture)
                    {
                        using var frame = window.CaptureRenderedFrame();
                        frame!.Save(publishCapture + "-" + theme + ".png", new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                    }
                }
                Click(Buttons().First(b => b.Name == "RemovePackage"));
                await Until(() => Buttons().Count(b => b.Name == "RemovePackage") == 1);
                Assert.False(PublishButton().IsEnabled);
                Assert.Equal("Publish package", Avalonia.Automation.AutomationProperties.GetName(PublishButton()));
                Click(PublishButton());
                Assert.Empty(Directory.GetFiles(target));
                ReviewFiles();
                await Until(() => PublishButton().IsEnabled);
                var dest = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "Destination");
                dest.SelectedIndex = 0;
                Assert.False(PublishButton().IsEnabled);
                dest.SelectedIndex = 1;
                Assert.False(PublishButton().IsEnabled);
                Click(Buttons().Single(b => b.Name == "ClosePublish"));
                File.Delete(extraPath);
                var older = Workflow.Fixture("1.0.0");
                var olderPath = Path.Combine(root.FullName, older.FileName);
                await older.Save(olderPath, default);
                var newerPath = Path.Combine(target, fixture.FileName);
                await fixture.Save(newerPath, default);
                window.OpenDroppedPackages(olderPath);
                await Until(() => Buttons().Any(b => b.Name == "RemovePackage"));
                Click(Buttons().Single(b => b.Name == "ReviewDestination"));
                await Until(() => window.GetVisualDescendants().OfType<CheckBox>().Any(b => b.Name == "AcceptVersionWarning" && b.IsVisible));
                var confirm = Buttons().Single(b => b.Name == "ConfirmPublish");
                Assert.False(confirm.IsEnabled);
                window.GetVisualDescendants().OfType<CheckBox>().Single(b => b.Name == "AcceptVersionWarning").IsChecked = true;
                Assert.True(confirm.IsEnabled);
                Click(Buttons().Single(b => b.Name == "ClosePublish"));
                File.Delete(olderPath);
                File.Delete(newerPath);
                Assert.Empty(Directory.GetFiles(target));
                Click(Buttons().Single(b => b.Name == "NavAllPackages"));
                Click(Buttons().Single(b => b.Name == "Search"));
                await Until(() => Buttons().Any(b => b.Name == "PackageResult"));
                await Until(() => window.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "PackageMark"));
                Assert.Null(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PackageMark").Background);
                Click(Buttons().Single(b => b.Name == "PackageResult"));
                await Until(() => Buttons().Any(b => b.Name == "InspectFiles"));
                await Until(() => window.GetVisualDescendants().OfType<Border>().Any(b => b.Name == "PackageMark"));
                Assert.Null(window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PackageMark").Background);
                var toggle = Buttons().Single(b => b.Name == "PackageActionsToggle");
                var inspect = Buttons().Single(b => b.Name == "InspectFiles");
                window.UpdateLayout();
                var heading = window.GetVisualDescendants().OfType<StackPanel>().Single(p => p.Name == "PackageHeading");
                var versionField = window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "PackageVersion").Parent as StackPanel;
                Assert.NotNull(versionField);
                Assert.InRange(versionField.Bounds.X - heading.Bounds.Right, 23, 25);
                Assert.InRange(Math.Abs(versionField.Bounds.Center.Y - heading.Bounds.Center.Y), 0, 1);
                var wideWidth = inspect.Bounds.Width;
                window.Width = 900;
                await Until(() => toggle.IsEffectivelyVisible && !inspect.IsEffectivelyVisible);
                var panel = window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "PackageDetails");
                Assert.Equal(0, Grid.GetColumn(panel));
                Assert.Equal(0, Grid.GetRow(panel));
                Assert.Equal(1, Grid.GetRow(((Grid)panel.Parent!).Children[0]));
                Click(toggle);
                Assert.True(inspect.IsEffectivelyVisible);
                window.UpdateLayout();
                Assert.InRange(inspect.Bounds.Width, 1, wideWidth - 1);
                Assert.InRange(panel.Bounds.Height, 1, 260);
                if (Environment.GetEnvironmentVariable("COMPACT_CAPTURE") is { } output)
                {
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(output, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                }
                Assert.Equal(Brushes.Transparent, toggle.Background);
                var actions = Assert.IsType<WrapPanel>(inspect.Parent);
                var details = Assert.IsType<Grid>(actions.Parent);
                Assert.Equal(2, details.ColumnDefinitions.Count);
                Assert.Equal(2, Grid.GetColumnSpan(actions));
                Assert.Equal(1, Grid.GetRow(details.Children[1]));
                Assert.Equal(1, Grid.GetColumn(details.Children[2]));
                Assert.All(actions.Children, button => Assert.Equal(0, button.Bounds.Y));
                var targets = window.GetVisualDescendants().OfType<WrapPanel>().Single(p => p.Name == "PackageTargets");
                Assert.Contains(targets.GetVisualDescendants().OfType<TextBlock>(), label => label.Text == "net8.0");
                var compactWidth = inspect.Bounds.Width;
                window.Width = 1040;
                await Until(() => panel.Bounds.Width > 690);
                Assert.Equal(compactWidth, inspect.Bounds.Width);
                Click(toggle);
                Assert.False(inspect.IsEffectivelyVisible);
                window.Width = 1160;
                await Until(() => !toggle.IsEffectivelyVisible && inspect.IsEffectivelyVisible);
                Assert.Equal(1, Grid.GetColumn(panel));
                await Until(() => inspect.Bounds.Width == wideWidth);
                Assert.Single(details.ColumnDefinitions);
                Assert.Equal(1, Grid.GetRow(details.Children[1]));
                Assert.Equal("Example.Engine", Assert.Single(state.Recent).Id);
                Click(Buttons().Single(b => b.Name == "PackageTag" && b.Content is "logging"));
                await Until(() => Buttons().Any(b => b.Name == "PackageResult"));
                Assert.Equal("Tags:\"logging\"", window.GetVisualDescendants().OfType<TextBox>().Single(b => b.Name == "PackageSearch").Text);
                Click(Buttons().Single(b => b.Name == "PackageResult"));
                await Until(() => Buttons().Any(b => b.Name == "InspectFiles"));
                foreach (var version in new[] { "1.0.0", "1.5.0", "1.9.0-beta", "2.0.0" })
                {
                    var dependency = Workflow.Fixture(version, "Example.Core");
                    await dependency.Save(Path.Combine(root.FullName, dependency.FileName), default);
                }
                var sections = window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Name == "PackageSections");
                Assert.DoesNotContain(Buttons(), b => b.Name == "VersionRow");
                StackPanel Section(int index) => (StackPanel)((TabItem)sections.Items[index]!).Content!;
                Assert.Empty(Section(1).Children);
                Assert.Empty(Section(2).Children);
                sections.SelectedIndex = 1;
                Assert.Single(Section(1).Children);
                Assert.Empty(Section(2).Children);
                sections.SelectedIndex = 3;
                await Until(() => Buttons().Any(b => b.Name == "VersionRow"));
                sections.SelectedIndex = 2;
                await Until(() => Buttons().Any(b => b.Name == "PackageDependency"));
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == ">= 1.0.0 and < 2.0.0");
                var graphToggle=window.GetVisualDescendants().OfType<CheckBox>().Single(c=>c.Name=="DependencyGraph");
                graphToggle.IsChecked=true;
                await Until(()=>window.GetVisualDescendants().OfType<TreeView>().Any(t=>t.Name=="DependencyTree"));
                var graph=window.GetVisualDescendants().OfType<TreeView>().Single(t=>t.Name=="DependencyTree");
                var rootNode=graph.Items.OfType<TreeViewItem>().Single();
                var branch=rootNode.Items.OfType<TreeViewItem>().Single();
                branch.IsExpanded=true;
                await Until(()=>branch.Items.OfType<TextBlock>().Any(t=>t.Text=="No dependencies."));
                graphToggle.IsChecked=false;
                Click(Buttons().Single(b => b.Name == "PackageDependency"));
                await Until(() => Buttons().Any(b => b.Name == "InspectFiles"));
                Assert.Equal("Example.Core", state.Recent.First().Id);
                Assert.Equal("1.5.0", state.Recent.First().Version);
                Click(Buttons().Single(b => b.Name == "PackageBack"));
                await Until(() => Buttons().Any(b => b.Name == "PackageDependency"));
                Assert.Same(sections, window.GetVisualDescendants().OfType<TabControl>().Single(t => t.Name == "PackageSections"));
                Assert.Equal(2, sections.SelectedIndex);
                Click(Buttons().Single(b => b.Name == "InspectFiles"));
                await Until(() => window.GetVisualDescendants().OfType<TreeView>().Any());
                Assert.True(File.Exists(state.FileName));
                await CheckInspector();
                Click(Buttons().Single(b => b.Name == "NestedBack"));
                await Until(() => Buttons().Any(b => b.Name == "PackageDependency"));
                Assert.Equal(2, sections.SelectedIndex);
                Click(Buttons().Last(b => b.Name == "NavSource"));
                await Until(() => Buttons().Any(b => b.Name == "PublishPackage"));
                Click(Buttons().Single(b => b.Name == "PublishPackage"));
                window.OpenDroppedPackages(first);
                await Until(() => Buttons().Any(b => b.Name == "RemovePackage"));
                await Until(() => Buttons().Any(b => b.Name == "ReviewDestination"));
                await Until(() => window.GetVisualDescendants().OfType<ComboBox>().Any(c => c.Name == "Destination"));
                var picker = window.GetVisualDescendants().OfType<ComboBox>().Single(c => c.Name == "Destination");

                picker.SelectedIndex = 1;
                var symbols = Path.ChangeExtension(first, ".snupkg");
                File.Copy(first, symbols);
                using (var zip = System.IO.Compression.ZipFile.Open(symbols, System.IO.Compression.ZipArchiveMode.Update))
                    zip.CreateEntry("lib/net8.0/Example.pdb");
                await another.Save(extraPath, default);
                ReviewFiles();
                await Until(() => PublishButton().IsEnabled);
                Click(Buttons().Single(b => b.Name == "RemovePackage"));
                Assert.False(PublishButton().IsEnabled);
                window.OpenDroppedPackages(symbols);
                await Until(() => Buttons().Single(b => b.Name == "ReviewDestination").IsEnabled);
                ReviewFiles();
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("No matching package version") == true));
                Assert.False(PublishButton().IsEnabled);
                Assert.Empty(Directory.GetFiles(target));
                window.OpenDroppedPackages(first, extraPath);
                await Until(() => Buttons().Count(b => b.Name == "RemovePackage") == 3);
                Assert.False(PublishButton().IsEnabled);
                Click(Buttons().Single(b => b.Name == "ReviewDestination"));
                await Until(() => PublishButton().IsEnabled);
                Assert.Equal("Publish packages and symbols (3)", Avalonia.Automation.AutomationProperties.GetName(PublishButton()));
                var destination = Path.Combine(target, fixture.FileName);
                Assert.False(File.Exists(destination));
                Click(Buttons().Single(b => b.Name == "ConfirmPublish"));
                await Until(() => File.Exists(destination) && Buttons().Any(b => b.Name == "ViewFeed"));
                await Until(() => Buttons().Count(b => b.Content is "View package") == 2);
                Click(Buttons().First(b => b.Content is "View package"));
                await Until(() => Buttons().Any(b => b.Name == "PackageBack"));
                Assert.Equal(File.ReadAllBytes(extraPath), File.ReadAllBytes(Path.Combine(target, another.FileName)));
                Assert.Equal(File.ReadAllBytes(Path.Combine(root.FullName, fixture.FileName)), File.ReadAllBytes(destination));
                Assert.Equal(File.ReadAllBytes(symbols), File.ReadAllBytes(Path.ChangeExtension(destination, ".snupkg")));
                for (int i = 0; i < 49; i++)
                {
                    var extra = Workflow.Fixture("1.0.0", "Extra" + i);
                    await extra.Save(Path.Combine(target, extra.FileName), default);
                }
                Click(Buttons().Last(b => b.Name == "NavSource"));
                int LoadedResults() => window.GetVisualDescendants().OfType<ItemsControl>().Single(c => c.Name == "PackageResults").ItemCount;
                await Until(() => LoadedResults() == 25);
                Dispatcher.UIThread.RunJobs();
                var viewer = window.GetVisualDescendants().OfType<ScrollViewer>().Single(v => v.Content is StackPanel { Name: "Page" });
                var end = viewer.Extent.Height - viewer.Viewport.Height;
                viewer.Offset = new Vector(0, end - viewer.Viewport.Height / 2);
                await Until(() => LoadedResults() == 50);
                Assert.True(viewer.Offset.Y < end);
                Dispatcher.UIThread.RunJobs();
                viewer.ScrollToEnd();
                await Until(() => LoadedResults() == 51);
                Dispatcher.UIThread.RunJobs();
                Assert.InRange(Buttons().Count(b => b.Name == "PackageResult"), 1, 24);
                Assert.DoesNotContain(Buttons(), b => b.Content is "Load more");
                var order = window.GetVisualDescendants().OfType<ComboBox>().Single(b => b.Name == "SortPackages");
                foreach (var mode in new[] { 1, 2, 0 })
                {
                    order.SelectedIndex = mode;
                    Assert.Equal(51, LoadedResults());
                }
                Click(Buttons().Single(b => b.Name == "PagedMode"));
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Page 1 of 3"));
                viewer.ScrollToEnd();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(25, LoadedResults());
                Click(Buttons().Single(b => b.Name == "NextPage"));
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Page 2 of 3"));
                Assert.Equal(25, LoadedResults());
                Click(Buttons().Single(b => b.Name == "NextPage"));
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Page 3 of 3"));
                await Until(() => Buttons().Count(b => b.Name == "PackageResult") == 1);
                Assert.Single(Buttons(), b => b.Name == "PackageResult");
                var sizes = Assert.IsType<MenuFlyout>(Buttons().Single(b => b.Name == "PageSize").Flyout);
                var ten = sizes.Items.OfType<MenuItem>().Single(i => i.Name == "PageSize10");
                ten.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                await Until(() => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Page 1 of 6"));
                Assert.Equal(10, LoadedResults());
                window.Close();
            }
            finally { root.Delete(true); }
            return true;
        }, default);
    }
}
