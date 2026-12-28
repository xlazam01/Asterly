using Planner.Core;
using Planner.Data;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class PlanServiceTests : IDisposable
{
    private static readonly DateTimeOffset Now = TestData.Now;

    private readonly TestData _fixture = new();

    private string _data => _fixture.Folder;

    public void Dispose() => _fixture.Dispose();

    private string WriteCatalogue() => _fixture.WriteCatalogue();

    private sealed class FakeWeather : IWeatherSource
    {
        public int Calls { get; private set; }
        public WeatherResult Result { get; init; } = new(null, "unused", MetNorwayClient.Attribution, false);

        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Result);
        }
    }

    private PlanRequest Request(DateOnly? date = null, string? rig = null, bool weather = false, string? catalogue = null) =>
        new(_data, "home", Now, date ?? new DateOnly(2026, 10, 21), rig, catalogue ?? WriteCatalogue(), weather);

    private sealed class Breaking(Func<Exception> error) : IWeatherSource, ISeeingSource, IModelsSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => throw error();

        Task<SeeingResult> ISeeingSource.GetAsync(Site site, CancellationToken cancellationToken) => throw error();

        Task<ModelsResult> IModelsSource.GetAsync(Site site, CancellationToken cancellationToken) => throw error();
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Sources_that_break_in_a_way_nobody_foresaw_are_not_available_and_the_night_is_planned()
    {
        var source = new Breaking(() => new InvalidOperationException("odd"));
        var result = await new PlanService(source, null, source, source).RunAsync(Request(weather: true) with { UseSeeing = true, UseModels = true });

        Assert.NotEmpty(result.Plan.Picks);
        Assert.Null(result.Forecast!.Snapshot);
        Assert.Null(result.Seeing!.Snapshot);
        Assert.Null(result.Models!.Snapshot);
        Assert.All(new[] { result.Forecast.Problem, result.Seeing.Problem, result.Models.Problem },
            p => Assert.Equal("unexpected error, InvalidOperationException", p));
    }

    [Fact]
    public async Task A_cancelled_plan_stays_cancelled()
    {
        using var cancel = new CancellationTokenSource();
        var source = new Breaking(() =>
        {
            cancel.Cancel();
            return new OperationCanceledException();
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PlanService(source).RunAsync(Request(weather: true), cancel.Token));
    }

    // ---- one call plans the Night --------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task One_call_loads_the_data_and_plans_the_night_for_the_site()
    {
        var result = await new PlanService().RunAsync(Request());

        Assert.Equal("home", result.Site.Name);
        // Astropy golden data, prague 2026-10-21: nautical dusk 17:09:50Z, astronomical dusk 17:47:13Z (#243).
        Assert.InRange((result.Plan.Night.DuskUtc!.Value - new DateTime(2026, 10, 21, 17, 9, 50, DateTimeKind.Utc)).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
        Assert.InRange((result.Plan.Night.AstronomicalDuskUtc!.Value - new DateTime(2026, 10, 21, 17, 47, 13, DateTimeKind.Utc)).Duration(), TimeSpan.Zero, TimeSpan.FromMinutes(1));
        Assert.Contains(result.Plan.Picks, p => p.Target.Id == "NGC0224");
        Assert.Contains(result.Plan.Picks, p => p.Target.Id == "MOON");     // the Moon is always a candidate
        Assert.Null(result.Rig);
        Assert.Null(result.Forecast);
        Assert.True(result.HaveCatalogue);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task The_result_is_the_same_plan_the_engine_gives_for_the_same_inputs()
    {
        var result = await new PlanService().RunAsync(Request());

        var site = SiteFile.Load(_data, "home");
        var direct = NightPlanner.Plan(
            site, NightClock.ForLocalDate(site, new DateOnly(2026, 10, 21)),
            OpenNgcCatalogue.Load(Path.Combine(_data, "catalogue")).Append(Target.Moon).ToList());

        Assert.Equal(direct.Picks.Select(p => (p.Target.Id, p.Score)), result.Plan.Picks.Select(p => (p.Target.Id, p.Score)));
        Assert.Equal(direct.Night.DuskUtc, result.Plan.Night.DuskUtc);
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    public async Task Without_a_date_the_night_is_tonight_for_the_site()
    {
        var request = Request() with { Date = null, Now = DateTimeOffset.Parse("2026-10-22T01:30:00Z") };   // 03:30 local

        var result = await new PlanService().RunAsync(request);

        Assert.Equal(new DateOnly(2026, 10, 21), result.Plan.Night.Night.LocalDate);   // still the night that began the evening before
    }

    // ---- rig, projects, catalogue --------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public async Task A_rig_is_loaded_when_named_and_an_unknown_rig_is_an_error_naming_its_file()
    {
        var withRig = await new PlanService().RunAsync(Request(rig: "main"));

        Assert.Equal("main", withRig.Rig!.Name);
        Assert.All(withRig.Plan.Picks.Where(p => p.Target.MajorAxisArcmin is not null), p => Assert.NotNull(p.Framing));

        var ex = await Assert.ThrowsAsync<DataFileException>(() => new PlanService().RunAsync(Request(rig: "nope")));
        Assert.Contains("nope.json", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public async Task Projects_are_read_and_those_about_unknown_targets_are_reported()
    {
        Directory.CreateDirectory(Path.Combine(_data, "projects"));
        File.WriteAllText(Path.Combine(_data, "projects", "m31.json"),
            """{ "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 10 } ] }""");
        File.WriteAllText(Path.Combine(_data, "projects", "typo.json"),
            """{ "schemaVersion": 1, "name": "typo", "target": "NGC9999", "state": "active" }""");

        var result = await new PlanService().RunAsync(Request());

        Assert.Equal(2, result.Projects.Count);
        Assert.Equal("m31", result.Plan.Picks.Single(p => p.Target.Id == "NGC0224").Project!.Name);
        Assert.Equal("Warning: project 'typo' is about NGC9999, which is not a candidate (check the identifier)", Assert.Single(result.ProjectWarnings));
    }

    [Fact]
    [Trait("Requirement", "DATA-012")]
    public async Task Only_filtered_candidates_are_planned_and_a_favourite_or_project_target_always_is()
    {
        var catalogue = WriteCatalogue();
        File.AppendAllText(Path.Combine(catalogue, "NGC.csv"), string.Concat(
            "\nIC0341;Neb;03:40:55.69;+21:57:36.7;Tau;134.90;;;;;;;;;;;;;;;;;;;;;;;;;;",
            "\nIC0353;Neb;03:55:00.00;+25:20:00.0;Tau;181.97;;;;;;;;;;;;;;;;;;;;;;;;;;",
            "\nNGC5385;OCl;13:52:31.92;+76:09:46.0;UMi;;;;;;;;;;;;;;;;;;;;;;;;;;;"));
        string[] Planned(PlanResult r) => r.Plan.Picks.Select(p => p.Target.Id).Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(new[] { "MOON", "NGC0224", "NGC3031" }, Planned(await new PlanService().RunAsync(Request(catalogue: catalogue))));

        FavouritesFile.Set(_data, "IC0341", true);
        Directory.CreateDirectory(Path.Combine(_data, "projects"));
        File.WriteAllText(Path.Combine(_data, "projects", "cluster.json"),
            """{ "schemaVersion": 1, "name": "cluster", "target": "NGC5385", "state": "idea" }""");

        var result = await new PlanService().RunAsync(Request(catalogue: catalogue));
        Assert.Equal(new[] { "IC0341", "MOON", "NGC0224", "NGC3031", "NGC5385" }, Planned(result));
        Assert.Empty(result.ProjectWarnings);
    }

    [Fact]
    public void The_default_catalogue_is_the_one_beside_the_exe_and_else_the_working_folders()
    {
        var app = Path.Combine(_data, "app");
        Assert.Equal(PlanService.DefaultCatalogueFolder, PlanService.DefaultCatalogue(app));

        var shipped = Path.Combine(app, "catalogue", "openngc");
        Directory.CreateDirectory(shipped);
        Assert.Equal(shipped, PlanService.DefaultCatalogue(app));
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public async Task A_missing_default_catalogue_leaves_only_the_moon_and_an_explicit_missing_one_is_an_error()
    {
        var request = Request() with { CatalogueFolder = null };   // the default folder, relative to the working folder
        var withoutCatalogue = await new PlanService().RunAsync(request with { DataFolder = _data });

        Assert.Equal(PlanService.DefaultCatalogueFolder, withoutCatalogue.CatalogueFolder);
        Assert.False(withoutCatalogue.HaveCatalogue);
        Assert.DoesNotContain(withoutCatalogue.Plan.Picks, p => p.Target.Id == "NGC0224");

        var ex = await Assert.ThrowsAsync<DataFileException>(
            () => new PlanService().RunAsync(Request(catalogue: Path.Combine(_data, "missing"))));
        Assert.Contains("NGC.csv", ex.Message);
    }

    // ---- weather ---------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Weather_is_only_asked_for_when_requested()
    {
        var weather = new FakeWeather();

        await new PlanService(weather).RunAsync(Request(weather: false));
        Assert.Equal(0, weather.Calls);

        var result = await new PlanService(weather).RunAsync(Request(weather: true));
        Assert.Equal(1, weather.Calls);
        Assert.NotNull(result.Forecast);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task A_forecast_gives_the_plan_a_verdict_and_a_failed_fetch_still_gives_a_plan()
    {
        var clear = new ConditionsSnapshot(
            Enumerable.Range(0, 24).Select(h => new HourlyConditions(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(h), 5, 5, 60, 2)).ToList(),
            new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc));
        var good = await new PlanService(new FakeWeather { Result = new WeatherResult(clear, null, MetNorwayClient.Attribution, false) })
            .RunAsync(Request(weather: true));
        var failed = await new PlanService(new FakeWeather()).RunAsync(Request(weather: true));

        Assert.Equal(VerdictLevel.Go, good.Plan.Conditions.Verdict!.Level);
        Assert.False(failed.Plan.Conditions.WeatherAvailable);
        Assert.Equal("unused", failed.Forecast!.Problem);
        Assert.NotEmpty(failed.Plan.Picks);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task A_blank_user_agent_is_refused_before_any_request_is_made()
    {
        var request = Request(weather: true) with { UserAgent = " " };

        await Assert.ThrowsAsync<ArgumentException>(() => new PlanService().RunAsync(request));
    }

    // ---- the names the window offers -----------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void The_sites_and_rigs_in_the_data_folder_are_listed_by_name()
    {
        File.WriteAllText(Path.Combine(_data, "sites", "cabin.json"), TestData.HomeSite);
        File.WriteAllText(Path.Combine(_data, "sites", "notes.txt"), "not a site");

        Assert.Equal(new[] { "cabin", "home" }, DataLists.Names(_data, "sites"));
        Assert.Equal(new[] { "main" }, DataLists.Names(_data, "rigs"));
        Assert.Empty(DataLists.Names(_data, "projects"));
        Assert.Empty(DataLists.Names(Path.Combine(_data, "nowhere"), "sites"));
    }
}


