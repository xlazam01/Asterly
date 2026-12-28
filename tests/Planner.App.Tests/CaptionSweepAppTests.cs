using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;
using Planner.Weather;

namespace Planner.App.Tests;

/// <summary>
/// Pick, Preflight and Export without captions, legends or repeated facts, at the full width (#261): the charts name their own lines,
/// each fact is said once, and wide windows use two columns.
/// </summary>
public sealed class CaptionSweepAppTests : IDisposable
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "template.asterly.json");
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class Fixed(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private static WeatherResult Clear()
    {
        var hours = Enumerable.Range(0, 30).Select(h =>
            new HourlyConditions(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h), 5, 5, 60, 2, 0, 5, -3)).ToList();
        return new WeatherResult(new ConditionsSnapshot(hours, TestData.Now.UtcDateTime.AddHours(-1)), null, MetNorwayClient.Attribution, false);
    }

    private MainViewModel Model()
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(new Fixed(Clear())), _data.Folder, _data.Catalogue, () => TestData.Now, Fixture)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            UseWeather = true,
        };
    }

    private static async Task<(Views.MainWindow Window, ListBox Rail)> OpenAsync(MainViewModel model, int width, int height)
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        window.Width = width;
        window.Height = height;
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, window.FindControl<ListBox>("StageRail")!);
    }

    private static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        Dispatcher.UIThread.RunJobs();
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Inlines is { Count: > 0 } inlines ? string.Concat(inlines.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text ?? "")
            .Where(t => t.Length > 0).ToList();

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Pick_shows_no_caption_legend_or_prompt_line()
    {
        var model = Model();
        model.IsProMode = true;
        var (window, rail) = await OpenAsync(model, 1440, 900);
        rail.Select("Pick");
        model.PickTab = "Situation";
        model.TimelinePanel.IsExpanded = true;
        model.ProPanel.IsExpanded = true;
        Settle(window);

        var texts = Texts(window);
        string[] gone =
        {
            "through the night:", "Thick line", "Ring: start", "Values at each whole hour", "Lower bar", "usable hours on each night of",
            "Projects, goal first", "Targets by Score", "Active projects with hours to do first",
        };
        foreach (var caption in gone)
            Assert.DoesNotContain(texts, t => t.Contains(caption));
        Assert.DoesNotContain(texts, t => t.StartsWith("Dark ") && t.Contains("Usable"));     // the Timeline caption

        model.PickTab = "Framing";
        Settle(window);
        texts = Texts(window);
        foreach (var caption in new[] { "of the short side; 100 %", "from the target size and the project", "Saved frame:", "Sensor " })
            Assert.DoesNotContain(texts, t => t.Contains(caption));

        model.PickTab = "Project";
        Settle(window);
        texts = Texts(window);
        foreach (var caption in new[] { "A new file in the projects folder", "Progress comes from the project file", "Only one project per target", "Choose a Rig to set" })
            Assert.DoesNotContain(texts, t => t.Contains(caption));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Situation_keeps_the_target_signal_and_shows_the_weather_as_a_chip()
    {
        var model = Model();
        var (window, rail) = await OpenAsync(model, 1440, 900);
        rail.Select("Pick");
        model.PickTab = "Situation";
        Settle(window);

        // #261: Weather and Seeing are the same for every target and live on Today; Pick keeps the Target signal.
        Assert.Equal("Target", model.PickTargetSignal!.Label);
        var signals = Named<Grid>(window, "PickTargetSignal");
        Assert.True(signals.IsEffectivelyVisible);
        var pane = Named<ScrollViewer>(window, "PickPane");
        Assert.DoesNotContain(pane.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible), t => t.Text is "Seeing" or "Weather");
        var chip = Named<Border>(window, "PickWeather");
        Assert.True(chip.IsEffectivelyVisible);
        Assert.Equal(("Night", SignalLevel.Green), (model.PickWeather!.Label, model.PickWeather.Level));

        // The Detail expander keeps only the segment and filter reason lines; Why, Framing and Project have their own homes.
        Assert.All(model.SelectedPickDetail, l => Assert.StartsWith("Segment ", l));
        Assert.Equal(model.SelectedPickDetail.Count > 0, Named<CollapsibleCard>(window, "DetailExpander").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task The_meridian_time_is_said_once_as_the_flip_line_on_the_chart()
    {
        var model = Model();
        model.IsProMode = true;
        var (window, rail) = await OpenAsync(model, 1440, 900);
        rail.Select("Pick");
        Settle(window);

        var flip = Assert.Single(model.SelectedTimeline!.Marks, m => m.Text.StartsWith("Flip "));
        Assert.DoesNotContain(model.SelectedProDetail, l => l.Contains(flip.Text[5..]));
        Assert.DoesNotContain(model.FrameDetailLines, l => l.Contains(flip.Text[5..]) && l.StartsWith("Meridian"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Export_draws_the_target_and_backup_lanes_and_says_the_file_once()
    {
        var model = Model();
        var (window, rail) = await OpenAsync(model, 1440, 900);
        rail.Select("Export");
        Settle(window);

        var lanes = Named<ExportLanesView>(window, "ExportLanes");
        Assert.True(lanes.IsEffectivelyVisible);
        Assert.Equal(new[] { "Target", "Backup" }, model.ExportLanes!.Lanes.Take(2).Select(l => l.Role));
        var texts = Texts(window);
        Assert.DoesNotContain(texts, t => t.StartsWith("Target: ") || t.StartsWith("Backup: ") || t.StartsWith("No project") || t.StartsWith("Project ("));
        Assert.DoesNotContain(texts, t => t.StartsWith("Filled: "));
        Assert.DoesNotContain(texts, t => t.StartsWith("Export the NINA sequence"));
        Assert.Single(texts, t => t.Contains(Path.GetFileName(model.ExportFilePath!)));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Preflight_heads_with_rig_ready_and_lists_each_check_as_a_mark_and_a_short_value()
    {
        var model = Model();
        model.IsProMode = true;
        var (window, rail) = await OpenAsync(model, 1440, 900);
        rail.Select("Preflight");
        Settle(window);

        var texts = Texts(window);
        Assert.Contains(model.SelectedPreflight!.RigText, texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("Preflight for "));
        Assert.DoesNotContain(texts, t => t.StartsWith("Flats budget"));
        Assert.DoesNotContain(texts, t => t.Contains("looked for"));
        var rows = Named<ItemsControl>(window, "PreflightRows");
        Assert.Empty(rows.GetVisualDescendants().OfType<SignalBar>());
        Assert.NotEmpty(rows.GetVisualDescendants().OfType<SignalMark>());
        foreach (var row in model.SelectedPreflight.Rows)
            Assert.Contains(row.Short, texts);
    }

    [AvaloniaTheory]
    [InlineData(1100, 680, false, false)]
    [InlineData(1440, 900, true, false)]
    [InlineData(2560, 1400, true, true)]
    [Trait("Requirement", "UI-002")]
    public async Task Wide_windows_use_two_columns_on_Preflight_Export_and_Situation(int width, int height, bool twoPanes, bool twoSituation)
    {
        var model = Model();
        model.IsProMode = true;
        var (window, rail) = await OpenAsync(model, width, height);

        rail.Select("Preflight");
        Settle(window);
        // #386, #388: the check tiles fill the width in two columns (one column in a narrow pane) instead of a split with an empty half.
        Assert.Equal(!twoPanes, Named<ItemsControl>(window, "PreflightRows").Classes.Contains("compact"));

        rail.Select("Export");
        Settle(window);
        Assert.Equal(!twoPanes, Named<AdaptiveSplit>(window, "ExportSplit").IsStacked);

        rail.Select("Pick");
        model.PickTab = "Situation";
        model.TimelinePanel.IsExpanded = true;
        Settle(window);
        var situation = Named<AdaptiveSplit>(window, "SituationSplit");
        Assert.Equal(!twoSituation, situation.IsStacked);
        if (twoSituation)
            Assert.True(Named<AltitudeChart>(window, "AltitudeChart").Bounds.Width > 400);
    }
}
