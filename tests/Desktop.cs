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

public class Desktop
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>().UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });

    [Fact]
    public async Task VersionFiltersCombineAndRestore()
    {
        using var session = HeadlessUnitTestSession.StartNew(typeof(Desktop));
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
        using var session = HeadlessUnitTestSession.StartNew(typeof(Desktop));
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
                var shell = new Shell(new Preferences { Theme = theme, LoadRemoteImages = false });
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
        using var session = HeadlessUnitTestSession.StartNew(typeof(Desktop));
        await session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "dark");
            foreach (var frame in new[] { Shell.Frame.Mac, Shell.Frame.Linux })
            {
                var demo = new Shell(new Preferences(), "", frame) { Width = 900, Height = 620 };
                demo.Show();
                Dispatcher.UIThread.RunJobs();
                Button Get(string id) => demo.GetVisualDescendants().OfType<Button>().Single(b => b.Name == id);
                double Left(Button b) => b.TranslatePoint(default, demo)!.Value.X;
                var buttons = new[] { Get("CloseButton"), Get("MinimizeButton"), Get("MaximizeButton") };
                var searchButton = Get("TitleSearch");
                Assert.Contains(searchButton.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.Text == "Search");
                Assert.Contains(searchButton.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == (frame == Shell.Frame.Mac ? "⌘ K" : "Ctrl K"));
                foreach (var button in buttons)
                {
                    Assert.Single(button.GetVisualDescendants().OfType<PathIcon>());
                    Assert.True(frame == Shell.Frame.Mac
                        ? Left(button) + button.Bounds.Width < Left(searchButton)
                        : Left(button) > Left(searchButton) + searchButton.Bounds.Width);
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
                var shell = new Shell(new Preferences { Theme = theme.Id, Sources = [new Feed("Local", AppContext.BaseDirectory)] });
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
                var shell = new Shell(new Preferences { Theme = theme, Accent = accent, Paginated = true });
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
                Click(Buttons().Single(b => b.Name == "NavLocalPackages"));
                var first = Path.Combine(root.FullName, fixture.FileName);
                var second = Path.Combine(root.FullName, "copy.nupkg");
                File.Copy(first, second);
                window.OpenDroppedPackages(first, second, first, "notes.txt");
                await Until(() => Buttons().Count(b => b.Name == "InspectLocal") == 2);
                Click(Buttons().Last(b => b.Name == "InspectLocal"));
                await Until(() => Buttons().Any(b => b.Name == "NestedBack"));
                Click(Buttons().Single(b => b.Name == "NestedBack"));
                await Until(() => Buttons().Count(b => b.Name == "InspectLocal") == 2);
                Click(Buttons().Last(b => b.Name == "RemoveLocal"));
                await Until(() => Buttons().Count(b => b.Name == "InspectLocal") == 1);
                Click(Buttons().Single(b => b.Name == "ClearLocal"));
                Assert.True(File.Exists(second));
                File.Delete(second);
                Click(Buttons().Last(b => b.Name == "NavSource"));
                await Until(() => Buttons().Any(b => b.Name == "PublishPackage"));
                window.OpenDroppedPackages(Path.Combine(root.FullName, fixture.FileName));
                await Until(() => Buttons().Any(b => b.Name == "ReviewDestination"));
                Assert.Equal(state.Sources[1], window.GetVisualDescendants().OfType<ComboBox>().Single().SelectedItem);
                Assert.Empty(Directory.GetFiles(target));
                Click(Buttons().Single(b => b.Name == "InspectFiles"));
                await Until(() => Buttons().Any(b => b.Name == "NestedBack"));
                Click(Buttons().Single(b => b.Name == "NestedBack"));
                await Until(() => Buttons().Any(b => b.Name == "ReviewDestination"));
                Click(Buttons().Single(b => b.Name == "NestedBack"));
                await Until(() => Buttons().Any(b => b.Name == "PublishPackage"));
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
                sections.SelectedIndex = 3;
                await Until(() => Buttons().Any(b => b.Name == "VersionRow"));
                sections.SelectedIndex = 2;
                await Until(() => Buttons().Any(b => b.Name == "PackageDependency"));
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == ">= 1.0.0 and < 2.0.0");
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
                Click(Buttons().Single(b => b.Name == "Publish"));
                await Until(() => Buttons().Any(b => b.Name == "ReviewDestination"));
                var picker = window.GetVisualDescendants().OfType<ComboBox>().Single();
                Assert.Null(picker.SelectedItem);
                picker.SelectedIndex = 1;
                Click(Buttons().Single(b => b.Name == "ReviewDestination"));
                await Until(() => Buttons().Any(b => b.Name == "ConfirmPublish"));
                var destination = Path.Combine(target, fixture.FileName);
                Assert.False(File.Exists(destination));
                Click(Buttons().Single(b => b.Name == "ConfirmPublish"));
                await Until(() => File.Exists(destination) && picker.IsEnabled);
                Assert.Equal(File.ReadAllBytes(Path.Combine(root.FullName, fixture.FileName)), File.ReadAllBytes(destination));
                for (int i = 0; i < 50; i++)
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
