using Avalonia.Media;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Theme;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

public sealed class NightModeTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private MainViewModel Create()
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
    }

    // ---- the palette -----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-004")]
    public void Every_night_colour_is_red_or_black_with_no_blue_or_green()
    {
        Assert.NotEmpty(NightPalette.Colors);

        foreach (var (name, color) in NightPalette.Colors)
        {
            Assert.True(color.G <= color.R * 0.45 && color.B <= color.R * 0.45, $"{name} {color} is not red");
            Assert.True(color.R > 0 || (color.G == 0 && color.B == 0), $"{name} is not red or black");
        }
    }

    [Fact]
    [Trait("Requirement", "UI-004")]
    public void The_text_steps_differ_in_brightness_so_meaning_does_not_rest_on_hue()
    {
        var dim = NightPalette.Colors["NightTextDim"].R;
        var normal = NightPalette.Colors["NightText"].R;
        var emphasis = NightPalette.Colors["NightTextEmphasis"].R;

        Assert.True(dim < normal && normal < emphasis);
        Assert.True(NightPalette.Colors["NightBackground"].R < dim / 4);
    }

    [Fact]
    [Trait("Requirement", "UI-004")]
    public void A_bar_track_is_a_step_darker_than_the_dimmest_fill_so_a_full_bar_never_reads_as_empty()
    {
        // #181: the track and the bad fill were the same red, so "Cloud 100 %" looked like an empty bar at night.
        var track = NightPalette.Colors["NightTrack"].R;
        Assert.True(track + 0x28 <= NightPalette.Colors["NightEdge"].R, "the track is too close to the dimmest fill");
        Assert.True(track >= NightPalette.Colors["NightRaised"].R + 0x10, "the track does not show on a card");
    }

    // ---- the setting -----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-004")]
    public void Night_mode_is_off_until_chosen_and_the_choice_is_remembered_in_the_data_folder()
    {
        var first = Create();
        Assert.False(first.IsNightMode);
        Assert.Equal(ThemeVariant.Dark, first.ThemeVariant);

        first.IsNightMode = true;

        Assert.Equal(NightPalette.Variant, first.ThemeVariant);
        Assert.True(Create().IsNightMode);

        first.IsNightMode = false;
        Assert.False(Create().IsNightMode);
    }

    [Fact]
    [Trait("Requirement", "UI-004")]
    public void An_unreadable_settings_file_means_night_mode_off()
    {
        File.WriteAllText(Path.Combine(_data.Folder, AppSettings.FileName), "{ not json");

        Assert.False(Create().IsNightMode);
    }

    [Fact]
    [Trait("Requirement", "UI-004")]
    public void Saving_the_choice_keeps_other_fields_of_the_settings_file()
    {
        File.WriteAllText(Path.Combine(_data.Folder, AppSettings.FileName), "{ \"nightMode\": false, \"note\": \"mine\" }");

        Create().IsNightMode = true;

        var text = File.ReadAllText(Path.Combine(_data.Folder, AppSettings.FileName));
        Assert.Contains("\"note\"", text);
        Assert.Contains("\"mine\"", text);
        Assert.Contains("true", text);
    }

    // ---- what is drawn ---------------------------------------------------------------------------------------------

    private static async Task<Views.MainWindow> OpenNightAsync(MainViewModel model)
    {
        model.IsNightMode = true;
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return window;
    }

    private static string SaveFrame(Views.MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        frame.Save(path);
        return path;
    }

    internal static void AssertOnlyRedAndBlack(string path)
    {
        using var bitmap = new Bitmap(path);
        var pixels = new byte[bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new Avalonia.PixelRect(bitmap.PixelSize), handle.AddrOfPinnedObject(), pixels.Length, bitmap.PixelSize.Width * 4);
        }
        finally
        {
            handle.Free();
        }

        // BGRA or RGBA, the red and blue bytes swap but green stays at offset 1; check both outer bytes against it.
        for (var i = 0; i < pixels.Length; i += 4)
        {
            var green = pixels[i + 1];
            var outer = Math.Max(pixels[i], pixels[i + 2]);
            var other = Math.Min(pixels[i], pixels[i + 2]);
            Assert.True(green <= outer && other <= outer, $"pixel {i / 4} in {path} is not red: {pixels[i]},{green},{pixels[i + 2]}");
            Assert.True(green <= 2 + outer * 0.5 && other <= 2 + outer * 0.5, $"pixel {i / 4} in {path} has green or blue: {pixels[i]},{green},{pixels[i + 2]}");
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public void Night_body_text_is_heavier_and_the_brightest_pure_red()
    {
        // #128: thin Medium strokes in red on black read at under half the text step; at night the body weight is SemiBold, body
        // and selected text are full red, and no text colour carries green or blue (they fringe where text is drawn sub-pixel).
        var model = Create();
        Assert.Equal(Avalonia.Media.FontWeight.Normal, model.BodyFontWeight);
        model.IsNightMode = true;
        Assert.Equal(Avalonia.Media.FontWeight.SemiBold, model.BodyFontWeight);

        var night = Application.Current!.Resources.ThemeDictionaries[Theme.NightPalette.Variant];
        foreach (var key in new[] { "TextFillColorPrimaryBrush", "AsterlySelectedTextBrush", "ButtonForeground", "ListBoxItemForeground", "CheckBoxForegroundChecked" })
        {
            Assert.True(night.TryGetResource(key, null, out var value), key);
            var color = ((ISolidColorBrush)value!).Color;
            Assert.True(color.G == 0 && color.B == 0, $"{key} is {color}");
        }
        night.TryGetResource("TextFillColorPrimaryBrush", null, out var primary);
        Assert.Equal(0xFF, ((ISolidColorBrush)primary!).Color.R);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public void Night_links_are_drawn_at_the_secondary_text_step()
    {
        // #442: the Fluent link colour came from the system accent and stayed near black; a link reads like other secondary text.
        var night = Application.Current!.Resources.ThemeDictionaries[Theme.NightPalette.Variant];
        foreach (var key in new[] { "HyperlinkButtonForeground", "HyperlinkButtonForegroundVisited" })
        {
            Assert.True(night.TryGetResource(key, null, out var value), key);
            var color = ((ISolidColorBrush)value!).Color;
            Assert.Equal(Color.FromRgb((byte)Math.Round(0xFF * Theme.NightPalette.SecondaryOpacity), 0, 0), color);
        }
        night.TryGetResource("AsterlySecondaryOpacity", null, out var opacity);
        Assert.Equal(Theme.NightPalette.SecondaryOpacity, (double)opacity!);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task Night_screens_draw_only_red_on_black()
    {
        var model = Create();
        var window = await OpenNightAsync(model);
        var rail = window.FindControl<ListBox>("StageRail")!;

        AssertOnlyRedAndBlack(SaveFrame(window, "night-conditions"));
        rail.Select("Pick");
        AssertOnlyRedAndBlack(SaveFrame(window, "night-pick"));
        rail.Select("Export");
        AssertOnlyRedAndBlack(SaveFrame(window, "night-placeholder"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task Status_is_written_as_words_and_the_selected_row_has_a_marker()
    {
        var model = Create();
        var window = await OpenNightAsync(model);
        var texts = () => window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToList();

        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), "{ \"schemaVersion\": 9 }");
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(texts(), t => t.StartsWith("Error: ") && t.Contains("home.json"));

        // One marker for the selected stage in the rail; the Pick screen adds one for the selected row.
        Assert.Single(texts(), t => t == SelectionMarker.Text);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_selected_pick_row_is_marked_as_well_as_the_selected_stage()
    {
        var model = Create();
        var window = await OpenNightAsync(model);

        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        var markers = window.GetVisualDescendants().OfType<TextBlock>()
            .Count(t => t.IsEffectivelyVisible && t.Text == SelectionMarker.Text);
        Assert.Equal(2, markers);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task The_toggle_in_the_top_bar_switches_the_window_theme()
    {
        var model = Create();
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Assert.Equal(ThemeVariant.Dark, window.ActualThemeVariant);

        window.FindControl<CheckBox>("NightChoice")!.IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(model.IsNightMode);
        Assert.Equal(NightPalette.Variant, window.ActualThemeVariant);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task At_night_no_text_names_a_colour_the_palette_does_not_show()
    {
        var model = Create();
        var window = await OpenNightAsync(model);
        var rail = window.FindControl<ListBox>("StageRail")!;

        // #90: legends said "green usable, yellow up but not usable" on a screen with no green or yellow.
        var texts = new List<string>();
        foreach (var stage in new[] { "Conditions", "Pick", "Preflight", "Export" })
        {
            rail.Select(stage);
            Dispatcher.UIThread.RunJobs();
            texts.AddRange(window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.Text is not null).Select(t => t.Text!));
        }

        var all = string.Join("\n", texts).ToLowerInvariant();
        foreach (var colour in new[] { "green", "yellow", "amber", "blue" })
            Assert.DoesNotContain(colour, all);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task At_night_secondary_text_is_dimmed_less_than_by_day_and_never_below_the_floor()
    {
        var model = Create();
        var window = await OpenNightAsync(model);
        var rail = window.FindControl<ListBox>("StageRail")!;

        // #90: card labels, captions and "Recent targets" were close to invisible at 0.65 to 0.8 of dim red.
        foreach (var stage in new[] { "Conditions", "Pick", "Weather", "Sky" })
        {
            rail.Select(stage);
            Dispatcher.UIThread.RunJobs();
            Assert.All(window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)),
                t => Assert.True(t.Opacity >= NightPalette.SecondaryTextFloor, $"'{t.Text}' is drawn at {t.Opacity} on {stage}"));
        }

        model.IsNightMode = false;
        Dispatcher.UIThread.RunJobs();
        var heading = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == model.SidebarHeading);
        Assert.Equal(0.8, heading.Opacity, 6);                               // the day look is unchanged
    }
}