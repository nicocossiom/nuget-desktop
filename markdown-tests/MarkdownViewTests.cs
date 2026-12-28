using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NuGetDesktop.Markdown;
using Xunit;

// Avalonia caches thread-affine theme resources. Keep one dispatcher for the suite.
public sealed class MarkdownSession : IDisposable
{
    public HeadlessUnitTestSession Dispatcher { get; } = HeadlessUnitTestSession.StartNew(typeof(MarkdownViewTests));
    public void Dispose() => Dispatcher.Dispose();
}

public class MarkdownViewTests(MarkdownSession fixture) : IClassFixture<MarkdownSession>
{
    public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<Application>()
        .UseSkia().UseHeadless(new() { UseHeadlessDrawing = false });

    async Task Check(Action test)
    {
        var session = fixture.Dispatcher;
        await session.Dispatch(() =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            test();
            return Task.CompletedTask;
        }, default);
    }

    static Window Show(MarkdownView view)
    {
        var window = new Window { Content = view, Width = 320, Height = 680 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    [Fact]
    public Task VideoLinksRequireExplicitPlayback() => Check(() =>
    {
        var view = new MarkdownView("""
            [Demo](https://example.org/demo.mp4?v=1)

            <video controls><source src="https://example.org/demo.webm"></video>

            <video><source src="https://example.org/a.mp4" height="720"><source height="360" src="https://example.org/b.mp4"></video>

            <video src="file:///C:/test.mp4"></video>

            [Private](https://localhost/a.mp4)
            """, _ => Brushes.Black, _ => { });
        var window = Show(view);
        Assert.Equal(3, view.GetVisualDescendants().OfType<VideoViewer>().Count());
        Assert.DoesNotContain(view.GetVisualDescendants().OfType<Image>(), i => i.Source != null);
        window.Close();
    });

    [Fact]
    public async Task PlaygroundVideoExamples()
    {
        var session = fixture.Dispatcher;
        await session.Dispatch<bool>(async () =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            var sample = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sample.md"));
            var view = new MarkdownView(sample.Split("## Quick start")[0], _ => Brushes.Black, _ => { },
                loadRemoteImages: Environment.GetEnvironmentVariable("TEST_HOSTED_VIDEO") == "youtube", readVideo: _ => throw new InvalidOperationException("Unexpected local playback"));
            var window = Show(view);
            var videos = view.GetVisualDescendants().OfType<VideoViewer>().ToArray();
            Assert.Equal(4, videos.Length);
            Assert.Single(videos[2].GetVisualDescendants().OfType<Border>(), b => b.Name == "YouTubeMark" && b.IsEffectivelyVisible);
            Assert.DoesNotContain(videos[3].GetVisualDescendants().OfType<Border>(), b => b.Name == "YouTubeMark");
            var urls = view.GetVisualDescendants().OfType<HyperlinkButton>().Select(b => b.NavigateUri?.Host).ToList();
            Assert.Contains("www.youtube.com", urls);
            Assert.Contains("vimeo.com", urls);
            if (Environment.GetEnvironmentVariable("TEST_HOSTED_VIDEO") is { } provider)
            {
                Console.WriteLine("Starting hosted " + provider);
                var clip = videos[provider == "youtube" ? 2 : 3];
                if (provider == "youtube")
                {
                    for (int i = 0; i < 180 && !clip.GetVisualDescendants().OfType<Image>().Any(x => x.Name == "VideoThumbnail"); i++) await Task.Delay(100);
                    Assert.Contains(clip.GetVisualDescendants().OfType<Image>(), x => x.Name == "VideoThumbnail" && x.Source != null);
                    Assert.Contains(clip.GetVisualDescendants().OfType<TextBlock>(), x => x.Name == "VideoTitle" && x.Text!.Contains("Big Buck Bunny"));
                    Assert.Contains(clip.GetVisualDescendants().OfType<TextBlock>(), x => x.Name == "VideoChannel" && x.Text == "Blender");
                }
                var start = clip.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoStart");
                var timeline = clip.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "VideoSeek");
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 500 && timeline.Value < .2 && (!start.IsEffectivelyVisible || !start.IsEnabled); i++) await Task.Delay(100);
                var quality = clip.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoQuality");
                Assert.True(timeline.Value >= .2, $"{quality.Content} " + string.Join(" ", clip.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
                Console.WriteLine($"Loaded {Avalonia.Automation.AutomationProperties.GetName(quality)} at {timeline.Value}");
                if (provider == "youtube")
                {
                    Assert.IsType<Avalonia.Controls.Shapes.Path>(quality.Content);
                    Assert.Equal("Video quality (720p)", Avalonia.Automation.AutomationProperties.GetName(quality));
                    Assert.True(clip.HasAudio);
                    var menu = Assert.IsType<MenuFlyout>(quality.Flyout);
                    Assert.Equal("720p", menu.Items.OfType<MenuItem>().Single(i => i.IsChecked).Header);
                    menu.ShowAt(quality);
                    Dispatcher.UIThread.RunJobs();
                    Assert.True(menu.IsOpen);
                    var item = menu.Items.OfType<MenuItem>().Single(i => i.Header is "360p");
                    double previous = timeline.Value;
                    item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    for (int i = 0; i < 150 && timeline.Value < previous + .3; i++) await Task.Delay(100);
                    Assert.Equal("360p", menu.Items.OfType<MenuItem>().Single(i => i.IsChecked).Header);
                    menu.Hide();
                    Assert.True(timeline.Value > previous);
                    Assert.True(clip.HasAudio);
                    var pause = clip.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoPlay");
                    pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Assert.Contains(clip.GetVisualDescendants().OfType<TextBlock>(), x => x.Name == "PlayingChannel" && x.Text == "Blender" && x.IsEffectivelyVisible);
                    Assert.Contains(clip.GetVisualDescendants().OfType<TextBlock>(), x => x.Name == "PlayingTitle" && x.Text!.Contains("Big Buck Bunny") && x.IsEffectivelyVisible);
                    var image = clip.GetVisualDescendants().OfType<Image>().Single(i => i.Source is Avalonia.Media.Imaging.WriteableBitmap);
                    Assert.Equal(360, Assert.IsType<Avalonia.Media.Imaging.WriteableBitmap>(image.Source).PixelSize.Height);
                }
            }
            if (Environment.GetEnvironmentVariable("TEST_LIVE_VIDEO") == "1")
            {
                var remote = videos[1];
                var start = remote.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoStart");
                var timeline = remote.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "VideoSeek");
                start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                for (int i = 0; i < 200 && timeline.Value < .2; i++) await Task.Delay(100);
                Assert.True(timeline.Value >= .2, string.Join(" ", remote.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
            }
            window.Close();
            return true;
        }, default);
    }

    sealed class VideoHandler : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests++;
            var offset = request.Headers.Range!.Ranges.Single().From!.Value;
            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "red.mp4"));
            var response = new HttpResponseMessage(System.Net.HttpStatusCode.PartialContent)
            {
                Content = new StreamContent(new MemoryStream(bytes, (int)offset, bytes.Length - (int)offset))
            };
            response.Content.Headers.ContentRange = new(offset, bytes.Length - 1, bytes.Length);
            return Task.FromResult(response);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task VideoDecodesPackageFrame(bool online)
    {
        var session = fixture.Dispatcher;
        await session.Dispatch<bool>(async () =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            if (!OperatingSystem.IsWindows()) return true;
            var handler = new VideoHandler();
            using var client = new HttpClient(handler) { MaxResponseContentBufferSize = 10 };
            var view = new MarkdownView(online ? "[Video](https://example.org/red.mp4)" : "[Video](red.mp4)", _ => Brushes.Black, _ => { },
                path: "docs/readme.md", videoTransport: client, readVideo: file => file == "docs/red.mp4" ? File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "red.mp4")) : null);
            var window = Show(view);
            var play = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoPlay");
            var image = view.GetVisualDescendants().OfType<Image>().Single();
            Assert.Equal(0, handler.Requests);
            view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoStart").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            bool red = false;
            for (int i = 0; i < 150 && !red; i++)
            {
                await Task.Delay(30);
                Dispatcher.UIThread.RunJobs();
                if (image.Source is Avalonia.Media.Imaging.WriteableBitmap bitmap)
                {
                    using var buffer = bitmap.Lock();
                    var pixel = buffer.Address + buffer.RowBytes * 200 + 400 * 4;
                    red = System.Runtime.InteropServices.Marshal.ReadByte(pixel, 2) > 200 && System.Runtime.InteropServices.Marshal.ReadByte(pixel, 1) < 30;
                }
            }
            Assert.Equal(online, handler.Requests > 0);
            Assert.True(red, string.Join(" ", view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text)));
            var header = view.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "VideoHeader");
            window.MouseMove(image.TranslatePoint(new Point(30, 50), window)!.Value);
            Dispatcher.UIThread.RunJobs();
            Assert.True(header.IsEffectivelyVisible);
            window.MouseMove(new Point(10, 650));
            Dispatcher.UIThread.RunJobs();
            Assert.False(header.IsEffectivelyVisible);
            void ClickFrame(Window host)
            {
                var point = image.TranslatePoint(new Point(image.Bounds.Width / 2, image.Bounds.Height / 2), host)!.Value;
                host.MouseMove(point);
                host.MouseDown(point, Avalonia.Input.MouseButton.Left);
                host.MouseUp(point, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            var interval = Application.Current!.PlatformSettings!.GetDoubleTapTime(Avalonia.Input.PointerType.Mouse) + TimeSpan.FromMilliseconds(100);
            ClickFrame(window);
            await Task.Delay(interval);
            Assert.Equal("Resume", Avalonia.Automation.AutomationProperties.GetName(play));
            var browser = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoBrowser");
            Assert.Equal(online, browser.IsEffectivelyVisible);
            var close = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoClose");
            Assert.True(close.IsEffectivelyVisible);
            var mute = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoMute");
            var volume = view.GetVisualDescendants().OfType<Slider>().Single(b => b.Name == "VideoVolume");
            Assert.True(play.TranslatePoint(default, window)!.Value.X < mute.TranslatePoint(default, window)!.Value.X);
            Assert.Equal(play.TranslatePoint(default, window)!.Value.Y, mute.TranslatePoint(default, window)!.Value.Y);
            mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(0, volume.Value);
            mute.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(70, volume.Value);
            var seek = view.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "VideoSeek");
            seek.Value = 1.5;
            await Task.Delay(350);
            Assert.InRange(seek.Value, 1.3, 1.7);
            var expand = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoFullscreen");
            ClickFrame(window);
            ClickFrame(window);
            var full = Assert.Single(window.OwnedWindows);
            await Task.Delay(interval);
            Assert.Equal("Resume", Avalonia.Automation.AutomationProperties.GetName(play));
            ClickFrame(full);
            ClickFrame(full);
            await Task.Delay(interval);
            Assert.Empty(window.OwnedWindows);
            Assert.Equal("Resume", Avalonia.Automation.AutomationProperties.GetName(play));
            ClickFrame(window);
            await Task.Delay(interval);
            Assert.Equal("Pause", Avalonia.Automation.AutomationProperties.GetName(play));
            expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Single(window.OwnedWindows);
            close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(window.OwnedWindows);
            Assert.Null(image.Source);
            Assert.True(view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoStart").IsEffectivelyVisible);
            window.Close();
            Assert.Null(image.Source);
            return true;
        }, default);
    }

    [Fact]
    public Task HeadingBadgesAlignWithHeadingText() => Check(() =>
    {
        var view = new MarkdownView("# Serilog [![Build](a.svg)](https://example.org) ![Version](b.svg)", _ => Brushes.Black, _ => { },
            _ => System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='80' height='20'><rect width='80' height='20'/></svg>"));
        var window = Show(view);
        var title = view.GetVisualDescendants().OfType<SelectableTextBlock>().First();
        var line = title.TextLayout.TextLines[0];
        var badges = view.GetVisualDescendants().OfType<Image>().ToArray();
        Assert.Equal(2, badges.Length);
        foreach (var badge in badges)
        {
            double center = badge.TranslatePoint(new Point(0, badge.Bounds.Height / 2), title)!.Value.Y;
            Assert.True(Math.Abs(center - line.Height / 2) < 3, $"Badge center {center}, line height {line.Height}");
        }
        window.Close();
    });

    [Fact]
    public Task LinkedBadgeHasImageAndLinkActions() => Check(() =>
    {
        string? copied = null;
        var view = new MarkdownView("[![Build](badge.svg)](https://example.org/docs)", _ => Brushes.Black, value => copied = value,
            _ => System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='80' height='20'><rect width='80' height='20'/></svg>"));
        var window = Show(view);
        var badge = Assert.Single(view.GetVisualDescendants().OfType<Image>());
        Assert.Equal(80, badge.Bounds.Width);
        var point = badge.TranslatePoint(new Point(5, 5), window)!.Value;
        ContextMenu? opened = null;
        using var subscription = ContextMenu.OpenedEvent.AddClassHandler<ContextMenu>((menu, _) => opened = menu);
        window.MouseDown(point, Avalonia.Input.MouseButton.Right);
        window.MouseUp(point, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(opened);
        var items = opened.Items.OfType<MenuItem>().ToArray();
        Assert.Contains(items, i => i.Header is "Copy image");
        Assert.Contains(items, i => i.Header is "Save image as\u2026");
        Assert.Contains(items, i => i.Header is "Open in browser");
        items.Single(i => i.Header is "Copy link").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("https://example.org/docs", copied);
        opened.Close();
        window.Close();
    });

    [Fact]
    public Task DragSelectsAcrossParagraphs() => Check(() =>
    {
        string? copied = null;
        var window = Show(new MarkdownView("First paragraph\n\nSecond paragraph", _ => Brushes.Black, value => copied = value));
        var blocks = window.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
        Point At(int index, int x) => blocks[index].TranslatePoint(new Point(x, 8), window)!.Value;
        window.MouseDown(At(0, 3), Avalonia.Input.MouseButton.Left);
        window.MouseMove(At(0, 40), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        window.MouseMove(At(1, 70), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        window.MouseUp(At(1, 70), Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("paragraph", blocks[0].SelectedText);
        Assert.Contains("Second", blocks[1].SelectedText);
        window.KeyPress(Avalonia.Input.Key.C, OperatingSystem.IsMacOS() ? Avalonia.Input.RawInputModifiers.Meta : Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.C, "c");
        Assert.Contains("paragraph" + Environment.NewLine + "Second", copied);
        window.Close();
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task WrappedSelectionSurvivesFocusChanges(bool reverse) => Check(() =>
    {
        string? copied = null;
        var view = new MarkdownView("""
            First paragraph about **Azure** service clients that wraps onto several lines with `SecretClient` examples.

            See [documentation](https://example.org) for the next step.

            Last paragraph with *configuration* details.
            """, key => key switch { "TextSelection" => Brushes.Silver, "AccentSoft" => Brushes.Transparent, _ => Brushes.Black }, value => copied = value);
        var window = new Window { Content = new ScrollViewer { Content = view }, Width = 320, Height = 400 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        var blocks = view.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
        blocks[reverse ? 0 : 2].Focus();
        Point At(int index, int x) => blocks[index].TranslatePoint(new Point(x, 8), window)!.Value;
        // The text width depends on the platform's installed fonts.
        var last = blocks[2].TextLayout.HitTestTextPosition("Last paragraph ".Length);
        var target = blocks[2].TranslatePoint(last.Center, window)!.Value;
        var (start, end) = reverse ? (target, At(0, 2)) : (At(0, 2), target);
        window.MouseDown(start, Avalonia.Input.MouseButton.Left);
        window.MouseMove(At(1, 50), Avalonia.Input.RawInputModifiers.LeftMouseButton);
        window.MouseMove(end, Avalonia.Input.RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        window.KeyPress(Avalonia.Input.Key.C, OperatingSystem.IsMacOS() ? Avalonia.Input.RawInputModifiers.Meta : Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.C, "c");
        using var sample = window.CaptureRenderedFrame();
        Assert.NotNull(sample);
        Assert.All(blocks, block => Assert.NotNull(block.Cursor));
        Assert.Contains("SecretClient examples.", copied);
        Assert.Contains("Azure service clients", copied);
        Assert.Contains("See documentation for the next step.", copied);
        Assert.Contains("Last paragraph", copied);
        window.Close();
    });

    [Fact]
    public Task SelectionCanStartBetweenParagraphs() => Check(() =>
    {
        string? copied = null;
        var view = new MarkdownView("First paragraph\n\nSecond paragraph\n\nThird paragraph", _ => Brushes.Black, value => copied = value);
        var window = Show(view);
        var blocks = view.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
        var gap = blocks[1].TranslatePoint(new Point(120, -3), window)!.Value;
        var end = blocks[2].TranslatePoint(new Point(80, 8), window)!.Value;
        window.MouseDown(gap, Avalonia.Input.MouseButton.Left);
        window.MouseMove(end, Avalonia.Input.RawInputModifiers.LeftMouseButton);
        window.MouseUp(end, Avalonia.Input.MouseButton.Left);
        window.KeyPress(Avalonia.Input.Key.C, OperatingSystem.IsMacOS() ? Avalonia.Input.RawInputModifiers.Meta : Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.C, "c");
        Assert.Contains("Second paragraph", copied);
        Assert.Contains("Third", copied);
        window.Close();
    });

    [Fact]
    public Task MermaidShowsDiagramAndKeepsInvalidSource() => Check(() =>
    {
        var view = new MarkdownView("```mermaid\nflowchart LR\n A --> B\n```\n\n```mermaid\nunknownDiagram\n```", _ => Brushes.Black, _ => { });
        var window = Show(view);
        for (int i = 0; i < 500 && view.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Drawing diagram…"); i++)
        {
            Thread.Sleep(10);
            Dispatcher.UIThread.RunJobs();
        }
        Assert.Single(view.GetVisualDescendants().OfType<Image>(), i => i.Name == "MermaidDiagram");
        Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Diagram unavailable. Showing Mermaid source.");
        window.Close();
    });

    [Theory]
    [InlineData("C#")]
    [InlineData("cs")]
    [InlineData("csharp")]
    public Task BadgeAndHighlighting(string language) => Check(() =>
    {
        var svg = "<svg xmlns='http://www.w3.org/2000/svg' width='80' height='20'><rect width='80' height='20' fill='green'/></svg>";
        var view = new MarkdownView($"![Build](badge.svg)\n\n```{language}\nvar x = 1;\r\nreturn x;\n```", _ => Brushes.Black, _ => { },
            _ => System.Text.Encoding.UTF8.GetBytes(svg));
        var window = Show(view);
        var badge = Assert.Single(view.GetVisualDescendants().OfType<Image>());
        Assert.Equal(80, badge.MaxWidth);
        Assert.Equal(240, Assert.IsType<Avalonia.Media.Imaging.Bitmap>(badge.Source).PixelSize.Width);
        Assert.Contains(view.GetVisualDescendants().OfType<SelectableTextBlock>(),
            t => t.Inlines?.Text == "var x = 1;\nreturn x;" && t.Inlines!.OfType<Avalonia.Controls.Documents.Run>().Any(r => r.Foreground != null));
        window.Close();
    });

    [Theory]
    [InlineData("javascript js JS node.js language-js", "const value = 'hello';")]
    [InlineData("typescript ts TS lang-ts", "const value: number = 42;")]
    [InlineData("python py python2 python3 py2 py3 Py3 .py", "print('hello')")]
    [InlineData("csharp cshar C# cs c-sharp", "var value = 42;")]
    [InlineData("shellscript bash sh zsh shell", "echo 'hello'")]
    [InlineData("powershell ps1 pwsh", "Write-Host 'hello'")]
    [InlineData("yaml yml", "name: example")]
    [InlineData("dockerfile Docker Containerfile", "FROM alpine")]
    [InlineData("xml nuspec csproj fsproj vbproj msbuild props targets xaml axaml NuGet.Config", "<Project Sdk=\"Microsoft.NET.Sdk\" />")]
    [InlineData("jsonc appsettings.json", "{ \"enabled\": true }")]
    [InlineData("kotlin kt kts", "val answer = 42")]
    [InlineData("scala sc", "val answer = 42")]
    [InlineData("graphql gql graphqls", "query GetUser { user { id } }")]
    [InlineData("toml .toml", "enabled = true")]
    [InlineData("terraform tf tfvars", "resource \"aws_instance\" \"app\" {}")]
    [InlineData("bicep bicepparam", "param location string = 'eastus'")]
    [InlineData("hcl .hcl", "enabled = true")]
    [InlineData("http rest", "GET https://example.org/api HTTP/1.1")]
    [InlineData("proto protobuf proto3", "message User { string name = 1; }")]
    [InlineData("dotenv env .env", "PORT=8080")]
    public Task FenceAliasesMatchCanonicalColors(string names, string code) => Check(() =>
    {
        string[]? expected = null;
        foreach (var name in names.Split(' '))
        {
            var view = new MarkdownView($"```{name}\n{code}\n```", _ => Brushes.Black, _ => { });
            var window = Show(view);
            var text = Assert.Single(view.GetVisualDescendants().OfType<SelectableTextBlock>());
            var colors = text.Inlines!.OfType<Avalonia.Controls.Documents.Run>()
                .Select(r => $"{r.Text}:{r.Foreground}").ToArray();
            Assert.True(colors.Length > 1, name);
            Assert.Equal(code, text.Inlines!.Text);
            Assert.True(text.Inlines.OfType<Avalonia.Controls.Documents.Run>()
                .Select(r => r.Foreground?.ToString()).Distinct().Count() > 1, name);
            Assert.Equal(expected ??= colors, colors);
            window.Close();
        }
    });

    [Fact]
    public Task CodeScrollsLocallyAndCopiesOriginalText() => Check(() =>
    {
        var code = "    " + new string('x', 240) + "\nreturn 42;";
        string? copied = null;
        var view = new MarkdownView($"```cs\n{code}\n```", _ => Brushes.Black, text => copied = text);
        var window = Show(view);
        var controls = view.GetVisualDescendants().ToList();
        var copy = Assert.Single(controls.OfType<Button>(), b => b.Name == "CopyCode");
        copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(code, copied);
        Assert.Contains(controls.OfType<ScrollViewer>(), s => s.Extent.Width > s.Viewport.Width && s.Viewport.Width <= 320);
        var wrap = Assert.Single(controls.OfType<CheckBox>(), b => b.Name == "WrapCode");
        var codeText = Assert.Single(controls.OfType<SelectableTextBlock>());
        var bar = Assert.Single(controls.OfType<Avalonia.Controls.Primitives.ScrollBar>(),
            b => b.Orientation == Avalonia.Layout.Orientation.Horizontal);
        void CheckClearance()
        {
            Assert.True(bar.IsVisible);
            var bottom = codeText.TranslatePoint(new Point(0, codeText.Bounds.Height), window)!.Value.Y;
            var top = bar.TranslatePoint(default, window)!.Value.Y;
            Assert.True(top >= bottom + 8, $"Text ends at {bottom}, scrollbar starts at {top}");
        }
        CheckClearance();
        var height = codeText.Bounds.Height;
        wrap.IsChecked = true;
        window.UpdateLayout();
        Assert.True(codeText.Bounds.Height > height);
        Assert.False(bar.IsVisible);
        copied = null;
        copy.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(code, copied);
        wrap.IsChecked = false;
        window.UpdateLayout();
        Assert.Equal(height, codeText.Bounds.Height);
        CheckClearance();
        window.Close();
    });

    [Fact]
    public Task RemoteImagesLoadOrFallBackToCaption() => Check(() =>
    {
        var calls = new List<Uri>();
        Task<byte[]?> Load(Uri uri, CancellationToken token)
        {
            calls.Add(uri);
            return uri.AbsolutePath switch
            {
                "/ok" => Task.FromResult<byte[]?>(Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=")),
                "/broken" => Task.FromResult<byte[]?>([1, 2, 3]),
                _ => throw new HttpRequestException()
            };
        }
        var view = new MarkdownView("""
            [![Logo](https://example.org/ok)](https://example.org/docs)
            ![Invalid](https://example.org/broken)
            ![Offline](https://example.org/offline)
            ![Local](https://localhost/icon)
            ![Plain](http://example.org/icon)
            """, _ => Brushes.Black, _ => { }, fetchImage: Load);
        var window = Show(view);
        Assert.Equal(3, calls.Count);
        var logo = Assert.Single(view.GetVisualDescendants().OfType<Image>());
        Assert.Equal("/docs", logo.FindAncestorOfType<HyperlinkButton>()!.NavigateUri!.AbsolutePath);
        Assert.Contains(new Uri("https://example.org/ok"), calls);
        var missing = view.GetVisualDescendants().OfType<Border>().Where(b => b.Name == "MissingImage")
            .Select(Avalonia.Automation.AutomationProperties.GetName).ToList();
        Assert.Contains("Image unavailable · Invalid", missing);
        Assert.Contains("Image unavailable · Offline", missing);
        window.Close();
    });

    [Fact]
    public Task TableHonorsHeaderAndColumnAlignment() => Check(() =>
    {
        var view = new MarkdownView("| Name | Count |\n| :--- | ---: |\n| One | 123 |", _ => Brushes.Black, _ => { });
        var window = Show(view);
        var table = Assert.Single(view.GetVisualDescendants().OfType<Grid>(), g => g.Name == "ReadmeTable");
        var cells = table.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
        Assert.Equal(4, cells.Length);
        Assert.Equal(FontWeight.SemiBold, cells[0].FontWeight);
        Assert.Equal(TextAlignment.Right, cells[3].TextAlignment);
        Assert.True(table.Bounds.Width <= view.Bounds.Width);
        window.Close();
    });

    [Fact]
    public Task OnlyArchiveImagesAndSafeWebLinksAreResolved() => Check(() =>
    {
        var reads = new List<string>();
        var view = new MarkdownView("""
            ![Local](../assets/logo%20small.png)
            ![Remote](https://example.org/a.png)
            ![File](file:///private.png)
            [Bad](javascript:alert)
            [Credentials](https://name:password@example.org/)
            [Docs](https://example.org/docs)
            """, _ => Brushes.Black, _ => { }, name => { reads.Add(name); return null; }, "docs/intro.md", loadRemoteImages: false);
        var window = Show(view);
        Assert.Equal("assets/logo small.png", Assert.Single(reads));
        var links = view.GetVisualDescendants().OfType<HyperlinkButton>().ToList();
        Assert.Equal(2, links.Count);
        Assert.All(links, b => Assert.True(b.NavigateUri is { Scheme: "https", UserInfo: "" }));
        Assert.Empty(view.GetVisualDescendants().OfType<Image>());
        window.Close();
    });

    [Fact]
    public Task InlineLinksUseTheSurroundingBaselineAndLinkColor() => Check(() =>
    {
        var view = new MarkdownView("Under the [System.Diagnostics](https://example.org) namespace", key =>
            key == "Link" ? Brushes.Blue : Brushes.Black, _ => { });
        var window = Show(view);
        var text = Assert.Single(view.GetVisualDescendants().OfType<SelectableTextBlock>());
        var button = Assert.Single(view.GetVisualDescendants().OfType<HyperlinkButton>());
        var label = Assert.IsType<TextBlock>(button.Content);
        var actual = label.TranslatePoint(new Point(0, label.TextLayout.TextLines[0].Baseline), text)!.Value.Y;
        var expected = text.TextLayout.TextLines[0].Baseline;
        Assert.True(Math.Abs(actual - expected) <= 1, $"Expected {expected}, got {actual}, button {button.Bounds}, label {label.Bounds}, offset {TextBlock.GetBaselineOffset(button)}");
        Assert.Same(Brushes.Blue, label.Foreground);
        window.Close();
    });

    [Fact]
    public Task LongLinksReflowWhenTheViewportShrinks() => Check(() =>
    {
        var caption = string.Join(" ", Enumerable.Repeat("Documentation", 9));
        var view = new MarkdownView($"[{caption}](https://example.org)", _ => Brushes.Black, _ => { });
        var window = Show(view);
        var link = Assert.Single(view.GetVisualDescendants().OfType<HyperlinkButton>());
        var height = link.Bounds.Height;
        Assert.InRange(link.Bounds.Width, 1, 320);
        window.Width = 680;
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Assert.True(link.Bounds.Height < height);
        window.Close();
    });

    [Fact]
    public async Task PausedVideoSkipsIdleFrameRendersAndUpdatesOnSeek()
    {
        if (!OperatingSystem.IsWindows()) return;
        var session = fixture.Dispatcher;
        await session.Dispatch<bool>(async () =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            var bytes = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "red.mp4"));
            var view = new MarkdownView("[Video](red.mp4)", _ => Brushes.Black, _ => { }, readVideo: f => f == "red.mp4" ? bytes : null);
            var window = Show(view);
            var video = Assert.Single(view.GetVisualDescendants().OfType<VideoViewer>());
            var start = video.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoStart");
            var play = video.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoPlay");
            var seek = video.GetVisualDescendants().OfType<Slider>().Single(s => s.Name == "VideoSeek");

            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 150 && (video.RenderedFrameCount == 0 || !seek.IsEnabled); i++)
            {
                await Task.Delay(30);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.True(video.RenderedFrameCount > 0);
            Assert.True(video.IsTimerEnabled);

            // Pause playback: timer must stop and idle period must not render extra frames.
            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(video.IsTimerEnabled);
            await Task.Delay(120);
            Dispatcher.UIThread.RunJobs();

            int rendersAfterPause = video.RenderedFrameCount;
            for (int i = 0; i < 12; i++)
            {
                await Task.Delay(50);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(rendersAfterPause, video.RenderedFrameCount);
            Assert.False(video.IsTimerEnabled);

            // Seeking while paused must render the target frame and then go idle again.
            seek.Value = 1.5;
            for (int i = 0; i < 40 && video.RenderedFrameCount == rendersAfterPause; i++)
            {
                await Task.Delay(25);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.True(video.RenderedFrameCount > rendersAfterPause, "Expected seek while paused to render a new frame.");
            Assert.InRange(seek.Value, 1.3, 1.7);

            await Task.Delay(250);
            Dispatcher.UIThread.RunJobs();
            int rendersAfterSeek = video.RenderedFrameCount;
            for (int i = 0; i < 12; i++)
            {
                await Task.Delay(50);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(rendersAfterSeek, video.RenderedFrameCount);

            window.Close();
            return true;
        }, default);
    }

    [Fact]
    public async Task PausedVideoQualitySwitchRendersNewResolutionAndStaysIdle()
    {
        if (!OperatingSystem.IsWindows()) return;
        var session = fixture.Dispatcher;
        await session.Dispatch<bool>(async () =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            var handler = new VideoHandler();
            using var client = new HttpClient(handler);
            var view = new MarkdownView(
                "<video><source src=\"https://example.org/a.mp4\" height=\"720\"><source src=\"https://example.org/b.mp4\" height=\"360\"></video>",
                _ => Brushes.Black, _ => { }, videoTransport: client);
            var window = Show(view);
            var video = Assert.Single(view.GetVisualDescendants().OfType<VideoViewer>());
            var start = video.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoStart");
            var play = video.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoPlay");
            var quality = video.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoQuality");
            var image = video.GetVisualDescendants().OfType<Image>().Single();

            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 150 && video.RenderedFrameCount == 0; i++)
            {
                await Task.Delay(30);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(720, Assert.IsType<Avalonia.Media.Imaging.WriteableBitmap>(image.Source).PixelSize.Height);

            play.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.False(video.IsTimerEnabled);

            var menu = Assert.IsType<MenuFlyout>(quality.Flyout);
            menu.Items.OfType<MenuItem>().Single(i => i.Header is "360p").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            for (int i = 0; i < 150 && video.RenderedFrameCount == 0; i++)
            {
                await Task.Delay(30);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(360, Assert.IsType<Avalonia.Media.Imaging.WriteableBitmap>(image.Source).PixelSize.Height);
            Assert.True(video.RenderedFrameCount > 0);
            Assert.False(video.IsTimerEnabled);

            await Task.Delay(120);
            Dispatcher.UIThread.RunJobs();
            int settled = video.RenderedFrameCount;
            for (int i = 0; i < 10; i++)
            {
                await Task.Delay(50);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Equal(settled, video.RenderedFrameCount);

            window.Close();
            return true;
        }, default);
    }

    [Fact]
    public async Task CorruptVideoTriggersErrorFallback()
    {
        if (!OperatingSystem.IsWindows()) return;
        var session = fixture.Dispatcher;
        await session.Dispatch<bool>(async () =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            var view = new MarkdownView("[Broken](broken.mp4)", _ => Brushes.Black, _ => { }, readVideo: _ => [1, 2, 3, 4]);
            var window = Show(view);
            var video = Assert.Single(view.GetVisualDescendants().OfType<VideoViewer>());
            var start = video.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "VideoStart");
            var image = video.GetVisualDescendants().OfType<Image>().Single();

            start.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            bool failed = false;
            for (int i = 0; i < 100 && !failed; i++)
            {
                await Task.Delay(30);
                Dispatcher.UIThread.RunJobs();
                failed = video.GetVisualDescendants().OfType<TextBlock>()
                    .Any(t => t.Text == "Could not play this video. Check the source or format.");
            }
            Assert.True(failed);
            Assert.Null(image.Source);
            Assert.False(video.IsTimerEnabled);
            window.Close();
            return true;
        }, default);
    }

    [Fact]
    public async Task AsyncRemoteImagesDecodeOffUiThreadAndRespectCancellation()
    {
        var session = fixture.Dispatcher;
        await session.Dispatch<bool>(async () =>
        {
            Application.Current!.Styles.Add(new FluentTheme());
            var svgPending = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var pngPending = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelledPending = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelledTokens = new List<CancellationToken>();

            Task<byte[]?> Load(Uri uri, CancellationToken token)
            {
                if (uri.AbsolutePath == "/cancel.png")
                {
                    cancelledTokens.Add(token);
                    return cancelledPending.Task;
                }
                return uri.AbsolutePath == "/badge.svg" ? svgPending.Task : pngPending.Task;
            }

            var view = new MarkdownView("""
                ![Badge](https://example.org/badge.svg)
                ![Pixel](https://example.org/pixel.png)
                """, _ => Brushes.Black, _ => { }, fetchImage: Load);
            var window = Show(view);
            Assert.Empty(view.GetVisualDescendants().OfType<Image>());

            svgPending.SetResult(System.Text.Encoding.UTF8.GetBytes(
                "<svg xmlns='http://www.w3.org/2000/svg' width='80' height='20'><rect width='80' height='20' fill='green'/></svg>"));
            pngPending.SetResult(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));

            for (int i = 0; i < 100 && view.GetVisualDescendants().OfType<Image>().Count() < 2; i++)
            {
                await Task.Delay(20);
                Dispatcher.UIThread.RunJobs();
            }
            var images = view.GetVisualDescendants().OfType<Image>().ToArray();
            Assert.Equal(2, images.Length);
            Assert.Contains(images, img => img.MaxWidth == 80 && Assert.IsType<Avalonia.Media.Imaging.Bitmap>(img.Source).PixelSize.Width == 240);
            Assert.Contains(images, img => Assert.IsType<Avalonia.Media.Imaging.Bitmap>(img.Source).PixelSize.Width == 1);
            window.Close();

            // Detaching cancels an in-flight async fetch safely.
            var view2 = new MarkdownView("![Late](https://example.org/cancel.png)", _ => Brushes.Black, _ => { }, fetchImage: Load);
            var window2 = Show(view2);
            Assert.Single(cancelledTokens);
            Assert.False(cancelledTokens[0].IsCancellationRequested);
            window2.Close();
            Dispatcher.UIThread.RunJobs();
            Assert.True(cancelledTokens[0].IsCancellationRequested);
            cancelledPending.SetResult(Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
            await Task.Delay(50);
            Dispatcher.UIThread.RunJobs();
            return true;
        }, default);
    }

    [Fact]
    public Task SvgSafetyLimitsAndSanitizationArePreserved() => Check(() =>
    {
        Assert.True(VectorImages.IsSvg(System.Text.Encoding.UTF8.GetBytes("<svg width='10' height='10'/>")));
        Assert.True(VectorImages.IsSvg(System.Text.Encoding.UTF8.GetBytes("\uFEFF<?xml version='1.0'?><SVG width='10' height='10'/>")));
        Assert.False(VectorImages.IsSvg([0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A]));
        Assert.False(VectorImages.IsSvg([]));

        // Disallowed elements/attributes stripped while valid gradient/local url(#id) renders cleanly.
        var sanitized = """
            <svg xmlns="http://www.w3.org/2000/svg" width="40" height="20" onload="alert(1)">
              <script>alert(1)</script>
              <defs><linearGradient id="g1"><stop offset="0" stop-color="#fff"/></linearGradient></defs>
              <rect width="40" height="20" fill="url(#g1)" filter="url(https://evil.example/f)"/>
            </svg>
            """;
        var ok = VectorImages.BadgeBitmap(System.Text.Encoding.UTF8.GetBytes(sanitized));
        try
        {
            Assert.Equal(120, ok.Width);
            Assert.Equal(60, ok.Height);
            Assert.Equal(3f, ok.Scale);
        }
        finally { ok.Bitmap.Dispose(); }

        // Oversized (> 256 KB) rejected.
        var huge = System.Text.Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'>" + new string(' ', 260_000) + "</svg>");
        Assert.Throws<InvalidDataException>(() => VectorImages.BadgeBitmap(huge));

        // DTD rejected.
        var dtd = System.Text.Encoding.UTF8.GetBytes("<!DOCTYPE svg [<!ENTITY x 'y'>]><svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'/>");
        Assert.ThrowsAny<Exception>(() => VectorImages.BadgeBitmap(dtd));

        // Depth >= 32 rejected (including inside disallowed elements).
        var deepValid = "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'>" + string.Concat(Enumerable.Repeat("<g>", 33)) + string.Concat(Enumerable.Repeat("</g>", 33)) + "</svg>";
        Assert.Throws<InvalidDataException>(() => VectorImages.BadgeBitmap(System.Text.Encoding.UTF8.GetBytes(deepValid)));
        var deepDisallowed = "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'><script>" + string.Concat(Enumerable.Repeat("<x>", 32)) + string.Concat(Enumerable.Repeat("</x>", 32)) + "</script></svg>";
        Assert.Throws<InvalidDataException>(() => VectorImages.BadgeBitmap(System.Text.Encoding.UTF8.GetBytes(deepDisallowed)));

        // > 4000 elements rejected.
        var many = "<svg xmlns='http://www.w3.org/2000/svg' width='10' height='10'>" + string.Concat(Enumerable.Repeat("<rect/>", 4001)) + "</svg>";
        Assert.Throws<InvalidDataException>(() => VectorImages.BadgeBitmap(System.Text.Encoding.UTF8.GetBytes(many)));
    });

    [Fact]
    public Task CodeHighlightPreservesFormattingCoalescingAndLimits() => Check(() =>
    {
        var code = "public static class Demo\r\n{\r\n    public int Value => 42;\r\n}";
        var inlines = CodeHighlight.TryCreateInlines(code, "csharp", TextMateSharp.Grammars.ThemeName.LightPlus);
        Assert.NotNull(inlines);
        Assert.Equal("public static class Demo\n{\n    public int Value => 42;\n}", inlines.Text);
        var runs = inlines.OfType<Avalonia.Controls.Documents.Run>().ToArray();
        Assert.True(runs.Length > 1 && runs.Length < 15, $"Expected coalesced runs, got {runs.Length}");
        Assert.All(runs.Where(r => r.Foreground != null), r => Assert.IsAssignableFrom<IImmutableBrush>(r.Foreground));

        // Safety limits: >32000 chars, >2048 char line, >4096 tokens all fall back cleanly.
        Assert.Null(CodeHighlight.TryCreateInlines(new string('a', 32001), "csharp", TextMateSharp.Grammars.ThemeName.LightPlus));
        Assert.Null(CodeHighlight.TryCreateInlines(new string('a', 2049), "csharp", TextMateSharp.Grammars.ThemeName.LightPlus));
        var manyTokens = string.Join("\n", Enumerable.Repeat("a + b + c + d + e;", 450));
        Assert.Null(CodeHighlight.TryCreateInlines(manyTokens, "csharp", TextMateSharp.Grammars.ThemeName.LightPlus));

        // MarkdownView falls back to plain text when limits are exceeded.
        var longLine = new string('x', 2050);
        var view = new MarkdownView($"```cs\n{longLine}\n```", _ => Brushes.Black, _ => { });
        var window = Show(view);
        var tb = Assert.Single(view.GetVisualDescendants().OfType<SelectableTextBlock>());
        Assert.Equal(longLine, tb.Text);
        window.Close();
    });

    [Fact]
    public Task PlainParagraphFastPathAndRichFormattingPreserveCopyAndLayout() => Check(() =>
    {
        string? copied = null;
        var view = new MarkdownView("""
            Line one of a plain paragraph
            continues onto line two with &amp; entity.

            Mixed **bold**, *italic*, ~~strike~~, `code`, line<br/>break and [link](https://example.org).

            - Item one
            - Item two

              Second block in item two.
            """, _ => Brushes.Black, value => copied = value);
        var window = Show(view);
        var blocks = view.GetVisualDescendants().OfType<SelectableTextBlock>().ToArray();
        Assert.Equal("Line one of a plain paragraph continues onto line two with & entity.", blocks[0].Text);
        Assert.Equal("Mixed bold, italic, strike, code, line\nbreak and \uFFFC.", blocks[1].Inlines!.Text);
        Assert.Contains(blocks, b => b.Text == "Item one");
        Assert.Contains(blocks, b => b.Text == "Second block in item two.");

        // Context menu "Copy paragraph" still works on plain-text fast-path paragraphs.
        var point = blocks[0].TranslatePoint(new Point(10, 6), window)!.Value;
        ContextMenu? opened = null;
        using var subscription = ContextMenu.OpenedEvent.AddClassHandler<ContextMenu>((menu, _) => opened = menu);
        window.MouseDown(point, Avalonia.Input.MouseButton.Right);
        window.MouseUp(point, Avalonia.Input.MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        Assert.NotNull(opened);
        opened.Items.OfType<MenuItem>().Single(i => i.Header is "Copy paragraph").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("Line one of a plain paragraph continues onto line two with & entity.", copied);
        opened.Close();
        window.Close();
    });
}
