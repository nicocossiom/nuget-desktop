using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace NuGetDesktop.Markdown;

public sealed class VideoViewer : Border
{
    readonly Image image = new() { Stretch = Stretch.Uniform };
    readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    readonly Button play = new() { Name = "VideoPlay", Content = "Play" };
    readonly Slider seek = new() { Name = "VideoSeek", Minimum = 0, Maximum = 1, IsEnabled = false };
    readonly Slider volume = new() { Width = 85, Minimum = 0, Maximum = 100, Value = 70 };
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    CancellationTokenSource? loading;
    MpvPlayer? player;
    internal bool HasAudio => player?.Get("audio-params/samplerate") > 0;
    internal int RenderedFrameCount => player?.RenderedFrameCount ?? 0;
    internal bool IsTimerEnabled => timer.IsEnabled;
    bool updating, paused;
    int lastStatusPosition = -1, lastStatusDuration = -1;
    Window? fullscreen;

    internal VideoViewer(string caption, string format, Uri? remote, Func<byte[]?>? read, Func<string, IBrush> brush, HttpClient? transport = null, Control? poster = null, VideoSource[]? alternatives = null,
        Func<Uri, CancellationToken, Task<byte[]?>>? previewFetch = null, Func<byte[]?, Image?>? decode = null)
    {
        Background = brush("Panel");
        BorderBrush = brush("Line");
        BorderThickness = new(1);
        CornerRadius = new(8);
        Padding = new(0);
        const string triangle = "M6,3 L20,12 6,21 Z";
        const string full = "M3,9 V3 H9 M15,3 H21 V9 M21,15 V21 H15 M9,21 H3 V15";
        const string speaker = "M3,9 H7 L12,5 V19 L7,15 H3 Z M16,8 Q20,12 16,16 M19,5 Q26,12 19,19";
        void Icon(Button b, string label, string data)
        {
            b.Content = new Avalonia.Controls.Shapes.Path
            {
                Width = 24, Height = 24, Data = Geometry.Parse(data), StrokeThickness = 1.7,
                Stroke = brush("Ink"), Fill = data == triangle ? brush("Ink") : null,
                StrokeLineCap = PenLineCap.Round
            };
            b.Width = b.Height = 34;
            b.Padding = new(5);
            b.Background = Brushes.Transparent;
            b.BorderThickness = new(0);
            b.HorizontalContentAlignment = HorizontalAlignment.Center;
            b.VerticalContentAlignment = VerticalAlignment.Center;
            ToolTip.SetTip(b, label);
            Avalonia.Automation.AutomationProperties.SetName(b, label);
        }
        var expand = new Button { Name = "VideoFullscreen" };
        var mute = new Button { Name = "VideoMute" };
        Icon(expand, "Full screen", full);
        Icon(mute, "Mute", speaker);
        Icon(play, "Play", triangle);
        double previous = volume.Value;
        mute.Click += (_, _) =>
        {
            if (volume.Value > 0) { previous = volume.Value; volume.Value = 0; }
            else volume.Value = previous;
        };
        volume.Name = "VideoVolume";
        ToolTip.SetTip(volume, "Volume");
        status.Foreground = brush("Ink");
        status.FontSize = 12;
        status.TextWrapping = TextWrapping.NoWrap;
        bool hosted = format == "hosted";
        var quality = new Button { Name = "VideoQuality", IsVisible = false };
        Icon(quality, "Video quality",
            "M10.4,2 H13.6 L14.1,4.3 16,5.1 18,3.8 20.2,6 18.9,8 19.7,9.9 22,10.4 V13.6 " +
            "L19.7,14.1 18.9,16 20.2,18 18,20.2 16,18.9 14.1,19.7 13.6,22 H10.4 L9.9,19.7 8,18.9 " +
            "6,20.2 3.8,18 5.1,16 4.3,14.1 2,13.6 V10.4 L4.3,9.9 5.1,8 3.8,6 6,3.8 8,5.1 9.9,4.3 Z " +
            "M16,12 A4,4 0 1 1 8,12 A4,4 0 1 1 16,12 Z");
        var menu = new MenuFlyout();
        quality.Flyout = menu;
        int selectedHeight = 0;
        void MarkQuality(int height)
        {
            selectedHeight = height;
            foreach (var item in menu.Items.OfType<MenuItem>()) item.IsChecked = Equals(item.Tag, height);
            var label = $"Video quality ({height}p)";
            ToolTip.SetTip(quality, label);
            Avalonia.Automation.AutomationProperties.SetName(quality, label);
        }
        var footer = new Grid { ColumnDefinitions = new("Auto,*,Auto,Auto,Auto,Auto,Auto"), Margin = new(4), IsVisible = false };
        foreach (var control in new Control[] { play, seek, status, mute, volume, quality, expand })
        {
            Grid.SetColumn(control, footer.Children.Count);
            footer.Children.Add(control);
        }
        footer.SizeChanged += (_, e) =>
        {
            footer.ColumnSpacing = e.NewSize.Width < 390 ? 3 : e.NewSize.Width < 510 ? 6 : 10;
            volume.Width = e.NewSize.Width < 425 ? 48 : 85;
            volume.IsVisible = !quality.IsVisible || e.NewSize.Width >= 350;
            status.FontSize = e.NewSize.Width < 350 ? 10 : 12;
        };
        var singleTap = new DispatcherTimer();
        var speeds = new ContextMenu();
        double rate = 1;
        var note = new TextBlock { Text = caption, Foreground = brush("Ink"), FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
        var start = new Button { Name = "VideoStart", HorizontalAlignment = HorizontalAlignment.Center };
        Icon(start, "Play video", triangle);
        start.Width = start.Height = 48;
        start.CornerRadius = new(24);
        start.Background = brush("Raised");
        var stage = new Grid { MinHeight = 96, ClipToBounds = true, Children = { start } };
        start.VerticalAlignment = VerticalAlignment.Center;
        var title = new TextBlock { Name = "VideoTitle", FontWeight = FontWeight.SemiBold, FontSize = 14, Foreground = brush("Ink"),
            TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis };
        var channel = new TextBlock { Name = "VideoChannel", Foreground = brush("Muted"), FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
        bool youtube = hosted && caption == "YouTube";
        Control SourceLabel(Control text)
        {
            if (!youtube) return text;
            var mark = new Border
            {
                Name = "YouTubeMark", Width = 24, Height = 17, CornerRadius = new(5),
                Margin = new(0, 2, 8, 0), VerticalAlignment = VerticalAlignment.Top,
                Background = new SolidColorBrush(Color.Parse("#FF0033")),
                Child = new Avalonia.Controls.Shapes.Path
                {
                    Width = 8, Height = 9, HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center, Fill = Brushes.White,
                    Data = Geometry.Parse("M1,0 L8,4.5 1,9 Z")
                }
            };
            Avalonia.Automation.AutomationProperties.SetName(mark, "YouTube");
            ToolTip.SetTip(mark, "YouTube");
            Grid.SetColumn(text, 1);
            return new Grid { ColumnDefinitions = new("Auto,*"), Children = { mark, text } };
        }
        if (youtube) { title.Text = caption; note.IsVisible = false; }
        var details = SourceLabel(new StackPanel { Spacing = 3, Children = { title, channel } });
        details.Margin = new(12, 0);
        details.IsVisible = youtube;
        var preview = new StackPanel { Spacing = 8, Children = { stage, details, note } };
        note.Margin = new(12, 0, 12, 10);
        if (remote != null) preview.Children.Add(new HyperlinkButton { Content = "Open in browser", NavigateUri = remote, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0,0,0,6) });
        var cover = new Grid { MinHeight = 144, Children = { preview } };
        bool busy = false;
        void SetPoster(Control picture)
        {
            poster = picture;
            stage.Children.Insert(0, picture);
            picture.IsVisible = !busy;
            if (!busy) note.IsVisible = false;
        }
        if (poster != null) SetPoster(poster);
        var heading = new TextBlock { Text = caption, Name = "PlayingTitle", FontWeight = FontWeight.SemiBold,
            Foreground = brush("Ink"), TextTrimming = TextTrimming.CharacterEllipsis };
        var byline = new TextBlock { Name = "PlayingChannel", FontSize = 12, Foreground = brush("Muted"), TextTrimming = TextTrimming.CharacterEllipsis };
        var labels = SourceLabel(new StackPanel { Children = { heading, byline } });
        labels.VerticalAlignment = VerticalAlignment.Center;
        var close = new Button { Name = "VideoClose" };
        Icon(close, "Close video", "M6,6 L18,18 M18,6 L6,18");
        var browser = new Button { Name = "VideoBrowser", IsVisible = remote != null };
        Icon(browser, "Open in browser", "M13,4 H20 V11 M20,4 L10,14 M9,5 H4 V20 H19 V15");
        browser.Click += async (_, _) =>
        {
            if (remote == null || TopLevel.GetTopLevel(browser) is not { } top) return;
            try { if (await top.Launcher.LaunchUriAsync(remote)) return; }
            catch (Exception) { }
            ToolTip.SetTip(browser, "Could not open browser");
            ToolTip.SetIsOpen(browser, true);
        };
        Grid.SetColumn(browser, 1);
        Grid.SetColumn(close, 2);
        var header = new Border
        {
            Name = "VideoHeader", VerticalAlignment = VerticalAlignment.Top, Background = brush("Panel"),
            Padding = new(12, 6, 6, 6), Opacity = .96, IsVisible = false,
            Child = new Grid { ColumnDefinitions = new("*,Auto,Auto"), Children = { labels, browser, close } }
        };
        void Metadata(VideoInfo info)
        {
            if (!string.IsNullOrWhiteSpace(info.Title))
            {
                title.Text = heading.Text = info.Title;
                ToolTip.SetTip(heading, info.Title);
                ToolTip.SetTip(title, info.Title);
                details.IsVisible = true;
                if (!busy) note.IsVisible = false;
            }
            if (!string.IsNullOrWhiteSpace(info.Channel)) channel.Text = byline.Text = info.Channel;
        }
        CancellationTokenSource? lookup = null;
        AttachedToVisualTree += async (_, _) =>
        {
            if (previewFetch == null || remote == null || poster != null && !string.IsNullOrEmpty(channel.Text)) return;
            using var request = new CancellationTokenSource();
            lookup = request;
            cover.Tag = "LoadingVideoPreview";
            try
            {
                var info = await HostedVideo.Preview(remote, previewFetch, request.Token);
                if (request.IsCancellationRequested || info == null) return;
                Metadata(info);
                if (poster == null && info.Thumbnail != null)
                {
                    var bytes = await previewFetch(info.Thumbnail, request.Token);
                    if (!request.IsCancellationRequested && decode?.Invoke(bytes) is { } picture)
                    {
                        picture.Name = "VideoThumbnail";
                        picture.Height = 190;
                        picture.Stretch = Stretch.UniformToFill;
                        SetPoster(picture);
                    }
                }
            }
            catch (Exception) { /* Preview failure must never prevent playback. */ }
            finally { if (lookup == request) { lookup = null; cover.Tag = null; } }
        };
        Grid.SetRow(footer, 1);
        var panel = new Grid { RowDefinitions = new("*,Auto"), Children = { image, cover, header, footer } };
        void UpdateHeader() => header.IsVisible = busy && (cover.IsVisible || paused || panel.IsPointerOver || header.IsKeyboardFocusWithin);
        panel.PointerEntered += (_, _) => UpdateHeader();
        panel.PointerExited += (_, _) => UpdateHeader();
        header.LostFocus += (_, _) => UpdateHeader();
        image.ContextMenu = speeds;
        Child = panel;

        MaxWidth = 340;
        HorizontalAlignment = HorizontalAlignment.Stretch;
        image.IsVisible = false;
        bool install = false;
        start.Click += (_, _) => play.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        foreach (double value in new[] { .5, 1, 1.5, 2 })
        {
            var item = new MenuItem { Header = $"Playback speed  {value}x" };
            item.Click += (_, _) => { rate = value; Change(p => p.Set("speed", rate)); };
            speeds.Items.Add(item);
        }
        // Wait for the platform double-tap gesture before committing a single click.
        singleTap.Tick += (_, _) =>
        {
            singleTap.Stop();
            if (player != null) play.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
        bool doubleTap = false;
        image.PointerPressed += (_, _) => doubleTap = false;
        image.Tapped += (_, e) =>
        {
            if (player == null || doubleTap) return;
            singleTap.Stop();
            singleTap.Interval = Application.Current?.PlatformSettings?.GetDoubleTapTime(e.Pointer.Type)
                ?? TimeSpan.FromMilliseconds(500);
            singleTap.Start();
            e.Handled = true;
        };
        image.DoubleTapped += (_, e) =>
        {
            singleTap.Stop();
            e.Handled = true;
            doubleTap = true;
        };
        // DoubleTapped fires on the second press. Keep the host alive through release.
        image.PointerReleased += (_, _) =>
        {
            if (!doubleTap) return;
            doubleTap = false;
            singleTap.Stop();
            if (player != null) expand.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        };
        image.DetachedFromVisualTree += (_, _) => { singleTap.Stop(); doubleTap = false; };
        void Reset()
        {
            singleTap.Stop();
            busy = false;
            header.IsVisible = false;
            stage.Margin = default;
            timer.Stop();
            fullscreen?.Close();
            image.Source = null;
            player?.Dispose();
            player = null;
            paused = false;
            lastStatusPosition = lastStatusDuration = -1;
            image.IsVisible = footer.IsVisible = seek.IsEnabled = false;
            cover.IsVisible = start.IsEnabled = true;
            MaxWidth = 340;
            Icon(play, "Play", triangle);
            play.IsEnabled = true;
        }
        void CloseVideo()
        {
            loading?.Cancel();
            Reset();
            install = false;
            Icon(start, "Play video", triangle);
            start.Width = start.Height = 48;
            start.Background = brush("Raised");
            note.Text = caption;
            note.IsVisible = poster == null && !details.IsVisible;
            if (poster != null) poster.IsVisible = true;
        }
        close.Click += (_, _) => CloseVideo();
        void Fail(Exception ex)
        {
            Reset();
            note.Text = ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException
                ? "Video playback requires libmpv 0.40 or later."
                : hosted ? $"No playable stream from {caption}. Try opening it in your browser."
                : "Could not play this video. Check the source or format.";
        }
        void Change(Action<MpvPlayer> action)
        {
            if (player == null) return;
            try { action(player); }
            catch (Exception ex) { Fail(ex); }
        }
        static string Time(double seconds) => $"{(int)seconds / 60}:{(int)seconds % 60:00}";
        void Refresh(MpvPlayer p)
        {
            p.ClearPendingNotification();
            if (p.Draw())
                image.InvalidateVisual();
            var length = p.Get("duration");
            if (!double.IsFinite(length) || length <= 0) return;
            var position = p.Get("time-pos");
            updating = true;
            if (!seek.IsEnabled) seek.IsEnabled = true;
            if (seek.Maximum != length) seek.Maximum = length;
            if (Math.Abs(seek.Value - position) > 1e-4) seek.Value = position;
            updating = false;
            int posSec = (int)position, lenSec = (int)length;
            if (posSec != lastStatusPosition || lenSec != lastStatusDuration)
            {
                lastStatusPosition = posSec;
                lastStatusDuration = lenSec;
                status.Text = $"{Time(position)} / {Time(length)}";
            }
            if (!paused && p.Ended) { Pause(p, true); Icon(play, "Replay", triangle); }
        }
        void ScheduleRefresh(MpvPlayer target)
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (player == target)
                    Change(Refresh);
            });
        }
        void Pause(MpvPlayer p, bool value)
        {
            p.Pause(value);
            paused = value;
            UpdateHeader();
            if (paused) timer.Stop();
            else
            {
                timer.Interval = TimeSpan.FromMilliseconds(50);
                timer.Start();
            }
            Icon(play, paused ? "Resume" : "Pause", paused ? triangle : "M8,5 V19 M16,5 V19");
        }
        void SelectQuality(VideoSource source)
        {
            if (source.Height == selectedHeight) return;
            Change(old =>
            {
                double position = old.Get("time-pos");
                var replacement = new MpvPlayer(null, source.Format, source.Url, transport, source, position, paused, ScheduleRefresh);
                player = replacement;
                lastStatusPosition = lastStatusDuration = -1;
                image.Source = replacement.Frame;
                old.Dispose();
                replacement.Set("volume", volume.Value);
                replacement.Set("speed", rate);
                MarkQuality(source.Height);
                Refresh(replacement);
            });
        }
        play.Click += async (_, _) =>
        {
            singleTap.Stop();
            if (player != null)
            {
                Change(p =>
                {
                    if (p.Ended) p.Set("time-pos", 0);
                    Pause(p, !paused);
                });
                return;
            }
            busy = true;
            stage.Margin = new(0, 52, 0, 0);
            UpdateHeader();
            if (poster != null) poster.IsVisible = false;
            note.IsVisible = true;
            if ((VideoRuntime.NeedsInstall || hosted && HostedVideo.NeedsInstall) && !install)
            {
                note.Text = "Install optional playback components? " +
                    (VideoRuntime.NeedsInstall ? "libmpv from NuGet.org (82 MB). " : "") +
                    (hosted && HostedVideo.NeedsInstall ? "yt-dlp from GitHub (24 MB)." : "");
                start.Content = "Install and play";
                start.Width = 150;
                install = true;
                return;
            }
            using var request = new CancellationTokenSource();
            loading = request;
            start.IsEnabled = play.IsEnabled = false;
            if (install)
            {
                Icon(start, "Play video", triangle);
                start.Width = start.Height = 48;
                start.Background = brush("Raised");
                install = false;
            }
            note.Text = VideoRuntime.NeedsInstall ? "Installing libmpv..." : "Loading video...";
            try
            {
                if (VideoRuntime.NeedsInstall) await Task.Run(() => VideoRuntime.Install(request.Token), request.Token);
                if (request.IsCancellationRequested) return;
                VideoSource? choice = null;
                if (hosted || alternatives != null)
                {
                    if (hosted && HostedVideo.NeedsInstall) await HostedVideo.Install(request.Token);
                    if (request.IsCancellationRequested) return;
                    note.Text = $"Checking {caption} video qualities...";
                    var options = alternatives;
                    if (options == null)
                    {
                        var result = await Task.Run(() => HostedVideo.Resolve(remote!, request.Token), request.Token);
                        if (request.IsCancellationRequested) return;
                        Metadata(result.Info);
                        options = result.Sources;
                    }
                    if (request.IsCancellationRequested) return;
                    choice = options.FirstOrDefault(x => x.Height <= 720) ?? options.First();
                    menu.Items.Clear();
                    foreach (var source in options)
                    {
                        var item = new MenuItem { Header = $"{source.Height}p", Tag = source.Height, ToggleType = MenuItemToggleType.Radio };
                        item.Click += (_, _) => SelectQuality(source);
                        menu.Items.Add(item);
                    }
                    MarkQuality(choice.Height);
                    quality.IsVisible = true;
                    quality.IsEnabled = options.Length > 1;
                }
                var opened = await Task.Run(() => new MpvPlayer(read?.Invoke(), choice?.Format ?? format, choice?.Url ?? remote, transport, choice, onActivity: ScheduleRefresh), request.Token);
                if (request.IsCancellationRequested) { opened.Dispose(); return; }
                player = opened;
                lastStatusPosition = lastStatusDuration = -1;
                player.Set("volume", volume.Value);
                player.Set("speed", rate);
                image.Source = player.Frame;
                cover.IsVisible = false;
                MaxWidth = choice == null ? 960 : 1920;
                image.IsVisible = footer.IsVisible = true;
                UpdateHeader();
                status.Text = "0:00 / --:--";
                play.IsEnabled = true;
                Icon(play, "Pause", "M8,5 V19 M16,5 V19");
                timer.Interval = TimeSpan.FromMilliseconds(50);
                timer.Start();
                Change(Refresh);
            }
            catch (Exception ex) { if (!request.IsCancellationRequested) Fail(ex); }
            finally { if (loading == request) loading = null; }
        };
        bool mutedIcon = false;
        volume.ValueChanged += (_, _) =>
        {
            bool nowMuted = volume.Value <= 0;
            if (nowMuted != mutedIcon)
            {
                mutedIcon = nowMuted;
                Icon(mute, nowMuted ? "Unmute" : "Mute", nowMuted ? "M3,9 H7 L12,5 V19 L7,15 H3 Z M16,9 L22,15 M22,9 L16,15" : speaker);
            }
            Change(p => p.Set("volume", volume.Value));
        };
        seek.ValueChanged += (_, _) =>
        {
            if (updating) return;
            if (paused) Icon(play, "Resume", triangle);
            Change(p => p.Set("time-pos", seek.Value));
        };
        timer.Tick += (_, _) => Change(Refresh);
        expand.Click += (_, _) =>
        {
            if (fullscreen != null) { fullscreen.Close(); return; }
            if (TopLevel.GetTopLevel(this) is not Window parent) return;
            Child = null;
            Icon(expand, "Exit full screen", "M3,9 H9 V3 M15,3 V9 H21 M21,15 H15 V21 M9,21 V15 H3");
            fullscreen = new Window { Background = Background, WindowState = WindowState.FullScreen, Content = panel };
            fullscreen.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Escape) fullscreen?.Close(); };
            fullscreen.Closed += (_, _) =>
            {
                fullscreen!.Content = null;
                fullscreen = null;
                Icon(expand, "Full screen", full);
                Child = panel;
            };
            fullscreen.Show(parent);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            lookup?.Cancel();
            CloseVideo();
        };
    }
}
