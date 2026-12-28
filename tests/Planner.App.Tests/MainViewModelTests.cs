using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Engine;
using Planner.Weather;

namespace Planner.App.Tests;

public sealed class MainViewModelTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class CountingWeather : IWeatherSource
    {
        public int Calls { get; private set; }

        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(new WeatherResult(null, "unused", MetNorwayClient.Attribution, false));
        }
    }

    private MainViewModel Create(IWeatherSource? weather = null, bool catalogue = true)
    {
        if (catalogue)
            _data.WriteCatalogue();
        return new MainViewModel(new PlanService(weather), _data.Folder, catalogue ? _data.Catalogue : null, () => TestData.Now);
    }

    // ---- the stage rail ------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void The_stage_rail_lists_the_five_stages_in_order_and_all_are_available()
    {
        var vm = Create();

        Assert.Equal(new[] { "Conditions", "Pick", "Frame", "Preflight", "Export", "Projects", "Weather", "Sky", "Site" }, vm.Stages.Select(s => s.Name));      // ADR 0006; the Week page went in #130
        Assert.All(vm.Stages, s => Assert.True(s.IsAvailable));
        Assert.Equal("Conditions", vm.SelectedStage.Name);
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void Choosing_a_stage_shows_its_content()
    {
        var vm = Create();
        Assert.True(vm.IsConditionsStage);
        Assert.False(vm.IsPickStage);

        vm.SelectedStage = vm.Stages[1];
        Assert.True(vm.IsPickStage);
        Assert.False(vm.IsConditionsStage);

        vm.SelectedStage = vm.Stages[4];
        Assert.True(vm.IsExportStage);
        Assert.False(vm.IsPlaceholderStage);
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void Changing_the_stage_tells_the_view_which_parts_to_show()
    {
        var vm = Create();
        var changed = new List<string?>();
        vm.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.SelectedStage = vm.Stages[1];

        Assert.Contains(nameof(MainViewModel.IsPickStage), changed);
        Assert.Contains(nameof(MainViewModel.IsConditionsStage), changed);
        Assert.Contains(nameof(MainViewModel.IsPlaceholderStage), changed);
    }

    // ---- the choices ---------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void Sites_and_rigs_come_from_the_data_folder_and_the_first_of_each_is_chosen()
    {
        var vm = Create();

        Assert.Equal(new[] { "home" }, vm.Sites);
        Assert.Equal("home", vm.SelectedSite);
        Assert.Equal(new[] { "(no rig)", "main" }, vm.RigChoices);
        Assert.Equal("main", vm.SelectedRig);
        Assert.Equal(new DateOnly(2026, 10, 21), DateOnly.FromDateTime(vm.SelectedDate!.Value.DateTime));   // tonight for the Site, shown from the start
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public async Task An_empty_data_folder_says_what_is_missing_instead_of_failing()
    {
        Directory.Delete(Path.Combine(_data.Folder, "sites"), recursive: true);
        var vm = Create();

        await vm.RefreshAsync();

        Assert.Empty(vm.Sites);
        Assert.Contains("No Site files", vm.ErrorMessage);
        Assert.Null(vm.Conditions);
        Assert.Null(vm.Picks);
    }

    // ---- planning ------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task Refresh_runs_the_shared_plan_and_fills_both_screens()
    {
        var vm = Create();
        vm.SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero);

        await vm.RefreshAsync();

        Assert.Null(vm.ErrorMessage);
        Assert.Equal("Night of Wed 21 Oct 2026 at home (Europe/Prague)", vm.Conditions!.Heading);
        Assert.Equal(new[] { "NGC0224", "NGC3031" }, vm.Picks!.Rows.Select(r => r.Id));
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);                 // the best pick is selected
        Assert.StartsWith("NGC0224", vm.PickTargetSignal!.Detail);        // the Why is the Target signal's (#261)
        Assert.False(vm.IsBusy);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task The_screens_equal_what_the_shared_service_and_screen_models_give_for_the_same_request()
    {
        var vm = Create();
        vm.SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero);
        await vm.RefreshAsync();

        var direct = await new PlanService().RunAsync(new PlanRequest(
            _data.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _data.Catalogue));

        Assert.Equal(PickScreen.From(direct).Rows.Select(r => (r.Id, r.Score, r.Hours)), vm.Picks!.Rows.Select(r => (r.Id, r.Score, r.Hours)));
        Assert.Equal(ConditionsScreen.From(direct).Lines, vm.Conditions!.Lines);
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    public async Task Without_a_chosen_date_the_night_is_tonight_by_the_clock()
    {
        var vm = new MainViewModel(new PlanService(), _data.Folder, _data.WriteCatalogue(), () => DateTimeOffset.Parse("2026-10-22T01:30:00Z"));

        await vm.RefreshAsync();

        Assert.StartsWith("Night of Wed 21 Oct 2026", vm.Conditions!.Heading);   // 03:30 local still belongs to the evening before
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task The_forecast_is_only_asked_for_once_it_is_ticked()
    {
        var weather = new CountingWeather();
        var vm = Create(weather);

        await vm.RefreshAsync();
        Assert.Equal(0, weather.Calls);

        vm.UseWeather = true;                       // ticking it plans again by itself
        await vm.RefreshCommand.WaitAsync();
        Assert.Equal(1, weather.Calls);
        Assert.Contains("MET Norway", vm.Conditions!.Attribution);
    }

    [Fact]
    [Trait("Requirement", "DATA-005")]
    public async Task A_data_problem_is_shown_as_a_message_and_the_old_screens_are_cleared()
    {
        var vm = Create();
        await vm.RefreshAsync();
        Assert.NotNull(vm.Picks);

        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), "{ \"schemaVersion\": 9 }");
        await vm.RefreshAsync();

        Assert.Contains("home.json", vm.ErrorMessage);
        Assert.Null(vm.Conditions);
        Assert.Null(vm.Picks);
        Assert.Empty(vm.SelectedPickDetail);
        Assert.False(vm.IsBusy);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task Choosing_no_rig_plans_without_framing()
    {
        var vm = Create();
        vm.SelectedRig = "(no rig)";
        vm.SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero);

        await vm.RefreshAsync();

        Assert.DoesNotContain(vm.SelectedPickDetail, line => line.StartsWith("Framing:"));
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task The_refresh_command_runs_the_same_refresh_and_cannot_run_twice_at_once()
    {
        var vm = Create();

        Assert.True(vm.RefreshCommand.CanExecute(null));
        vm.RefreshCommand.Execute(null);
        await vm.RefreshCommand.WaitAsync();

        Assert.NotNull(vm.Picks);
        Assert.True(vm.RefreshCommand.CanExecute(null));
    }
}

