using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>#378: Preflight tells "connected, no filter wheel listed" from "no answer" and counts what it did not check.</summary>
public sealed class PreflightReachTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private async Task<PreflightScreen> ScreenAsync(StationReach reach, IReadOnlyList<string>? filters = null)
    {
        var result = await new PlanService().RunAsync(new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue()));
        var context = new PreflightContext(TestData.Now, TemplateState.Valid, "astro-data/nina/template.json", StationFilters: filters,
            Station: new StationInfo(StationType.Polaris, "Test Polaris"), StationReach: reach);
        return PreflightScreen.For(result, result.Plan.Picks[0], context);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task A_station_that_answered_but_listed_no_filter_wheel_is_yellow_and_offers_no_connect()
    {
        var row = (await ScreenAsync(StationReach.Answering)).Rows.Single(r => r.Title == "Polaris filters");

        Assert.Equal(SignalLevel.Yellow, row.Signal.Level);
        Assert.Equal("no filter wheel listed", row.Short);
        Assert.Contains("is connected but has not listed a filter wheel", row.Detail);
        Assert.DoesNotContain("not connected", row.Detail);
        Assert.Equal(PreflightFix.None, row.Fix);
        Assert.Equal("", row.FixLabel);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task A_station_that_did_not_answer_is_red_and_offers_to_connect()
    {
        var row = (await ScreenAsync(StationReach.NoAnswer)).Rows.Single(r => r.Title == "Polaris filters");

        Assert.Equal(SignalLevel.Red, row.Signal.Level);
        Assert.Equal("no answer", row.Short);
        Assert.Equal(PreflightFix.OpenStations, row.Fix);
        Assert.Equal("Connect the station", row.FixLabel);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task A_station_not_asked_yet_stays_grey_with_the_connect_button()
    {
        var row = (await ScreenAsync(StationReach.Unknown)).Rows.Single(r => r.Title == "Polaris filters");

        Assert.Null(row.Signal.Level);
        Assert.Equal(PreflightFix.OpenStations, row.Fix);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public async Task The_count_and_the_heading_say_how_many_checks_did_not_run()
    {
        var screen = await ScreenAsync(StationReach.Answering);
        var notChecked = screen.Report.Checks.Count(c => c.Status == CheckStatus.NotChecked);
        var ran = screen.Report.Checks.Count - notChecked;

        Assert.True(notChecked >= 1);
        Assert.Equal($"{ran} checked · {notChecked} not checked", screen.CheckedText);
        Assert.Contains($"{notChecked} not checked", screen.RigText);
        Assert.StartsWith("Rig ready", screen.RigText);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void With_every_check_run_the_heading_and_the_count_stay_quiet()
    {
        var checks = new[] { CheckStatus.Pass, CheckStatus.Pass }.Select((s, i) => new PreflightCheck($"c{i}", $"C{i}", s, "")).ToList();
        var screen = new PreflightScreen("", Array.Empty<string>(), null, Array.Empty<string>(), Array.Empty<string>(),
            new PreflightReport(checks), Array.Empty<PreflightRow>());

        Assert.Equal("", screen.CheckedText);
        Assert.Equal("Rig ready", screen.RigText);
    }
}
