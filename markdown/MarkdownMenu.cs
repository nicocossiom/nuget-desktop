using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;

namespace NuGetDesktop.Markdown;

public sealed partial class MarkdownView
{
    void EnableMenu(Func<string, IBrush> brush, Action<string> copy)
    {
        ContextMenu? pending = null;
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            pending = null;
            if (!e.GetCurrentPoint(this).Properties.IsRightButtonPressed || e.Source is not Visual source) return;
            var path = source.GetSelfAndVisualAncestors().TakeWhile(v => v != this).ToArray();
            if (path.OfType<VideoViewer>().Any()) return;
            var link = path.OfType<HyperlinkButton>().FirstOrDefault();
            var image = path.OfType<Image>().FirstOrDefault() ?? link?.Content as Image;
            var selected = string.Join(Environment.NewLine, this.GetVisualDescendants().OfType<DocumentText>()
                .Where(b => b.IsEffectivelyVisible).Select(b => b.CopySelection()).Where(s => s.Length > 0));
            var text = path.OfType<DocumentText>().FirstOrDefault();
            var menu = new ContextMenu { Background = brush("Panel"), BorderBrush = brush("Line"), Foreground = brush("Ink") };
            void Item(string header, Func<TopLevel, Task> action)
            {
                var item = new MenuItem { Header = header, Foreground = brush("Ink") };
                item.Click += async (_, _) =>
                {
                    if (TopLevel.GetTopLevel(this) is not { } top) return;
                    try { await action(top); }
                    catch (Exception)
                    {
                        var error = new Window
                        {
                            Title = header, SizeToContent = SizeToContent.WidthAndHeight, Background = brush("Panel"),
                            Content = new TextBlock { Text = $"Could not complete {header.ToLowerInvariant()}.", Margin = new(24), Foreground = brush("Ink") }
                        };
                        if (top is Window owner) await error.ShowDialog(owner);
                    }
                };
                menu.Items.Add(item);
            }
            void Copy(string label, string value) => Item(label, _ => { copy(value); return Task.CompletedTask; });
            if (selected.Length > 0) Copy("Copy", selected);
            else if (link?.Content is TextBlock { Text: { } caption }) Copy("Copy text", caption);
            else if (image == null && text != null && (text.Inlines?.Text ?? text.Text) is { Length: > 0 } paragraph)
                Copy("Copy paragraph", paragraph);
            if (link?.NavigateUri is { Scheme: "https" or "http" } uri)
            {
                Copy("Copy link", uri.AbsoluteUri);
                Item("Open in browser", async top => await top.Launcher.LaunchUriAsync(uri));
            }
            if (image?.Source is Bitmap bitmap)
            {
                Item("Copy image", async top =>
                {
                    var clipboard = top.Clipboard ?? throw new InvalidOperationException();
                    await clipboard.SetBitmapAsync(bitmap);
                });
                Item("Save image as…", async top =>
                {
                    var file = await top.StorageProvider.SaveFilePickerAsync(new()
                    {
                        Title = "Save image", SuggestedFileName = "image.png", DefaultExtension = "png",
                        FileTypeChoices = [new("PNG image") { Patterns = ["*.png"] }]
                    });
                    if (file == null) return;
                    await using var stream = await file.OpenWriteAsync();
                    if (stream.CanSeek) stream.SetLength(0);
                    bitmap.Save(stream, new PngBitmapEncoderOptions());
                });
            }
            if (menu.Items.Count == 0) return;
            pending = menu;
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.InitialPressMouseButton != MouseButton.Right || pending == null) return;
            e.Handled = true;
            pending.Open(this);
            pending = null;
        }, RoutingStrategies.Tunnel);
    }
}
