using System.Windows;
using System.Windows.Media;
using Veneer.Core.Identity;
using Veneer.Core.Themes;

namespace Veneer.App;

/// <summary>
/// Puts Veneer's identity colors and type on the Fluent resource keys of one window. Fluent controls look their brushes
/// up by key, nearest first, so a window's own resources win over the app-wide Fluent dictionary for everything inside
/// that window, and only there: theme-styled menus and surfaces keep the app-wide values.
/// </summary>
static class IdentityResources
{
    public static readonly FontFamily Font = new(new Uri("pack://application:,,,/"), "./Fonts/#Nunito");

    public static void Apply(ResourceDictionary target, IdentityColors c, bool opaque)
    {
        Set(target, "ApplicationBackgroundBrush", opaque ? c.TintOpaque : c.Tint);
        Set(target, "CardBackgroundFillColorDefaultBrush", c.Card);
        Set(target, "CardStrokeColorDefaultBrush", c.CardStroke);
        Set(target, "TextFillColorPrimaryBrush", c.TextPrimary);
        Set(target, "TextFillColorSecondaryBrush", c.TextPrimary with { A = 178 });
        Set(target, "TextFillColorTertiaryBrush", c.TextPrimary with { A = 140 });
        Set(target, "AccentFillColorDefaultBrush", c.Accent);
        Set(target, "AccentFillColorSecondaryBrush", c.AccentHover);
        Set(target, "AccentFillColorTertiaryBrush", c.AccentHover);
        Set(target, "TextOnAccentFillColorPrimaryBrush", c.OnAccent);
        Set(target, "SubtleFillColorSecondaryBrush", c.Subtle);
        // Fluent's control brushes take the Windows accent by StaticResource when its dictionary loads, so they do not
        // follow the keys above: give them the identity accent by name (keys from PresentationFramework.Fluent 10.0).
        foreach (string key in AccentKeys)
            Set(target, key, key.EndsWith("PointerOver") || key.EndsWith("Pressed") ? c.AccentHover : c.Accent);
        foreach (string key in OnAccentKeys)
            Set(target, key, c.OnAccent);
        target["ContentControlThemeFontFamily"] = Font;
    }

    static readonly string[] AccentKeys =
    [
        "CheckBoxCheckBackgroundFillChecked", "CheckBoxCheckBackgroundFillCheckedPointerOver", "CheckBoxCheckBackgroundFillCheckedPressed",
        "CheckBoxCheckBackgroundStrokeChecked", "CheckBoxCheckBackgroundStrokeCheckedPointerOver", "CheckBoxCheckBackgroundStrokeCheckedPressed",
        "CheckBoxCheckBackgroundFillIndeterminate", "CheckBoxCheckBackgroundFillIndeterminatePointerOver", "CheckBoxCheckBackgroundFillIndeterminatePressed",
        "RadioButtonOuterEllipseCheckedFill", "RadioButtonOuterEllipseCheckedStroke", "RadioButtonOuterEllipseCheckedStrokePointerOver",
        "RadioButtonCheckOuterEllipseCheckedFillPointerOver", "RadioButtonCheckOuterEllipseCheckedFillPressed",
        "SliderThumbBackground", "SliderThumbBackgroundPointerOver",
        "ToggleButtonBackgroundChecked", "ToggleButtonBackgroundCheckedPointerOver", "ToggleButtonBackgroundCheckedPressed",
        "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed",
        "ComboBoxItemPillFillBrush", "ListViewItemPillFillBrush",
    ];

    static readonly string[] OnAccentKeys =
    [
        "CheckBoxCheckGlyphForeground", "CheckBoxCheckGlyphForegroundPressed", "RadioButtonCheckGlyphFill",
        "ToggleButtonForegroundChecked", "ToggleButtonForegroundCheckedPressed",
        "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
    ];

    static void Set(ResourceDictionary target, string key, ThemeColor color)
    {
        var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
        brush.Freeze();
        target[key] = brush;
    }
}
