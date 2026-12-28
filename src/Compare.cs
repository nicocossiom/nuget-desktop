using Avalonia.Controls;
using NuGet.Versioning;

namespace NuGetDesktop;

public sealed partial class Shell
{
    static string VisitKey(Bookmark b) => $"{b.Address}\n{b.Id}\n{b.Version}";

    internal static Dictionary<string,string[]> Changes(Archive before, Archive after,CancellationToken ct=default)
    {
        static IEnumerable<string> Dependencies(Archive a) => a.Manifest.GetDependencyGroups()
            .SelectMany(g => g.Packages.Select(d => $"{g.TargetFramework.GetShortFolderName()} · {d.Id} {DependencyRange(d.VersionRange ?? VersionRange.All)}"));
        static string[] Diff(IEnumerable<string> a, IEnumerable<string> b) =>
            a.Except(b).Order().Select(x => "−  " + x).Concat(b.Except(a).Order().Select(x => "+  " + x)).ToArray();
        static Dictionary<string,string?> Fields(Archive a) => new()
        {
            ["Authors"] = a.Manifest.GetAuthors(), ["Description"] = a.Manifest.GetDescription(),
            ["License"] = a.Manifest.GetLicenseMetadata()?.License ?? a.Manifest.GetLicenseUrl(),
            ["Project"] = a.Manifest.GetProjectUrl(), ["Repository"] = a.Manifest.GetRepositoryMetadata()?.Url,
            ["Tags"] = a.Manifest.GetTags(), ["Release notes"] = a.Manifest.GetReleaseNotes(),
            ["Icon"] = a.Manifest.GetIcon(), ["README"] = a.Manifest.GetReadme()
        };
        var old = Fields(before);
        string[] api;
        try { api=Diff(BinaryBrowser.Surface(before,ct).ToArray(),BinaryBrowser.Surface(after,ct).ToArray()); }
        catch (Exception ex) when (ex is not OperationCanceledException) { api=[L("Comparison unavailable")+" · "+ex.Message]; }
        return new()
        {
            ["Public API"] = api,
            ["Metadata"] = Fields(after).Where(p => p.Value != old[p.Key]).Select(p => $"{p.Key} · {old[p.Key] ?? "—"} → {p.Value ?? "—"}").ToArray(),
            ["Frameworks"] = Diff(before.Targets.Select(f => f.GetShortFolderName()), after.Targets.Select(f => f.GetShortFolderName())),
            ["Dependencies"] = Diff(Dependencies(before), Dependencies(after)),
            ["Files"] = Diff(before.Files, after.Files)
        };
    }

    void CompareVersions(Archive current, Catalog catalog, NuGetVersion[] versions)
    {
        Nested("Compare versions", current.Identity.Id);
        var index = Array.IndexOf(versions, current.Identity.Version);
        var from = new ComboBox { ItemsSource = versions, SelectedIndex = index + 1 < versions.Length ? index + 1 : 0 };
        var to = new ComboBox { ItemsSource = versions, SelectedIndex = index };
        var body = Stack(12);
        void Compare() => Work("Comparing versions", async ct =>
        {
            body.Children.Clear();
            if (from.SelectedItem is not NuGetVersion a || to.SelectedItem is not NuGetVersion b || a == b)
            { body.Children.Add(Label("Select two different versions.")); return; }
            Task<Archive> Load(NuGetVersion v) => v == current.Identity.Version ? Task.FromResult(current) :
                catalog.OpenVersion(new(current.Identity.Id, v), ct);
            var left = await Load(a);
            var right = await Load(b);
            var changes = await Task.Run(() => Changes(left, right,ct), ct);
            ct.ThrowIfCancellationRequested();
            foreach (var (title, items) in changes)
            {
                var block = Stack(6, Label($"{L(title)} · {items.Length}", 17));
                if (title=="Public API" && items.Any(x=>x.StartsWith('−')))
                    block.Children.Add(Label(L("Potential breaking changes · Review removed or changed signatures in red."),13,"Busy"));
                if (items.Length == 0) block.Children.Add(Label("No changes", 13, "Muted"));
                else block.Children.Add(new ListBox { ItemsSource = items, MaxHeight = 340,
                    ItemTemplate = new Avalonia.Controls.Templates.FuncDataTemplate<string>((s, _) =>
                        Label(s, 13, s?.StartsWith('+') == true ? "Pass" : s?.StartsWith('−') == true ? "Fail" : "Ink")) });
                body.Children.Add(Card(block));
            }
        });
        Add(Row(Label("From"), from, Label("To"), to), body);
        from.SelectionChanged += (_, _) => Compare();
        to.SelectionChanged += (_, _) => Compare();
        Compare();
    }
}
