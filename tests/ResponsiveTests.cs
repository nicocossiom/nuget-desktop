using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NuGetDesktop;
using Xunit;

[Collection("Avalonia")]
public class ResponsiveTests(DesktopFixture fixture)
{
    [Fact]
    public async Task ResizeWorkspace()
    {
        await fixture.Session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "dark");
            var feed = Directory.CreateDirectory(Path.Combine(fixture.Root.FullName, Guid.NewGuid().ToString()));
            var package = Workflow.Fixture("1.2.3", "Example.Extensions.Logging");
            await package.Save(Path.Combine(feed.FullName, package.FileName), default);
            var window = new Shell(new Preferences { FileName = fixture.Profile(), Sources = [new Feed("Local", feed.FullName)] });
            window.Show();
            try
            {
                Control Get(string name) => window.GetVisualDescendants().OfType<Control>().Single(c => c.Name == name);
                void Click(string name) => Get(name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void Press(Control target)
                {
                    var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
                    window.MouseMove(point);
                    window.MouseDown(point, Avalonia.Input.MouseButton.Left);
                    window.MouseUp(point, Avalonia.Input.MouseButton.Left);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }
                void Layout(string name)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    if (Environment.GetEnvironmentVariable("LAYOUT_CAPTURE") is not { } output) return;
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(output + name + ".png", new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                }
                async Task WaitFor(string name)
                {
                    for (int i = 0; i < 200 && !window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name); i++)
                        await Task.Delay(25);
                    Assert.True(Get(name).IsEffectivelyVisible);
                }
                await WaitFor("PackageResult");
                foreach (int width in new[] { 320, 375, 768, 1280, 375 })
                {
                    window.Width = width;
                    window.Height = 720;
                    Layout("browse" + width);
                    Assert.Equal(width, window.Bounds.Width);
                    Assert.Equal(width >= 850, Get("SidebarSearch").IsEffectivelyVisible);
                    Assert.Equal(width >= 850, Get("NewTab").IsEffectivelyVisible);
                    Assert.Equal(width < 850, Get("Tabs").IsEffectivelyVisible);
                    Assert.Equal(width is 320 or 375, Get("BrowseFilters").IsEffectivelyVisible);
                    Assert.True(Get("PackageSearch").Bounds.Width >= 130);
                }
                var filters = (Expander)Get("BrowseFilters");
                filters.IsExpanded = true;
                Layout("filters");
                Click("FeedFilter");
                Layout("feeds");
                var choices = Get("FeedChoices");
                Assert.InRange(choices.TranslatePoint(default, window)!.Value.X + choices.Bounds.Width, 200, window.Bounds.Width);
                window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
                filters.IsExpanded = false;
                Layout("closed");
                Click("PackageResult");
                await WaitFor("PackageHeading");
                Layout("details");
                Assert.True(Get("PackageHeading").Bounds.Width >= 240);
                Assert.True(Get("PackageVersion").TranslatePoint(default, window)!.Value.Y >=
                    Get("PackageHeading").TranslatePoint(default, window)!.Value.Y + Get("PackageHeading").Bounds.Height);
                Click("PackageActionsToggle");
                Layout("actions");
                Click("InspectFiles");
                await WaitFor("PackageFiles");
                Layout("inspector");
                Assert.True(Get("PackageFiles").Bounds.Width >= 320);
                Assert.True(Get("FilePreview").TranslatePoint(default, window)!.Value.Y >
                    Get("PackageFiles").TranslatePoint(default, window)!.Value.Y);
                window.Width = 667;
                window.Height = 320;
                Layout("landscape");
                Press(Get("ToggleSidebar"));
                Layout("open");
                Press(Get("SidebarSearch"));
                Layout("palette");
                var results = Get("PaletteResults");
                Assert.InRange(results.TranslatePoint(default, window)!.Value.Y + results.Bounds.Height, 100, window.Bounds.Height);
                Assert.False(Get("SidebarSearch").IsEffectivelyVisible);
                Press(((ListBox)results).ContainerFromIndex(0)!);
                await WaitFor("PackageSearch");
                Assert.DoesNotContain(results, window.GetVisualDescendants());
                window.Width = 375;
                window.Height = 720;
                Click("ToggleSidebar");
                Layout("drawer");
                Click("NavSettings");
                Layout("settings");
                Assert.True(Get("Page").Bounds.Width >= 320);
                var themes = (Avalonia.Controls.Primitives.UniformGrid)Get("ThemeChoices");
                Assert.Equal(2, themes.Columns);
                window.Width = 1160;
                Layout("desktopSettings");
                Assert.Equal(3, themes.Columns);
                window.Width = 375;
                Layout("phoneSettings");
                Assert.False(Get("SidebarSearch").IsEffectivelyVisible);
                ((RadioButton)Get("SettingsSources")).IsChecked = true;
                Layout("sources");
                Get("OpenFolder").BringIntoView();
                Layout("sourceActions");
                Assert.Equal(1, Get("OpenFolder").Opacity);
                Click("ToggleSidebar");
                Click("NavAllPackages");
                Layout("home");
                Press(Get("Tabs"));
                Layout("switcher");
                Press(Get("CreateTab"));
                var strip = (Avalonia.Controls.Primitives.TabStrip)Get("WorkspaceTabs");
                Assert.Equal(2, strip.Items.Count);
                window.Width = 1160;
                Layout("wideTabs");
                Assert.True(strip.IsEffectivelyVisible);
                window.Width = 375;
                Layout("compactTabs");
                Press(Get("Tabs"));
                Layout("twoTabs");
                Press(window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "CloseListedTab"));
                Assert.Single(strip.Items);
                Assert.True(Get("PackageSearch").Bounds.Width >= 130);
            }
            finally { window.Close(); }
            return true;
        }, default);
    }
}
