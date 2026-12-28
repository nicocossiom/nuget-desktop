using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;

namespace NuGetDesktop;

/// <summary>
/// A colour theme: the surfaces, text, accent and state colours every view takes by name through dynamic resources.
/// </summary>
/// <param name="Id">Its key in settings.</param>
/// <param name="Name">What people see.</param>
/// <param name="Dark">Whether it is dark, for the controls' own light or dark look.</param>
/// <param name="Canvas">Behind everything.</param>
/// <param name="Panel">Cards and bars.</param>
/// <param name="Raised">Hovered, pressed and nested surfaces.</param>
/// <param name="Line">Borders and dividers.</param>
/// <param name="Ink">Text.</param>
/// <param name="Muted">Secondary text and icons.</param>
/// <param name="Accent">The one accent: primary actions, the selected area.</param>
/// <param name="OnAccent">Text and icons on the accent.</param>
/// <param name="Pass">Passed, ready, connected.</param>
/// <param name="Fail">Failed, stopped, refused.</param>
/// <param name="Busy">Running, waiting, warnings.</param>
public sealed record Palette(
    string Id,
    string Name,
    bool Dark,
    string Canvas,
    string Panel,
    string Raised,
    string Line,
    string Ink,
    string Muted,
    string Accent,
    string OnAccent,
    string Pass,
    string Fail,
    string Busy
);

/// <summary>The themes, and applying one to the running app.</summary>
public static class Themes
{
    /// <summary>The Crimson, kept for the brand marks whatever the theme.</summary>
    public static readonly Color BrandRed = Color.Parse("#DF0024");

    /// <summary>Follows the system's light or dark setting.</summary>
    public const string System = "system";

    /// <summary>Every theme, in the order they are offered.</summary>
    public static IReadOnlyList<Palette> All { get; } =
    [
        new(
            "light",
            "Light",
            false,
            "#F4F4F4",
            "#FFFFFF",
            "#EBEBEB",
            "#DEDEDE",
            "#191919",
            "#666666",
            "#B8001C",
            "#FFFFFF",
            "#3E7D2C",
            "#C4001F",
            "#A67C00"
        ),
        // VS Code's Dark+ colours with the Crimson (the "dark-plus" of 0.8.0-dev builds is unknown now, so it falls back to this)
        new(
            "dark",
            "Dark",
            true,
            "#1E1E1E",
            "#252526",
            "#2D2D2D",
            "#3C3C3C",
            "#D4D4D4",
            "#9D9D9D",
            "#D8364E",
            "#FFFFFF",
            "#89D185",
            "#F48771",
            "#CCA700"
        ),
        // true black, after Vesper, with the Crimson
        new(
            "black",
            "Black",
            true,
            "#000000",
            "#000000",
            "#161616",
            "#1C1C1C",
            "#FFFFFF",
            "#8B8B8B",
            "#E5334F",
            "#FFFFFF",
            "#99FFE4",
            "#FF8080",
            "#FFC799"
        ),
        new(
            "solarized-light",
            "Solarized Light",
            false,
            "#FDF6E3",
            "#FFFBEF",
            "#EEE8D5",
            "#E2DBC6",
            "#073642",
            "#657B83",
            "#268BD2",
            "#FDF6E3",
            "#859900",
            "#DC322F",
            "#B58900"
        ),
        new(
            "solarized-dark",
            "Solarized Dark",
            true,
            "#002B36",
            "#073642",
            "#0B4150",
            "#124B5A",
            "#EEE8D5",
            "#93A1A1",
            "#268BD2",
            "#FDF6E3",
            "#859900",
            "#DC322F",
            "#B58900"
        ),
        new(
            "dracula",
            "Dracula",
            true,
            "#282A36",
            "#21222C",
            "#343746",
            "#44475A",
            "#F8F8F2",
            "#A4A9CC",
            "#BD93F9",
            "#21222C",
            "#50FA7B",
            "#FF5555",
            "#F1FA8C"
        ),
        new(
            "tokyo-night",
            "Tokyo Night",
            true,
            "#1A1B26",
            "#16161E",
            "#24283B",
            "#292E42",
            "#C0CAF5",
            "#7A82AB",
            "#7AA2F7",
            "#16161E",
            "#9ECE6A",
            "#F7768E",
            "#E0AF68"
        ),
        new(
            "monokai",
            "Monokai",
            true,
            "#272822",
            "#1E1F1C",
            "#3E3D32",
            "#49483E",
            "#F8F8F2",
            "#A59F85",
            "#F92672",
            "#FFFFFF",
            "#A6E22E",
            "#F92672",
            "#E6DB74"
        ),
    ];

