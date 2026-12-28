using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>#338: the startup screen's checks, without the screen (docs/startup.md).</summary>
public sealed class StartupCheckTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private StartupLine Line(IReadOnlyList<StartupLine> lines, string name) => lines.Single(l => l.Name == name);

    private IReadOnlyList<StartupLine> Files(string? catalogue = "", string? skyCache = null) =>
        StartupCheck.Files(new StartupInputs(_data.Folder, catalogue == "" ? _data.WriteCatalogue() : catalogue, NinaSkyCacheFolder: skyCache));

    [Fact]
    public void A_full_profile_has_no_line_that_stops_the_start()
    {
        var lines = Files();

        Assert.DoesNotContain(lines, l => l.Blocks);
        Assert.False(StartupCheck.NeedsWizard(_data.Folder));
        Assert.Equal(new[] { "Data folder", "Site", "Star catalogue", "Rig", "NINA template", "NINA sky cache", "Survey images" }, lines.Select(l => l.Name));
        var site = Line(lines, StartupCheck.SiteName);
        Assert.Equal(StartupState.Ready, site.State);
        Assert.Contains("home: 50.08° N, 14.44° E, 250 m, Europe/Prague, flat horizon, 30° minimum", site.Detail);
        Assert.Equal("OpenNGC, 2 objects", Line(lines, StartupCheck.CatalogueName).Detail);
        Assert.StartsWith("main: 900 mm", Line(lines, StartupCheck.RigName).Detail);
        // #340: with a Polaris station active the export needs no template, so the line is left out, as in Preflight.
        var polaris = StartupCheck.Files(new StartupInputs(_data.Folder, _data.WriteCatalogue(), Station: new StationInfo(StationType.Polaris, "Home")));
        Assert.DoesNotContain(polaris, l => l.Name == StartupCheck.TemplateName);
        Assert.Contains(StartupCheck.Files(new StartupInputs(_data.Folder, _data.WriteCatalogue(), Station: new StationInfo(StationType.Nina, "This PC"))), l => l.Name == StartupCheck.TemplateName);
        // No probe file is left behind by the write check.
        Assert.Empty(Directory.GetFiles(_data.Folder, ".asterly-write-check-*"));
    }

    [Fact]
    public void A_data_folder_that_is_not_there_asks_for_the_wizard_and_stops_the_start()
    {
        var missing = Path.Combine(_data.Folder, "nowhere");
        var lines = StartupCheck.Files(new StartupInputs(missing, _data.WriteCatalogue()));

        Assert.True(StartupCheck.NeedsWizard(missing));
        var folder = Line(lines, StartupCheck.DataFolderName);
        Assert.Equal(StartupState.Missing, folder.State);
        Assert.Equal(SignalLevel.Red, folder.Level);
        Assert.True(folder.Blocks);
        Assert.Equal(StartupFix.ChooseDataFolder, folder.Fix);
        Assert.True(Line(lines, StartupCheck.SiteName).Blocks);
    }

    [Fact]
    public void An_empty_profile_asks_for_the_wizard()
    {
        File.Delete(Path.Combine(_data.Folder, "sites", "home.json"));
        File.Delete(Path.Combine(_data.Folder, "rigs", "main.json"));

        Assert.True(StartupCheck.NeedsWizard(_data.Folder));
        var site = Line(Files(), StartupCheck.SiteName);
        Assert.Equal(StartupState.Missing, site.State);
        Assert.True(site.Blocks);
        Assert.Equal(StartupFix.Wizard, site.Fix);
    }

    [Fact]
    public void A_Site_without_a_Rig_starts_with_a_yellow_Rig_line()
    {
        File.Delete(Path.Combine(_data.Folder, "rigs", "main.json"));

        Assert.False(StartupCheck.NeedsWizard(_data.Folder));
        var rig = Line(Files(), StartupCheck.RigName);
        Assert.Equal(StartupState.Missing, rig.State);
        Assert.Equal(SignalLevel.Yellow, rig.Level);
        Assert.False(rig.Blocks);
    }

    [Fact]
    public void A_Site_file_that_cannot_be_read_is_named_and_stops_the_start()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), "{ not json");

        var site = Line(Files(), StartupCheck.SiteName);
        Assert.Equal(StartupState.Failed, site.State);
        Assert.True(site.Blocks);
        Assert.StartsWith("home: ", site.Detail);
        Assert.Equal(StartupFix.OpenFolder, site.Fix);
    }

    [Fact]
    public void Another_Site_that_cannot_be_read_is_named_without_stopping_the_start()
    {
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "other.json"), "{ not json");

        var site = StartupCheck.SiteLine(_data.Folder, "home");
        Assert.Equal(StartupState.Partial, site.State);
        Assert.False(site.Blocks);
        Assert.Contains("Cannot be read: other:", site.Detail);
    }

    [Fact]
    public void A_missing_catalogue_stops_the_start()
    {
        var line = Line(Files(Path.Combine(_data.Folder, "no-catalogue")), StartupCheck.CatalogueName);

        Assert.Equal(StartupState.Failed, line.State);
        Assert.True(line.Blocks);
    }

    [Fact]
    public void The_sky_cache_is_off_until_set_and_fails_when_its_folder_has_no_index()
    {
        Assert.Equal(StartupState.Off, Line(Files(), StartupCheck.SkyCacheName).State);
        Assert.Null(Line(Files(), StartupCheck.SkyCacheName).Level);

        var cache = Line(Files(skyCache: _data.Folder), StartupCheck.SkyCacheName);
        Assert.Equal(StartupState.Failed, cache.State);
        Assert.False(cache.Blocks);
    }

    [Fact]
    public void The_template_is_optional()
    {
        var line = Line(Files(), StartupCheck.TemplateName);
        Assert.Equal(StartupState.Ready, line.State);                       // Asterly's simple template stands in
        Assert.StartsWith("Asterly's simple template", line.Detail);
        Assert.False(line.Blocks);
        Assert.Equal(StartupState.Failed, StartupCheck.TemplateLine(_data.Folder, Path.Combine(_data.Folder, "gone.json")).State);

        Directory.CreateDirectory(Path.Combine(_data.Folder, "nina"));
        File.WriteAllText(Path.Combine(_data.Folder, "nina", "template.json"), "{}");
        Assert.EndsWith("template.json", StartupCheck.TemplateLine(_data.Folder, null).Detail);
    }

    [Fact]
    public void Survey_images_show_the_setting()
    {
        Assert.StartsWith("Offline", StartupCheck.SurveyLine(false, false).Detail);   // #334: never ticked means offline
        Assert.StartsWith("Online", StartupCheck.SurveyLine(true, false).Detail);
        Assert.StartsWith("Offline", StartupCheck.SurveyLine(true, true).Detail);
    }

    [Fact]
    public async Task The_first_plan_gives_the_plan_and_forecast_lines()
    {
        var result = await new PlanService().RunAsync(new PlanRequest(_data.Folder, "home", TestData.Now, null, "main", _data.WriteCatalogue(), false, "test", false));

        var lines = StartupCheck.FromPlan(result, null, weatherOn: false, seeingOn: false);
        Assert.Equal(StartupState.Ready, Line(lines, StartupCheck.PlanName).State);
        Assert.StartsWith("home, night of ", Line(lines, StartupCheck.PlanName).Detail);
        Assert.Equal(StartupState.Off, Line(lines, StartupCheck.WeatherName).State);
        Assert.Equal(StartupState.Off, Line(lines, StartupCheck.SeeingName).State);
    }

    [Fact]
    public void A_plan_that_failed_stops_the_start_with_its_reason()
    {
        var lines = StartupCheck.FromPlan(null, "Site file not found", weatherOn: true, seeingOn: false);

        var plan = Line(lines, StartupCheck.PlanName);
        Assert.True(plan.Blocks);
        Assert.Equal("Site file not found", plan.Detail);
        Assert.Equal(StartupState.Missing, Line(lines, StartupCheck.WeatherName).State);
    }

    [Fact]
    public void The_station_line_follows_the_station_check()
    {
        Assert.Equal(StartupState.Off, StartupCheck.Station(false, false, null, "○ Station: not set up").State);
        Assert.Equal("NINA: This PC off", StartupCheck.Station(true, false, null, "○ NINA: This PC off").Detail);
        Assert.Equal(StartupState.Ready, StartupCheck.Station(true, true, true, "● NINA: This PC, NINA 3.1").State);
        var failed = StartupCheck.Station(true, true, false, "○ NINA: This PC not reachable");
        Assert.Equal(StartupState.Failed, failed.State);
        Assert.False(failed.Blocks);
        Assert.Equal(StartupState.Missing, StartupCheck.Station(true, true, null, "○ NINA: This PC not checked yet").State);
    }

    [Fact]
    public void Every_state_has_a_word_and_a_level_that_is_not_hue_alone()
    {
        foreach (var state in Enum.GetValues<StartupState>())
        {
            var line = new StartupLine("x", true, state, "");
            Assert.False(string.IsNullOrEmpty(line.Word));
        }

        Assert.Equal(SignalLevel.Red, new StartupLine("x", true, StartupState.Missing, "").Level);
        Assert.Equal(SignalLevel.Yellow, new StartupLine("x", false, StartupState.Missing, "").Level);
        Assert.Null(new StartupLine("x", false, StartupState.Off, "").Level);
    }
}
