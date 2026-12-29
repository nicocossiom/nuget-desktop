using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NuGetDesktop;

public sealed partial class Shell
{
    readonly Border feedLayer = new() { IsVisible = false, Background = Brushes.Transparent };
    void CloseFeeds() { feedLayer.Child = null; feedLayer.IsVisible = false; }
    Button FeedPicker(Feed[] enabled, Feed[]? scope, Action<Feed[]?> apply)
    {
        var selected = scope ?? enabled;
        var title = scope switch
        {
            null => "All feeds",
            [var feed] => feed.Name,
            _ => $"{selected.Length} feeds"
        };
        var label = Label(title);
        label.MaxWidth = 142;
        label.MaxLines = 1;
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        var entries = Stack(3);
        var body = Stack(10);
        var panel = Card(new ScrollViewer { Content = body });
        panel.MaxWidth = 465;
        panel.HorizontalAlignment = HorizontalAlignment.Left;
        panel.VerticalAlignment = VerticalAlignment.Top;
        panel.BorderBrush = Brush("PopupEdge");
        panel.Name = "FeedChoices";
        var choices = new List<(Feed Feed, CheckBox Box)>();
        var confirm = Button("Apply", () =>
        {
            var feeds = choices.Where(c => c.Box.IsChecked == true).Select(c => c.Feed).ToArray();
            CloseFeeds(); if (feeds.Length > 0) apply(feeds.Length == enabled.Length ? null : feeds);
        }, true);
        confirm.Name = "ApplyFeeds";
        var summary = Label("", 13, "Muted");
        void Update()
        {
            int n = choices.Count(c => c.Box.IsChecked == true);
            confirm.IsEnabled = n > 0;
            summary.Text = n == 0 ? "Choose at least one feed" : $"{n} of {enabled.Length} selected";
        }
        void Select(Func<Feed, bool> predicate)
        {
            foreach (var (feed, box) in choices) box.IsChecked = predicate(feed);
            Update();
        }
        foreach (var feed in enabled)
        {
            var box = new CheckBox
            {
                Name = "FeedChoice",
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsChecked = selected.Contains(feed)
            };
            var address = Label(feed.Address, 12, "Muted");
            address.MaxLines = 1;
            address.TextTrimming = TextTrimming.CharacterEllipsis;
            box.Content = Columns("32,*", FeedIcon(feed), Stack(1, Label(feed.Name), address));
            ToolTip.SetTip(box, feed.Address);
            AutomationProperties.SetName(box, feed.Name);
            box.IsCheckedChanged += (_, _) => Update();
            choices.Add((feed, box));
            entries.Children.Add(box);
        }
        var toggle = Button(title, null);
        toggle.Click += (_, _) =>
        {
            Select(selected.Contains);
            feedLayer.Child = panel;
            feedLayer.IsVisible = true;
            var p = toggle.TranslatePoint(new Point(0, toggle.Bounds.Height + 5), feedLayer) ?? default;
            panel.Margin = new(Math.Max(0, Math.Min(p.X, Bounds.Width - 470)), Math.Max(0, Math.Min(p.Y, Bounds.Height - 425)), 0, 0);
            confirm.Focus();
        };
        toggle.Name = "FeedFilter";
        toggle.IsEnabled = enabled.Length > 0;
        toggle.Content = Row(Glyph("M2,4 H18 M5,10 H15 M8,16 H12"), label, Glyph("M5,8 L10,13 15,8", size: 13));
        AutomationProperties.SetName(toggle, "Filter feeds");
        ToolTip.SetTip(toggle, string.Join("\n", selected.Select(f => f.Name)));
        var shortcuts = Row(Button("All", () => Select(_ => true)));
        if (enabled.Any(f => f.Local) && enabled.Any(f => !f.Local))
        {
            shortcuts.Children.Add(Button("Local", () => Select(f => f.Local)));
            shortcuts.Children.Add(Button("Remote", () => Select(f => !f.Local)));
        }
        shortcuts.Children.Add(Button("None", () => Select(_ => false)));
        body.Children.Add(ResponsivePair(Label("Search feeds", 17), shortcuts, 380));
        body.Children.Add(new ScrollViewer { MaxHeight = 210, Content = entries });
        body.Children.Add(Columns("*,Auto", summary, Row(Button("Cancel", CloseFeeds), confirm)));
        return toggle;
    }
}