    /// <summary>The accents offered beside the theme's: their colour in light and in dark themes.</summary>
    public static readonly (string Id, string Name, string Light, string Dark)[] Accents =
    [
        ("red", "Crimson", "#B8001C", "#D8364E"),
        ("blue", "Blue", "#2563C9", "#6FA3F5"),
        ("teal", "Teal", "#00796B", "#4DB6AC"),
        ("green", "Green", "#2E7D32", "#66BB6A"),
        ("orange", "Orange", "#C25A00", "#F0954A"),
        ("purple", "Purple", "#7B3FC4", "#B08CF0"),
        ("gray", "Gray", "#4C4C4C", "#B8B8B8"),
    ];

    /// <summary>The accent's colour in a light or dark theme; null for the theme's own or one that is not valid.</summary>
    public static string? AccentColour(string accent, bool dark)
    {
        if (Accents.FirstOrDefault(a => a.Id == accent) is { Id: not null } preset) return dark ? preset.Dark : preset.Light;
        return IsColour(accent) ? accent : null;
    }

    /// <summary>#RRGGBB.</summary>
    public static bool IsColour(string text) =>
        text.Length == 7 && text[0] == '#' && text.Skip(1).All(Uri.IsHexDigit);

    static double Luminance(Color color)
    {
        static double Linear(double c) => c <= .04045 ? c / 12.92 : Math.Pow((c + .055) / 1.055, 2.4);
        return .2126 * Linear(color.R / 255d) + .7152 * Linear(color.G / 255d) + .0722 * Linear(color.B / 255d);
    }

    // Pick the higher contrast foreground for an arbitrary sRGB accent.
    public static string Foreground(Color color) => Luminance(color) > .179 ? "#000000" : "#FFFFFF";

    static Color AccentState(Palette palette, double amount)
    {
        var accent = Color.Parse(palette.Accent);
        bool darkText = Luminance(Color.Parse(palette.OnAccent)) < .179;
        // Deepen midtones for light text and lighten them for dark text.
        // Near black or white, reverse direction so feedback stays visible.
        double light = Luminance(accent);
        int target = (darkText ? light < .65 : light < .05) ? 255 : 0;
        byte Mix(byte component) => (byte)Math.Round(component + (target - component) * amount);
        return Color.FromRgb(Mix(accent.R), Mix(accent.G), Mix(accent.B));
    }

