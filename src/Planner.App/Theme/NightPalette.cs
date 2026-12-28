using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Media;

namespace Planner.App.Theme;

/// <summary>
/// Night mode: red on black only, in three brightness steps, so that nothing depends on hue and nothing is blue or
/// green. The Fluent system colours are all mapped onto this palette so no control keeps its default accent.
/// </summary>
public static class NightPalette
{
    public static readonly ThemeVariant Variant = new("Night", ThemeVariant.Dark);

    /// <summary>The least share of the normal text brightness any text is drawn with at night (#90).</summary>
    public const double SecondaryTextFloor = 0.85;

    /// <summary>The share of the body text brightness secondary text is drawn with at night (AsterlySecondaryOpacity).</summary>
    public const double SecondaryOpacity = 0.92;

    private static readonly Color Black = Color.FromRgb(0x0A, 0x00, 0x00);
    private static readonly Color Raised = Color.FromRgb(0x24, 0x04, 0x04);
    private static readonly Color Selected = Color.FromRgb(0x4A, 0x0A, 0x0A);
    // #181: under a bar's fill, a step darker than the dimmest fill (Edge) and a step lighter than a card (Raised).
    private static readonly Color Track = Color.FromRgb(0x3A, 0x08, 0x08);
    private static readonly Color Edge = Color.FromRgb(0x6A, 0x14, 0x14);
    private static readonly Color Dim = Color.FromRgb(0xA0, 0x24, 0x24);
    private static readonly Color Text = Color.FromRgb(0xD8, 0x38, 0x38);
    private static readonly Color Emphasis = Color.FromRgb(0xFF, 0x50, 0x50);

    /// <summary>Every colour the night theme uses, by resource name.</summary>
    public static IReadOnlyDictionary<string, Color> Colors { get; } = new Dictionary<string, Color>
    {
        ["NightBackground"] = Black,
        ["NightRaised"] = Raised,
        ["NightSelected"] = Selected,
        ["NightTrack"] = Track,
        ["NightEdge"] = Edge,
        ["NightTextDim"] = Dim,
        ["NightText"] = Text,
        ["NightTextEmphasis"] = Emphasis,
    };

    /// <summary>
    /// Maps any colour onto red by its brightness (alpha is kept), so a control that keeps its own Fluent resource
    /// still ends up red or black, never blue, green or grey.
    /// </summary>
    public static Color ToRed(Color color)
    {
        var brightness = (0.2126 * color.R + 0.7152 * color.G + 0.0722 * color.B) / 255.0;
        var red = (byte)Math.Round(Black.R + brightness * (Text.R - Black.R));
        return Color.FromArgb(color.A, red, 0, 0);
    }

