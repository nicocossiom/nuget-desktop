using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using System.Text.Json;

namespace NuGetDesktop;

public sealed partial class Shell
{
    static bool Portable(Feed f) => f.Local || Uri.TryCreate(f.Address, UriKind.Absolute, out var u) &&
        u.Scheme == "https" && u.UserInfo + u.Query + u.Fragment == "";

    internal static void ExportFeeds(Stream stream, IEnumerable<Feed> feeds)
    {
        using var writer = new Utf8JsonWriter(stream, new() { Indented = true });
        writer.WriteStartArray();
        foreach (var f in feeds.Where(Portable))
        {
            writer.WriteStartObject();
            writer.WriteString("name", f.Name);
            writer.WriteString("address", f.Address);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }
    void Transfer(bool export) => Work(export ? "Exporting sources" : "Importing sources", async ct =>
    {
        if (export)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new() { SuggestedFileName = "sources.json" });
            if (file == null) return;
            await SaveFile(file, output =>
            {
                ExportFeeds(output, state.Sources);
                return Task.CompletedTask;
            }, ct);
            status.Text = "Exported source names and addresses only.";
            return;
        }
        var files = await StorageProvider.OpenFilePickerAsync(new() { FileTypeFilter = [new("Sources") { Patterns = ["*.json"] }] });
        if (files.Count == 0) return;
        await using var input = await files[0].OpenReadAsync();
        if (!input.CanSeek || input.Length > 1048576) throw new InvalidDataException("Choose a sources file under 1 MiB.");
        using var doc = await JsonDocument.ParseAsync(input, cancellationToken:ct);
        var additions = new List<Feed>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            var f = Feed.Create(item.GetProperty("name").GetString() ?? "", item.GetProperty("address").GetString() ?? "", false);
            if (!state.Sources.Concat(additions).Any(x => x.Address == f.Address || x.Name.Equals(f.Name,StringComparison.OrdinalIgnoreCase))) additions.Add(f);
        }
        ct.ThrowIfCancellationRequested();
        state.Sources.AddRange(additions);
        Save(); OpenSettings("Sources");
        status.Text = $"Imported {additions.Count} disabled sources. Review each address before enabling.";
    });

    Feed? dragging;
    void FeedActions(Button button, Feed feed)
    {
        var menu = new ContextMenu();
        void Item(string name, Action run)
        {
            var item = new MenuItem { Header = L(name) };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        Item("Open in new tab", () => OpenInTab(feed));
        if (!feed.Local && Portable(feed)) Item("Open in browser", () => Work("Opening source", async _ => await Launcher.LaunchUriAsync(new Uri(feed.Address))));
        if (!OperatingSystem.IsBrowser() && !feed.Local && !feed.GitLabGroup) Item("Manage listing…", () => Listing(feed));
        Item("Edit source", () => Edit(feed));
        Item("Appearance and cache", () => FeedOptions(feed));
        void Move(Feed source, int index)
        {
            if (index < 0 || index >= state.Sources.Count || !state.Sources.Remove(source)) return;
            state.Sources.Insert(index, source);
            Navigation(); Save();
        }
        Item("Move up", () => Move(feed, state.Sources.IndexOf(feed)-1));
        Item("Move down", () => Move(feed, state.Sources.IndexOf(feed)+1));
        button.ContextMenu = menu;
        PointerPressedEventArgs? start = null;
        button.AddHandler(PointerPressedEvent, (_,e) =>
        {
            var p = e.GetCurrentPoint(button);
            if (p.Properties.IsMiddleButtonPressed) { OpenInTab(feed); e.Handled = true; }
            start = p.Properties.IsLeftButtonPressed ? e : null;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        if (OperatingSystem.IsBrowser()) return;
        button.AddHandler(PointerReleasedEvent, (_,_) => start = null, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        button.PointerMoved += async (_,e) =>
        {
            if (start is not { } at || !e.GetCurrentPoint(button).Properties.IsLeftButtonPressed ||
                Math.Abs(at.GetPosition(button).Y - e.GetPosition(button).Y) < 7) return;
            start = null;
            dragging = feed;
            try
            {
                var transfer = new DataTransfer();
                transfer.Add(DataTransferItem.CreateText(feed.Name));
                await DragDrop.DoDragDropAsync(at, transfer, DragDropEffects.Move);
            }
            catch { status.Text = "Drag unavailable. Use Move up or Move down."; }
            finally { dragging = null; }
        };
        DragDrop.SetAllowDrop(button,true);
        button.AddHandler(DragDrop.DragOverEvent, (_, e) =>
        {
            if (dragging == null) return;
            e.DragEffects = state.GroupSources && dragging.Local != feed.Local ? DragDropEffects.None : DragDropEffects.Move;
            e.Handled = true;
        });
        button.AddHandler(DragDrop.DropEvent, (_, e) =>
        {
            if (dragging == null) return;
            if (!state.GroupSources || dragging.Local == feed.Local) Move(dragging, state.Sources.IndexOf(feed));
            e.Handled = true;
        });
    }

    void FeedOptions(Feed feed)
    {
        Start("Appearance and cache");
        Add(Button("Back to feed", () => Browse(feed)), Label(feed.Name,19));
        var symbols = new[] { "Default", "Package", "Folder", "Globe", "Star", "GitHub", "GitLab" };
        var shape = new ComboBox { ItemsSource = symbols, SelectedItem = state.FeedSymbols.GetValueOrDefault(feed.Address,"Default") };
        var tint = new TextBox { Text = state.FeedTints.GetValueOrDefault(feed.Address), PlaceholderText = "#RRGGBB", Width=120 };
        Add(Row(shape,tint,Button("Apply", () =>
        {
            var hex = tint.Text?.Trim() ?? "";
            if (hex.Length != 0 && (hex.Length != 7 || !hex.StartsWith('#') || !Color.TryParse(hex,out _))) { status.Text = "Enter #RRGGBB."; return; }
            state.FeedSymbols[feed.Address] = shape.SelectedItem as string ?? "Default";
            state.FeedTints[feed.Address] = hex;
            Save(); Navigation();
        },true)));
        if (OperatingSystem.IsBrowser()) return;
        var usage = Label("Calculating…");
        void Measure(bool clear) => Work("Checking cache", async ct =>
        {
            var size = await disk.FeedSize(feed, clear);
            ct.ThrowIfCancellationRequested();
            if (clear) ResetReads();
            usage.Text = $"{size / 1048576d:N2} MiB in package cache";
        });
        Add(Row(usage,Button("Clear feed cache",()=>Measure(true))));
        Measure(false);
    }
}