    /// <summary>The theme for an id; for <see cref="System"/>, light or dark as the system is.</summary>
    public static Palette Resolve(string? id, string? accent = null)
    {
        var p = id is null or System
            ? All.First(each => each.Id == (SystemIsDark() ? "dark" : "light"))
            : All.FirstOrDefault(each => each.Id == id) ?? All.First(each => each.Id == "dark");
        if (accent != null && AccentColour(accent, p.Dark) is { } hex)
            return p with { Accent = hex, OnAccent = Foreground(Color.Parse(hex)) };
        return p;
    }
    /// <summary>Makes the app use a theme, at once, everywhere.</summary>
    public static void Apply(Application app, string? id, string? accentId = null, bool accentSelection = true)
    {
        Palette palette = Resolve(id, accentId);

        app.RequestedThemeVariant = palette.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        void Brush(string key, string colour) => app.Resources[key] = new SolidColorBrush(Color.Parse(colour));
        Brush("Canvas", palette.Canvas);
        Brush("Panel", palette.Panel);
        Brush("Raised", palette.Raised);
        Brush("Line", palette.Line);
        Brush("Ink", palette.Ink);
        Brush("Link", palette.Dark ? "#80BFFF" : "#075AA8");
        Brush("Muted", palette.Muted);
        Brush("Accent", palette.Accent);
        Brush("OnAccent", palette.OnAccent);
        app.Resources["AccentHover"] = new SolidColorBrush(AccentState(palette, .14));
        app.Resources["AccentPressed"] = new SolidColorBrush(AccentState(palette, .23));
        // Keep the thumb visible even when the user chooses pure white as the accent.
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
            Brush("ToggleSwitchKnobFillOn" + state, palette.OnAccent);

        // Fluent uses separate glyph brushes for each check state and pointer state.
        foreach (var state in new[] { "Checked", "Indeterminate" })
            foreach (var pointer in new[] { "", "PointerOver", "Pressed" })
                Brush($"CheckBoxCheckGlyphForeground{state}{pointer}", palette.OnAccent);
        Brush("Pass", palette.Pass);
        Brush("Fail", palette.Fail);
        Brush("Busy", palette.Busy);
        app.Resources["TextSelection"] = new SolidColorBrush(Color.Parse(accentSelection ? palette.Accent : palette.Ink), accentSelection ? 0.42 : 0.22);
        app.Resources["AccentSoft"] = new SolidColorBrush(Color.Parse(palette.Accent), 0.16);
        // selection and hover: neutral grey, not pink
        app.Resources["Selection"] = new SolidColorBrush(Color.Parse(palette.Ink), palette.Dark ? 0.12 : 0.08);
        app.Resources["PassSoft"] = new SolidColorBrush(Color.Parse(palette.Pass), 0.16);
        app.Resources["FailSoft"] = new SolidColorBrush(Color.Parse(palette.Fail), 0.16);
        app.Resources["BusySoft"] = new SolidColorBrush(Color.Parse(palette.Busy), 0.16);
        app.Resources["Scrim"] = new SolidColorBrush(Colors.Black, palette.Dark ? 0.55 : 0.35);
        // Windows 11's caption buttons: a faint wash of the text colour on hover, fainter when pressed.
        app.Resources["CaptionHover"] = new SolidColorBrush(palette.Dark ? Colors.White : Colors.Black, palette.Dark ? 0.0605 : 0.0373);
        app.Resources["CaptionPressed"] = new SolidColorBrush(palette.Dark ? Colors.White : Colors.Black, palette.Dark ? 0.0419 : 0.0241);
        // Fluent's own popup colours (lists, menus, flyouts, tool tips), so they follow the theme whatever template draws them
        var panel = new SolidColorBrush(Color.Parse(palette.Panel));
        var line = new SolidColorBrush(Color.Parse(palette.Line));
        var ink = new SolidColorBrush(Color.Parse(palette.Ink));
        var muted = new SolidColorBrush(Color.Parse(palette.Muted));
        var hover = new SolidColorBrush(Color.Parse(palette.Ink), palette.Dark ? 0.08 : 0.06);
        var pressed = new SolidColorBrush(Color.Parse(palette.Ink), palette.Dark ? 0.12 : 0.1);
        // Fluent replaces the resting fill on hover. Blend from Raised so
        // hovering a raised button cannot leave it the same colour as before.
        var raised = Color.Parse(palette.Raised);
        SolidColorBrush ButtonFill(double amount)
        {
            byte Mix(byte start, byte end) => (byte)Math.Round(start + (end - start) * amount);
            return new SolidColorBrush(Color.FromRgb(Mix(raised.R, ink.Color.R),
                Mix(raised.G, ink.Color.G), Mix(raised.B, ink.Color.B)));
        }
        var buttonHover = ButtonFill(palette.Dark ? .16 : .12);
        var buttonPressed = ButtonFill(palette.Dark ? .24 : .20);
        var chosen = new SolidColorBrush(Color.Parse(palette.Accent), 0.2);
        var none = new SolidColorBrush(Colors.Transparent);
        var edge = new SolidColorBrush(Color.Parse(palette.Ink), palette.Dark ? 0.30 : 0.24);
        app.Resources["PanelEdge"] = edge;
        app.Resources["PopupEdge"] = new SolidColorBrush(Color.Parse(palette.Ink), palette.Dark ? 0.60 : 0.52);
        app.Resources["SelectedTool"] = chosen;
        app.Resources["SelectedToolEdge"] = new SolidColorBrush(Color.Parse(palette.Accent), 0.70);
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            app.Resources["ButtonBackground" + state] = state switch { "PointerOver" => buttonHover, "Pressed" => buttonPressed, "Disabled" => app.Resources["Raised"], _ => panel };
            app.Resources["ButtonBorderBrush" + state] = state switch { "PointerOver" => muted, "Pressed" => ink, "Disabled" => none, _ => edge };
            app.Resources["ButtonForeground" + state] = state == "Disabled" ? muted : ink;
        }
        // Fluent shares the text field brushes with NumericUpDown and its spinner.
        var field = app.Resources[palette.Dark && palette.Id != "black" ? "Raised" : "Panel"];
        app.Resources["Field"] = field;
        app.Resources["ExpanderContentBackground"] = panel;
        app.Resources["ExpanderContentBorderBrush"] = line;
        app.Resources["ExpanderHeaderBackground"] = panel;
        app.Resources["ExpanderHeaderForeground"] = ink;
        var accent = app.Resources["Accent"];
        foreach (var prefix in new[] { "TextControl", "ComboBox", "CalendarDatePicker" })
        {
            app.Resources[prefix + "Background"] = field;
            app.Resources[prefix + "BackgroundPointerOver"] = field;
            app.Resources[prefix + "BackgroundDisabled"] = panel;
            app.Resources[prefix + "BorderBrush"] = edge;
            app.Resources[prefix + "BorderBrushPointerOver"] = muted;
            app.Resources[prefix + "BorderBrushDisabled"] = line;
            app.Resources[prefix + "Foreground"] = ink;
            app.Resources[prefix + "ForegroundDisabled"] = muted;
        }
        foreach (var prefix in new[] { "ComboBox", "CalendarDatePicker" })
        {
            app.Resources[prefix + "BackgroundPressed"] = field;
            app.Resources[prefix + "BorderBrushPressed"] = accent;
        }
        foreach (var key in new[] { "TextControlBackgroundFocused", "CalendarDatePickerBackgroundFocused", "ComboBoxBackgroundUnfocused" })
            app.Resources[key] = field;
        app.Resources["TextControlBorderBrushFocused"] = accent;
        app.Resources["ComboBoxBackgroundBorderBrushFocused"] = accent;
        app.Resources["ComboBoxBackgroundBorderBrushUnfocused"] = edge;
        foreach (var key in new[] { "TextControlForegroundFocused", "TextControlForegroundPointerOver", "ComboBoxForegroundFocused",
                     "ComboBoxForegroundFocusedPressed", "CalendarDatePickerTextForeground", "CalendarDatePickerCalendarGlyphForeground",
                     "ComboBoxDropDownGlyphForeground", "ComboBoxDropDownGlyphForegroundFocused", "ComboBoxDropDownGlyphForegroundFocusedPressed" })
            app.Resources[key] = ink;
        foreach (var key in new[] { "TextControlPlaceholderForeground", "TextControlPlaceholderForegroundFocused",
                     "TextControlPlaceholderForegroundPointerOver", "ComboBoxPlaceHolderForeground", "CalendarDatePickerTextForegroundDisabled" })
            app.Resources[key] = muted;