    /// <summary>Adds the night theme to the application resources.</summary>
    public static void Register(Application application)
    {
        var night = new ResourceDictionary();

        // Every colour and plain brush the Fluent theme defines for Dark, remapped, so no control keeps its accent.
        foreach (var (key, value) in FluentDarkResources(application))
        {
            switch (value)
            {
                case Color color:
                    night[key] = ToRed(color);
                    break;
                case ISolidColorBrush brush:
                    night[key] = new SolidColorBrush(ToRed(brush.Color), brush.Opacity);
                    break;
            }
        }

        foreach (var (name, color) in Colors)
        {
            night[name] = color;
            night[name + "Brush"] = new SolidColorBrush(color);
        }

        // Accent and selection: bright text on a dark red band, so selection is not a hue.
        night["SystemAccentColor"] = Emphasis;
        night["ListBoxItemBackgroundSelected"] = new SolidColorBrush(Selected);
        night["ListBoxItemBackgroundSelectedPointerOver"] = new SolidColorBrush(Selected);
        night["ListBoxItemBackgroundSelectedPressed"] = new SolidColorBrush(Selected);

        // Controls on solid dark fills (#128): Fluent's fills are translucent white, which the red mapping turned into a red tint under
        // dim red text. Buttons, list rows, tab strips and text boxes get a solid dark fill and the text step, the brightest when chosen.
        SolidColorBrush Solid(Color color) => new(color);
        // Text colours are pure red: green and blue in a text colour come out as coloured fringes where text is drawn sub-pixel.
        Color Pure(Color color) => Color.FromRgb(color.R, 0, 0);
        foreach (var state in new[] { "", "PointerOver", "Pressed", "Disabled" })
        {
            night[$"ButtonBackground{state}"] = Solid(state switch { "PointerOver" => Selected, "Pressed" => Edge, _ => Raised });
            night[$"ButtonForeground{state}"] = Solid(Pure(state switch { "PointerOver" or "Pressed" => Emphasis, "Disabled" => Dim, _ => Text }));
            night[$"ButtonBorderBrush{state}"] = Solid(state == "Disabled" ? Raised : Edge);
            night[$"TextControlBackground{(state == "Pressed" ? "Focused" : state)}"] = Solid(state == "PointerOver" ? Selected : Raised);
            night[$"TextControlForeground{(state == "Pressed" ? "Focused" : state)}"] = Solid(Pure(state == "Disabled" ? Dim : Emphasis));
        }
        // Body text takes the brightest step at night (#128): red on black carries brightness in one channel only, and the thin strokes of
        // small Medium text never reached the text step, so 12 and 13 px labels read at under half of it.
        // Pure red, like every mapped colour: a text colour with green and blue in it gives coloured fringes at the glyph edges.
        var bodyText = Color.FromRgb(0xFF, 0, 0);
        night["TextFillColorPrimaryBrush"] = Solid(bodyText);
        night["TextFillColorSecondaryBrush"] = Solid(ToRed(Avalonia.Media.Colors.White));
        night["SystemControlForegroundBaseHighBrush"] = Solid(bodyText);
        night["SystemControlForegroundBaseMediumHighBrush"] = Solid(ToRed(Avalonia.Media.Colors.White));
        night["AsterlySelectedTextBrush"] = Solid(bodyText);
        night["ListBoxItemForeground"] = Solid(Pure(Text));
        night["ListBoxItemForegroundPointerOver"] = Solid(Pure(Emphasis));
        night["ListBoxItemForegroundSelected"] = Solid(Pure(Emphasis));
        night["ListBoxItemForegroundSelectedPointerOver"] = Solid(Pure(Emphasis));
        night["ListBoxItemBackgroundPointerOver"] = Solid(Raised);
        night["CheckBoxForegroundUnchecked"] = Solid(Pure(Text));
        night["CheckBoxForegroundChecked"] = Solid(Pure(Text));
        night["ComboBoxForeground"] = Solid(Pure(Text));
        night["ComboBoxBackground"] = Solid(Raised);
        night["DatePickerButtonForeground"] = Solid(Pure(Emphasis));
        night["DatePickerButtonBackground"] = Solid(Raised);

        // The app's own status colours, so the same views serve both themes.
        night["AsterlyWarningBrush"] = new SolidColorBrush(Emphasis);
        night["AsterlyErrorBrush"] = new SolidColorBrush(Emphasis);
        night["AsterlyRuleBrush"] = new SolidColorBrush(Edge);
        night["AsterlyDimBrush"] = new SolidColorBrush(Dim);

        // Drawings differ by brightness, place and line pattern, not by hue.
        night["AsterlyUsableBrush"] = new SolidColorBrush(Text);
        night["AsterlyBlockedBrush"] = new SolidColorBrush(Dim);
        night["AsterlyLineBrush"] = new SolidColorBrush(Emphasis);
        night["AsterlyWeekEdgeBrush"] = new SolidColorBrush(Emphasis);
        night["AsterlyGaugeBrush"] = new SolidColorBrush(Dim);
        night["AsterlyShadeBrush"] = new SolidColorBrush(Color.FromRgb(0, 0, 0));
        night["AsterlyWindowBrush"] = new SolidColorBrush(Black);
        night["AsterlyMoonBrush"] = new SolidColorBrush(Emphasis);
        night["AsterlyTickBrush"] = new SolidColorBrush(Emphasis);
        night["AsterlyTickShadowBrush"] = new SolidColorBrush(Color.FromRgb(0, 0, 0));
        night["AsterlyHorizonBrush"] = new SolidColorBrush(Edge);
        night["AsterlyTerrainBrush"] = new SolidColorBrush(Track);
        night["AsterlyTwilightBrush"] = new SolidColorBrush(Edge);
        night["AsterlySidebarBrush"] = new SolidColorBrush(Raised);
        night["AsterlyCardBrush"] = new SolidColorBrush(Color.FromArgb(0xB0, Raised.R, Raised.G, Raised.B));

        // Signals at night: no hue, only brightness (docs/adr/0005). Good is the brightest, bad the dimmest; the mark and the filled length say the rest.
        night["AsterlySignalGoodBrush"] = new SolidColorBrush(Emphasis);
        night["AsterlySignalMidBrush"] = new SolidColorBrush(Dim);
        night["AsterlySignalBadBrush"] = new SolidColorBrush(Edge);
        night["AsterlySignalNoneBrush"] = new SolidColorBrush(Edge);
        night["AsterlyGridBrush"] = new SolidColorBrush(Edge);
        night["AsterlyTrackBrush"] = new SolidColorBrush(Track);

        // Secondary text is dimmed less than by day: red on black loses contrast fast, and a 0.65 or 0.8 step made captions and labels
        // close to invisible (#90). No text falls below SecondaryTextFloor of the normal text brightness.
        night["AsterlySecondaryOpacity"] = SecondaryOpacity;
        night["AsterlySecondaryStrongOpacity"] = 0.95;

        // #442: a link is drawn at the secondary-text step (body text at SecondaryOpacity), brightest when pointed at. Fluent's link
        // colour comes from the system accent, which the red mapping left close to black.
        var link = Solid(Color.FromRgb((byte)Math.Round(bodyText.R * SecondaryOpacity), 0, 0));
        foreach (var visited in new[] { "", "Visited" })
        {
            night[$"HyperlinkButtonForeground{visited}"] = link;
            night[$"HyperlinkButtonForeground{visited}PointerOver"] = Solid(bodyText);
            night[$"HyperlinkButtonForeground{visited}Pressed"] = Solid(bodyText);
        }
        night["HyperlinkButtonForegroundDisabled"] = Solid(Pure(Dim));
        night["AsterlyFaintOpacity"] = SecondaryTextFloor;

        application.Resources.ThemeDictionaries[Variant] = night;
    }

