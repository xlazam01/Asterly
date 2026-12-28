using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>Today at every allowed window size (#183, #184): the week strip, the Best cards and the keogram.</summary>
public sealed class TodayLayoutAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<(Views.MainWindow Window, MainViewModel Model)> OpenAsync()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new Views.MainWindow { DataContext = model, Width = 1440, Height = 900 };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static void Resize(Window window, double width, double height)
    {
        window.Width = width;
        window.Height = height;
        // The keogram is fitted after a layout pass, so let it settle.
        for (var i = 0; i < 4; i++)
            Dispatcher.UIThread.RunJobs();
    }

    private static T Named<T>(Visual root, string name) where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static Rect InWindow(Visual control, Visual window) =>
        new(control.TranslatePoint(default, window)!.Value, control.Bounds.Size);

    [AvaloniaTheory]
    [InlineData(1100, 680)]
    [InlineData(1280, 800)]
    [InlineData(1440, 900)]
    [InlineData(1600, 900)]
    [Trait("Requirement", "UI-003")]
    public async Task All_seven_nights_and_every_best_window_show_whole(double width, double height)
    {
        var (window, _) = await OpenAsync();
        Resize(window, width, height);

        // #183: seven equal columns across the stage, none cut at the right edge, and no word on a line of its own.
        var strip = Named<ItemsControl>(window, "WeekStrip");
        var cards = strip.GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(7, cards.Count);
        var stage = InWindow(Named<Control>(window, "StageArea"), window);
        Assert.All(cards, c => Assert.True(InWindow(c, window).Right <= stage.Right + 0.5, $"a night ends past the stage at {width}"));
        foreach (var text in cards.SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>()).Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
            Assert.True(text.Bounds.Height < text.FontSize * 3.5, $"'{text.Text}' wraps to three lines or more at {width}");
        if (strip.Classes.Contains("compact"))
            Assert.DoesNotContain(cards.SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>()), t => t.IsEffectivelyVisible && t.Text?.StartsWith("Seeing") == true);

        // #183: the usable window of a Best card is never cut.
        foreach (var shown in Named<ItemsControl>(window, "BestPicksList").GetVisualDescendants().OfType<TextBlock>().Where(t => t.Name == "BestWindow" && t.IsEffectivelyVisible))
        {
            shown.Measure(Size.Infinity);
            Assert.True(shown.Bounds.Width + 0.5 >= shown.DesiredSize.Width, $"'{shown.Text}' is cut at {width}");
        }
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_status_bar_keeps_the_forecast_credit_and_its_right_group_inside_the_smallest_window()
    {
        var (window, _) = await OpenAsync();
        Resize(window, 1100, 680);
        var bar = InWindow(Named<Border>(window, "StatusBar"), window);

        // #182: every item ends inside the window, and the credit the forecast services require keeps a readable part.
        foreach (var text in Named<Border>(window, "StatusBar").GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)))
            Assert.True(InWindow(text, window).Right <= bar.Right + 0.5, $"'{text.Text}' runs past the window");
        var credit = Named<TextBlock>(window, "AttributionText");
        if (credit.IsEffectivelyVisible)
            Assert.True(credit.Bounds.Width >= 100, $"the forecast credit is {credit.Bounds.Width:0} px");
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_night_bars_keep_a_readable_width_in_the_narrowest_right_panel()
    {
        var (window, _) = await OpenAsync();
        var tiles = Named<ItemsControl>(window, "TonightTiles");
        List<Controls.GaugeBar> Bars() => tiles.GetVisualDescendants().OfType<Controls.GaugeBar>().Where(g => g.IsEffectivelyVisible).ToList();

        // #185: at 1440 the bar sits in its row beside the label; at the smallest window it moves under it rather than shrinking to a stub.
        Assert.NotEmpty(Bars());
        Assert.All(Bars(), b => Assert.True(b.Bounds.Width >= 60, $"a bar is {b.Bounds.Width:0} px at 1440"));
        Resize(window, 1100, 680);
        Assert.All(Bars(), b => Assert.True(b.Bounds.Width >= 60, $"a bar is {b.Bounds.Width:0} px at 1100"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_dial_never_grows_while_the_window_narrows_and_the_week_stays_in_view()
    {
        var (window, _) = await OpenAsync();
        var dial = Named<Viewbox>(window, "KeogramBox");
        var scroller = Named<ScrollViewer>(window, "TodayScroller");

        // #184: a drag from wide to narrow changes the dial one way only, also across the breakpoint where the cards go below it.
        var previous = double.MaxValue;
        for (var width = 1700; width >= 1100; width -= 40)
        {
            Resize(window, width, 900);
            Assert.True(dial.Bounds.Width <= previous + 1, $"the dial grew to {dial.Bounds.Width} at {width} from {previous}");
            previous = dial.Bounds.Width;
        }

        // #184: with the cards beside the dial, the week strip is fully in view without scrolling the stage. Stacked (the smallest
        // windows) the dial, the cards and the readout do not all fit above it, so the stage scrolls there.
        foreach (var (width, height) in new[] { (1440.0, 900.0), (1920.0, 1080.0), (2560.0, 1400.0) })
        {
            Resize(window, width, height);
            var strip = InWindow(Named<ItemsControl>(window, "WeekStrip"), window);
            var view = InWindow(scroller, window);
            Assert.True(strip.Bottom <= view.Bottom + 0.5, $"the week strip ends at {strip.Bottom}, below the stage at {view.Bottom}, at {width}x{height}");
        }

        // #184: a maximised window gets at least the dial of a 1920 one.
        Resize(window, 1920, 1080);
        var at1920 = dial.Bounds.Width;
        Resize(window, 2560, 1400);
        Assert.True(dial.Bounds.Width >= at1920 - 1, $"the dial is {dial.Bounds.Width} at 2560, {at1920} at 1920");
    }
}
