using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

public sealed class FramePreflightAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private const string CheckedRig = """
        { "schemaVersion": 1, "name": "checked",
          "scope": { "name": "Refractor", "focalLengthMm": 900 },
          "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
          "filters": [ { "name": "L-Pro", "kind": "broadband", "flatExposureSec": 1.5 } ],
          "flatsMethod": "panel",
          "checklist": [ "Cap off", "Dew heater on" ] }
        """;

    private MainViewModel Create(string? template = null)
    {
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "checked.json"), CheckedRig);
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, template)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "checked",
        };
    }

    private string WriteTemplate(string? text = null)
    {
        var path = Path.Combine(_data.Folder, "template.json");
        File.WriteAllText(path, text ?? File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "template.asterly.json")));
        return path;
    }

    // ---- the stages and the shared selection -----------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Frame_and_Preflight_show_the_same_ranked_list_with_one_shared_selection()
    {
        var vm = Create();
        await vm.RefreshAsync();

        vm.SelectedStage = vm.Stages[2];
        Assert.True(vm.IsFrameStage);
        Assert.True(vm.IsListStage);
        Assert.Contains("Field of view: 89.8 x 60.0 arcmin (1.50 x 1.00 degrees, Rig checked)", vm.SelectedFrameDetail);

        vm.SelectedPick = vm.Picks!.Rows[1];
        vm.SelectedStage = vm.Stages[3];

        Assert.True(vm.IsPreflightStage);
        Assert.Equal("NGC3031", vm.SelectedPick!.Id);
        Assert.StartsWith("Flats plan for NGC3031", vm.SelectedPreflight!.Flats[0]);
        Assert.False(vm.IsPlaceholderStage);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_is_not_ready_when_the_template_is_not_there_and_ready_with_the_simple_one_or_the_one_given_at_startup()
    {
        var simple = Create();
        await simple.RefreshAsync();
        Assert.EndsWith(": rig ready", simple.SelectedPreflight!.Heading);
        Assert.Contains(simple.SelectedPreflight.Checks, c => c.Contains("Asterly's simple template"));

        var without = Create(Path.Combine(_data.Folder, "gone.json"));
        await without.RefreshAsync();
        Assert.EndsWith(": rig not ready", without.SelectedPreflight!.Heading);

        var withTemplate = Create(WriteTemplate());
        await withTemplate.RefreshAsync();
        Assert.True(withTemplate.SelectedPreflight!.Heading.EndsWith(": rig ready"), string.Join(" | ", withTemplate.SelectedPreflight.Checks));
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task A_plan_says_when_it_was_made_beside_the_headline()
    {
        // #123: the time and the forecast's age sit on Today, not only in the status bar.
        var vm = Create();

        await vm.RefreshAsync();

        Assert.StartsWith("Planned at ", vm.PlanStamp);
        Assert.EndsWith("; no forecast", vm.PlanStamp);                 // this test plans without a forecast
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_fails_the_template_that_export_would_refuse()
    {
        // #114: readable JSON is not enough; Preflight asks the export, so it never says ready when Export says it cannot export.
        var vm = Create(WriteTemplate("{ \"Name\": \"template\" }"));
        await vm.RefreshAsync();

        Assert.EndsWith(": rig not ready", vm.SelectedPreflight!.Heading);
        var row = vm.SelectedPreflight.Rows.Single(r => r.Title == "NINA template");
        Assert.StartsWith("The template cannot build this sequence:", row.Detail);
        Assert.Equal(Planner.Engine.SignalLevel.Red, row.Signal.Level);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task Preflight_still_shows_the_checks_when_nothing_can_be_imaged()
    {
        var vm = Create();
        vm.SelectedDate = new DateTimeOffset(2026, 6, 21, 0, 0, 0, TimeSpan.Zero);   // midsummer: no astronomical night in Prague
        await vm.RefreshAsync();

        Assert.Null(vm.SelectedPick);
        Assert.NotEmpty(vm.SelectedPreflight!.Checks);
        Assert.Empty(vm.SelectedPreflight.Flats);
    }

    // ---- what is drawn ---------------------------------------------------------------------------------------------

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!).ToList();

    private static async Task<(Views.MainWindow Window, MainViewModel Model, ListBox Rail)> OpenAsync(MainViewModel model)
    {
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, model, window.FindControl<ListBox>("StageRail")!);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task The_Frame_stage_shows_the_ranked_list_and_the_framing_detail()
    {
        var (window, vm, rail) = await OpenAsync(Create());

        rail.Select("Frame");
        Dispatcher.UIThread.RunJobs();

        var texts = Texts(window);
        Assert.DoesNotContain(texts, t => t.StartsWith("Field of view: "));      // #286: the picture's sensor label says it
        Assert.Contains(vm.SelectedFrameDetail, t => t == "Field of view: 89.8 x 60.0 arcmin (1.50 x 1.00 degrees, Rig checked)");
        Assert.DoesNotContain(texts, t => t.StartsWith("Framing: fills 297%"));     // #260: the Fit and Fill cards say it
        Assert.Contains(vm.SelectedFrameDetail, t => t.StartsWith("Framing: fills 297%"));
        Assert.DoesNotContain(texts, t => t.StartsWith("Meridian: crosses"));    // #261: the flip line on the Situation chart says it
        Assert.Contains(vm.SelectedFrameDetail, t => t.StartsWith("Meridian: crosses"));
        Assert.Contains(texts, t => t.Contains("NGC0224"));                       // the same ranked list
        Assert.DoesNotContain(texts, t => t.StartsWith("Why: "));                 // the Pick detail is not shown here
    }

    [AvaloniaFact]
    [Trait("Requirement", "PREF-001")]
    public async Task The_Preflight_stage_shows_checks_and_flats_and_no_checklist()
    {
        var basic = Create(Path.Combine(_data.Folder, "gone.json"));
        basic.IsProMode = false;
        var (window, model, rail) = await OpenAsync(basic);

        rail.Select("Preflight");
        Dispatcher.UIThread.RunJobs();

        var texts = Texts(window);
        Assert.Contains("Rig not ready", texts);                            // #261: target, night and Site are the top bar's
        Assert.Contains("Rig", texts);
        Assert.Contains("NINA template", texts);
        Assert.Contains("not found", texts);                                // the failed template check, as a short value
        Assert.Contains("checked", texts);                                  // the rig check
        Assert.DoesNotContain(texts, t => t.StartsWith("Flats plan for NGC0224"));   // #284: the Flats plan check says the count once
        // #388: the sets and warnings sit behind the Flats plan tile's "i"; opening it shows them, one line each.
        var flats = window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>()
            .Single(b => b.Name == "DetailToggle" && b.IsEffectivelyVisible && b.DataContext is Planner.Core.PreflightRow { Title: "Flats plan" });
        flats.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(Texts(window), t => t.Contains("camera angle"));

        model.IsProMode = true;
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Flats budget"));   // #261: a caption, gone in Pro too

        Assert.DoesNotContain(Texts(window), t => t.Contains("hecklist"));
        Assert.Empty(window.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible && c.Content as string == "1  Cap off"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task Frame_and_Preflight_draw_only_red_on_black_at_night_and_are_saved_as_screenshots()
    {
        var model = Create();
        var (window, _, rail) = await OpenAsync(model);
        model.IsNightMode = true;
        Dispatcher.UIThread.RunJobs();

        foreach (var (stage, name) in new[] { ("Frame", "night-frame"), ("Preflight", "night-preflight") })
        {
            rail.Select(stage);
            Dispatcher.UIThread.RunJobs();
            var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
            var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, name + ".png");
            frame.Save(path);
            NightModeTests.AssertOnlyRedAndBlack(path);
        }
    }
}
