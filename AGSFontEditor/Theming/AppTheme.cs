using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace AGSFontEditor.Theming
{
    /// <summary>The colors of one theme. Windows use them as dynamic resources named "Th.&lt;Property&gt;".</summary>
    public sealed record Palette(string Name, bool IsDark,
        string Bg, string Panel, string Toolbar, string Input,
        string Border, string BorderSubtle, string BorderStrong,
        string Text, string TextBright, string TextStrong, string TextMuted, string TextDim,
        string Accent, string AccentMuted, string OnAccent,
        string Hover, string Pressed, string Selection,
        string Error, string Warning, string Info, string Success, string Special)
    {
        /// <summary>Background of rows that still need a translation.</summary>
        public string Untranslated => AppTheme.Mix(Bg, Warning, IsDark ? 0.07 : 0.08);
        public string SuccessBg => AppTheme.Mix(Bg, Success, IsDark ? 0.16 : 0.14);
        public string SuccessText => AppTheme.Mix(Text, Success, 0.6);
        public string InfoBg => AppTheme.Mix(Bg, Info, IsDark ? 0.12 : 0.10);
        public string ErrorBg => AppTheme.Mix(Bg, Error, IsDark ? 0.2 : 0.16);
        public string OnAccentMuted => AppTheme.Mix(Accent, OnAccent, 0.8);
        public string Overlay => "#CC" + Bg.TrimStart('#');
        /// <summary>Menus and other pop-ups: a little lighter than the panels in dark themes.</summary>
        public string Popup => IsDark ? AppTheme.Mix(Panel, Text, 0.05) : Bg;

        // Ordinary buttons, combo boxes and spinners: a raised surface on the panels, a white card in light themes
        public string Control => IsDark ? AppTheme.Mix(Panel, Text, 0.10) : AppTheme.Mix(Bg, "#FFFFFF", 0.6);
        public string ControlHover => IsDark ? AppTheme.Mix(Panel, Text, 0.16) : AppTheme.Mix(Control, Text, 0.07);
        public string ControlPressed => IsDark ? AppTheme.Mix(Panel, Text, 0.06) : AppTheme.Mix(Control, Text, 0.12);
        /// <summary>Text boxes: the theme's input color in dark themes, a light card in light ones.</summary>
        public string Field => IsDark ? Input : Control;
        public string ControlDisabled => AppTheme.Mix(Panel, Text, IsDark ? 0.04 : 0.03);
        public string ControlBorder => IsDark ? AppTheme.Mix(Panel, Text, 0.15) : AppTheme.Mix(Bg, Text, 0.2);
        public string ControlBorderHover => IsDark ? AppTheme.Mix(Panel, Text, 0.26) : AppTheme.Mix(Bg, Text, 0.34);
        /// <summary>Text of disabled controls: clearly dimmer than the text, but still about 3:1 on the panels.</summary>
        public string TextDisabled => AppTheme.Mix(Bg, Text, IsDark ? 0.5 : 0.6);
        public string AccentHover => AppTheme.Mix(Accent, IsDark ? "#FFFFFF" : "#000000", 0.12);
        public string AccentPressed => AppTheme.Mix(Accent, "#000000", IsDark ? 0.12 : 0.22);
        /// <summary>Rows of lists under the mouse: quieter than <see cref="Hover"/>, which marks toolbar buttons.</summary>
        public string ListHover => AppTheme.Mix(Panel, Text, IsDark ? 0.07 : 0.06);
        public string SelectionHover => AppTheme.Mix(Selection, Text, 0.07);
        /// <summary>
        /// <see cref="Warning"/> for text: as it is where it reads well, else darkened (light themes) or lightened
        /// towards the text color until it has a contrast of 4.5:1 on the panels (WCAG for normal text).
        /// </summary>
        public string WarningText => AppTheme.Readable(Warning, Panel, Text);
        /// <summary><see cref="Error"/> for text, made readable like <see cref="WarningText"/>.</summary>
        public string ErrorText => AppTheme.Readable(Error, Panel, Text);
    }

    /// <summary>
    /// The color themes of the translator and the font and image editors: the original dark and light look and the
    /// four Catppuccin flavors. <see cref="Apply"/> replaces the brushes at runtime, so open windows change at once.
    /// </summary>
    public static class AppTheme
    {
        public const string Dark = "Dark";
        public const string Light = "Light";

        public static readonly IReadOnlyList<Palette> All = new[]
        {
            new Palette(Dark, true, "#1E1E1E", "#252526", "#3C3C3C", "#3C3C3C", "#474747", "#2A2A2A", "#6A6A6A",
                "#CCCCCC", "#D4D4D4", "#FFFFFF", "#8F8F8F", "#6B6B6B", "#007ACC", "#0E4F80", "#FFFFFF",
                "#505050", "#094771", "#264F78", "#F48771", "#E8A060", "#75BEFF", "#89D185", "#C586C0"),
            new Palette(Light, false, "#FFFFFF", "#F3F3F3", "#E4E4E4", "#FFFFFF", "#C8C8C8", "#E5E5E5", "#A0A0A0",
                "#333333", "#1E1E1E", "#000000", "#6B6B6B", "#8E8E8E", "#007ACC", "#CCE4F7", "#FFFFFF",
                "#E0E0E0", "#C7DFF5", "#ADD6FF", "#C72E0F", "#B07800", "#0062A3", "#388A34", "#AF00DB"),
            // Catppuccin (https://catppuccin.com/palette): base, mantle, crust, surface0-2, text, subtext0, overlay1, accents
            Catppuccin("Catppuccin Mocha", true, "#1E1E2E", "#181825", "#11111B", "#313244", "#45475A", "#585B70",
                "#CDD6F4", "#A6ADC8", "#7F849C", "#CBA6F7", "#F38BA8", "#FAB387", "#89B4FA", "#A6E3A1", "#F5C2E7"),
            Catppuccin("Catppuccin Macchiato", true, "#24273A", "#1E2030", "#181926", "#363A4F", "#494D64", "#5B6078",
                "#CAD3F5", "#A5ADCB", "#8087A2", "#C6A0F6", "#ED8796", "#F5A97F", "#8AADF4", "#A6DA95", "#F5BDE6"),
            Catppuccin("Catppuccin Frappé", true, "#303446", "#292C3C", "#232634", "#414559", "#51576D", "#626880",
                "#C6D0F5", "#A5ADCE", "#838BA7", "#CA9EE6", "#E78284", "#EF9F76", "#8CAAEE", "#A6D189", "#F4B8E4"),
            Catppuccin("Catppuccin Latte", false, "#EFF1F5", "#E6E9EF", "#DCE0E8", "#CCD0DA", "#BCC0CC", "#ACB0BE",
                "#4C4F69", "#6C6F85", "#8C8FA1", "#8839EF", "#D20F39", "#FE640B", "#1E66F5", "#40A02B", "#EA76CB"),
        };

        private static Palette Catppuccin(string name, bool dark, string @base, string mantle, string crust,
            string surface0, string surface1, string surface2, string text, string subtext0, string overlay1,
            string mauve, string red, string peach, string blue, string green, string pink) =>
            new(name, dark, @base, mantle, crust, surface0, surface1, surface0, surface2,
                text, text, text, subtext0, overlay1,
                mauve, Mix(@base, mauve, 0.35), crust,
                surface1, Mix(@base, mauve, 0.22), Mix(@base, blue, 0.25),
                red, peach, blue, green, pink);

        public static Palette Current { get; private set; } = All[0];

        /// <summary>The current brush for a palette color such as "Error", for code that cannot use a dynamic resource.</summary>
        public static IBrush Brush(string color) =>
            Application.Current?.Resources.TryGetValue("Th." + color, out object? brush) == true && brush is IBrush b ? b : Brushes.Gray;

        public static Palette Find(string? name) => All.FirstOrDefault(p => p.Name == name) ?? All[0];

        /// <summary>Sets the theme's brushes and the matching Fluent light or dark variant.</summary>
        public static void Apply(Application app, string? name)
        {
            Palette palette = Find(name);
            Current = palette;
            app.RequestedThemeVariant = palette.IsDark ? ThemeVariant.Dark : ThemeVariant.Light;
            // The brushes are changed in place, so that code holding one (converters, view models) follows the theme too
            foreach (var property in typeof(Palette).GetProperties().Where(p => p.PropertyType == typeof(string) && p.Name != nameof(Palette.Name)))
            {
                Color color = Color.Parse((string)property.GetValue(palette)!);
                if (app.Resources.TryGetValue("Th." + property.Name, out object? existing) && existing is SolidColorBrush brush)
                    brush.Color = color;
                else
                    app.Resources["Th." + property.Name] = new SolidColorBrush(color);
            }
            // Accent of the Fluent controls (focus borders, check boxes, sliders)
            app.Resources["SystemAccentColor"] = Color.Parse(palette.Accent);
            foreach (var (key, color) in FluentBrushes)
                app.Resources[key] = app.Resources["Th." + color];
            app.Resources["ControlCornerRadius"] = new CornerRadius(6);
            app.Resources["OverlayCornerRadius"] = new CornerRadius(8);
            app.Resources["MenuFlyoutPresenterThemePadding"] = new Thickness(4);
            app.Resources["MenuFlyoutPresenterBorderThemeThickness"] = new Thickness(1);
        }

        /// <summary>Fluent resources of menus and pop-ups, set to the theme's own brushes.</summary>
        private static readonly (string Key, string Color)[] FluentBrushes =
        {
            ("MenuFlyoutPresenterBackground", "Popup"),
            ("MenuFlyoutPresenterBorderBrush", "Border"),
            ("MenuFlyoutItemForeground", "Text"),
            ("MenuFlyoutItemForegroundPointerOver", "TextStrong"),
            ("MenuFlyoutItemForegroundPressed", "TextStrong"),
            ("MenuFlyoutItemForegroundDisabled", "TextDim"),
            ("MenuFlyoutItemBackgroundPointerOver", "AccentMuted"),
            ("MenuFlyoutItemBackgroundPressed", "AccentMuted"),
            ("MenuFlyoutItemKeyboardAcceleratorTextForeground", "TextMuted"),
            ("MenuFlyoutItemKeyboardAcceleratorTextForegroundPointerOver", "TextBright"),
            ("MenuFlyoutItemKeyboardAcceleratorTextForegroundDisabled", "TextDim"),
            ("MenuFlyoutSubItemChevron", "TextMuted"),
            ("MenuFlyoutSubItemChevronPointerOver", "TextStrong"),
            ("MenuFlyoutSubItemChevronSubMenuOpened", "TextStrong"),
            ("MenuFlyoutSeparatorBackground", "BorderSubtle"),
            ("DataGridCurrencyVisualPrimaryBrush", "Accent"),
            ("DataGridColumnHeaderHoveredBackgroundBrush", "ListHover"),
            ("DataGridColumnHeaderPressedBackgroundBrush", "Hover"),
            ("DataGridFillerColumnGridLinesBrush", "BorderSubtle"),
            ("DataGridScrollBarsSeparatorBackground", "Bg"),
            ("ToolTipBackground", "Popup"),
            ("ToolTipBorderBrush", "Border"),
            ("ToolTipForeground", "Text"),

            // Buttons (also the spinners of number fields)
            ("ButtonBackground", "Control"),
            ("ButtonBackgroundPointerOver", "ControlHover"),
            ("ButtonBackgroundPressed", "ControlPressed"),
            ("ButtonBackgroundDisabled", "ControlDisabled"),
            ("ButtonBorderBrush", "ControlBorder"),
            ("ButtonBorderBrushPointerOver", "ControlBorderHover"),
            ("ButtonBorderBrushPressed", "ControlBorder"),
            ("ButtonBorderBrushDisabled", "BorderSubtle"),
            ("ButtonForeground", "TextBright"),
            ("ButtonForegroundPointerOver", "TextStrong"),
            ("ButtonForegroundPressed", "TextStrong"),
            ("ButtonForegroundDisabled", "TextDisabled"),
            ("RepeatButtonBackground", "Control"),
            ("RepeatButtonBackgroundPointerOver", "ControlHover"),
            ("RepeatButtonBackgroundPressed", "ControlPressed"),
            ("RepeatButtonBackgroundDisabled", "ControlDisabled"),
            ("RepeatButtonBorderBrush", "ControlBorder"),
            ("RepeatButtonBorderBrushPointerOver", "ControlBorderHover"),
            ("RepeatButtonBorderBrushPressed", "ControlBorder"),
            ("RepeatButtonBorderBrushDisabled", "BorderSubtle"),
            ("RepeatButtonForeground", "TextBright"),
            ("RepeatButtonForegroundPointerOver", "TextStrong"),
            ("RepeatButtonForegroundPressed", "TextStrong"),
            ("RepeatButtonForegroundDisabled", "TextDisabled"),
            ("ToggleButtonBackground", "Control"),
            ("ToggleButtonBackgroundPointerOver", "ControlHover"),
            ("ToggleButtonBackgroundPressed", "ControlPressed"),
            ("ToggleButtonBackgroundDisabled", "ControlDisabled"),
            ("ToggleButtonBackgroundChecked", "AccentMuted"),
            ("ToggleButtonBackgroundCheckedPointerOver", "AccentMuted"),
            ("ToggleButtonBackgroundCheckedPressed", "AccentMuted"),
            ("ToggleButtonForegroundChecked", "TextStrong"),
            ("ToggleButtonForegroundCheckedPointerOver", "TextStrong"),
            ("ToggleButtonForegroundCheckedPressed", "TextStrong"),

            // Text boxes and number fields
            ("TextControlBackground", "Field"),
            ("TextControlBackgroundPointerOver", "Field"),
            ("TextControlBackgroundFocused", "Field"),
            ("TextControlBackgroundDisabled", "ControlDisabled"),
            ("TextControlBorderBrush", "ControlBorder"),
            ("TextControlBorderBrushPointerOver", "ControlBorderHover"),
            ("TextControlBorderBrushFocused", "Accent"),
            ("TextControlBorderBrushDisabled", "BorderSubtle"),
            ("TextControlForeground", "TextBright"),
            ("TextControlForegroundPointerOver", "TextBright"),
            ("TextControlForegroundFocused", "TextBright"),
            ("TextControlForegroundDisabled", "TextDisabled"),
            ("TextControlPlaceholderForeground", "TextMuted"),
            ("TextControlPlaceholderForegroundPointerOver", "TextMuted"),
            ("TextControlPlaceholderForegroundFocused", "TextMuted"),
            ("TextControlPlaceholderForegroundDisabled", "TextDisabled"),

            // Combo boxes and their lists
            ("ComboBoxBackground", "Control"),
            ("ComboBoxBackgroundPointerOver", "ControlHover"),
            ("ComboBoxBackgroundPressed", "ControlPressed"),
            ("ComboBoxBackgroundDisabled", "ControlDisabled"),
            ("ComboBoxBorderBrush", "ControlBorder"),
            ("ComboBoxBorderBrushPointerOver", "ControlBorderHover"),
            ("ComboBoxBorderBrushPressed", "ControlBorderHover"),
            ("ComboBoxBorderBrushDisabled", "BorderSubtle"),
            ("ComboBoxForeground", "TextBright"),
            ("ComboBoxForegroundDisabled", "TextDisabled"),
            ("ComboBoxPlaceHolderForeground", "TextMuted"),
            ("ComboBoxDropDownGlyphForeground", "TextMuted"),
            ("ComboBoxDropDownGlyphForegroundDisabled", "TextDisabled"),
            ("ComboBoxDropDownBackground", "Popup"),
            ("ComboBoxDropDownBorderBrush", "Border"),
            ("ComboBoxItemForeground", "Text"),
            ("ComboBoxItemForegroundPointerOver", "TextStrong"),
            ("ComboBoxItemForegroundPressed", "TextStrong"),
            ("ComboBoxItemForegroundSelected", "TextStrong"),
            ("ComboBoxItemForegroundSelectedPointerOver", "TextStrong"),
            ("ComboBoxItemForegroundSelectedPressed", "TextStrong"),
            ("ComboBoxItemForegroundDisabled", "TextDisabled"),
            ("ComboBoxItemBackgroundPointerOver", "ListHover"),
            ("ComboBoxItemBackgroundPressed", "Selection"),
            ("ComboBoxItemBackgroundSelected", "Selection"),
            ("ComboBoxItemBackgroundSelectedPointerOver", "SelectionHover"),
            ("ComboBoxItemBackgroundSelectedPressed", "SelectionHover"),

            // Check boxes: the frame of an unchecked box stays visible in light themes
            ("CheckBoxForegroundUnchecked", "Text"),
            ("CheckBoxForegroundUncheckedPointerOver", "TextStrong"),
            ("CheckBoxForegroundUncheckedPressed", "TextStrong"),
            ("CheckBoxForegroundUncheckedDisabled", "TextDisabled"),
            ("CheckBoxForegroundChecked", "Text"),
            ("CheckBoxForegroundCheckedPointerOver", "TextStrong"),
            ("CheckBoxForegroundCheckedPressed", "TextStrong"),
            ("CheckBoxForegroundCheckedDisabled", "TextDisabled"),
            ("CheckBoxCheckBackgroundFillUnchecked", "Field"),
            ("CheckBoxCheckBackgroundFillUncheckedPointerOver", "Field"),
            ("CheckBoxCheckBackgroundFillUncheckedPressed", "ControlPressed"),
            ("CheckBoxCheckBackgroundFillUncheckedDisabled", "ControlDisabled"),
            ("CheckBoxCheckBackgroundStrokeUnchecked", "ControlBorderHover"),
            ("CheckBoxCheckBackgroundStrokeUncheckedPointerOver", "TextMuted"),
            ("CheckBoxCheckBackgroundStrokeUncheckedPressed", "TextMuted"),
            ("CheckBoxCheckBackgroundStrokeUncheckedDisabled", "BorderSubtle"),
            ("CheckBoxCheckBackgroundFillChecked", "Accent"),
            ("CheckBoxCheckBackgroundFillCheckedPointerOver", "AccentHover"),
            ("CheckBoxCheckBackgroundFillCheckedPressed", "AccentPressed"),
            ("CheckBoxCheckBackgroundFillCheckedDisabled", "TextDisabled"),
            ("CheckBoxCheckGlyphForegroundChecked", "OnAccent"),
            ("CheckBoxCheckGlyphForegroundCheckedPointerOver", "OnAccent"),
            ("CheckBoxCheckGlyphForegroundCheckedPressed", "OnAccent"),
            ("CheckBoxCheckGlyphForegroundCheckedDisabled", "ControlDisabled"),

            // List rows: a quiet hover, the theme's selection color
            ("SystemControlHighlightListLowBrush", "ListHover"),
            ("SystemControlHighlightListMediumBrush", "Hover"),
            ("SystemControlHighlightListAccentLowBrush", "Selection"),
            ("SystemControlHighlightListAccentMediumBrush", "SelectionHover"),
            ("SystemControlHighlightListAccentHighBrush", "SelectionHover"),

            // Sliders, scroll bars and the keyboard focus frame
            ("SliderTrackFill", "Border"),
            ("SliderTrackFillPointerOver", "ControlBorderHover"),
            ("SliderTrackFillPressed", "ControlBorderHover"),
            ("SliderThumbBackground", "Accent"),
            ("SliderThumbBackgroundPointerOver", "AccentHover"),
            ("SliderThumbBackgroundPressed", "AccentPressed"),
            ("SliderTrackValueFill", "Accent"),
            ("SliderTrackValueFillPointerOver", "AccentHover"),
            ("SliderTrackValueFillPressed", "AccentPressed"),
            ("ScrollBarPanningThumbBackground", "ControlBorderHover"),
            ("ScrollBarThumbFillPointerOver", "TextMuted"),
            ("ScrollBarThumbFillPressed", "Text"),
            ("SystemControlFocusVisualPrimaryBrush", "Accent"),
            ("SystemControlFocusVisualSecondaryBrush", "Bg"),
        };

        /// <summary>The theme saved by the translator, for the standalone font editor.</summary>
        public static string ReadSaved()
        {
            try
            {
                string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "AGSTranslationEditor", "settings.json");
                using var json = JsonDocument.Parse(File.ReadAllText(path));
                return json.RootElement.TryGetProperty("Theme", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()! : Dark;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return Dark;
            }
        }

        /// <summary>Color between <paramref name="from"/> (0) and <paramref name="to"/> (1), as #RRGGBB.</summary>
        /// <summary>
        /// <paramref name="color"/>, moved towards <paramref name="text"/> in small steps until it has a contrast of
        /// at least 4.5:1 against <paramref name="background"/>.
        /// </summary>
        public static string Readable(string color, string background, string text)
        {
            for (double amount = 0; amount < 1; amount += 0.05)
            {
                string c = Mix(color, text, amount);
                if (Contrast(c, background) >= 4.5)
                    return c;
            }
            return Mix(color, text, 1);
        }

        /// <summary>The WCAG contrast ratio of two colors (1 to 21).</summary>
        public static double Contrast(string a, string b)
        {
            static double Luminance(string hex)
            {
                Color c = Color.Parse(hex);
                static double Channel(byte v)
                {
                    double x = v / 255.0;
                    return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
                }
                return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
            }
            double la = Luminance(a), lb = Luminance(b);
            return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
        }

        public static string Mix(string from, string to, double amount)
        {
            Color a = Color.Parse(from), b = Color.Parse(to);
            byte Lerp(byte x, byte y) => (byte)Math.Round(x + (y - x) * amount);
            return $"#{Lerp(a.R, b.R):X2}{Lerp(a.G, b.G):X2}{Lerp(a.B, b.B):X2}";
        }
    }
}
