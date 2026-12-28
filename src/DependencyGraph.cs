using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using NuGet.Frameworks;
using NuGet.Packaging.Core;
using NuGet.Versioning;

namespace NuGetDesktop;

public sealed partial class Shell
{
    Control DependencyGraph(Archive root, Feed feed)
    {
        var groups = root.Manifest.GetDependencyGroups().Where(g => g.Packages.Any()).ToArray();
        var picker = new ComboBox { ItemsSource = groups.Select(g => g.TargetFramework.GetShortFolderName()).ToArray(), SelectedIndex = 0 };
        var tree = new TreeView { Name = "DependencyTree", MaxHeight = 540 };
        Control Connector(Control row) => new Border { BorderThickness = new Thickness(1, 0, 0, 0), BorderBrush = Brush("Muted"), Padding = new Thickness(8, 2, 0, 2), Child = row };
        TreeViewItem Node(PackageDependency dependency, NuGetFramework target, HashSet<string> ancestors)
        {
            var id = dependency.Id;
            var range = dependency.VersionRange ?? VersionRange.All;
            var version = Label(DependencyRange(range), 12, "Muted");
            var link = Button(id, () =>
            {
                var parent = pageTitle;
                Details(feed, id, null, parent, PushPage(id), range);
            });
            link.Background = Brushes.Transparent;
            link.Padding = new(4, 2);
            link.Content = Label(id, 14, "Link");
            var node = new TreeViewItem { Header = Connector(Row(Glyph(Cube, "Muted", 14), link, version)) };
            if (ancestors.Contains(id) || ancestors.Count >= 32)
            {
                version.Text += " · " + L(ancestors.Contains(id) ? "Cycle" : "Depth limit");
                return node;
            }
            bool loaded = false;
            node.Items.Add(L("Loading…"));
            node.Expanded += (_, e) =>
            {
                if (e.Source != node || loaded) return;
                loaded = true;
                Work(L("Loading dependencies"), async ct =>
                {
                    try
                    {
                        var catalog = await Client(feed, ct);
                        var versions = await Task.Run(() => catalog.Versions(id, ct), ct);
                        var match = versions.Where(v => range.Satisfies(v.Identity.Version)).OrderBy(v => v.Identity.Version.IsPrerelease).FirstOrDefault();
                        if (match == null) throw new InvalidDataException(L("No matching version"));
                        var package = await catalog.OpenVersion(match.Identity, ct);
                        ct.ThrowIfCancellationRequested();
                        var children = package.Manifest.GetDependencyGroups().ToList();
                        var nearest = new FrameworkReducer().GetNearest(target, children.Select(c => c.TargetFramework));
                        var selected = children.FirstOrDefault(c => c.TargetFramework.Equals(nearest));
                        version.Text = DependencyRange(range) + " → " + match.Identity.Version.ToNormalizedString();
                        node.Items.Clear();
                        if (children.Count > 0 && selected == null)
                            node.Items.Add(Label(L("No compatible dependency group"), 13, "Muted"));
                        else if (selected == null || !selected.Packages.Any())
                            node.Items.Add(Label(L("No dependencies."), 13, "Muted"));
                        else
                        {
                            var seen = new HashSet<string>(ancestors, StringComparer.OrdinalIgnoreCase) { id };
                            foreach (var child in selected.Packages) node.Items.Add(Node(child, target, seen));
                        }
                    }
                    catch (Exception ex)
                    {
                        loaded = false;
                        node.Items.Clear();
                        node.Items.Add(Label(ct.IsCancellationRequested ? L("Expand to retry") : Error(ex), 13, "Busy"));
                    }
                });
            };
            return node;
        }
        void Draw()
        {
            tree.Items.Clear();
            if (picker.SelectedIndex < 0) return;
            var group = groups[picker.SelectedIndex];
            var parent = new TreeViewItem { Header = Row(Glyph(Cube, "Accent"), Label(root.Identity.Id, 16), Label(root.Identity.Version.ToNormalizedString(), 13, "Muted")) };
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root.Identity.Id };
            foreach (var d in group.Packages) parent.Items.Add(Node(d, group.TargetFramework, seen));
            tree.Items.Add(parent);
            parent.IsExpanded = true;
        }
        picker.SelectionChanged += (_, _) => Draw();
        Draw();
        return Stack(8, Row(Label(L("Frameworks")), picker), Label(L("Expand to explore matching versions on this feed. Project restore may resolve different versions."), 13, "Muted"), tree);
    }
}
