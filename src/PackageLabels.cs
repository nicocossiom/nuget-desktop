using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace NuGetDesktop;

internal static class PackageTags
{
    internal static string[] Split(string? tags) => (tags ?? "")
        .Split([' ', ',', ';', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
        .Select(tag => tag.Replace("\"", "")).Where(tag => tag.Length > 0)
        .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    internal static string? Query(string query)
    {
        if (!query.StartsWith("Tags:", StringComparison.OrdinalIgnoreCase)) return null;
        var tag = query[5..].Trim().Trim('"');
        return tag.Length > 0 && !tag.Contains('"') ? tag : null;
    }
}

public sealed partial class Shell
{
    static Control Updated(DateTimeOffset date)
    {
        var row = Row(Glyph(Calendar), Label($"Updated {RelativeTime(date, DateTimeOffset.UtcNow)}", 13, "Muted"));
        ToolTip.SetTip(row, date.ToLocalTime().ToString("F zzz"));
        return row;
    }

    internal static string RelativeTime(DateTimeOffset date, DateTimeOffset now)
    {
        date = date.ToUniversalTime();
        now = now.ToUniversalTime();
        var elapsed = now - date;
        if (elapsed.TotalMinutes < 1) return "just now";
        int months = (now.Year - date.Year) * 12 + now.Month - date.Month;
        if (date.AddMonths(months) > now) months--;
        var (number, unit) = months >= 12 ? (months / 12, "year")
            : months > 0 ? (months, "month")
            : elapsed.Days >= 7 ? (elapsed.Days / 7, "week")
            : elapsed.Days > 0 ? (elapsed.Days, "day")
            : elapsed.Hours > 0 ? (elapsed.Hours, "hour")
            : (elapsed.Minutes, "minute");
        return $"{number} {unit}{(number == 1 ? "" : "s")} ago";
    }

    Control TagButtons(Feed? feed, IEnumerable<string> tags)
    {
        var wrap = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        foreach (var tag in tags)
        {
            if (feed == null) { wrap.Children.Add(Chip(tag)); continue; }
            var query = $"Tags:\"{tag}\"";
            var button = Button(tag, null);
            button.Name = "PackageTag";
            button.Background = Brush("AccentSoft");
            button.Foreground = Brush("Ink");
            button.FontSize = 12;
            button.MinHeight = 0;
            button.Padding = new(9, 4);
            button.CornerRadius = new(6);
            button.MaxWidth = 196;
            button.Cursor = new Cursor(StandardCursorType.Hand);
            ToolTip.SetTip(button, $"Search {feed.Name} for {query}");
            button.Click += (_, e) =>
            {
                e.Handled = true;
                Browse(feed, query);
            };
            wrap.Children.Add(button);
        }
        return wrap;
    }
}
