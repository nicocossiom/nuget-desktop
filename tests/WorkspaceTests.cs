using NuGetDesktop;
using Xunit;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

[Collection("Avalonia")]
public class WorkspaceTests(DesktopFixture fixture)
{
    [Theory]
    [InlineData("light", "#191919", "#FFFFFF", "#B8001C")]
    [InlineData("dark", "#FFFFFF", "#000000", "#D8364E")]
    public void ThemeDefaultsAndExplicitAccents(string theme, string accent, string foreground, string crimson)
    {
        var defaults = new Preferences();
        Assert.Equal(Themes.System, defaults.Theme);
        var palette = Themes.Resolve(theme, defaults.Accent);
        Assert.Equal(accent, palette.Accent);
        Assert.Equal(foreground, palette.OnAccent);
        Assert.Equal(crimson, Themes.Resolve(theme, "red").Accent);
        Assert.Equal("#123456", Themes.Resolve(theme, "#123456").Accent);
    }

    [Fact]
    public void NewProfilesNeverTargetUserSettings()
    {
        var path = new Preferences().FileName;
        Assert.StartsWith(Path.GetTempPath(), path);
        Assert.NotEqual(new Preferences().FileName, path);
    }

    [Fact]
    public void StaleAndUnreadableProfilesRemainIntact()
    {
        var path = fixture.Profile();
        var first = Preferences.Load(out _, path);
        var second = Preferences.Load(out _, path);
        first.Theme = "black";
        first.Save();
        Assert.Throws<IOException>(() => second.Save());
        Assert.Equal("black", Preferences.Load(out _,path).Theme);
        File.WriteAllText(path,"invalid");
        var unreadable = Preferences.Load(out _,path);
        Assert.Throws<IOException>(() => unreadable.Save());
        Assert.Equal("invalid",File.ReadAllText(path));
    }

    [Fact]
    public async Task CachedImagesAreBoundedAndClearable()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var profile = Path.Combine(root.FullName, "prefs.json");
            var url = new Uri("https://example.org/logo.png");
            int calls = 0;
            Task<byte[]?> Load() { calls++; return Task.FromResult<byte[]?>([1,2,3]); }
            async Task Read(Uri uri) => Assert.Equal(new byte[] {1,2,3}, await new PackageDisk(profile).Image(uri,Load,3,default));
            await Read(url);
            await Read(url);
            Assert.Equal(1, calls);
            await Read(new Uri(url + "?token=private"));
            await Read(new Uri(url + "?token=private"));
            Assert.Equal(3, calls);
            await new PackageDisk(profile).Clear();
            await Read(url);
            Assert.Equal(4, calls);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void DiagnosticExcludesMessagesAndPaths()
    {
        try { throw new IOException(@"C:\private\test https://example.org/?token=secret"); }
        catch (Exception ex)
        {
            var report = Diagnostics.Summary(ex);
            Assert.Contains("IOException",report);
            Assert.DoesNotContain("private",report);
            Assert.DoesNotContain("secret",report);
        }
    }

    [Fact]
    public void CompareAndExport()
    {
        var changes = Shell.Changes(Workflow.Fixture("1.0.0"), Workflow.Fixture("2.0.0", dependencies:
            """<tags>example</tags><dependencies><dependency id="Foo" version="1.0.0" /></dependencies>"""));
        Assert.Contains(changes["Dependencies"], s => s.Contains("Foo"));
        Assert.Contains(changes["Metadata"], s => s.Contains("example"));
        using var output = new MemoryStream();
        Shell.ExportFeeds(output,[GitHubPackages.Source("team","privateuser"),new Feed("hidden","https://example.org/api?key=privatekey")]);
        var json = Encoding.UTF8.GetString(output.ToArray());
        Assert.DoesNotContain("private",json);
        Assert.Contains("team",json);
    }

