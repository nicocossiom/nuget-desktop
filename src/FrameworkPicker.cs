using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;

namespace NuGetDesktop;

public sealed partial class Shell
{
    Control FrameworkPicker(FrameworkFilter? initial, Action<FrameworkFilter?> changed)
    {
        var selected = new HashSet<string>(initial?.Targets ?? []);
        bool all = initial?.All ?? true;
        var compatible = new CheckBox { Content = L("Include compatible"), Name = "IncludeCompatible", IsChecked = initial?.Compatible ?? true };
        var summary = Label("", 12, "Muted");
        void Update()
        {
            summary.Text = selected.Count == 0 ? "Any" : $"{selected.Count} selected";
        }
        void Apply()
        {
            Update();
            changed(selected.Count == 0 ? null : new(selected.ToArray(), all, compatible.IsChecked == true));
        }
        Update();
        compatible.IsCheckedChanged += (_, _) => { if (selected.Count > 0) Apply(); };
        var modes = new Grid { ColumnDefinitions = new("*,*") };
        void ModeButtons()
        {
            modes.Children.Clear();
            foreach (bool value in new[] { true, false })
            {
                var b = Button(value ? "All" : "Any", () =>
                {
                    if (all == value) return;
                    all = value;
                    ModeButtons();
                    if (selected.Count > 0) Apply();
                }, all == value);
                b.Name = value ? "MatchAll" : "MatchAny";
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                b.HorizontalContentAlignment = HorizontalAlignment.Center;
                b.CornerRadius = value ? new(6, 0, 0, 6) : new(0, 6, 6, 0);
                b.Padding = new(6, 4);
                Grid.SetColumn(b, value ? 0 : 1);
                modes.Children.Add(b);
            }
        }
        ModeButtons();
        ToolTip.SetTip(modes, "Require all selected frameworks or at least one.");
        var panel = Stack(3, Columns("*,Auto", Label(L("Frameworks"), 16), summary), compatible, modes);
        panel.Name = "Framework";
        foreach (var (title, items) in new[] { (".NET", Frameworks[1..7]), (".NET Core", Frameworks[7..14]),
                     (".NET Standard", Frameworks[14..23]), (".NET Framework", Frameworks[23..]) })
        {
            var children = Stack(0);
            children.Margin = new(24, 0, 0, 0);
            var group = new CheckBox { Content = title };
            bool updating = false;
            void Sync()
            {
                updating = true;
                var count = items.Count(selected.Contains);
                group.IsChecked = count == 0 ? false : count == items.Length ? true : null;
                updating = false;
            }
            Sync();
            var expand = Button(title, null);
            expand.Background = Avalonia.Media.Brushes.Transparent;
            expand.Padding = new(2);
            void Show(bool open)
            {
                children.IsVisible = open;
                expand.Content = Glyph(open ? "M4,7 L10,13 16,7" : "M7,4 L13,10 7,16");
                Avalonia.Automation.AutomationProperties.SetName(expand, (open ? "Collapse " : "Expand ") + title);
            }
            Show(items.Any(selected.Contains));
            expand.Click += (_, _) => Show(!children.IsVisible);
            foreach (var item in items)
            {
                var box = new CheckBox { Content = item, Name = "Target_" + item.Replace('.', '_'), IsChecked = selected.Contains(item) };
                box.IsCheckedChanged += (_, _) =>
                {
                    if (box.IsChecked == true) selected.Add(item); else selected.Remove(item);
                    if (!updating) { Sync(); Apply(); }
                };
                children.Children.Add(box);
            }
            group.IsCheckedChanged += (_, _) =>
            {
                if (updating) return;
                updating = true;
                foreach (var box in children.Children.OfType<CheckBox>()) box.IsChecked = group.IsChecked == true;
                updating = false;
                Apply();
            };
            panel.Children.Add(Columns("26,*", expand, group));
            panel.Children.Add(children);
        }
        return panel;
    }
}