    private static IEnumerable<KeyValuePair<string, object>> FluentDarkResources(Application application)
    {
        var found = new Dictionary<string, object>();
        foreach (var style in application.Styles)
            Walk(style, found);
        return found;
    }

    private static void Walk(object? source, Dictionary<string, object> found)
    {
        switch (source)
        {
            case ResourceInclude include:
                Walk(include.Loaded, found);
                break;
            case ResourceDictionary dictionary:
                // Values are read through the resource lookup: the raw entries can be deferred and not yet built.
                foreach (var key in dictionary.Keys.ToList())
                    if (key is string name && dictionary.TryGetResource(name, ThemeVariant.Dark, out var value) && value is not null)
                        found[name] = value;
                foreach (var merged in dictionary.MergedDictionaries)
                    Walk(merged, found);
                if (dictionary.ThemeDictionaries.TryGetValue(ThemeVariant.Dark, out var dark))
                    Walk(dark, found);
                break;
            case Styles styles:
                Walk(styles.Resources, found);
                foreach (var child in styles)
                    Walk(child, found);
                break;
            case StyleInclude include:
                Walk(include.Loaded, found);
                break;
        }
    }
}
/// <summary>The glyph in front of the selected row, so selection is not shown by colour alone.</summary>
public static class SelectionMarker
{
    public const string Text = "›";
}


