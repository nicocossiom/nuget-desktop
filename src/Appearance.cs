using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using SkiaSharp;

namespace NuGetDesktop;

public sealed partial class Shell
{
    internal void ApplyAppearance()
    {
        Themes.Apply(Application.Current!, state.Theme, state.Accent, state.AccentSelection);
        UpdateLogo();
        Navigation();
    }

    void UpdateLogo()
    {
        var old = appIcon;
        appIcon = ProductIcon();
#if !BROWSER
        SetDesktopIcon();
#endif
        if (titleIcon != null) titleIcon.Source = appIcon;
        old.Dispose();
    }

#if !BROWSER
    void SetDesktopIcon()
    {
        if (macIcon && OperatingSystem.IsMacOS() &&
            Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)
            MacDockIcon.Set(appIcon);
        else Icon = new WindowIcon(appIcon);
    }
#endif

    Bitmap ProductIcon()
    {
        var palette = Themes.Resolve(state.Theme, state.Accent);
        var asset = !macIcon ? "NuGetDesktop.png" :
            palette.Dark ? "NuGetDesktop.mac.dark.png" : "NuGetDesktop.mac.png";
        using var source = AssetLoader.Open(new Uri($"avares://NuGetDesktop/Assets/{asset}"));
        if (!state.AccentLogo) return new Bitmap(source);

        // The blue folder's red channel carries the neutral highlights and white NuGet mark.
        var color = Color.Parse(palette.Accent);
        // Keep the white symbol legible even for very pale custom accents.
        var scale = Math.Min(1, 200d / Math.Max(1, 0.299 * color.R + 0.587 * color.G + 0.114 * color.B));
        using var image = SKBitmap.Decode(source);
        var pixels = image.Pixels;
        for (int i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            if (c.Alpha == 0) continue;
            var shade = Math.Max(0, c.Blue - c.Red) / 219d;
            byte Channel(byte value) => (byte)Math.Clamp(c.Red + shade * scale * value, 0, 255);
            pixels[i] = new SKColor(Channel(color.R), Channel(color.G), Channel(color.B), c.Alpha);
        }
        image.Pixels = pixels;
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = png.AsStream();
        return new Bitmap(stream);
    }

