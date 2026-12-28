using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>The Season panel (#111, ADR 0006): the year of each project and favourite at the chosen location.</summary>
public sealed class SeasonScreenTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private void WriteProject(string name, string target, string state)
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", name + ".json"),
            $$"""{ "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}", "goals": [ { "filter": "L-Pro", "hours": 10 } ] }""");
    }

    private async Task<PlanResult> PlanAsync()
    {
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());
        return await new PlanService().RunAsync(request);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task Season_covers_the_projects_that_are_not_archived_then_the_favourites()
    {
        WriteProject("m31", "NGC0224", "active");
        WriteProject("old", "NGC0224", "archived");
        Planner.Data.FavouritesFile.Set(_fixture.Folder, "NGC3031", true);
        Planner.Data.FavouritesFile.Set(_fixture.Folder, "NGC0224", true);    // a favourite with a project is listed once, as the project

        var targets = SeasonScreen.TargetsFor(await PlanAsync());

        Assert.Equal(new[] { "NGC0224", "NGC3031" }, targets.Select(t => t.Id));
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task Season_is_the_calendar_year_of_the_chosen_night()
    {
        var nights = SeasonScreen.NightsFor(await PlanAsync());

        Assert.Equal(365, nights.Count);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), (nights[0].LocalDate, nights[^1].LocalDate));
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task Each_line_draws_the_usable_hours_of_every_night_with_their_level_and_marks_the_chosen_night()
    {
        WriteProject("m31", "NGC0224", "active");
        Planner.Data.FavouritesFile.Set(_fixture.Folder, "NGC3031", true);
        var result = await PlanAsync();
        var season = SeasonScreen.Compute(result);

        var screen = SeasonScreen.From(result, season);

        Assert.Equal(2026, screen.Year);
        Assert.Equal(new[] { ("NGC0224", "Project"), ("NGC3031", "Favourite") }, screen.Lines.Select(l => (l.TargetId, l.Kind)));
        Assert.StartsWith("NGC0224", screen.Lines[0].Title);
        Assert.Equal(293.0 / 365, screen.MarkerAt, 9);                                              // 21 Oct is the 294th night
        Assert.Equal(new[] { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" }, screen.Months.Select(m => m.Label));
        Assert.Equal(0.0, screen.Months[0].At);

        var line = screen.Lines[0];
        var hours = season.Rows[0].UsableHours;
        Assert.Equal(365, line.Cells.Count);
        for (var n = 0; n < hours.Count; n++)
        {
            var score = Favourability.Availability(hours[n]);
            Assert.Equal(Math.Min(hours[n], result.Limits.SaturationHours) / result.Limits.SaturationHours, line.Cells[n].Fill, 9);
            Assert.Equal(hours[n] > 0 ? Favourability.Level(score) : null, line.Cells[n].Level);   // a night with no usable time is drawn empty
        }

        var best = hours.Select((h, n) => (h, n)).MaxBy(x => x.h);
        Assert.Equal(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"Usable on {hours.Count(h => h > 0)} nights; most {best.h:0.0} h, on {new DateOnly(2026, 1, 1).AddDays(best.n):d MMM}."), line.Summary);

        var dark = season.Nights.Select(n => n.DarkHours <= 0 ? 0.0 : n.MoonFreeHours / n.DarkHours);
        Assert.Equal(dark, screen.MoonFree);
    }

    [Fact]
    [Trait("Requirement", "PICK-003")]
    public async Task On_the_chosen_night_the_year_agrees_with_the_nights_own_plan()
    {
        WriteProject("m31", "NGC0224", "active");
        var result = await PlanAsync();                                                              // no forecast: astronomy only, as Season

        var season = SeasonScreen.Compute(result);

        var tonight = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224").UsableHours;
        Assert.InRange(season.Rows[0].UsableHours[293], tonight - 0.2, tonight + 0.2);
    }

    [Fact]
    [Trait("Requirement", "PICK-009")]
    public async Task Without_projects_or_favourites_Season_says_what_it_is_for()
    {
        var result = await PlanAsync();

        var screen = SeasonScreen.From(result, SeasonScreen.Compute(result));

        Assert.Empty(screen.Lines);
        Assert.Equal("No projects or favourites yet: Season shows their year here.", screen.Empty);
    }
}
