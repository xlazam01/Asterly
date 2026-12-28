using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

public sealed class ProjectsScreenTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class FixedWeather(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private void WriteProject(string name, string target, string state, int goal, int done)
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}", "goals": [ { "filter": "L-Pro", "hours": {{goal}} } ], "progress": [ { "filter": "L-Pro", "hours": {{done}} } ] }""");
    }

    // Three days of forecast: overcast except the night of the 22nd (noon on the 22nd to noon on the 23rd), which is clear.
    private async Task<PlanResult> PlanAsync(DateOnly? date = null)
    {
        var hours = Enumerable.Range(0, 96).Select(h =>
        {
            var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
            var clear = start >= new DateTime(2026, 10, 22, 10, 0, 0, DateTimeKind.Utc) && start < new DateTime(2026, 10, 23, 10, 0, 0, DateTimeKind.Utc);
            return new HourlyConditions(start, clear ? 5 : 95, 5, 60, 3);
        }).ToList();
        var forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, date ?? new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(), UseWeather: true);
        return await new PlanService(new FixedWeather(forecast)).RunAsync(request);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task Projects_lists_each_project_goal_first_with_its_progress_the_hours_still_needed_and_its_next_good_nights()
    {
        WriteProject("m31", "NGC0224", "active", 10, 4);
        WriteProject("old", "NGC3031", "archived", 5, 1);

        var screen = ProjectsScreen.From(await PlanAsync());

        // #110: the archived project is not listed; the active one shows what is left and when the sky and the target allow it.
        var row = Assert.Single(screen.Rows);
        Assert.Equal(("m31", "NGC0224", "active"), (row.Name, row.TargetId, row.State));
        Assert.Equal((10.0, 4.0), (row.Progress.Single().GoalHours, row.Progress.Single().Hours));
        Assert.Equal("6 h still needed", row.HoursNeededText);
        var night = Assert.Single(row.NextGoodNights);                    // only the 22nd is clear, and M31 is up then
        Assert.StartsWith("Thu 22 Oct", night);
        Assert.Null(screen.Empty);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task A_project_not_usable_on_this_night_says_why_here_and_on_the_pick_list()
    {
        // The planned night (the 21st) is overcast, so M31 has no window: the card says so instead of opening nothing (#120), and the
        // Pick list, which lists usable targets only, names it.
        WriteProject("m31", "NGC0224", "active", 10, 4);
        var result = await PlanAsync();

        var row = Assert.Single(ProjectsScreen.From(result).Rows);
        Assert.False(row.UsableTonight);
        Assert.Equal("Not usable tonight: no 60-minute window that is high enough, dark and clear", row.TonightText);   // #259
        // #190: named as on the Projects page, by its target, not by the project file's name.
        Assert.Equal($"Projects not usable on this night: {row.Title}.", PickScreen.From(result).ProjectsNote);
        Assert.DoesNotContain("m31", PickScreen.From(result).ProjectsNote);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task A_card_names_another_night_by_its_date_and_a_project_without_goals_is_not_done()
    {
        // #259: "tonight" or the night's name, never "on this night"; no "Goals done" for a project that has no goals.
        WriteProject("m31", "NGC0224", "active", 10, 4);
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m81.json"),
            """{ "schemaVersion": 1, "name": "m81", "target": "NGC3031", "state": "idea", "goals": [] }""");

        var rows = ProjectsScreen.From(await PlanAsync(new DateOnly(2026, 10, 22))).Rows;

        Assert.Matches(@"^\d+\.\d h usable on Thu 22 Oct$", rows.Single(r => r.Name == "m31").TonightText);
        Assert.Equal("No hour goals", rows.Single(r => r.Name == "m81").HoursNeededText);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task A_card_carries_the_targets_night_strip_and_score_as_on_Pick_and_seven_night_cells()
    {
        WriteProject("m31", "NGC0224", "active", 10, 4);
        var result = await PlanAsync(new DateOnly(2026, 10, 22));
        var row = Assert.Single(ProjectsScreen.From(result).Rows);

        // #259: the strip through the night and the 0 to 10 mark are the Pick row's own.
        var pick = PickScreen.RowFor(result, "NGC0224")!;
        Assert.Equal(pick.Strip!.Cells, row.Target!.Strip!.Cells);
        Assert.Equal(pick.ScoreMeter, row.Target.ScoreMeter);
        Assert.Equal(pick.ScoreExtra, row.Target.ScoreExtra);

        // The seven nights of Today's week strip, the planned one marked: the 21st and 23rd overcast (red, nothing usable), the 22nd
        // clear (green), the nights past the forecast with no rating (no level) and their geometric hours. The fill is the usable share
        // of the night's dark.
        Assert.Equal(WeekScreen.From(result).Rows.Select(r => r.Date), row.Nights.Select(n => n.Date));
        Assert.Equal(new[] { "Wed", "Thu", "Fri" }, row.Nights.Take(3).Select(n => n.Day));
        Assert.Equal(new[] { false, true, false }, row.Nights.Take(3).Select(n => n.IsPlanned));
        Assert.Equal(SignalLevel.Green, row.Nights[1].Level);
        Assert.InRange(row.Nights[1].Fill, 0.01, 1.0);
        Assert.Equal((SignalLevel.Red, 0.0), (row.Nights[2].Level, row.Nights[2].Hours));
        Assert.Contains(row.Nights, n => n.Rating is null);
        Assert.All(row.Nights.Where(n => n.Rating is null), n => Assert.Equal(n.Hours > 0 ? null : SignalLevel.Red, n.Level));
        Assert.StartsWith("Thu 22 Oct: ", row.Nights[1].Spoken);
        Assert.Equal(row.Nights[1].Hours.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), row.Nights[1].HoursText);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task At_a_southern_site_a_target_that_never_clears_the_limit_is_not_possible_and_listed_last()
    {
        // #297: from El Sauce (30.5 S, a flat 15 degrees) M81 (+69) never rises; M31 (+41) peaks near 18.7 degrees, over 3 h above 15.
        File.WriteAllText(Path.Combine(_fixture.Folder, "sites", "south.json"), """
            { "schemaVersion": 1, "name": "south", "latitude": -30.47, "longitude": -70.76,
              "elevationM": 1550, "timeZone": "America/Santiago", "minAltitude": 15 }
            """);
        WriteProject("a-m81", "NGC3031", "active", 10, 4);     // active and first by name, still listed after the possible one
        WriteProject("m31", "NGC0224", "planned", 10, 4);
        var request = new PlanRequest(_fixture.Folder, "south", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());

        var rows = ProjectsScreen.From(await new PlanService().RunAsync(request)).Rows;

        Assert.Equal(new[] { "m31", "a-m81" }, rows.Select(r => r.Name));
        Assert.Equal((true, ""), (rows[0].Possible, rows[0].PossibleText));
        Assert.Equal((false, "Never above the limit here"), (rows[1].Possible, rows[1].PossibleText));

        // The same projects at Prague are both possible, in the usual order.
        var home = ProjectsScreen.From(await PlanAsync()).Rows;
        Assert.Equal(new[] { "a-m81", "m31" }, home.Select(r => r.Name));
        Assert.All(home, r => Assert.True(r.Possible));
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task Without_projects_the_screen_says_how_to_start_one()
    {
        var screen = ProjectsScreen.From(await PlanAsync());

        Assert.Empty(screen.Rows);
        Assert.Equal("No projects yet. Start one from a target on Pick, Targets.", screen.Empty);
    }
}
