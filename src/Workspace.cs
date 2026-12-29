using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Controls.Chrome;
using Avalonia.Layout;
using Avalonia.Media;

namespace NuGetDesktop;

public sealed partial class Shell
{
    sealed record Route(string Title, Action Open, string Symbol, string? Source, bool Localize);
    sealed class Document
    {
        public List<Route> History = [];
        public int Index = -1;
    }
    readonly List<Document> documents = [new()];
    int selectedDocument;
    bool restoring;
    readonly TabStrip strip = new() { Name = "WorkspaceTabs", Classes = { "documents" } };
    readonly StackPanel navigationTools = Row();
    const double CompactWidth = 850;
    readonly Button sidebarToggle = new() { Name = "ToggleSidebar" };
    bool syncingTabs;
    Action? fitTabs;
    void UpdateArrows()
    {
        if (navigationTools.Children.Count != 2) return;
        navigationTools.Children[0].IsEnabled = nestedBack != null || Current.Index > 0;
        navigationTools.Children[1].IsEnabled = Current.Index + 1 < Current.History.Count;
    }
    const string Bell = "M3,15 H17 L15,12 V8 A5,5 0 0 0 5,8 V12 Z M8,18 H12";
    readonly List<string> messages = [];
    readonly Button inbox = new() { Name = "Notifications" };
    readonly StackPanel notices = Stack(8);
    Document Current => documents[selectedDocument];
    // Capture only navigation data. Page-local delegates can retain entire visual trees.
    void RememberSearch(string title, PackageQuery request, bool replace = false) =>
        Record(title, () =>
        {
            var scope = request.Scope?.Select(f => state.Sources.Find(s => s.Address == f.Address && s.Enabled)).OfType<Feed>().ToArray();
            if (scope is { Length: 0 }) ShowSearch(new(null, "", Landing:true));
            else ShowSearch(request with { Scope = scope });
        }, replace, source: request.Scope is [var feed] ? feed.Address : null);
    void RememberSaved(string title, bool favorites) => Record(title, () => Saved(favorites));
    void RememberSettings(string section, bool replace = false) => Record("Settings", () => OpenSettings(section), replace);
    void RememberDetails(Feed feed, string id, string? version, NuGet.Versioning.VersionRange? range, bool replace)
    {
        Record(id, () =>
        {
            var source = state.Sources.Find(s => s.Address == feed.Address && s.Enabled);
            if (source == null) { Browse(null); return; }
            var prev = Current.History.ElementAtOrDefault(Current.Index - 1);
            Details(source, id, version, prev?.Title ?? source.Name, prev?.Open ?? (() => Browse(source)), range);
        }, replace, symbol: Cube);
    }
    void Record(string title, Action open, bool replace = false, string? symbol = null, string? source = null)
    {
        if (restoring) return;
        var route = new Route(title, open, symbol ?? PageSymbol(title), source, source == null && symbol == null);
        var d = Current;
        if (replace && d.Index >= 0) d.History[d.Index] = route;
        else
        {
            d.History.RemoveRange(d.Index + 1, d.History.Count - d.Index - 1);
            d.History.Add(route);
            if (d.History.Count > 50) d.History.RemoveAt(0);
            d.Index = d.History.Count - 1;
        }
        Tabs();
    }
    void Travel(int delta)
    {
        if (delta < 0 && nestedBack != null)
        {
            var back = nestedBack;
            if (pageTitle is "Inspect files" or "Compare versions" or "License" or "Manage listing") { back(); return; }
            if (Current.Index > 0) Current.Index--;
            restoring = true;
            try { back(); } finally { restoring = false; Tabs(); }
            return;
        }
        int next = Current.Index + delta;
        if (next < 0 || next >= Current.History.Count) return;
        Current.Index = next;
        restoring = true;
        try { Current.History[next].Open(); } finally { restoring = false; Tabs(); }
    }
    Grid TitleIdentity(Image icon)
    {
        var title = Label("NuGet Desktop", 14);
        title.VerticalAlignment = VerticalAlignment.Center;
        title.FontWeight = FontWeight.SemiBold;
        title.IsHitTestVisible = false;
        var identity = Columns("Auto,Auto,Auto", icon, sidebarToggle, title);
        identity.ColumnSpacing = 8;
        SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < CompactWidth;
            Grid.SetColumn(icon, compact ? 1 : 0);
            Grid.SetColumn(sidebarToggle, compact ? 0 : 1);
            icon.Width = icon.Height = compact ? 24 : 28;
            title.IsVisible = e.NewSize.Width >= (OperatingSystem.IsBrowser() ? 320 : 640);
            sidebarToggle.Height = sidebarToggle.Width = compact ? 40 : 31;
            sidebarToggle.Content = compact
                ? Glyph("M2,4 H18 M2,10 H18 M2,16 H18", "Ink", 20)
                : Glyph("M2,3 H18 V17 H2 Z M8,3 V17", "Ink", 17);
        };
        return identity;
    }

    void OpenInTab(Feed feed, string? id = null, string? version = null)
    {
#if BROWSER
        if (state.UseBrowserTabs)
        {
            OpenPackageTab(feed.Address, id ?? "", version ?? "");
            return;
        }
#endif
        NewTab(() =>
        {
            if (id == null) Browse(feed);
            else Details(feed, id, version, feed.Name, () => Browse(feed));
        });
    }

    void PackageTabActions(Button button, Feed feed, string id, string version)
    {
        void Open() => OpenInTab(feed, id, version);
        var open = new MenuItem { Header = L("Open in new tab") };
        open.Click += (_, _) => Open();
        button.ContextMenu = new ContextMenu { Items = { open } };
        button.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(button).Properties.IsMiddleButtonPressed) return;
            e.Handled = true;
            Open();
        };
    }

    void NewTab(Action? open = null)
    {
        documents.Add(new());
        selectedDocument = documents.Count - 1;
        if (open != null) open(); else { ShowSearch(new(null, "", Landing:true)); searchInput?.Focus(); }
    }
    void CloseTab(int index)
    {
        if (documents.Count == 1) return;
        documents.RemoveAt(index);
        if (index < selectedDocument) selectedDocument--;
        else if (index == selectedDocument)
        {
            selectedDocument = Math.Min(index, documents.Count - 1);
            Travel(0);
        }
        Tabs();
    }
    static Button ChromeButton(string name, string icon, Action? run, int size = 17)
    {
        var b = new Button { Name = name.Replace(" ", ""), Classes = { "chromeTool" }, Content = Glyph(icon, "Ink", size) };
        AutomationProperties.SetName(b, L(name));
        ToolTip.SetTip(b, L(name));
        if (run != null) b.Click += (_, _) => run();
        return b;
    }

    Route? DocumentRoute(int i) => documents[i].History.ElementAtOrDefault(documents[i].Index);
    string DocumentTitle(int i) => DocumentRoute(i) is { } route
        ? route.Localize ? L(route.Title) : route.Title
        : L("New tab");

    Control DocumentIcon(int i)
    {
        var route = DocumentRoute(i);
        if (route?.Source is string url && state.Sources.Find(f => f.Address == url) is { } feed)
            return ScaledFeedIcon(feed, 16);
        return Glyph(route?.Symbol ?? Cube, i == selectedDocument ? "Ink" : "Muted", 16);
    }

    void Tabs()
    {
#if BROWSER
        // Keep existing documents reachable when the user changes the preference.
        tabHost.IsVisible = !state.UseBrowserTabs || documents.Count > 1;
#endif
        HideTabs();
        syncingTabs = true;
        try
        {
            while (strip.Items.Count > documents.Count) strip.Items.RemoveAt(strip.Items.Count - 1);
            for (int i = 0; i < documents.Count; i++)
            {
                if (i == strip.Items.Count)
                {
                    int slot = i;
                    var label = Label("", 13);
                    label.TextWrapping = TextWrapping.NoWrap;
                    label.TextTrimming = TextTrimming.CharacterEllipsis;
                    var close = ChromeButton("Close tab", "M4,4 L16,16 M16,4 L4,16", () => CloseTab(slot), 14);
                    close.Name = "CloseTab";
                    close.Width = close.Height = 23;
                    var icon = new Border { Name = "TabIcon", VerticalAlignment = VerticalAlignment.Center, Margin = new(0,0,6,0) };
                    var item = new TabStripItem { Name = "WorkspaceTab", Content = Columns("Auto,*,Auto", icon, label, close) };
                    item.AddHandler(PointerPressedEvent, (_, e) =>
                    {
                        if (e.GetCurrentPoint(item).Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed) return;
                        e.Handled = true;
                        CloseTab(slot);
                    }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
                    var closeItem = new MenuItem { Header = L("Close tab") };
                    closeItem.Click += (_, _) => CloseTab(slot);
                    item.ContextMenu = new ContextMenu { Items = { closeItem } };
                    item.ContextMenu.Opening += (_, _) => closeItem.IsEnabled = documents.Count > 1;
                    strip.Items.Add(item);
                }
                var tab = (TabStripItem)strip.Items[i]!;
                var content = (Grid)tab.Content!;
                var title = DocumentTitle(i);
                var iconHost = (Border)content.Children[0];
                var route = DocumentRoute(i);
                var key = (route?.Symbol, route?.Source, i == selectedDocument,
                    state.FeedSymbols.GetValueOrDefault(route?.Source ?? ""),
                    state.FeedTints.GetValueOrDefault(route?.Source ?? ""));
                if (!Equals(iconHost.Tag, key))
                {
                    iconHost.Child = DocumentIcon(i);
                    iconHost.Tag = key;
                }
                ((TextBlock)content.Children[1]).Text = title;
                content.Children[2].IsVisible = documents.Count > 1;
                AutomationProperties.SetName(tab, title);
                ToolTip.SetTip(tab, title);
            }
            strip.SelectedIndex = selectedDocument;
            fitTabs?.Invoke();
            UpdateArrows();
        }
        finally { syncingTabs = false; }
    }

    readonly Border tabLayer = new() { IsVisible = false };
    void HideTabs()
    {
        tabLayer.IsVisible = false;
        tabLayer.Child = null;
    }

    Border TitleTabs()
    {
        strip.SelectionChanged += (_, _) =>
        {
            int index = strip.SelectedIndex;
            if (syncingTabs || index < 0 || index == selectedDocument) return;
            selectedDocument = index;
            Travel(0);
        };
        var viewport = new ScrollViewer { Content = strip, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, VerticalAlignment = VerticalAlignment.Bottom };
        double step = 178;
        viewport.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (viewport.Extent.Width <= viewport.Viewport.Width || e.Delta.Y == 0) return;
            viewport.Offset = new(viewport.Offset.X - Math.Sign(e.Delta.Y) * step, 0);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var add = ChromeButton("New tab", "M3,10 H17 M10,3 V17", () => NewTab(), 18);
        add.Name = "NewTab";
        var more = ChromeButton("Tabs", "M3,7 L10,14 17,7", null, 15);
        more.IsVisible = false;
        more.Width = add.Width = 31;
        var arrow = more.Content;
        var count = Label("", 12);
        count.HorizontalAlignment = HorizontalAlignment.Center;
        count.VerticalAlignment = VerticalAlignment.Center;
        var badge = new Border { MinWidth = 21, Height = 21, CornerRadius = new(5), BorderThickness = new(1.6), Child = count };
        badge.Bind(Border.BorderBrushProperty, badge.GetResourceObservable("Ink"));
        more.Click += (_, _) =>
        {
            if (tabLayer.IsVisible) { HideTabs(); return; }
            CloseDrawer();
            dismissPalette?.Invoke();
            CloseFeeds();
            var items = Stack(4);
            var create = ActionButton("New tab", "M3,10 H17 M10,3 V17", () => { HideTabs(); NewTab(); });
            create.Name = "CreateTab";
            create.Height = 44;
            create.HorizontalAlignment = HorizontalAlignment.Stretch;
            items.Children.Add(create);
            for (int i = 0; i < documents.Count; i++)
            {
                int index = i;
                var title = Label(DocumentTitle(i));
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                title.MaxLines = 1;
                title.Margin = new(8, 0);
                var select = Button("", () => { HideTabs(); strip.SelectedIndex = index; });
                select.Name = "SelectTab";
                select.Height = 44;
                select.HorizontalAlignment = HorizontalAlignment.Stretch;
                select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                select.Content = Columns("Auto,*,Auto", DocumentIcon(i), title,
                    i == selectedDocument ? Glyph(CheckMark, "Accent") : new Border());
                AutomationProperties.SetName(select, DocumentTitle(i));
                var close = ChromeButton("Close tab", "M4,4 L16,16 M16,4 L4,16", () => { HideTabs(); CloseTab(index); });
                close.Name = "CloseListedTab";
                close.Width = close.Height = 44;
                close.IsVisible = documents.Count > 1;
                items.Children.Add(Columns("*,Auto", select, close));
            }
            var panel = Card(new ScrollViewer { Content = items });
            panel.MaxWidth = 340;
            panel.Margin = new(8);
            panel.Padding = new(8);
            panel.VerticalAlignment = VerticalAlignment.Top;
            panel.HorizontalAlignment = HorizontalAlignment.Right;
            panel.Width = Math.Min(340, Bounds.Width - 16);
            tabLayer.Child = panel;
            tabLayer.IsVisible = true;
            create.Focus();
        };
        var group = Columns("*,Auto,Auto", viewport, add, more);
        group.HorizontalAlignment = HorizontalAlignment.Left;
        group.ColumnSpacing = 3;
        WindowDecorationProperties.SetElementRole(group, WindowDecorationsElementRole.User);
        var slot = new Border { Child = group };
        fitTabs = () =>
        {
            double available = slot.Bounds.Width - 34;
            if (strip.Items.Count == 0) return;
            bool compact = Bounds.Width < CompactWidth;
            group.HorizontalAlignment = compact ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            add.IsVisible = !compact;
            more.Width = more.Height = compact ? 40 : 31;
            count.Text = documents.Count.ToString();
            more.Content = compact ? badge : arrow;
            viewport.IsVisible = !compact && available >= 90;
            if (!viewport.IsVisible) { more.IsVisible = true; return; }
            more.IsVisible = strip.Items.Count * 120 > available;
            if (more.IsVisible) available -= 34;
            int visible = Math.Clamp((int)(available / 120), 1, strip.Items.Count);
            step = Math.Clamp(Math.Floor(available / visible), 50, 178);
            viewport.Width = visible * step - 2;
            foreach (var tab in strip.Items.OfType<TabStripItem>()) tab.Width = step - 2;
            var selected = (TabStripItem)strip.Items[selectedDocument]!;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (selected.IsLoaded && selected.IsSelected) selected.BringIntoView();
            }, Avalonia.Threading.DispatcherPriority.Loaded);
        };
        slot.SizeChanged += (_, _) => fitTabs();
        SizeChanged += (_, _) => { HideTabs(); fitTabs(); };
        return slot;
    }

    readonly Dictionary<string,bool> health = [];
    void SetHealth(Feed feed, bool online)
    {
        if (feed.Local) return;
        health[feed.Address] = online;
        if (indicators.TryGetValue(feed.Address, out var dot))
        {
            dot.Background = Brush(online ? "Pass" : "Fail");
            ToolTip.SetTip(dot, online ? "Last check succeeded" : "Last check failed");
        }
    }
    readonly Dictionary<string,Border> indicators = [];
    void Notify(string message)
    {
        messages.Insert(0, message);
        if (messages.Count > 50) messages.RemoveAt(50);
        inbox.Content = Row(Glyph(Bell, "Ink", 18), Label(messages.Count.ToString(), 12));
    }
    readonly Border drawer = new() { IsVisible = false, ZIndex = 1 };
    void CloseDrawer() => drawer.IsVisible = false;

    void ConfigureWorkspace(Grid root, Border nav, Grid main)
    {
        var resize = new GridSplitter { Width = 5, Background = Brushes.Transparent, ResizeDirection = GridResizeDirection.Columns };
        Grid.SetColumn(resize, 1);
        root.Children.Add(resize);
        bool compact = false;
        Grid.SetColumnSpan(drawer, 3);
        drawer.Bind(Border.BackgroundProperty, drawer.GetResourceObservable("Scrim"));
        root.Children.Add(drawer);
        nav.ZIndex = 2;
        drawer.PointerPressed += (_, e) => { CloseDrawer(); e.Handled = true; };
        nav.AddHandler(Avalonia.Controls.Button.ClickEvent, (_, _) => CloseDrawer(), Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        void SizeRail()
        {
            bool docked = !compact && !state.HideSidebar;
            resize.IsVisible = docked;
            nav.IsVisible = docked || drawer.IsVisible;
            Grid.SetColumnSpan(nav, compact ? 3 : 1);
            nav.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            nav.Width = compact ? 270 : double.NaN;
            var column = root.ColumnDefinitions[0];
            column.MinWidth = docked ? 185 : 0;
            column.MaxWidth = docked ? 365 : 0;
            column.Width = new GridLength(docked ? Math.Clamp(state.SidebarWidth,185,365) : 0);
        }
        root.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < CompactWidth;
            main.Margin = e.NewSize.Width < 600 ? new(12, 0, 0, 0) : new(30, 0);
            if (compact == narrow) return;
            compact = narrow;
            drawer.IsVisible = false;
            SizeRail();
        };
        drawer.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && compact) nav.IsVisible = drawer.IsVisible;
        };
        SizeRail();
        resize.DragCompleted += (_, _) => { state.SidebarWidth = root.ColumnDefinitions[0].ActualWidth; Save(); };
        sidebarToggle.Classes.Add("chromeTool");
        sidebarToggle.Click += (_, _) =>
        {
            HideTabs();
            if (compact) drawer.IsVisible = !drawer.IsVisible;
            else { state.HideSidebar = !state.HideSidebar; Save(); }
            SizeRail();
        };
        ToolTip.SetTip(sidebarToggle, L("Toggle sidebar"));
        AutomationProperties.SetName(sidebarToggle, L("Toggle sidebar"));
        navigationTools.Spacing = 4;
        navigationTools.Margin = new(0, 7, 0, 0);
        navigationTools.Children.Add(ChromeButton("Back","M18,10 H2 M9,3 L2,10 9,17", () => Travel(-1)));
        navigationTools.Children.Add(ChromeButton("Forward","M2,10 H18 M11,3 L18,10 11,17", () => Travel(1)));
        inbox.Classes.Add("chromeTool");
        inbox.Content = Glyph(Bell, "Ink", 18);
        ToolTip.SetTip(inbox,L("Notifications"));
        Avalonia.Automation.AutomationProperties.SetName(inbox,L("Notifications"));
        var notifications = new ScrollViewer { Content = notices };
        var fly = new Flyout { Content = notifications };
        fly.Opening += (_, _) =>
        {
            notifications.Width = Math.Min(350, Bounds.Width - 56);
            notifications.MaxHeight = Math.Min(400, Bounds.Height - 100);
            notices.Children.Clear();
            notices.Children.Add(Columns("*,Auto",Label(L("Notifications"),17), Button("Clear", () =>
            { messages.Clear(); inbox.Content = Glyph(Bell, "Ink", 18); fly.Hide(); })));
            foreach (var m in messages) notices.Children.Add(SettingRow(Label(m)));
            if (messages.Count == 0) notices.Children.Add(Label(L("No notifications"),13,"Muted"));
        };
        inbox.Flyout = fly;
        AddHandler(PointerPressedEvent, (_,e) =>
        {
            if (publishLayer.IsVisible || paletteLayer.IsVisible) return;
            var p = e.GetCurrentPoint(this).Properties;
            if (p.IsXButton1Pressed || p.IsXButton2Pressed) { Travel(p.IsXButton1Pressed ? -1 : 1); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);

    }
}
