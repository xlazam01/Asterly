using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Planner.App.Theme;

/// <summary>
/// The navy rail of the light and dark looks (docs/adr/0008): the sidebar is drawn in the dark theme on navy, beside the white or
/// deep navy work area, so choosing (left) and reading (right) are two places. Night mode does not use it.
/// </summary>
public static class RailPalette
{
    public static readonly ThemeVariant Variant = new("Rail", ThemeVariant.Dark);

    private static readonly Color Navy = Color.FromRgb(0x14, 0x21, 0x3D);
    private static readonly Color Hover = Color.FromRgb(0x1C, 0x2B, 0x4D);
    private static readonly Color Selected = Color.FromRgb(0x2A, 0x3D, 0x66);
    private static readonly Color SelectedHover = Color.FromRgb(0x31, 0x47, 0x7A);
    private static readonly Color Edge = Color.FromRgb(0x2C, 0x3B, 0x5C);

    /// <summary>Adds the rail theme to the application resources; anything it does not name comes from the dark theme.</summary>
    public static void Register(Application application)
    {
        var rail = new ResourceDictionary
        {
            ["AsterlySidebarBrush"] = new SolidColorBrush(Navy),
            ["AsterlyRuleBrush"] = new SolidColorBrush(Edge),
            ["ListBoxItemBackgroundPointerOver"] = new SolidColorBrush(Hover),
            ["ListBoxItemBackgroundSelected"] = new SolidColorBrush(Selected),
            ["ListBoxItemBackgroundSelectedPointerOver"] = new SolidColorBrush(SelectedHover),
            ["ListBoxItemBackgroundSelectedPressed"] = new SolidColorBrush(Hover),
            // The stage list sits straight on the navy, not on the dark theme's grey list panel.
            ["SystemControlBackgroundChromeMediumLowBrush"] = new SolidColorBrush(Navy),
            // Buttons (Tonight, the night arrows): a step lighter than the navy with a rule, not the dark theme's grey fill.
            ["ButtonBackground"] = new SolidColorBrush(Hover),
            ["ButtonBackgroundPointerOver"] = new SolidColorBrush(Selected),
            ["ButtonBackgroundPressed"] = new SolidColorBrush(SelectedHover),
            ["ButtonBackgroundDisabled"] = new SolidColorBrush(Navy),
            ["ButtonBorderBrush"] = new SolidColorBrush(Edge),
            ["ButtonBorderBrushPointerOver"] = new SolidColorBrush(Edge),
            ["ButtonBorderBrushPressed"] = new SolidColorBrush(Edge),
            ["ButtonBorderBrushDisabled"] = new SolidColorBrush(Edge),
        };
        application.Resources.ThemeDictionaries[Variant] = rail;
    }
}
