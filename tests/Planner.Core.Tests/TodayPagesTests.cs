using Planner.Core;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core.Tests;

/// <summary>The sub-pages of Today (#109, ADR 0006): Weather, Sky and Moon, and Site. Week is the week strip as a full page.</summary>
public sealed class TodayPagesTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class FixedWeather(WeatherResult result) : IWeatherSource
    {
        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class FixedSeeing(SeeingResult result) : ISeeingSource
    {
        public Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private async Task<PlanResult> PlanAsync(Func<DateTime, HourlyConditions, HourlyConditions>? weather = null, int? seeingLevel = null)
    {
        WeatherResult? forecast = null;
        if (weather is not null)
        {
            var hours = Enumerable.Range(0, 36).Select(h =>
            {
                var start = new DateTime(2026, 10, 21, 8, 0, 0, DateTimeKind.Utc).AddHours(h);
                return weather(start, new HourlyConditions(start, 10, 5, 60, 3));
            }).ToList();
            forecast = new WeatherResult(new ConditionsSnapshot(hours, new DateTime(2026, 10, 21, 13, 0, 0, DateTimeKind.Utc)), null, MetNorwayClient.Attribution, false);
        }

        SeeingResult? seeing = null;
        if (seeingLevel is { } level)
        {
            var points = Enumerable.Range(0, 8).Select(i => new SeeingPoint(
                new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(3 * i),
                new DateTime(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc).AddHours(3 * i), level, level)).ToList();
            seeing = new SeeingResult(new SeeingSnapshot(points, new DateTime(2026, 10, 21, 6, 0, 0, DateTimeKind.Utc)), null, SevenTimerClient.Attribution, false);
        }

        var request = new PlanRequest(
            _fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue(),
            UseWeather: forecast is not null, UseSeeing: seeing is not null);
        return await new PlanService(forecast is null ? null : new FixedWeather(forecast), seeing: seeing is null ? null : new FixedSeeing(seeing)).RunAsync(request);
    }

    private static string Local(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(utc, TimeZoneInfo.FindSystemTimeZoneById("Europe/Prague")).ToString("HH:mm");

    // ---- Weather ----------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "COND-005")]
    public async Task Weather_lists_each_hour_from_sunset_to_sunrise_with_every_value_and_its_level()
    {
        var result = await PlanAsync((start, hour) => start.Hour switch
        {
            20 => hour with { WindSpeedMs = 6, GustMs = 14 },                         // gust over the 12 m/s warning
            22 => hour with { CloudCoverPercent = 95, PrecipitationMm = 0.5 },       // overcast and rain
            23 => hour with { DewPointC = 3.2, HumidityPercent = 96 },               // 1.8 C to the dew point, damp
            _ => hour with { DewPointC = -2 },
        });

        var page = WeatherPage.From(result);

        Assert.Null(page.Empty);
        Assert.Equal(Tonight.CloudHours(result).Select(h => h.Label), page.Hours.Select(h => h.Label));   // the cloud strip's hours, now here

        WeatherHour At(int utcHour) => page.Hours.Single(h => h.Label == Local(new DateTime(2026, 10, 21, utcHour, 0, 0, DateTimeKind.Utc))[..2]);

        var calm = At(19);
        Assert.Equal(("10", SignalLevel.Green), (calm.Cloud.Value, calm.Cloud.Gauge!.Level!.Value));
        Assert.Equal(("0.0", SignalLevel.Green), (calm.Rain.Value, calm.Rain.Gauge!.Level!.Value));
        Assert.Equal(("3", SignalLevel.Green), (calm.Wind.Value, calm.Wind.Gauge!.Level!.Value));        // no gust that hour: the wind alone (#91)
        Assert.Equal(("7.0", SignalLevel.Green), (calm.Dew.Value, calm.Dew.Gauge!.Level!.Value));
        Assert.Equal(("60", SignalLevel.Green), (calm.Humidity.Value, calm.Humidity.Gauge!.Level!.Value));

        Assert.Equal(("6 / 14", SignalLevel.Yellow), (At(20).Wind.Value, At(20).Wind.Gauge!.Level!.Value));
        Assert.Equal(SignalLevel.Red, At(22).Cloud.Gauge!.Level);
        Assert.Equal(("0.5", SignalLevel.Red), (At(22).Rain.Value, At(22).Rain.Gauge!.Level!.Value));
        Assert.Equal(("1.8", SignalLevel.Yellow), (At(23).Dew.Value, At(23).Dew.Gauge!.Level!.Value));
        Assert.Equal(("96", SignalLevel.Yellow), (At(23).Humidity.Value, At(23).Humidity.Gauge!.Level!.Value));

        // The gauges use the scales and limits of the night's tiles, so the two never disagree.
        Assert.Equal(0.30, calm.Cloud.Gauge.Limit!.Value, 6);
        Assert.Equal(0.5, calm.Wind.Gauge.Limit!.Value, 6);
        Assert.Equal(0.25, calm.Dew.Gauge.Limit!.Value, 6);
        Assert.Equal(0.95, calm.Humidity.Gauge.Limit!.Value, 6);
        Assert.Contains(page.Hours, h => h.Dark);
        Assert.Contains(page.Hours, h => !h.Dark);   // the twilight hours either side are shown, marked as not dark
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public async Task An_hour_without_a_dew_point_shows_a_dash_and_no_gauge_for_the_dew_margin()
    {
        var page = WeatherPage.From(await PlanAsync((_, hour) => hour));

        Assert.All(page.Hours, h => Assert.Equal(("-", (TileGauge?)null), (h.Dew.Value, h.Dew.Gauge)));
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public async Task Weather_shows_the_seeing_blocks_and_the_forecast_sources_with_their_age()
    {
        var page = WeatherPage.From(await PlanAsync((_, hour) => hour, seeingLevel: 3));

        Assert.NotEmpty(page.Seeing);
        Assert.All(page.Seeing, block => Assert.Equal(("0.75-1.0 arcsec", SignalLevel.Green), (block.Arcsec, block.Gauge.Level!.Value)));
        Assert.Matches(@"^\d\d–\d\d$", page.Seeing[0].Label);

        // TestData.Now is 2026-10-21 14:00 UTC: the MET Norway forecast was issued at 13:00 UTC, the seeing at 06:00 UTC.
        Assert.Equal(new[] { "MET Norway: in use, issued 15:00, 1 h old", "7Timer seeing: in use, issued 08:00, 8 h old",
            "Other models (Open-Meteo): off" },
            page.Sources);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public async Task Without_a_forecast_Weather_says_so_and_lists_no_hours()
    {
        var page = WeatherPage.From(await PlanAsync());

        Assert.Empty(page.Hours);
        Assert.Empty(page.Seeing);
        Assert.Equal("No forecast for this night. Turn on MET Norway in Settings, Basic.", page.Empty);
        Assert.Equal(new[] { "MET Norway: off", "7Timer seeing: off", "Other models (Open-Meteo): off" }, page.Sources);
    }

    // ---- Weather, the meteogram page (#112) -------------------------------------------------------------------------

    // Dark (nautical, #243) from 17:09:50Z to 04:24:33Z (19:09 to 06:24 local). Overcast but for a clear first quarter-hour, a clear 22Z-00Z, a broken 01Z,
    // rain at 02Z and the air within 1 C of the dew point at 03Z.
    private Task<PlanResult> NightOfChaptersAsync() => PlanAsync((start, hour) =>
    {
        var day22 = start.Day == 22;
        var cloud = (start.Day, start.Hour) switch { (21, 17) or (21, 22) or (21, 23) => 10, (22, 1) => 45, _ => 95 };
        return hour with
        {
            CloudCoverPercent = cloud, DewPointC = day22 && start.Hour == 3 ? 4.0 : -1.0, PrecipitationMm = day22 && start.Hour == 2 ? 0.5 : 0,
            CloudLowPercent = 8, CloudMidPercent = cloud == 95 ? 83 : 3, CloudHighPercent = cloud == 95 ? 89 : 5, WindFromDeg = 187,
        };
    });

    [Fact]
    [Trait("Requirement", "COND-005")]
    public async Task The_chapters_split_the_dark_by_cloud_and_say_what_each_stretch_means()
    {
        var page = WeatherPage.From(await NightOfChaptersAsync());

        Assert.Equal(new[]
        {
            ("19:09", "20:00", "A short gap"), ("20:00", "00:00", "Overcast"), ("00:00", "02:00", "Clear"),
            ("02:00", "03:00", "Overcast"), ("03:00", "04:00", "Broken cloud"), ("04:00", "06:24", "Overcast"),
        }, page.Chapters.Select(c => (c.From, c.To, c.Title)));
        Assert.Equal(new[] { SignalLevel.Green, SignalLevel.Red, SignalLevel.Green, SignalLevel.Red, SignalLevel.Yellow, SignalLevel.Red },
            page.Chapters.Select(c => c.Level));

        Assert.Contains("under the 60-minute window", page.Chapters[0].Text);       // 13 minutes: a test frame, not a sequence
        Assert.Contains("long enough for a sequence", page.Chapters[2].Text);
        Assert.Contains("Rain 0.5 mm", page.Chapters[5].Text);
        Assert.Contains("within 1.0 °C of the dew point", page.Chapters[5].Text);
        Assert.StartsWith("cloud up to 95 %", page.Chapters[1].Facts);                // the highest hour, named as such (#117)
        Assert.Contains("Cloud averaging ", page.Chapters[1].Text);                 // the mean, named as such
        Assert.Contains("mostly mid and high cloud", page.Chapters[1].Text);       // the layers say which deck it is
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public async Task The_margins_give_the_worst_dark_hour_of_each_factor_against_the_verdicts_limit()
    {
        var page = WeatherPage.From(await NightOfChaptersAsync());
        LimitMargin Row(string name) => page.Margins.Single(m => m.Name == name);

        Assert.Equal(new[] { "Cloud", "Rain", "Wind", "Dew margin", "Humidity" }, page.Margins.Select(m => m.Name));   // no gust in this forecast
        // #399: the verdict rests on the clear stretch 00:00 to 02:00, so only its hours are judged (not the overcast evening).
        Assert.Equal("Worst hour of the clear stretch 00:00–02:00, against the limits", page.MarginsTitle);
        Assert.All(page.Margins, m => Assert.False(m.Exceeded && m.Name == "Cloud"));
        Assert.Equal(("10 %", "00:00", "20 % under a 30 % limit"), (Row("Cloud").Value, Row("Cloud").When, Row("Cloud").Distance));
        Assert.Equal("0.0 mm", Row("Rain").Value);
        Assert.Equal("0.2 mm under a 0.2 mm limit", Row("Rain").Distance);
        Assert.Equal("5 m/s under a 8 m/s warning", Row("Wind").Distance);
        Assert.Equal("35 % under a 95 % dew limit", Row("Humidity").Distance);

        // The bars use the scales and colours of the night's tiles.
        var tile = Tonight.Tiles(await NightOfChaptersAsync()).Single(t => t.Label == "Cloud").Gauge!;
        Assert.Equal((0.10, tile.Limit, SignalLevel.Green), (Row("Cloud").Gauge.Fill, Row("Cloud").Gauge.Limit, Row("Cloud").Gauge.Level));
    }

    [Fact]
    [Trait("Requirement", "COND-005")]
    public async Task The_meteogram_lays_the_hours_on_the_sunset_to_sunrise_axis_with_a_readout_for_each()
    {
        var result = await NightOfChaptersAsync();
        var page = WeatherPage.From(result);
        var m = page.Meteogram!;
        var t = result.Plan.Night.Twilight!;

        Assert.Equal((Local(t.SunsetUtc), Local(t.SunriseUtc)), (m.StartLabel, m.EndLabel));
        Assert.True(m.DarkFrom > 0 && m.DarkTo < 1 && m.DarkFrom < m.DarkTo);
        Assert.Equal(page.Hours.Count, m.Hours.Count);
        Assert.Equal(0.0, Math.Max(0, m.Hours[0].From), 9);                         // the first hour starts at or before sunset
        // The Moon in the keogram's stages, one after another across the axis; no target here, so never blocking (owner, 2026-10-31).
        Assert.Contains(m.Moon, s => s.Stage == KeogramMoonStage.Up);
        Assert.Contains(m.Moon, s => s.Stage == KeogramMoonStage.Below);
        Assert.DoesNotContain(m.Moon, s => s.Stage == KeogramMoonStage.Blocks);
        Assert.All(m.Moon.Zip(m.Moon.Skip(1)), p => Assert.Equal(p.First.To, p.Second.From, 9));

        var midnight = m.Hours.Single(h => h.Label == "00");
        Assert.Equal((8.0, 3.0, 5.0, 187.0), (midnight.Low, midnight.Mid, midnight.High, midnight.WindFromDeg));
        Assert.Equal("00:00 · cloud 10 % (low 8, mid 3, high 5) · air 5.0 °C, dew point -1.0 °C · humidity 60 % · wind 3 m/s from S · rain 0.0 mm",
            midnight.Readout);
    }
    // ---- Sky and Moon -----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_lays_out_the_twilight_stages_and_the_dark_window_on_one_axis()
    {
        var result = await PlanAsync();
        var page = SkyPage.From(result, null);
        var t = result.Plan.Night.Twilight!;

        Assert.Equal(new[] { "Civil dusk", "Nautical dusk", "Astronomical dusk", "Dark", "Astronomical dawn", "Nautical dawn", "Civil dawn" },
            page.Phases.Select(p => p.Name));
        Assert.Equal((Local(t.SunsetUtc), Local(t.CivilDuskUtc)), (page.Phases[0].From, page.Phases[0].To));
        Assert.Equal(("19:47", "05:47"), (page.Phases[3].From, page.Phases[3].To));
        Assert.Equal((Local(t.CivilDawnUtc), Local(t.SunriseUtc)), (page.Phases[6].From, page.Phases[6].To));
        Assert.Equal((Local(t.SunsetUtc), Local(t.SunriseUtc)), (page.StartLabel, page.EndLabel));

        // The stages tile the axis from sunset (0) to sunrise (1), and the darker a stage's sky the more ink it gets, the dark window the most.
        Assert.Equal(0.0, page.Phases[0].Start, 9);
        Assert.Equal(1.0, page.Phases[^1].End, 9);
        for (var i = 1; i < page.Phases.Count; i++)
            Assert.Equal(page.Phases[i - 1].End, page.Phases[i].Start, 9);
        Assert.True(page.Phases[0].Darkness < page.Phases[1].Darkness && page.Phases[1].Darkness < page.Phases[2].Darkness
            && page.Phases[2].Darkness < page.Phases[3].Darkness);
        Assert.Equal(1.0, page.Phases[3].Darkness);
        Assert.Equal(page.Phases.Select(p => p.Darkness), page.Phases.Reverse().Select(p => p.Darkness));   // dusk and dawn alike
        // The night is the nautical dark, 19:09 to 06:24; broadband has the astronomical dark inside it (#243, golden data).
        Assert.Equal("11.2 h dark, 19:09–06:24, broadband 10.0 h", page.DarkText);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_gives_the_moon_phase_rise_and_set_and_when_it_is_up()
    {
        var result = await PlanAsync();
        var page = SkyPage.From(result, null);
        var moon = result.Plan.Night.Moon;

        Assert.Equal("80 % lit, waxing gibbous", page.MoonText);
        Assert.Equal(0.8, page.MoonGauge.Fill, 2);
        Assert.Null(page.MoonGauge.Level);                                                     // the Moon is not good or bad by itself
        Assert.Equal(string.Join(", ", moon.RiseUtc.Select(r => "rises " + Local(r)).Concat(moon.SetUtc.Select(s => "sets " + Local(s)))),
            page.MoonRiseSet);
        // The Moon in the same stages as the meteogram (owner, 2026-10-31): one shared rule, so the two pages never disagree.
        Assert.Contains(page.Moon, span => span.Stage == KeogramMoonStage.Up);
        Assert.All(page.Moon, span => Assert.True(span.From >= 0 && span.To <= 1 && span.From < span.To));
        Assert.Equal(WeatherNight.MoonStages(result.Plan.Night), page.Moon);
        Assert.Null(page.Separation);                                                          // no target picked
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_says_how_close_the_moon_comes_to_the_selected_target()
    {
        var result = await PlanAsync();
        var picks = PickScreen.From(result);
        var row = picks.Rows.First(r => r.Id == "NGC0224");
        // The Moon is 80% lit and up until 02:50, so the distance is the closest approach while it could block (#113).
        var closest = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224").Sky!.ClosestBlockingMoonDeg!.Value;

        var page = SkyPage.From(result, row);

        // The limit is the night's Moon avoidance angle (#250): 43° for this 80% Moon, the same number the engine blocked with.
        var avoidance = result.Plan.Night.Moon.AvoidanceDeg!.Value;
        Assert.Equal(43, Math.Round(avoidance));
        Assert.Equal($"NGC0224: the Moon comes within {Math.Floor(closest):0}° while up and lit; broadband needs 43° or more", page.Separation);
        Assert.Equal(closest / 180.0, page.SeparationGauge!.Fill, 6);
        Assert.Equal(avoidance / 180.0, page.SeparationGauge.Limit!.Value, 6);
        Assert.Equal("43° limit tonight", page.SeparationLimit);
        Assert.Equal(row.Moon!.Level, page.SeparationGauge.Level);                              // the same signal as the chip on the row
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_names_tonights_moon_free_window_and_marks_it_on_the_strip()
    {
        var result = await PlanAsync();
        var night = result.Plan.Night;
        var page = SkyPage.From(result, null);

        // The Moon (80 % lit) sets at about 02:50 and stays down until astronomical dawn at 05:47 (#201); Moon-free time is
        // broadband's, so it ends there and not at nautical dawn (#243).
        var free = Assert.Single(SkyMoon.MoonFree(result));
        Assert.InRange((free.From - night.Moon.SetUtc.Single(s => s > night.DuskUtc)).TotalMinutes, -6, 6);
        Assert.Equal(night.AstronomicalDawnUtc, free.To);
        Assert.Equal(FormattableString.Invariant($"Moon-free {Local(free.From)}–05:47, {(free.To - free.From).TotalHours:0.0} h"), page.MoonFreeText);

        // The same stretch on the strip's axis, inside the dark window and where the Moon lane says it is down.
        var span = Assert.Single(page.MoonFree);
        Assert.Equal(page.Phases[3].End, span.To, 6);
        Assert.Contains(page.Moon, m => m.Stage == KeogramMoonStage.Below && m.From <= span.From + 0.02 && m.To >= span.To - 0.02);
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_says_where_the_moon_rises_and_sets_and_when_it_clears_the_horizon()
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "horizons", "home.json"), """
            { "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2020-01-01",
              "points": [ { "azimuth": 0, "altitude": 10 }, { "azimuth": 360, "altitude": 10 } ] } ] }
            """);
        var result = await PlanAsync();
        var moon = result.Plan.Night.Moon;

        var (text, marks) = SkyMoon.MoonHorizon(result);

        // The Moon sets in the west and goes behind a 10° horizon before it does (#204).
        var set = moon.SetUtc.Single(s => s > result.Plan.Night.DuskUtc);
        var setMark = marks.Single(m => m.Utc == set);
        Assert.InRange(setMark.Azimuth, 225, 315);
        Assert.Contains($"sets {Local(set)} in the {SkyMoon.CompassName(setMark.Azimuth)}", text);
        var behind = marks.Single(m => m.Label.StartsWith("goes behind") && m.Utc < set && m.Utc > set.AddHours(-6));
        Assert.Equal(10.0, behind.Altitude, 1);
        Assert.Contains($"goes behind your horizon at {Local(behind.Utc)} (10° there)", text);
        Assert.Equal(marks.OrderBy(m => m.Utc).Select(m => m.Utc), marks.Select(m => m.Utc));
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_maps_the_moon_and_the_selected_target_over_the_horizon()
    {
        var result = await PlanAsync();
        var row = PickScreen.From(result).Rows.First(r => r.Id == "NGC0224");
        var sky = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224").Sky!;

        var map = SkyPage.From(result, row).Map!;

        Assert.Equal("NGC0224", map.TargetName);
        Assert.NotEmpty(map.MoonPath);
        Assert.NotEmpty(map.TargetPath);
        Assert.All(map.MoonPath.Concat(map.TargetPath).SelectMany(p => p), p => Assert.True(p.X is >= 0 and <= 1 && p.Y is >= 0 and <= 1));
        // No path jumps across the chart: a step past north starts a new piece (#203).
        Assert.All(map.MoonPath.Concat(map.TargetPath), path =>
            Assert.All(path.Zip(path.Skip(1)), pair => Assert.True(Math.Abs(pair.First.X - pair.Second.X) < 0.5)));
        // Without a horizon file nothing hides the sky; the flat minimum is a line, so the Moon low in the south still shows.
        Assert.Empty(map.Horizon);
        Assert.Equal(30.0 / 90.0, map.Minimum!.Value, 6);
        Assert.Contains(map.MoonPath.SelectMany(p => p), p => p.Y < 30.0 / 90.0);
        Assert.NotEmpty(map.TargetHours);

        // The closest approach while both are up is never closer than the engine's closest anywhere in the dark.
        var degrees = int.Parse(map.ClosestTarget!.Label.Split('°')[0]);
        Assert.True(degrees >= Math.Floor(sky.ClosestMoonDeg!.Value) - 1, $"{degrees} against {sky.ClosestMoonDeg}");
        Assert.Equal("Moon", map.ClosestMoon!.Label);

        Assert.Null(SkyPage.From(result, null).Map!.TargetName);                                // no target picked: the Moon alone
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_gives_the_moons_age_next_phases_and_distance()
    {
        var result = await PlanAsync();
        var facts = MoonMonth.At(result.Plan.Night.Night.SearchStartUtc.AddHours(12));

        var page = SkyPage.From(result, null);

        // #205: the age at local midnight, and the next four phases in their order around the month, each with its picture.
        Assert.StartsWith(FormattableString.Invariant($"Day {facts.AgeDays:0.0} of {facts.LunationDays:0.0}; "), page.AgeText);
        Assert.Equal(facts.AgeDays / facts.LunationDays, page.AgeGauge!.Fill, 6);
        Assert.Equal(4, page.NextPhases.Count);
        var names = new[] { "New Moon", "First quarter", "Full Moon", "Last quarter" };
        var firstIndex = Array.IndexOf(names, page.NextPhases[0].Name);
        Assert.Equal(Enumerable.Range(0, 4).Select(i => names[(firstIndex + i) % 4]), page.NextPhases.Select(p => p.Name));
        Assert.All(page.NextPhases, p => Assert.Equal(p.Name switch { "New Moon" => 0.0, "Full Moon" => 1.0, _ => 0.5 }, p.Fraction));
        Assert.Equal(page.NextPhases.Select(p => p.Name == "Last quarter"), page.NextPhases.Select(p => p.Waning));

        // #206: the distance to 100 km, the size against the average, and the next perigee and apogee in time order.
        Assert.StartsWith(SkyMoon.Km(facts.DistanceKm) + " away, ", page.DistanceText);
        Assert.Matches(@"(\d+ % (larger|smaller) than average|the average size)$", page.DistanceText);
        Assert.Equal((SkyMoon.FarthestKm - facts.DistanceKm) / (SkyMoon.FarthestKm - SkyMoon.ClosestKm), page.DistanceGauge!.Fill, 6);
        Assert.Matches(@"^(Perigee|Apogee) \w{3} \d+ \w{3}, [\d ]+ km; (Perigee|Apogee) ", page.ApsisText);
        Assert.Equal("384 400 km", SkyMoon.Km(384_412));
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Sky_and_Moon_shows_the_month_ahead_and_the_dark_hours_over_the_coming_weeks()
    {
        var result = await PlanAsync();
        var nights = MoonAhead.Compute(result);

        var ahead = MoonAhead.From(result, nights);

        // #200: thirty nights from the chosen one, each with its picture and its Moon-free stretches inside its dark window.
        Assert.Equal(MoonAhead.MonthNights, ahead.Month.Count);
        Assert.True(ahead.Month[0].Chosen);
        Assert.Equal("21", ahead.Month[0].Day);
        Assert.All(ahead.Month, n =>
        {
            Assert.True(n.DarkFrom >= 0 && n.DarkTo <= 1 && n.DarkFrom < n.DarkTo);
            Assert.All(n.Free, f => Assert.True(f.From >= n.DarkFrom - 1e-9 && f.To <= n.DarkTo + 1e-9));
        });
        // Tonight's Moon-free hours are the same as Sky and Moon gives for tonight, within the five-minute sampling.
        var tonight = SkyMoon.MoonFree(result).Sum(f => (f.To - f.From).TotalHours);
        Assert.InRange(nights[0].MoonFreeHours - tonight, -0.1, 0.1);
        Assert.Matches(@"^(Tonight has|Next night with 6 h Moon-free:|No night in the next 30)", ahead.NextMoonFree);

        // #202: twelve weeks of dark hours, longer towards the winter solstice from Prague in October.
        Assert.Equal(MoonAhead.WeekNights, ahead.DarkHours.Count);
        Assert.True(ahead.DarkHours[^1] > ahead.DarkHours[0]);
        Assert.StartsWith(FormattableString.Invariant($"{nights[0].DarkHours:0.0} h dark tonight"), ahead.DarkTrend);
        Assert.All(ahead.Weeks, w => Assert.InRange(w.At, 0, 1));
    }

    // ---- Site -------------------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Site_gives_the_location_and_the_flat_limit_without_a_horizon()
    {
        var page = SitePage.From(await PlanAsync());

        Assert.Equal("home", page.Name);
        Assert.Equal("50.0755° N, 14.4378° E", page.Coordinates);
        Assert.Equal("250 m", page.Elevation);
        Assert.Equal("Europe/Prague", page.TimeZone);
        Assert.Equal("permanent", page.Pier);
        Assert.Equal("No horizon file: targets must be 30° up everywhere.", page.Horizon);
        Assert.Equal("30° flat", page.LimitShort);                                           // #388: the Limit row is a value, not a paragraph
        Assert.All(page.Limit, p => Assert.Equal(30.0, p.AltitudeDeg, 6));
        Assert.Equal(30.0, page.FlatMinimumDeg);
        Assert.Equal(45, page.StripTopDeg);
        Assert.Equal("not set", page.SkyDarkness);
        Assert.Null(page.Landscape);
        Assert.Null(page.LandscapeText);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public async Task Site_draws_one_limit_the_horizon_raised_to_the_floor_and_drops_the_minimum_altitude()
    {
        WriteHorizon("""[ { "azimuth": 0, "altitude": 10 }, { "azimuth": 180, "altitude": 40 } ]""");

        var page = SitePage.From(await PlanAsync());

        Assert.Equal("Horizon from 2020-01-01, 2 points, 10° to 40°. The limit is the higher of it and the 20° floor; it replaces the 30° minimum altitude.", page.Horizon);
        Assert.Equal("horizon 10° to 40°", page.LimitShort);
        Assert.Equal(361, page.Limit.Count);                                               // every degree, 0 to 360
        Assert.Equal(20, page.Limit[0].AltitudeDeg, 6);                                      // 10° of Horizon, raised to the floor
        Assert.Equal(40, page.Limit[180].AltitudeDeg, 6);
        Assert.Equal(25, page.Limit[90].AltitudeDeg, 6);                                     // east, halfway between the points
        Assert.Null(page.FlatMinimumDeg);                                                    // no dashed 30° line: it does not apply
        Assert.Equal(60, page.StripTopDeg);                                                  // 40° plus room, to the next 15° step
    }

    [Fact]
    [Trait("Requirement", "COND-002")]
    public async Task Site_scores_the_open_sky_and_names_the_lowest_and_highest_directions()
    {
        var flat = SitePage.From(await PlanAsync());
        Assert.Equal(5, flat.OpenSky.Value);                                                 // a flat 30° leaves half the sky
        Assert.Equal(SignalLevel.Yellow, flat.OpenSky.Level);
        Assert.Equal("50 % of the sky is above the limit", flat.OpenSky.Detail);

        WriteHorizon("""[ { "azimuth": 0, "altitude": 10 }, { "azimuth": 180, "altitude": 40 } ]""");
        var result = await PlanAsync();
        var page = SitePage.From(result);

        Assert.Equal("Lowest N 20°, highest S 38°", page.SectorsText);                         // the north is at the 20° floor                         // the mean over each 45° sector
        Assert.Equal(SiteSky.OpenScore(SiteSky.OpenFraction(result.Site, result.Plan.Night.Night.LocalDate)), page.OpenSky.Value);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public async Task Site_gives_the_declination_reach_and_marks_the_current_target()
    {
        var result = await PlanAsync();
        var row = PickScreen.From(result).Rows.First(r => r.Id == "NGC3031");

        var page = SitePage.From(result, row);

        // Prague at 50° N over a flat 30°: south of -10° never clears it; from +70° it never sets.
        Assert.Equal(181, page.Reach.Count);
        Assert.Equal(0, page.Reach.Single(r => r.DeclinationDeg == -15).Hours);
        Assert.True(page.Reach.Single(r => r.DeclinationDeg == 75).NeverSets);
        Assert.Equal(SignalLevel.Green, page.Reach.Single(r => r.DeclinationDeg == 40).Level);
        Assert.Equal("Clears the limit from −9°", page.ReachText[0]);
        Assert.Equal("Never sets from +70°", page.ReachText[^1]);
        // #388: the same three declinations are named lines on the chart, lowest first, and the target's line says its hours.
        Assert.Equal(new[] { "clears −9°", "6 h from +4°", "never sets +70°" }, page.ReachTicks.Select(t => t.Label));
        Assert.Equal(new[] { ReachTickKind.Clears, ReachTickKind.Full, ReachTickKind.NeverSets }, page.ReachTicks.Select(t => t.Kind));

        var marker = page.Marker!;
        Assert.Equal("NGC3031", marker.Name);
        Assert.Equal(69.07, marker.DeclinationDeg, 2);
        Assert.Equal("NGC3031 at +69°: up to 21.3 h above the limit in a turn of the sky", marker.Text);  // it dips to 29° under the pole
        Assert.Equal(361, marker.Circle.Count);
        Assert.Null(SitePage.From(result).Marker);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public async Task Site_gives_tonights_cost_of_the_limit_for_the_current_target_then_the_recent_ones()
    {
        WriteHorizon("""[ { "azimuth": 0, "altitude": 10 }, { "azimuth": 180, "altitude": 40 } ]""");
        var result = await PlanAsync();
        var row = PickScreen.From(result).Rows.First(r => r.Id == "NGC3031");

        var page = SitePage.From(result, row, new[] { "NGC0224", "NGC3031", "NOT-IN-PLAN" });

        Assert.Equal(new[] { "NGC3031", "NGC0224" }, page.Costs.Select(c => c.Name.Split(' ')[0]));
        Assert.True(page.Costs[0].IsCurrent);
        Assert.False(page.Costs[1].IsCurrent);
        var dark = (result.Plan.Night.DawnUtc!.Value - result.Plan.Night.DuskUtc!.Value).TotalHours;
        Assert.Equal(FormattableString.Invariant($"Tonight in the dark, {dark:0.0} h: clear of the limit, behind it"), page.CostsHeading);

        var costs = SiteSky.Tonight(result.Site, result.Plan.Night, result.Plan.Picks.Where(p => p.Target.Id is "NGC3031" or "NGC0224").OrderByDescending(p => p.Target.Id).Select(p => p.Target).ToList());
        Assert.Equal(costs[0].ClearHours / dark, page.Costs[0].ClearShare, 6);
        Assert.Equal(costs[0].BehindHours / dark, page.Costs[0].BehindShare, 6);
        Assert.Equal(FormattableString.Invariant($"{costs[0].ClearHours:0.0} h clear, {costs[0].BehindHours:0.0} h behind"), page.Costs[0].Text);
    }

    [Fact]
    public async Task Site_names_the_stellarium_landscape_it_draws()
    {
        var landscape = new Planner.Data.StellariumLandscape("Asterly home (photo)", "pano.png", 45, -90, 0, "folder");

        var page = SitePage.From(await PlanAsync(), landscape: landscape);

        Assert.Same(landscape, page.Landscape);
        Assert.Equal("Stellarium landscape \"Asterly home (photo)\"", page.LandscapeText);
    }

    private void WriteHorizon(string points)
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "horizons", "home.json"),
            $$"""{ "schemaVersion": 1, "horizons": [ { "effectiveFrom": "2020-01-01", "points": {{points}} } ] }""");
    }
}

/// <summary>The Site page's further parts (#212 to #219): paths, horizon history, sky darkness scale, light domes, meridian, year, comparison.</summary>
public sealed class SitePagePartsTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private Task<PlanResult> PlanAsync(string site = "home") =>
        new PlanService().RunAsync(new PlanRequest(_fixture.Folder, site, TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue()));

    private void WriteSite(string name, string extra = "", double latitude = 50.0755)
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "sites"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "sites", name + ".json"), FormattableString.Invariant($$"""
            { "schemaVersion": 1, "name": "{{name}}", "latitude": {{latitude}}, "longitude": 14.4378, "elevationM": 250,
              "timeZone": "Europe/Prague"{{extra}} }
            """));
    }

    private void WriteHorizons(string json)
    {
        Directory.CreateDirectory(Path.Combine(_fixture.Folder, "horizons"));
        File.WriteAllText(Path.Combine(_fixture.Folder, "horizons", "home.json"), $$"""{ "schemaVersion": 1, "horizons": [ {{json}} ] }""");
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public async Task Tonights_paths_run_from_dusk_to_dawn_with_their_hours_and_say_where_they_clear_the_limit()
    {
        var result = await PlanAsync();
        var row = PickScreen.From(result).Rows.First(r => r.Id == "NGC0224");

        var page = SitePage.From(result, row);

        var path = page.TargetPath!;
        Assert.Equal("NGC0224", path.Name);
        var pick = result.Plan.Picks.Single(p => p.Target.Id == "NGC0224");
        var dark = pick.Sky!.TimesUtc.Select((t, i) => (t, i)).Where(x => x.t >= result.Plan.Night.DuskUtc && x.t <= result.Plan.Night.DawnUtc).ToList();
        Assert.Equal(dark.Count, path.Points.Count);
        Assert.All(path.Points.Zip(dark), z => Assert.Equal(pick.Sky.TargetAltitudeDeg[z.Second.i] >= 30, z.First.Clear));
        Assert.Contains(path.Points, p => p.Clear);
        Assert.All(path.Hours, h => Assert.Matches("^[0-2][0-9]$", h.Label));
        Assert.InRange(path.Hours.Count, 8, 12);                                             // about one per hour of a 10 h dark

        Assert.Equal("Moon", page.MoonPath!.Name);
        Assert.Null(SitePage.From(result).TargetPath);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public async Task Older_horizons_are_outlines_with_their_date_and_open_sky()
    {
        WriteHorizons("""
            { "effectiveFrom": "2020-01-01", "points": [ { "azimuth": 0, "altitude": 10 }, { "azimuth": 180, "altitude": 10 } ] },
            { "effectiveFrom": "2025-01-01", "points": [ { "azimuth": 0, "altitude": 20 }, { "azimuth": 180, "altitude": 20 } ] }
            """);

        var page = SitePage.From(await PlanAsync());

        var older = Assert.Single(page.History);
        Assert.Equal("2020-01-01", older.Label);
        Assert.All(older.Points, p => Assert.Equal(10, p.AltitudeDeg, 6));
        Assert.Equal("From 2020-01-01: 83 % open", older.Text);                              // 1 - sin 10°
        Assert.Equal(20, page.Limit[0].AltitudeDeg, 6);
    }

    [Theory]
    [InlineData("""{ "kind": "manualBortle", "value": 6, "source": "manual" }""", 6, SignalLevel.Yellow, "Bortle 6")]
    [InlineData("""{ "kind": "manualBortle", "value": 3, "source": "manual" }""", 3, SignalLevel.Green, "Bortle 3")]
    [InlineData("""{ "kind": "measuredSqm", "value": 18.5, "source": "manual" }""", 7, SignalLevel.Red, "SQM 18.50, about Bortle 7")]
    [InlineData("""{ "kind": "modelledSqm", "value": 21.2, "source": "computed" }""", 4, SignalLevel.Green, "SQM 21.20, about Bortle 4")]
    public void Sky_darkness_sits_on_the_bortle_scale_with_the_engines_dark_rule(string json, double bortle, SignalLevel level, string text)
    {
        var site = Planner.Data.SiteFile.Parse($$"""
            { "schemaVersion": 1, "name": "x", "latitude": 50, "longitude": 14, "elevationM": 0, "timeZone": "Europe/Prague", "skyDarkness": {{json}} }
            """);

        var scale = SitePage.DarknessOf(site.SkyDarkness)!;

        Assert.Equal((bortle, level, text), (scale.Bortle, scale.Level, scale.Text));
        Assert.Null(SitePage.DarknessOf(null));
    }

    [Fact]
    public async Task Light_domes_and_the_meridian_come_from_the_site()
    {
        WriteSite("home", """, "lightDomes": [ { "name": "Praha", "azimuth": 300, "width": 40 } ]""");
        WriteHorizons("""{ "effectiveFrom": "2020-01-01", "points": [ { "azimuth": 0, "altitude": 10 }, { "azimuth": 180, "altitude": 40 } ] }""");

        var page = SitePage.From(await PlanAsync());

        Assert.Equal(new LightDome("Praha", 300, 40), Assert.Single(page.LightDomes));
        Assert.Equal("S 40°, N 20°", page.MeridianText);                    // the north is 10° of Horizon, raised to the floor
    }

    [Fact]
    public async Task The_year_gives_every_nights_dark_and_says_when_there_is_no_astronomical_night()
    {
        var result = await PlanAsync();

        var year = SitePage.From(result).Year!;

        Assert.Equal(365, year.Hours.Count);
        Assert.Equal(12, year.Months.Count);
        Assert.Equal("Jan", year.Months[0].Label);
        Assert.Equal((293 + 0.5) / 365, year.TonightAt, 6);                                  // 21 October is day 294
        var tonight = result.Plan.Night;
        // The year counts the astronomical dark, the part of tonight's nautical night that broadband uses (#243).
        Assert.Equal((tonight.AstronomicalDawnUtc!.Value - tonight.AstronomicalDuskUtc!.Value).TotalHours, year.Hours[293], 3);
        Assert.Contains(year.Hours, h => h == 0);                                            // Prague at 50° N has white nights in June
        Assert.Matches(@"^Longest dark 1\d\.\d h on 2[0-9] Dec; no astronomical night from \d+ (May|Jun) to \d+ (Jul|Aug)$", year.Text);
    }

    [Fact]
    [Trait("Requirement", "PICK-006")]
    public async Task A_second_site_is_compared_tonight_on_one_scale()
    {
        WriteSite("south", latitude: 40);
        var result = await PlanAsync();
        var other = Planner.Data.SiteFile.Load(_fixture.Folder, "south");
        var row = PickScreen.From(result).Rows.First(r => r.Id == "NGC3031");

        var comparison = SiteComparison.From(result, other, row, new[] { "NGC0224" });

        Assert.Equal("south", comparison.Name);
        Assert.Equal(new[] { "NGC3031", "NGC0224" }, comparison.Rows.Select(r => r.Name.Split(' ')[0]));
        Assert.Equal(5, comparison.OpenSky.Value);
        Assert.Matches(@"^south: open sky 5 / 10, 50 % above its limit\. Dark tonight: home \d+\.\d h, south \d+\.\d h\.$", comparison.Summary);
        Assert.Equal(("home", "south"), (comparison.Rows[0].HereName, comparison.Rows[0].ThereName));
        // M81 at +69° is circumpolar over 30° at 50° N but not at 40° N, so it clears the limit for less of the night in the south.
        Assert.True(comparison.Rows[0].There.ClearShare < comparison.Rows[0].Here.ClearShare);
        Assert.All(comparison.Rows, r => Assert.InRange(r.Here.ClearShare + r.Here.BehindShare, 0, 1.000001));
    }
}