    [Fact]
    public async Task TitleTabsAndOverflow()
    {
        await fixture.Session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "black", "#FFFFFF");
            var window = new Shell(new Preferences { FileName = fixture.Profile(), WindowWidth = 900, WindowHeight = 620 });
            window.Show();
            try
            {
                IEnumerable<T> Find<T>() where T : Control => window.GetVisualDescendants().OfType<T>();
                Button Get(string id) => Find<Button>().Single(btn => btn.Name == id);
                void Click(string id) => Get(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void Layout() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                void Capture(string suffix)
                {
                    if (Environment.GetEnvironmentVariable("TABS_CAPTURE") is not { } output) return;
                    using var frame = window.CaptureRenderedFrame();
                    frame!.Save(output + suffix + ".png", new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                }
                Layout();
                Click("NewTab");
                Click("NavSettings");
                Layout();
                Capture("pair");
                var tabs = Find<Avalonia.Controls.Primitives.TabStrip>().Single();
                Assert.Equal(1, tabs.SelectedIndex);
                void Press(Control target, Avalonia.Input.MouseButton button = Avalonia.Input.MouseButton.Left)
                {
                    var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), window)!.Value;
                    window.MouseMove(point);
                    window.MouseDown(point, button);
                    window.MouseUp(point, button);
                    Layout();
                }
                Press((Control)tabs.Items[0]!);
                Assert.Equal(0, tabs.SelectedIndex);
                Press((Control)tabs.Items[1]!);
                Assert.Equal(1, tabs.SelectedIndex);
                Assert.True(Get("SidebarSearch").TranslatePoint(default, window)!.Value.Y >= Get("Back").TranslatePoint(default, window)!.Value.Y + Get("Back").Bounds.Height);
                Assert.True(Get("Back").TranslatePoint(default, window)!.Value.Y >= 44);
                for (int i = 0; i < 5; i++) Click("NewTab");
                await Task.Delay(80);
                Layout();
                Capture("many");
                Assert.True(Get("Tabs").IsVisible);
                Assert.Equal(6, tabs.SelectedIndex);
                tabs.SelectedIndex = 0;
                Layout();
                tabs.SelectedIndex = 1;
                Layout();
                Assert.Contains(Find<TextBox>(), t => t.Name == "SearchSettings");
                var firstClose = Find<Button>().First(b => b.Name == "CloseTab");
                Assert.True(firstClose.TranslatePoint(default, window)!.Value.X > 80);
                Press(firstClose);
                Layout();
                Assert.Equal(0, tabs.SelectedIndex);
                Assert.Contains(Find<TextBox>(), t => t.Name == "SearchSettings");
                Assert.Equal(6, tabs.Items.Count);
                Press((Control)tabs.Items[1]!, Avalonia.Input.MouseButton.Middle);
                Assert.Equal(5, tabs.Items.Count);
                Assert.Equal(0, tabs.SelectedIndex);
                Press(Get("ToggleSidebar"));
                Assert.False(Get("Back").IsEffectivelyVisible);
                Press(Get("ToggleSidebar"));
                Assert.True(Get("Back").IsEffectivelyVisible);
                for (int i = tabs.Items.Count; i > 2; i--)
                    Find<Button>().Last(b => b.Name == "CloseTab").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Click("NavFavorites");
                Layout();
                Assert.Single(Find<Control>(), c => c.Name == "PageIcon");
                tabs.SelectedIndex = 1;
                Click("NavRecent");
                Layout();
                var icons = Find<Border>().Where(b => b.Name == "TabIcon").ToArray();
                Assert.Equal(2, icons.Length);
                Assert.All(icons, b => Assert.NotNull(b.Child));
                string GeometryOf(Control host) => host.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Single().Data!.ToString()!;
                Assert.Equal(GeometryOf(Get("NavFavorites")), GeometryOf(icons[0]));
                Assert.Equal(GeometryOf(Get("NavRecent")), GeometryOf(icons[1]));
                Assert.Equal(GeometryOf(icons[1]), GeometryOf(Find<Control>().Single(c => c.Name == "PageIcon")));
                Capture("library");
            }
            finally { window.Close(); }
            return true;
        }, default);
    }

    [Fact]
    public async Task MultiFeedReview()
    {
        var session = fixture.Session;
        await session.Dispatch<bool>(async () =>
        {
            Themes.Apply(Application.Current!, "black");
            var root = Directory.CreateTempSubdirectory();
            var a = root.CreateSubdirectory("a").FullName;
            var b = root.CreateSubdirectory("b").FullName;
            var prefs = new Preferences { FileName = Path.Combine(root.FullName,"prefs.json"), Sources = [new("One",a),new("Two",b)] };
            var window = new Shell(prefs);
            window.Show();
            IEnumerable<T> Find<T>() where T : Control => window.GetVisualDescendants().OfType<T>();
            Button Get(string id) => Find<Button>().First(btn => btn.Name == id);
            void Click(string id) => Get(id).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            async Task Wait(Func<bool> ready)
            {
                for (int i=0;i<200 && !ready();i++) await Task.Delay(20);
                Assert.True(ready());
            }
            try
            {
                await Wait(() => window.IsEnabled);
                Click("NewTab");
                await Wait(() => Find<Avalonia.Controls.Primitives.TabStripItem>().Count(btn => btn.Name == "WorkspaceTab") == 2);
                Click("NavSettings");
                await Wait(() => Find<ComboBox>().Any(c => c.Name == "Language"));
                Find<ComboBox>().First(c => c.Name == "Language").SelectedIndex = 1;
                await Wait(() => Find<TextBlock>().Any(c => c.Text == "Configuración"));
                Find<ComboBox>().First(c => c.Name == "Language").SelectedIndex = 0;
                Click("Back");
                await Wait(() => !Find<ComboBox>().Any(c => c.Name == "Language"));
                Click("Forward");
                await Wait(() => Find<ComboBox>().Any(c => c.Name == "Language"));
                Click("NavSource");
                var package = Workflow.Fixture("1.2.3");
                var path = Path.Combine(root.FullName,package.FileName);
                await package.Save(path,default);
                var duplicate = Path.Combine(b,package.FileName);
                File.Copy(path,duplicate);
                window.OpenDroppedPackages(path);
                await Wait(() => Find<Button>().Any(btn => btn.Name == "RemovePackage"));
                var more = Find<Expander>().First(e => e.Header is "Additional destinations");
                more.IsExpanded = true;
                await Wait(() => Find<CheckBox>().Any(c => c.Content is "Two"));
                Find<CheckBox>().First(c => c.Content is "Two").IsChecked = true;
                Click("ReviewDestination");
                await Wait(() => Get("ReviewDestination").IsEnabled);
                Assert.False(Get("ConfirmPublish").IsEnabled);
                Assert.Empty(Directory.GetFiles(a));
                File.Delete(duplicate);
                Click("ReviewDestination");
                await Wait(() => Get("ConfirmPublish").IsEnabled);
                Click("ConfirmPublish");
                await Wait(() => prefs.Publications.Count == 2);
                Assert.True(File.Exists(duplicate));
                Assert.True(File.Exists(Path.Combine(a, package.FileName)));
            }
            finally { window.Close(); root.Delete(true); }
            return true;
        }, default);
    }
}