        // Fluent also paints the month and year grids with the calendar border brush.
        app.Resources["CalendarViewBackground"] = app.Resources["Raised"];
        app.Resources["CalendarViewBorderBrush"] = app.Resources["Panel"];
        app.Resources["CalendarViewForeground"] = ink;
        app.Resources["CalendarViewCalendarItemForeground"] = ink;
        app.Resources["CalendarViewOutOfScopeBackground"] = none;
        app.Resources["CalendarViewOutOfScopeForeground"] = muted;
        app.Resources["CalendarViewTodayForeground"] = app.Resources["OnAccent"];
        app.Resources["CalendarViewHoverBorderBrush"] = muted;
        app.Resources["CalendarViewPressedBorderBrush"] = accent;
        foreach (var state in new[] { "", "Hover", "Pressed" })
            app.Resources[$"CalendarViewSelected{state}BorderBrush"] = accent;
        foreach (var key in new[] { "ComboBoxDropDownBackground", "MenuFlyoutPresenterBackground", "FlyoutPresenterBackground" }) app.Resources[key] = panel;
        foreach (var key in new[] { "ComboBoxDropDownBorderBrush", "MenuFlyoutPresenterBorderBrush", "ToolTipBorderBrush", "FlyoutPresenterBorderBrush" }) app.Resources[key] = app.Resources["PopupEdge"];
        app.Resources["ToolTipBackground"] = new SolidColorBrush(Color.Parse(palette.Raised));
        foreach (var key in new[] { "ComboBoxItemBackground", "MenuFlyoutItemBackground" }) app.Resources[key] = none;
        foreach (var key in new[] { "ComboBoxItemBackgroundPointerOver", "MenuFlyoutItemBackgroundPointerOver" }) app.Resources[key] = hover;
        foreach (var key in new[] { "ComboBoxItemBackgroundPressed", "MenuFlyoutItemBackgroundPressed", "ComboBoxItemBackgroundSelectedPressed" }) app.Resources[key] = pressed;
        app.Resources["ComboBoxItemBackgroundSelected"] = chosen;
        app.Resources["ComboBoxItemBackgroundSelectedPointerOver"] = new SolidColorBrush(Color.Parse(palette.Accent), 0.28);
        foreach (var key in new[] { "ComboBoxItemBorderBrushPointerOver", "ComboBoxItemBorderBrushPressed", "ComboBoxItemBorderBrushSelected",
                     "ComboBoxItemBorderBrushSelectedPointerOver", "ComboBoxItemBorderBrushSelectedPressed" }) app.Resources[key] = none;
        foreach (var key in new[] { "ComboBoxItemForeground", "ComboBoxItemForegroundPointerOver", "ComboBoxItemForegroundPressed", "ComboBoxItemForegroundSelected",
                     "ComboBoxItemForegroundSelectedPointerOver", "ComboBoxItemForegroundSelectedPressed", "MenuFlyoutItemForeground",
                     "MenuFlyoutItemForegroundPointerOver", "MenuFlyoutItemForegroundPressed", "ToolTipForeground" }) app.Resources[key] = ink;
        foreach (var key in new[] { "MenuFlyoutItemKeyboardAcceleratorTextForeground", "MenuFlyoutItemKeyboardAcceleratorTextForegroundPointerOver",
                     "MenuFlyoutItemKeyboardAcceleratorTextForegroundPressed" }) app.Resources[key] = muted;
        app.Resources["SystemAccentColor"] = Color.Parse(palette.Accent);
        app.Resources["SystemAccentColorLight1"] = Color.Parse(palette.Accent);
        app.Resources["SystemAccentColorDark1"] = Color.Parse(palette.Accent);
    }

    private static bool SystemIsDark() => Application.Current?.PlatformSettings?.GetColorValues().ThemeVariant == PlatformThemeVariant.Dark;
}