    Control AccentSettings(UniformGrid previews)
    {
        var colors = new WrapPanel { Name = "AccentColors", ItemSpacing = 6, LineSpacing = 6 };
        static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
        var saved = state.CustomAccents;
        if (Themes.IsColour(state.Accent)) saved.TryAdd(state.Accent, state.Accent);
        void Choose(string id)
        {
            state.Accent = id;
            ApplyAppearance();
            Save();
            for (int i = 0; i < previews.Children.Count; i++)
            {
                var radio = (RadioButton)previews.Children[i];
                var theme = i == 0 ? Themes.System : Themes.All[i - 1].Id;
                ((StackPanel)radio.Content!).Children[0] = ThemePreview(Themes.Resolve(theme, state.Accent));
            }
            Refresh();
        }

        void Refresh()
        {
            var palette = Themes.Resolve(state.Theme, state.Accent);
            colors.Children.Clear();
            foreach (var (id, name) in Themes.Accents.Select(a => (a.Id, a.Name)).Prepend(("theme", "Theme default")).Concat(saved.Where(x => Themes.IsColour(x.Key)).Select(x => (x.Key, x.Value))))
            {
                var swatchHex = Themes.Resolve(state.Theme, id).Accent;
                var selected = state.Accent == id;
                var button = new Button
                {
                    Name = "Accent_" + id.TrimStart('#'),
                    Background = Brushes.Transparent,
                    Padding = new(3),
                    BorderThickness = new(2),
                    BorderBrush = selected ? Brush("Ink") : Brushes.Transparent,
                    CornerRadius = new(18),
                    MinWidth = 0,
                    MinHeight = 0,
                    Content = new Border
                    {
                        Background = SolidColorBrush.Parse(swatchHex),
                        CornerRadius = new(13),
                        Width = 26,
                        Height = 26,
                        Child = selected ? Glyph(CheckMark, Themes.Foreground(Color.Parse(swatchHex)) == "#FFFFFF" ? "WhiteMark" : "BlackMark", 16) : null
                    }
                };
                if (id == "theme")
                {
                    button.Content = Label("Theme default", 13);
                    button.CornerRadius = new(8);
                    button.Padding = new(10, 6);
                    button.Background = Brush("Raised");
                }
                ToolTip.SetTip(button, name + "  " + swatchHex);
                AutomationProperties.SetName(button, name);
                button.Click += (_, _) => Choose(id);
                if (Themes.IsColour(id))
                {
                    void Remove() { saved.Remove(id); Choose(state.Accent == id ? "theme" : state.Accent); }
                    var delete = new MenuItem { Header = "Delete color" };
                    delete.Click += (_, _) => Remove();
                    button.ContextMenu = new ContextMenu { Items = { delete } };
                    button.KeyDown += (_, e) => { if (e.Key == Key.Delete) Remove(); };
                }
                colors.Children.Add(button);
            }
            IBrush wheel = new ConicGradientBrush
            {
                GradientStops =
                    {
                        new GradientStop(Color.Parse("#FF4D4D"), 0), new GradientStop(Color.Parse("#FFD24D"), 0.17),
                        new GradientStop(Color.Parse("#5CE65C"), 0.33), new GradientStop(Color.Parse("#4DD2FF"), 0.5),
                        new GradientStop(Color.Parse("#5C5CFF"), 0.67), new GradientStop(Color.Parse("#E64DE6"), 0.83),
                        new GradientStop(Color.Parse("#FF4D4D"), 1),
                    },
            };
            var custom = new Button { Name = "SettingAccentCustom", Background = wheel, Width = 36, Height = 36, MinWidth = 0, Padding = new(0), CornerRadius = new(18), Content = Glyph("M2,10 H18 M10,2 V18", "WhiteMark", 14) };
            ToolTip.SetTip(custom, "Custom color");
            // one's own colour: a saturation and brightness square, a hue bar and #RRGGBB, all inside the flyout
            var start = Color.Parse(Themes.Resolve(state.Theme, state.Accent).Accent);
            var square = new Avalonia.Controls.Primitives.ColorSpectrum
            {
                Name = "SettingAccentSpectrum",
                Width = 248,
                Height = 168,
                Color = start,
                Shape = ColorSpectrumShape.Box,
                Components = ColorSpectrumComponents.SaturationValue,
                CornerRadius = new CornerRadius(6),
            };
            var hue = new Avalonia.Controls.Primitives.ColorSlider
            {
                Name = "SettingAccentHue",
                Width = 248,
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Color = start,
                ColorModel = ColorModel.Hsva,
                ColorComponent = ColorComponent.Component1,
                IsAlphaVisible = false,
                IsPerceptive = false,
                IsRoundingEnabled = true,
            };
            var hex = new TextBox { Name = "CustomAccent", PlaceholderText = "#RRGGBB", Text = Hex(start), Width = 248 };
            var nameBox = new TextBox { Name = "SettingAccentName", PlaceholderText = "Color name (optional)", Width = 248 };
            var save = Button("Save", null, true);
            save.Name = "SaveAccent";
            var picker = new StackPanel { Name = "SettingAccentPicker", Spacing = 10, Children = { square, hue, hex, nameBox, save } };
            var syncing = false;
#if !BROWSER
            var previewing = false;
#endif
            void Take(Color c, Control from)
            {
                if (syncing) return;
                syncing = true;
                if (from != square) square.Color = c;
                if (from != hue) hue.Color = c;
                if (from != hex) hex.Text = Hex(c);
                syncing = false;
                save.IsEnabled = true;
#if BROWSER
                // Updating every dynamic resource on each pointer move stalls the WASM UI thread.
                save.Background = new SolidColorBrush(c);
                save.Foreground = Themes.Foreground(c) == "#FFFFFF" ? Brushes.White : Brushes.Black;
#else
                if (custom.Flyout?.IsOpen == true)
                {
                    previewing = true;
                    Themes.Apply(Application.Current!, state.Theme, Hex(c), state.AccentSelection);
                }
#endif
            }
            square.ColorChanged += (_, e) => Take(e.NewColor, square);
            hue.ColorChanged += (_, e) => Take(e.NewColor, hue);
            hex.TextChanging += (_, _) =>
            {
                if (syncing) return;
                var text = (hex.Text ?? "").Trim();
                if (!text.StartsWith('#')) text = "#" + text;
                save.IsEnabled = Themes.IsColour(text);
                if (save.IsEnabled) Take(Color.Parse(text), hex);
            };
            var flyout = new Flyout { Content = picker, Placement = PlacementMode.BottomEdgeAlignedLeft };
            save.Click += (_, _) =>
            {
                var color = Hex(square.Color);
                var label = nameBox.Text?.Trim();
                saved[color] = string.IsNullOrEmpty(label) ? saved.GetValueOrDefault(color, color) : label;
#if !BROWSER
                previewing = false;
#endif
                flyout.Hide();
                Choose(color);
            };
#if !BROWSER
            flyout.Closed += (_, _) =>
            {
                if (previewing) Themes.Apply(Application.Current!, state.Theme, state.Accent, state.AccentSelection);
                previewing = false;
            };
#endif
            custom.Flyout = flyout;
            colors.Children.Add(custom);
        }
        var logo = Switch("AccentLogo", state.AccentLogo, value => { state.AccentLogo = value; UpdateLogo(); });
        var selection = Switch("AccentSelection", state.AccentSelection, value =>
        {
            state.AccentSelection = value;
            Themes.Apply(Application.Current!, state.Theme, state.Accent, value);
        });
        AutomationProperties.SetName(logo, "Match logo to accent");
        AutomationProperties.SetName(selection, "Use accent for text selection");
        Refresh();
        var controls = Stack(8, Label("Accent color", 17), colors);
        controls.Children.Add(SettingRow(Columns("*,Auto", Label("Match logo to accent"), logo)));
        controls.Children.Add(SettingRow(Columns("*,Auto", Label("Use accent for text selection"), selection)));
        return Card(controls);
    }
}
