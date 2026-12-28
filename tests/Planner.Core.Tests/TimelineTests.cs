using Planner.Core;

namespace Planner.Core.Tests;

public sealed class TimelineTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private async Task<PickScreen> PicksAsync(string? rig = "main", DateOnly? date = null)
    {
        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, date ?? new DateOnly(2026, 10, 21), rig, _fixture.WriteCatalogue());
        return PickScreen.From(await new PlanService().RunAsync(request));
    }

    // Prague, night of 2026-10-21 (Astropy golden times, UTC): sunset 15:59:14, civil dusk 16:32:15, nautical dusk 17:09:50,
    // astronomical dusk 17:47:13; astronomical dawn 03:47:05, nautical dawn 04:24:33, civil dawn 05:02:15, sunrise 05:35:23.
    // The chart and strip run from sunset to sunrise (13 h 36 min), so the twilight on both sides shows. The first pick (M31)
    // is usable through the whole astronomical dark, since the 80% Moon stays more than the night's 43° avoidance from it (#250),
    // and crosses the meridian at 23:45 local.
    private static readonly DateTime Sunset = new(2026, 10, 21, 15, 59, 14, DateTimeKind.Utc);
    private static readonly DateTime Sunrise = new(2026, 10, 22, 5, 35, 23, DateTimeKind.Utc);

    private static double At(DateTime utc) => (utc - Sunset).TotalSeconds / (Sunrise - Sunset).TotalSeconds;

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_strip_places_usable_windows_and_the_meridian_as_fractions_of_sunset_to_sunrise()
    {
        var timeline = (await PicksAsync()).Rows[0].Timeline!;

        Assert.Equal("17:59", timeline.StartLabel);     // sunset, local
        Assert.Equal("07:35", timeline.EndLabel);       // sunrise, local

        var usable = timeline.Bands.Where(b => b.Kind == BandKind.Usable).ToList();
        var only = Assert.Single(usable);
        Assert.Equal(At(new DateTime(2026, 10, 21, 17, 47, 13, DateTimeKind.Utc)), only.From, 3);    // from astronomical dusk (golden)
        Assert.Equal(At(new DateTime(2026, 10, 22, 3, 47, 5, DateTimeKind.Utc)), only.To, 3);        // to astronomical dawn (golden)

        var meridian = Assert.Single(timeline.Marks);
        Assert.Equal(At(new DateTime(2026, 10, 21, 21, 45, 0, DateTimeKind.Utc)), meridian.At, 2);   // 23:45 local, to the minute
        Assert.Equal("Flip 23:45", meridian.Text);            // #261: the line is named on the chart, as the flip
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_axis_has_an_hour_tick_per_local_hour_labelled_every_third_and_the_transit_names_its_side()
    {
        var timeline = (await PicksAsync()).Rows[0].Timeline!;

        var ticks = timeline.Ticks!;
        Assert.Equal(At(new DateTime(2026, 10, 21, 16, 0, 0, DateTimeKind.Utc)), ticks[0].At, 3);   // first whole local hour after sunset: 18:00
        Assert.Equal("18", ticks[0].Label);
        Assert.Null(ticks[1].Label);                                                                  // 19:00 is not a third hour
        Assert.Equal(new[] { "18", "21", "00", "03", "06" }, ticks.Where(t => t.Label is not null).Select(t => t.Label));

        var transit = timeline.Chart.Transit!;
        Assert.Equal("south", transit.Side);
        Assert.Equal(At(new DateTime(2026, 10, 21, 21, 45, 0, DateTimeKind.Utc)), transit.At, 1);   // the meridian crossing, 23:45 local
        Assert.InRange(transit.AltitudeDeg, 75, 90);
        Assert.EndsWith(" Transit south", transit.Label);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_Now_mark_appears_only_when_the_clock_is_inside_the_axis()
    {
        async Task<PickTimeline> At(DateTime now)
        {
            var request = new PlanRequest(
                _fixture.Folder, "home", new DateTimeOffset(now, TimeSpan.Zero), new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());
            return PickScreen.From(await new PlanService().RunAsync(request)).Rows[0].Timeline!;
        }

        var during = await At(new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc));
        var now = Assert.Single(during.Marks, m => m.Text == "Now");
        Assert.Equal((new DateTime(2026, 10, 21, 22, 0, 0, DateTimeKind.Utc) - Sunset).TotalSeconds / (Sunrise - Sunset).TotalSeconds, now.At, 3);
        Assert.DoesNotContain((await At(new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc))).Marks, m => m.Text == "Now");
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_twilight_stages_are_bands_on_both_sides_of_the_night()
    {
        var bands = (await PicksAsync()).Rows[0].Timeline!.Twilight;

        Assert.Equal(
            new[] { "Civil twilight", "Nautical twilight", "Astronomical twilight", "Astronomical twilight", "Nautical twilight", "Civil twilight" },
            bands.Select(b => b.Name));
        var expected = new (DateTime From, DateTime To)[]
        {
            (Sunset, new(2026, 10, 21, 16, 32, 15, DateTimeKind.Utc)),
            (new(2026, 10, 21, 16, 32, 15, DateTimeKind.Utc), new(2026, 10, 21, 17, 9, 50, DateTimeKind.Utc)),
            (new(2026, 10, 21, 17, 9, 50, DateTimeKind.Utc), new(2026, 10, 21, 17, 47, 13, DateTimeKind.Utc)),
            (new(2026, 10, 22, 3, 47, 5, DateTimeKind.Utc), new(2026, 10, 22, 4, 24, 33, DateTimeKind.Utc)),
            (new(2026, 10, 22, 4, 24, 33, DateTimeKind.Utc), new(2026, 10, 22, 5, 2, 15, DateTimeKind.Utc)),
            (new(2026, 10, 22, 5, 2, 15, DateTimeKind.Utc), Sunrise),
        };
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(At(expected[i].From), bands[i].From, 3);
            Assert.Equal(At(expected[i].To), bands[i].To, 3);
        }
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_strip_has_a_text_caption_that_says_the_same_in_words()
    {
        var timeline = (await PicksAsync()).Rows[0].Timeline!;

        // The night in the caption is the nautical dark (#243), broadband M31's windows the astronomical part of it; the axis is wider.
        Assert.StartsWith("Dark 19:09-06:24. Usable 19:47-05:47. Meridian 23:45.", timeline.Caption);   // "Dark", not "Night": the bar runs sunset to sunrise (#89)
    }
    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_broadband_pick_shows_when_the_moon_blocks_it()
    {
        // 2026-10-28: the 89% Moon blocks M31 from astronomical dusk to 19:35Z (Astropy golden, #250).
        var rows = (await PicksAsync(date: new DateOnly(2026, 10, 28))).Rows;

        Assert.Contains(rows, r => r.Timeline!.Bands.Any(b => b.Kind == BandKind.MoonBlocked) && r.Timeline.Caption.Contains("Moon blocks"));
        Assert.All(rows.Where(r => r.Mode == "NB"), r =>
        {
            Assert.DoesNotContain(r.Timeline!.Bands, b => b.Kind == BandKind.MoonBlocked);
            Assert.DoesNotContain("Moon blocks", r.Timeline.Caption);
        });
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_chart_carries_altitude_against_time_with_the_limit_and_the_moon()
    {
        var chart = (await PicksAsync()).Rows[0].Timeline!.Chart!;

        Assert.Equal(chart.Target.Count, chart.Limit.Count);
        Assert.Equal(chart.Target.Count, chart.Moon.Count);
        Assert.Equal(0.0, chart.Target[0].X, 6);
        Assert.Equal(1.0, chart.Target[^1].X, 6);
        Assert.All(chart.Target, p => Assert.InRange(p.Y, -90, 90));
        Assert.All(chart.Limit, p => Assert.Equal(30.0, p.Y, 6));      // the flat 30 degree minimum of the test Site
        Assert.Contains(chart.Target, p => p.Y > 60);                  // M31 passes high over Prague in the evening
        Assert.Equal("30 degrees", chart.LimitLabel);
        Assert.Equal("Minimum 30 degrees", chart.HorizonLabel);     // no horizon file: the flat minimum is what is shaded
        Assert.Equal("Moon 80% lit", chart.MoonLabel);              // 80% lit at local midnight on this Night
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_chart_carries_the_targets_compass_bearing_so_the_view_can_show_east_south_and_west()
    {
        var timeline = (await PicksAsync()).Rows[0].Timeline!;
        var azimuth = timeline.Chart.Azimuth;

        Assert.Equal(timeline.Chart.Target.Count, azimuth.Count);
        // The target passes due south on the meridian. M31 goes almost through the zenith here, so the bearing swings quickly and
        // is only compared at the time it crosses 180 degrees (samples are ten minutes apart, about 0.012 of the axis).
        Assert.InRange(azimuth.First(p => p.Y >= 180).X, timeline.Marks[0].At - 0.02, timeline.Marks[0].At + 0.02);
        Assert.True(azimuth[0].Y < 180);        // M31 is east of south when it is rising in the evening
        Assert.True(azimuth[^1].Y > 180);       // and west of south by morning
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public async Task Pro_lines_show_where_the_score_came_from_and_never_change_the_ranking_text()
    {
        var row = (await PicksAsync()).Rows[0];

        Assert.Equal(
            // M31 is 10.0 h usable (hours part 0.9 + 0.1 x 4.0 / 6 = 0.967), fills 297% of the short side (a mosaic: fit 1.0 x 0.85) and
            // has no project or favourite: 80 x (0.70 x 0.967 + 0.30 x 0.85) = 74.5.
            "Score inputs: hours 97% (10.0 h, 90% at 6 h, full at 12 h), framing 85% (a mosaic counts 85% of the fit), progress +0.0, favourite +0.0, recent project +0.0, score 7.5 of 10",
            row.ProDetail.First(l => l.StartsWith("Score inputs")));
        Assert.Contains("Moon: no usable time lost", row.ProDetail);
        Assert.Contains(row.ProDetail, l => l.StartsWith("Peak altitude: "));
        Assert.Equal("Why: 10.0 h usable, broadband, framing fit 85%", row.Detail[0]);   // Basic text is untouched
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task With_a_horizon_the_shaded_limit_is_the_horizon_raised_to_the_floor()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "horizons", "home.json"), """
            { "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2020-01-01",
              "points": [ { "azimuth": 0, "altitude": 10 }, { "azimuth": 120, "altitude": 10 }, { "azimuth": 240, "altitude": 10 } ] } ] }
            """);

        var chart = (await PicksAsync()).Rows[0].Timeline!.Chart;

        Assert.Equal("Horizon, at least 20°", chart.HorizonLabel);
        Assert.Equal("horizon profile, at least 20 degrees", chart.LimitLabel);
        Assert.All(chart.Limit, p => Assert.Equal(20.0, p.Y, 6));   // a flat 10 degree profile, under the 20 degree floor
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    public async Task Each_pick_carries_its_availability_signal_and_the_strip_through_the_night()
    {
        var screen = await PicksAsync();

        foreach (var row in screen.Rows)
        {
            var engine = row.Hours;                       // "8.5 h"
            var hours = double.Parse(engine.Replace(" h", ""), System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(Planner.Engine.Favourability.Availability(hours), row.Signal!.Value);
            Assert.Equal(Planner.Engine.Favourability.Level(row.Signal.Value!.Value), row.Signal.Level);
            Assert.Equal($"{row.Id}: {engine} usable", row.Signal.Detail);
            Assert.Equal(Tonight.Availability(row)!.Cells.Count, row.Strip!.Cells.Count);
        }

        Assert.Equal(Planner.Engine.SignalLevel.Green, screen.Rows[0].Signal!.Level);       // 8.5 h usable fills the 6-hour scale
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public async Task For_a_target_imaged_in_both_modes_the_Moon_line_says_why_no_time_is_lost()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "projects"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "projects", "m31.json"),
            """{ "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "planned", "mode": "both" }""");

        var row = (await PicksAsync()).Rows.Single(r => r.Id == "NGC0224");

        // #89: the segments say the Moon blocks broadband; the Pro line said "no usable time lost" with no reason beside them.
        Assert.Contains("Moon: no usable time lost; narrowband covers the time it blocks broadband", row.ProDetail);
    }
}