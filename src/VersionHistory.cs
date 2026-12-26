using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NuGet.Protocol.Core.Types;

namespace NuGetDesktop;

internal record Advisory(int Severity, Uri? Url)
{
    public string Level => Severity switch { 0 => "Low", 1 => "Moderate", 2 => "High", 3 => "Critical", _ => "Unknown" };
}

internal record PackageRelease(string Version, bool Prerelease, DateTimeOffset? Published, long? Downloads,
    Advisory[] Advisories, string? Deprecation, bool DeprecationUnavailable = false)
{
    public bool Vulnerable => Advisories.Length > 0;
    public bool Deprecated => Deprecation != null;

    public static async Task<PackageRelease> Read(IPackageSearchMetadata metadata, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var advisories = (metadata.Vulnerabilities ?? []).Select(v => new Advisory(v.Severity, v.AdvisoryUrl))
            .OrderByDescending(a => a.Severity).ToArray();
        string? reason = null;
        bool unavailable = false;
        try
        {
            var notice = await metadata.GetDeprecationMetadataAsync().WaitAsync(token);
            if (notice != null)
            {
                reason = string.IsNullOrWhiteSpace(notice.Message) ? string.Join(", ", notice.Reasons ?? []) : notice.Message;
                if (notice.AlternatePackage?.PackageId is { } alternative)
                    reason = $"{reason}  Suggested replacement: {alternative}".Trim();
            }
        }
        catch (Exception) when (!token.IsCancellationRequested) { unavailable = true; }
        return new(metadata.Identity.Version.ToNormalizedString(), metadata.Identity.Version.IsPrerelease,
            metadata.Published, metadata.DownloadCount, advisories, reason, unavailable);
    }
}

public sealed partial class Shell
{
    internal static Control ReleaseWarnings(PackageRelease current)
    {
        var warnings = Stack(6);
        if (current.Vulnerable)
        {
            warnings.Children.Add(Label("Known vulnerabilities", 17, "Fail"));
            foreach (var advisory in current.Advisories)
            {
                var text = $"{advisory.Level} severity";
                if (advisory.Url is { IsAbsoluteUri: true, Scheme: "https", UserInfo: "" } url)
                {
                    var link = new HyperlinkButton
                    {
                        Name = "SecurityAdvisory", NavigateUri = url, Padding = new(0),
                        Content = Label($"{text}  ·  {url.Host}  {url.Segments.LastOrDefault()?.TrimEnd('/')}", 13, "Link")
                    };
                    ToolTip.SetTip(link, url.AbsoluteUri);
                    warnings.Children.Add(link);
                }
                else warnings.Children.Add(Label(text, 13));
            }
        }
        if (current.Deprecated)
        {
            warnings.Children.Add(Label("Deprecated version", 17, "Busy"));
            if (!string.IsNullOrWhiteSpace(current.Deprecation)) warnings.Children.Add(Label(current.Deprecation));
        }
        return Card(warnings);
    }

    internal static StackPanel VersionHistory(IReadOnlyList<PackageRelease> releases, string version, bool local, Action<string> select)
    {
        var history = Stack(4);
        var filters = new WrapPanel { ItemSpacing = 18, LineSpacing = 4 };
        CheckBox Include(string name)
        {
            var box = new CheckBox { Content = L($"Include {name}"), Name = $"Include{char.ToUpperInvariant(name[0])}{name[1..]}", IsChecked = true };
            filters.Children.Add(box);
            return box;
        }
        var preview = Include("prerelease");
        var vulnerable = Include("vulnerable");
        var deprecated = Include("deprecated");
        history.Children.Add(filters);
        var hint = local ? "Local packages do not provide advisory or deprecation data."
            : "Only vulnerabilities and deprecations reported by this feed are shown.";
        if (!local && releases.Any(r => r.DeprecationUnavailable)) hint += " Some deprecation checks failed.";
        history.Children.Add(Label(hint, 12, "Muted"));
        const string widths = "2*,1.2*,1.2*,1.6*";
        var headers = Columns(widths, Label("VERSION", 11, "Muted"), Label("DOWNLOADS", 11, "Muted"),
            Label("PUBLISHED", 11, "Muted"), Label("STATUS", 11, "Muted"));
        headers.Margin = new(12, 10);
        history.Children.Add(headers);
        var rows = new List<(PackageRelease Release, Button Row)>();
        foreach (var release in releases)
        {
            var selected = release.Version == version;
            var row = Button(release.Version, () => { if (!selected) select(release.Version); });
            row.Name = "VersionRow";
            row.HorizontalAlignment = row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.Background = Brush(selected ? "AccentSoft" : "Canvas");
            row.Padding = new(12, 9);
            var flags = Stack(2);
            if (release.Vulnerable) flags.Children.Add(Label($"Vulnerable · {release.Advisories[0].Level}", 13, "Fail"));
            if (release.Deprecated) flags.Children.Add(Label(L("Deprecated"), 13, "Busy"));
            if (release.Prerelease || flags.Children.Count == 0) flags.Children.Add(Label(release.Prerelease ? "Prerelease" : "Stable", 13, "Muted"));
            var number = Stack(2, Label(release.Version, 15, "Link"));
            number.VerticalAlignment = flags.VerticalAlignment = VerticalAlignment.Center;
            if (selected) number.Children.Add(Label("Selected", 12, "Muted"));
            row.Content = Columns(widths, number, Label(release.Downloads?.ToString("N0") ?? "—", 13),
                Label(release.Published?.ToString("yyyy-MM-dd") ?? "—", 13), flags);
            rows.Add((release, row));
            history.Children.Add(row);
        }
        var empty = Label("No versions match these filters.", 14, "Muted");
        history.Children.Add(empty);
        void Apply()
        {
            int visible = 0;
            foreach (var (release, row) in rows)
            {
                row.IsVisible = (preview.IsChecked == true || !release.Prerelease)
                    && (vulnerable.IsChecked == true || !release.Vulnerable)
                    && (deprecated.IsChecked == true || !release.Deprecated);
                if (row.IsVisible) visible++;
            }
            empty.IsVisible = visible == 0;
        }
        foreach (var box in filters.Children.OfType<CheckBox>()) box.IsCheckedChanged += (_, _) => Apply();
        Apply();
        return history;
    }
}
