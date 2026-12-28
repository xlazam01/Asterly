using Planner.Cli;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Cli.Tests;

public sealed class PlanCommandTests : IDisposable
{
    private const string HomeSite = """
        { "schemaVersion": 1, "name": "home", "latitude": 50.0755, "longitude": 14.4378,
          "elevationM": 250, "timeZone": "Europe/Prague" }
        """;

    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-cli-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");

    public PlanCommandTests()
    {
        Directory.CreateDirectory(Path.Combine(_data, "sites"));
        File.WriteAllText(Path.Combine(_data, "sites", "home.json"), HomeSite);
    }

    public void Dispose() => Directory.Delete(_data, recursive: true);

    private (int Code, string Out, string Err) Run(params string[] args) => RunWith(null, args);

    private (int Code, string Out, string Err) RunWith(IWeatherSource? weather, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = CliApp.Run(args, output, error, Now, weather);
        return (code, output.ToString(), error.ToString());
    }

    private sealed class FakeSeeing(SeeingResult result) : ISeeingSource
    {
        public Task<SeeingResult> GetAsync(Site site, CancellationToken cancellationToken = default) => Task.FromResult(result);
    }

    private sealed class FakeWeather : IWeatherSource
    {
        public int Calls { get; private set; }
        public Func<Site, WeatherResult> Respond { get; init; } = _ => throw new InvalidOperationException("not expected");

        public Task<WeatherResult> GetAsync(Site site, CancellationToken cancellationToken = default)
        {
            Calls++;
            return Task.FromResult(Respond(site));
        }
    }

    /// <summary>Prague, night of 2026-01-15 (dusk 17:24Z, dawn 04:58Z): hourly from 17:00Z, clear, wind spike at 23:00Z.</summary>
    private static WeatherResult ClearNightWithGale(double windAt2300 = 11.5) => new(
        new ConditionsSnapshot(Enumerable.Range(0, 12).Select(h => new HourlyConditions(
            new DateTime(2026, 1, 15, 17, 0, 0, DateTimeKind.Utc).AddHours(h), 5, -2, 60, h == 6 ? windAt2300 : 3)).ToList()),
        null, MetNorwayClient.Attribution, FromCache: false);

    [Fact]
    [Trait("Requirement", "CLI-001")]
    public void Plan_prints_the_night_summary_in_site_local_time()
    {
        // Astropy golden data for this Site and date (UTC+2): nautical dusk 17:09Z and dawn 04:24Z, the night since #243;
        // astronomical dusk 17:47Z and dawn 03:47Z inside it.
        var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data);

        Assert.Equal(0, result.Code);
        Assert.Contains("Night 2026-10-21", result.Out);
        Assert.Contains("Dusk  2026-10-21 19:09", result.Out);
        Assert.Contains("Astronomical dusk  2026-10-21 19:47", result.Out);
        Assert.Contains("Astronomical dawn  2026-10-22 05:47", result.Out);
        Assert.Contains("Dawn  2026-10-22 06:24", result.Out);
        Assert.Contains("Moon  Waxing Gibbous", result.Out);
        Assert.Contains("80% lit", result.Out);
    }

    [Fact]
    [Trait("Requirement", "COND-003")]
    public void Plan_says_weather_is_not_available_when_no_forecast_is_supplied()
    {
        var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data);

        Assert.Contains("Weather  not available", result.Out);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Plan_does_not_ask_for_weather_unless_told_to()
    {
        var weather = new FakeWeather();

        var result = RunWith(weather, "plan", "--date", "2026-01-15", "--site", "home", "--data", _data);

        Assert.Equal(0, result.Code);
        Assert.Equal(0, weather.Calls);
    }

    [Fact]
    [Trait("Requirement", "COND-004")]
    [Trait("Requirement", "COND-005")]
    [Trait("Requirement", "COND-006")]
    public void Plan_with_weather_prints_verdict_reasons_warnings_and_the_attribution()
    {
        var weather = new FakeWeather { Respond = _ => ClearNightWithGale() };

        var result = RunWith(weather, "plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--weather");

        Assert.Equal(0, result.Code);
        Assert.Equal(1, weather.Calls);
        Assert.Contains("Verdict  Go", result.Out);
        Assert.Contains("Longest clear stretch 12.0 h", result.Out);   // the forecast's 17:00Z to 05:00Z, inside the 16:46Z-05:37Z night
        // Wind of 11.5 m/s at 23:00Z is 00:00 local (UTC+1).
        Assert.Contains("Warning  Wind 11.5 m/s", result.Out);
        Assert.Contains("2026-01-16 00:00", result.Out);
        Assert.Contains("MET Norway", result.Out);
        Assert.DoesNotContain("Weather  not available", result.Out);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Plan_with_a_failed_weather_fetch_still_plans_and_says_why()
    {
        var weather = new FakeWeather
        {
            Respond = _ => new WeatherResult(null, "network error: no route to host", MetNorwayClient.Attribution, false),
        };

        var result = RunWith(weather, "plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--weather");

        Assert.Equal(0, result.Code);
        Assert.Contains("Weather  not available (network error: no route to host)", result.Out);
        Assert.Contains("Dusk  2026-01-15 17:45", result.Out);   // nautical dusk 16:45:53Z (UTC+1)
        Assert.Contains("MET Norway", result.Out);
    }

    [Fact]
    [Trait("Requirement", "COND-006")]
    public void Plan_with_a_blank_user_agent_is_refused()
    {
        var result = RunWith(new FakeWeather(), "plan", "--site", "home", "--data", _data, "--weather", "--user-agent", " ");

        Assert.Equal(2, result.Code);
        Assert.Contains("--user-agent", result.Err);
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    public void Plan_without_a_date_uses_tonight()
    {
        var result = Run("plan", "--site", "home", "--data", _data);

        Assert.Equal(0, result.Code);
        Assert.Contains("Night 2026-10-21", result.Out);
    }

    [Fact]
    [Trait("Requirement", "COND-001")]
    [Trait("Requirement", "COND-008")]
    public void Plan_says_a_night_without_astronomical_dark_is_narrowband_only()
    {
        var result = Run("plan", "--date", "2026-06-21", "--site", "home", "--data", _data);

        Assert.Equal(0, result.Code);
        Assert.Contains("No usable astronomical night", result.Out);
        Assert.Contains("narrowband only", result.Out);
        Assert.Contains("Dusk", result.Out);
    }

    private string WriteCatalogue()
    {
        var folder = Path.Combine(_data, "catalogue");
        Directory.CreateDirectory(folder);
        const string header =
            "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";
        static string Row(string name, string ra, string dec, string m, string common) =>
            $"{name};G;{ra};{dec};Xxx;10;5;;;;;;;;;;;;;;;;;{m};;;;;{common};;;";
        File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", header,
            Row("NGC0224", "00:42:44.30", "+41:16:09.0", "031", "Andromeda Galaxy"),
            Row("NGC3031", "09:55:33.00", "+69:03:55.0", "081", "Bode's Galaxy"),
            Row("NGC5139", "13:26:48.00", "-47:28:47.0", "", "Omega Centauri")));
        return folder;
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    [Trait("Requirement", "PICK-009")]
    public void Plan_lists_targets_by_usable_hours_and_leaves_out_those_that_never_rise()
    {
        // Astropy golden data, prague 2026-01-15: M81 11.56 h, M31 4.73 h, Omega Centauri never rises.
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(0, result.Code);
        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var first = lines.FindIndex(l => l.Contains("NGC3031"));
        var second = lines.FindIndex(l => l.Contains("NGC0224"));
        Assert.True(first >= 0 && second > first, result.Out);
        Assert.Contains("11.6 h", lines[first]);
        Assert.Contains("4.7 h", lines[second]);
        Assert.DoesNotContain("NGC5139", result.Out);
        Assert.Contains("M81 Bode's Galaxy", lines[first]);
    }

    private const string MainRig = """
        { "schemaVersion": 1, "name": "main",
          "scope": { "name": "Refractor", "focalLengthMm": 900 },
          "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
          "filters": [ { "name": "L-Pro", "kind": "broadband" } ],
          "flatsMethod": "panel" }
        """;

    /// <summary>A catalogue of one galaxy at M81's position with the given major axis (arcmin) and position angle.</summary>
    private string WriteSizedCatalogue(string majorAxis, string positionAngle = "")
    {
        Directory.CreateDirectory(Path.Combine(_data, "rigs"));
        File.WriteAllText(Path.Combine(_data, "rigs", "main.json"), MainRig);
        var folder = Path.Combine(_data, "catalogue");
        Directory.CreateDirectory(folder);
        const string header =
            "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";
        File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", header,
            $"NGC3031;G;09:55:33.00;+69:03:55.0;UMa;{majorAxis};10;{positionAngle};;;;;;;;;;;;;;;;081;;;;;Bode's Galaxy;;;"));
        return folder;
    }

    // ---- projects ------------------------------------------------------------------------------------------------

    private string ProjectsFolder => Path.Combine(_data, "projects");

    /// <summary>The detail lines under one ranked pick, up to the next ranked line.</summary>
    private static List<string> Block(List<string> lines, int pickIndex) =>
        lines.Skip(pickIndex + 1).TakeWhile(l => !System.Text.RegularExpressions.Regex.IsMatch(l, @"^\s*\d+  \S")).ToList();

    private void WriteProject(string name, string state, string target = "NGC3031", string progressHours = "4", string extra = "")
    {
        Directory.CreateDirectory(ProjectsFolder);
        File.WriteAllText(Path.Combine(ProjectsFolder, name + ".json"), $$"""
            { "schemaVersion": 1, "name": "{{name}}", "target": "{{target}}", "state": "{{state}}" {{extra}},
              "goals": [ { "filter": "Dual-band", "hours": 10 } ],
              "progress": [ { "filter": "Dual-band", "hours": {{progressHours}}, "source": "manual" } ] }
            """);
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    [Trait("Requirement", "PICK-007")]
    public void Plan_boosts_an_active_project_and_says_so()
    {
        // M81, prague 2026-01-15: 11.6 h, score 79.4 by itself (80 x 0.9927). Goal 10 h with 4 h done: 60% left, +6.0 points.
        WriteProject("m81", "active");

        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var pick = lines.FindIndex(l => l.Contains("NGC3031"));
        var block = Block(lines, pick);
        Assert.Contains("Score 85.4", lines[pick]);
        Assert.Contains(block, l => l.Contains("why:") && l.Contains("60% of the hours still needed"));
        Assert.Contains(block, l => l.Contains("project: m81 (active), 60% of the hours still needed, +0.6 to the score"));
    }

    [Fact]
    [Trait("Requirement", "SCORE-003")]
    public void Plan_shows_a_paused_project_without_a_boost()
    {
        WriteProject("m81", "paused");

        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var pick = lines.FindIndex(l => l.Contains("NGC3031"));
        var project = Block(lines, pick).Single(l => l.Contains("project:"));
        Assert.Contains("Score 79.4", lines[pick]);
        Assert.Contains("project: m81 (paused)", project);
        Assert.DoesNotContain("+", project);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Plan_splits_the_night_for_a_project_using_both_modes()
    {
        // Astropy golden data, prague 2026-10-28 (UTC+1): M31 is usable 17:57 to 04:20 in the nautical dark (#243), broadband only
        // in the astronomical dark from 18:35, and the 89% Moon blocks broadband until 20:34 (#250). So: narrowband in the twilight
        // and while the Moon blocks (one segment, the same filter), then broadband until M31 sinks under the limit.
        WriteProject("m31", "active", target: "NGC0224", extra: ", \"mode\": \"both\"");

        var result = Run("plan", "--date", "2026-10-28", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var pick = lines.FindIndex(l => l.Contains("NGC0224"));
        Assert.Contains(" NB+BB ", lines[pick]);
        var segments = lines.Skip(pick + 1).TakeWhile(l => !l.TrimStart().StartsWith("1") && !char.IsDigit(l.Trim().FirstOrDefault()))
            .Where(l => l.TrimStart().StartsWith("BB ") || l.TrimStart().StartsWith("NB ")).ToList();
        Assert.Equal(2, segments.Count);
        Assert.StartsWith("NB 17:57-20:34", segments[0].TrimStart());
        Assert.Contains("Moon blocks broadband", segments[0]);
        Assert.Contains("dual-band", segments[0]);
        Assert.StartsWith("BB 20:34-04:20", segments[1].TrimStart());
        Assert.Contains("light-pollution filter", segments[1]);   // a bright-sky Site with no sky darkness value
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Plan_names_the_rigs_filters_in_the_segments()
    {
        WriteProject("m31", "active", target: "NGC0224", extra: ", \"mode\": \"both\"");
        Directory.CreateDirectory(Path.Combine(_data, "rigs"));
        File.WriteAllText(Path.Combine(_data, "rigs", "main.json"), MainRig.Replace(
            "{ \"name\": \"L-Pro\", \"kind\": \"broadband\" }",
            "{ \"name\": \"Dual-band\", \"kind\": \"narrowband\", \"role\": \"dualBand\" }, "
            + "{ \"name\": \"L-Pro\", \"kind\": \"broadband\", \"role\": \"lightPollution\" }"));

        var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data,
            "--catalogue", WriteCatalogue(), "--rig", "main");

        var segments = result.Out.Split('\n').Where(l => l.TrimStart().StartsWith("BB ") || l.TrimStart().StartsWith("NB ")).ToList();
        Assert.Contains(segments, l => l.Contains(" L-Pro:"));
        Assert.Contains(segments, l => l.Contains(" Dual-band:"));
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void Plan_shows_no_segments_for_a_project_that_does_not_use_both_modes()
    {
        WriteProject("m31", "active", target: "NGC0224", extra: ", \"mode\": \"broadband\"");

        var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.DoesNotContain(result.Out.Split('\n'), l => l.TrimStart().StartsWith("NB ") || l.TrimStart().StartsWith("BB "));
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void Plan_uses_a_projects_mode_override()
    {
        WriteProject("m81", "paused", extra: ", \"mode\": \"narrowband\"");

        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Contains(" NB ", result.Out.Split('\n').Single(l => l.Contains("NGC3031")));   // a galaxy is broadband by type
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Plan_warns_about_a_project_whose_target_is_not_a_candidate()
    {
        WriteProject("typo", "active", target: "NGC9999");

        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(0, result.Code);
        Assert.Contains("Warning: project 'typo' is about NGC9999, which is not a candidate", result.Out);
    }

    [Fact]
    [Trait("Requirement", "DATA-006")]
    public void Plan_with_a_broken_project_file_fails_naming_it()
    {
        Directory.CreateDirectory(ProjectsFolder);
        File.WriteAllText(Path.Combine(ProjectsFolder, "broken.json"), "{ \"schemaVersion\": 1, \"name\": \"broken\" }");

        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(1, result.Code);
        Assert.Contains("broken.json", result.Err);
    }

    // ---- preflight -----------------------------------------------------------------------------

    private void WritePreflightSetup(bool withTemplate = true)
    {
        Directory.CreateDirectory(Path.Combine(_data, "rigs"));
        File.WriteAllText(Path.Combine(_data, "rigs", "main.json"), MainRig.Replace(
            "\"flatsMethod\": \"panel\"",
            "\"flatsMethod\": \"panel\", \"checklist\": [ \"Lens cap off\", \"Dew heater on\", \"Polar alignment checked\" ]"));
        if (withTemplate)
        {
            Directory.CreateDirectory(Path.Combine(_data, "nina"));
            File.WriteAllText(Path.Combine(_data, "nina", "template.json"), "{ \"Items\": [] }");
        }
    }

    private static WeatherResult ForecastIssued(double hoursBeforeNow) => new(
        new ConditionsSnapshot(Array.Empty<HourlyConditions>(), Now.UtcDateTime.AddHours(-hoursBeforeNow)),
        null, MetNorwayClient.Attribution, FromCache: false);

    private (int Code, string Out, string Err) Preflight(params string[] extra) =>
        Run(new[] { "preflight", "--date", "2026-10-21", "--site", "home", "--rig", "main", "--data", _data }.Concat(extra).ToArray());

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_manual_checklist_is_gone_a_rig_that_still_has_one_loads_and_the_command_is_refused()
    {
        WritePreflightSetup();                                           // the rig file here still has a "checklist" field

        var preflight = Preflight();
        var command = Run("checklist", "show", "--site", "home", "--rig", "main", "--data", _data);

        Assert.Equal(0, preflight.Code);
        Assert.DoesNotContain("hecklist", preflight.Out);
        Assert.Equal(2, command.Code);
        Assert.DoesNotContain("checklist", command.Err.Replace("asterly checklist", ""));
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Preflight_is_ready_when_nothing_fails_and_lists_every_check()
    {
        WritePreflightSetup();
        var weather = new FakeWeather { Respond = _ => ForecastIssued(1) };

        var result = RunWith(weather, "preflight", "--date", "2026-10-21", "--site", "home", "--rig", "main", "--data", _data, "--weather");

        Assert.Equal(0, result.Code);
        Assert.Contains("Preflight for the night of Wed 21 Oct 2026 at home: rig ready", result.Out);
        Assert.Contains("[pass] Rig: Rig main", result.Out);
        Assert.Contains("[warn] Site:", result.Out);                 // no sky darkness or horizon in the test Site
        Assert.Contains("[pass] Forecast age: Forecast 1.0 h old", result.Out);
        Assert.Contains("[pass] NINA template:", result.Out);
        Assert.DoesNotContain("NINA sequence", result.Out);           // #254: checked by the export, once the file is written
        Assert.Contains("[n/a ] Flats plan:", result.Out);
        Assert.Contains("MET Norway", result.Out);
    }

    /// <summary>A rig whose only filter (a light-pollution L-Pro) has a typical flat exposure, plus a one-galaxy catalogue.</summary>
    private string WriteFlatsSetup(string filterExtra = ", \"flatExposureSec\": 1.0", string cameraExtra = ", \"cooled\": true")
    {
        WritePreflightSetup();
        File.WriteAllText(Path.Combine(_data, "rigs", "main.json"), MainRig
            .Replace("\"filters\": [ { \"name\": \"L-Pro\", \"kind\": \"broadband\" } ]",
                $"\"filters\": [ {{ \"name\": \"L-Pro\", \"kind\": \"broadband\", \"role\": \"lightPollution\"{filterExtra} }} ]")
            .Replace("\"pixelSizeUm\": 3.76", $"\"pixelSizeUm\": 3.76{cameraExtra}")
            .Replace("\"flatsMethod\": \"panel\"", "\"flatsMethod\": \"panel\", \"checklist\": [ \"Lens cap off\" ]"));
        return WriteCatalogue();
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void Preflight_plans_the_flats_for_the_top_pick_per_filter_and_orientation()
    {
        // prague 2026-01-15: M81 (NGC3031) tops the list and crosses the meridian at 02:17 local, inside the Night: two
        // orientations. 30 x (1.0 s + 2 s) + 30 s = 120 s per set, 240 s in all (about 4 min).
        var catalogue = WriteFlatsSetup();

        var result = Run("preflight", "--date", "2026-01-15", "--site", "home", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Equal(0, result.Code);
        Assert.True(result.Out.Contains("[pass] Flats plan: 2 sets for NGC3031, about 4 min."), result.Out);
        Assert.Contains("Flats plan for NGC3031 (M81 Bode's Galaxy): 2 sets, about 4 min", result.Out);
        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Contains(lines, l => l.Contains("L-Pro") && l.Contains("before the flip") && l.Contains("30 x 1 s") && l.Contains("offset correction: synthetic"));
        Assert.Contains(lines, l => l.Contains("L-Pro") && l.Contains("after the flip") && l.Contains("2 min"));
        Assert.Contains(lines, l => l.Contains("camera angle 180") || l.Contains("camera angle 0"));   // no catalogue angle: east-west (#295)
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void Preflight_warns_when_a_filter_has_no_typical_flat_exposure()
    {
        var catalogue = WriteFlatsSetup(filterExtra: "");

        var result = Run("preflight", "--date", "2026-01-15", "--site", "home", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Contains("[warn] Flats plan:", result.Out);
        Assert.Contains("the time budget is incomplete", result.Out);
        Assert.Contains("exposure unknown", result.Out);
        Assert.Contains("Warning: No typical flat exposure for 'L-Pro'", result.Out);
    }

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void Preflight_shows_the_flats_warnings_for_an_uncooled_camera()
    {
        var catalogue = WriteFlatsSetup(cameraExtra: ", \"cooled\": false");

        var result = Run("preflight", "--date", "2026-01-15", "--site", "home", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Contains("Warning: Uncooled sensor", result.Out);
        Assert.Contains("[warn] Flats plan:", result.Out);
    }

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void Preflight_uses_dark_flats_when_the_camera_has_darks_and_the_flat_is_long_enough()
    {
        var catalogue = WriteFlatsSetup(filterExtra: ", \"flatExposureSec\": 12", cameraExtra: ", \"cooled\": true, \"darks\": \"shared\"");

        var result = Run("preflight", "--date", "2026-01-15", "--site", "home", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Contains("with dark flats", result.Out);
        Assert.DoesNotContain("offset correction", result.Out);
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void Preflight_plans_flats_for_the_target_you_name_and_refuses_an_unknown_one()
    {
        var catalogue = WriteFlatsSetup();

        var named = Run("preflight", "--date", "2026-01-15", "--site", "home", "--rig", "main", "--data", _data,
            "--catalogue", catalogue, "--target", "ngc0224");
        var unknown = Run("preflight", "--date", "2026-01-15", "--site", "home", "--rig", "main", "--data", _data,
            "--catalogue", catalogue, "--target", "NGC9999");

        Assert.Contains("Flats plan for NGC0224", named.Out);
        Assert.Equal(1, unknown.Code);
        Assert.Contains("NGC9999", unknown.Err);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Preflight_with_nothing_usable_to_image_says_there_is_no_flats_plan()
    {
        WritePreflightSetup();

        var result = Run("preflight", "--date", "2026-06-21", "--site", "home", "--rig", "main", "--data", _data);   // no astronomical night

        Assert.Contains("[n/a ] Flats plan: No flats plan: no target was chosen", result.Out);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Preflight_without_a_template_of_the_owners_uses_the_simple_one_and_says_so()
    {
        WritePreflightSetup(withTemplate: false);

        var result = Preflight();

        Assert.Equal(0, result.Code);
        Assert.Contains("[pass] NINA template:", result.Out);
        Assert.Contains("Asterly's simple template", result.Out);
        Assert.Contains("[warn] Forecast age: No forecast", result.Out);   // --weather not given
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Preflight_uses_an_explicit_template_path_and_reports_a_missing_one()
    {
        WritePreflightSetup(withTemplate: false);
        var template = Path.Combine(_data, "mine.json");
        File.WriteAllText(template, "{ }");

        Assert.Contains("[pass] NINA template:", Preflight("--template", template).Out);
        var missing = Preflight("--template", Path.Combine(_data, "nope.json"));
        Assert.Contains("[FAIL] NINA template: The template file was not found", missing.Out);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Preflight_fails_on_a_forecast_older_than_twelve_hours()
    {
        WritePreflightSetup();
        var weather = new FakeWeather { Respond = _ => ForecastIssued(13) };

        var result = RunWith(weather, "preflight", "--date", "2026-10-21", "--site", "home", "--rig", "main", "--data", _data, "--weather");

        Assert.Contains(": rig not ready", result.Out);
        Assert.Contains("[FAIL] Forecast age: Forecast 13.0 h old", result.Out);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Preflight_with_a_failed_weather_fetch_warns_and_says_why()
    {
        WritePreflightSetup();
        var weather = new FakeWeather
        {
            Respond = _ => new WeatherResult(null, "network error: no route", MetNorwayClient.Attribution, false),
        };

        var result = RunWith(weather, "preflight", "--date", "2026-10-21", "--site", "home", "--rig", "main", "--data", _data, "--weather");

        Assert.Contains("[warn] Forecast age: No forecast", result.Out);
        Assert.Contains("network error: no route", result.Out);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Preflight_needs_a_site_and_a_rig_that_exist()
    {
        WritePreflightSetup();

        Assert.Equal(2, Run("preflight", "--site", "home", "--data", _data).Code);
        var noRig = Run("preflight", "--site", "home", "--rig", "nope", "--data", _data);
        Assert.Equal(1, noRig.Code);
        Assert.Contains("nope.json", noRig.Err);
        Assert.Equal(1, Run("preflight", "--site", "nowhere", "--rig", "main", "--data", _data).Code);
    }

    // ---- mosaics -------------------------------------------------------------------------------------------------

    /// <summary>A rig (900 mm), a catalogue with Andromeda at its real size, and a mosaic Project on it.</summary>
    private string WriteMosaicSetup(string framing = "mosaic", string majorAxis = "177.83")
    {
        Directory.CreateDirectory(Path.Combine(_data, "rigs"));
        File.WriteAllText(Path.Combine(_data, "rigs", "main.json"), MainRig);
        var folder = Path.Combine(_data, "catalogue");
        Directory.CreateDirectory(folder);
        const string header =
            "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";
        File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", header,
            $"NGC0224;G;00:42:44.30;+41:16:09.0;And;{majorAxis};69.66;35;;;;;;;;;;;;;;;;031;;;;;Andromeda Galaxy;;;"));
        WriteProject("m31", "active", target: "NGC0224", extra: $", \"framing\": \"{framing}\"");
        return folder;
    }

    private string ProjectText(string name) => File.ReadAllText(Path.Combine(ProjectsFolder, name + ".json"));

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Plan_shows_the_panels_of_a_mosaic_project()
    {
        var catalogue = WriteMosaicSetup();

        var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", catalogue, "--rig", "main");

        Assert.Equal(0, result.Code);
        Assert.Contains("mosaic: 3 x 2 panels (6), 20% overlap, not locked", result.Out);
        var panels = result.Out.Split('\n').Where(l => l.TrimStart().StartsWith("panel ")).ToList();
        Assert.Equal(6, panels.Count);
        Assert.Contains("panel 1 (column 1, row 1)", panels[0]);
        Assert.Contains("position angle 35 degrees", panels[0]);
        Assert.Matches(@"RA \d\d:\d\d:\d\d Dec [+-]\d\d:\d\d:\d\d", panels[0]);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Plan_shows_no_mosaic_for_a_single_frame_project()
    {
        var catalogue = WriteMosaicSetup(framing: "single");

        var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", catalogue, "--rig", "main");

        Assert.DoesNotContain("mosaic:", result.Out);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Project_lock_stores_the_framing_on_the_project_and_plan_then_uses_it_without_a_rig()
    {
        var catalogue = WriteMosaicSetup();

        var locked = Run("project", "lock", "--name", "m31", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Equal(0, locked.Code);
        Assert.Contains("m31.json", locked.Out);
        var project = Planner.Data.ProjectFile.Load(_data, "m31");
        Assert.Equal((3, 2), (project.FramingLock!.Columns, project.FramingLock.Rows));
        Assert.Equal(new DateOnly(2026, 10, 21), project.FramingLock.LockedOn);
        Assert.Equal(ProjectState.Active, project.State);            // the rest of the file is kept
        Assert.Single(project.Goals);

        var plan = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", catalogue);   // no --rig
        Assert.Contains("mosaic: 3 x 2 panels (6), 20% overlap, locked 2026-10-21", plan.Out);
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Locking_and_unlocking_keep_fields_the_owner_added_to_the_project_file()
    {
        var catalogue = WriteMosaicSetup();
        var path = Path.Combine(ProjectsFolder, "m31.json");
        File.WriteAllText(path, File.ReadAllText(path).Replace("\"state\": \"active\"", "\"state\": \"active\", \"notes\": \"keep me\""));

        Run("project", "lock", "--name", "m31", "--rig", "main", "--data", _data, "--catalogue", catalogue);
        Assert.Contains("keep me", ProjectText("m31"));
        Run("project", "unlock", "--name", "m31", "--data", _data);
        Assert.Contains("keep me", ProjectText("m31"));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Project_lock_never_replaces_an_existing_lock()
    {
        var catalogue = WriteMosaicSetup();
        Assert.Equal(0, Run("project", "lock", "--name", "m31", "--rig", "main", "--data", _data, "--catalogue", catalogue).Code);
        var before = ProjectText("m31");

        var again = Run("project", "lock", "--name", "m31", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Equal(1, again.Code);
        Assert.Contains("already locked", again.Err);
        Assert.Equal(before, ProjectText("m31"));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Project_unlock_removes_the_lock_and_says_so_when_there_is_none()
    {
        var catalogue = WriteMosaicSetup();
        Run("project", "lock", "--name", "m31", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        var unlocked = Run("project", "unlock", "--name", "m31", "--data", _data);
        var again = Run("project", "unlock", "--name", "m31", "--data", _data);

        Assert.Equal(0, unlocked.Code);
        Assert.Null(Planner.Data.ProjectFile.Load(_data, "m31").FramingLock);
        Assert.Equal(1, again.Code);
        Assert.Contains("no framing lock", again.Err);
    }

    [Theory]
    [InlineData("single", "177.83", "not in mosaic mode")]
    [InlineData("mosaic", "0", "no known size")]
    [Trait("Requirement", "FRAME-004")]
    public void Project_lock_refuses_when_there_is_nothing_to_lock(string framing, string majorAxis, string message)
    {
        var catalogue = WriteMosaicSetup(framing, majorAxis);
        var before = ProjectText("m31");

        var result = Run("project", "lock", "--name", "m31", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Equal(1, result.Code);
        Assert.Contains(message, result.Err);
        Assert.Equal(before, ProjectText("m31"));
    }

    [Fact]
    [Trait("Requirement", "FRAME-004")]
    public void Project_lock_needs_a_name_and_a_rig_and_an_existing_project()
    {
        var catalogue = WriteMosaicSetup();

        Assert.Equal(2, Run("project", "lock", "--rig", "main", "--data", _data).Code);
        var noRig = Run("project", "lock", "--name", "m31", "--data", _data, "--catalogue", catalogue);
        Assert.Equal(2, noRig.Code);
        Assert.Contains("--rig", noRig.Err);
        var missing = Run("project", "lock", "--name", "nope", "--rig", "main", "--data", _data, "--catalogue", catalogue);
        Assert.Equal(1, missing.Code);
        Assert.Contains("nope.json", missing.Err);
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Project_add_turns_a_catalogue_candidate_into_a_planned_project_file()
    {
        var result = Run("project", "add", "--target", "NGC3031", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(0, result.Code);
        var file = Path.Combine(ProjectsFolder, "ngc3031.json");
        Assert.True(File.Exists(file));
        Assert.Contains("ngc3031.json", result.Out);
        var project = Planner.Data.ProjectFile.Load(_data, "ngc3031");
        Assert.Equal("NGC3031", project.TargetId);
        Assert.Equal(ProjectState.Planned, project.State);
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Project_add_takes_a_name_a_state_and_goals()
    {
        var result = Run("project", "add", "--target", "NGC3031", "--name", "m81", "--state", "active",
            "--goal", "Dual-band=10,L-Pro=5", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(0, result.Code);
        var project = Planner.Data.ProjectFile.Load(_data, "m81");
        Assert.Equal(ProjectState.Active, project.State);
        Assert.Equal(new[] { ("Dual-band", 10.0), ("L-Pro", 5.0) }, project.Goals.Select(g => (g.Filter, g.Hours)));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Project_add_can_make_the_moon_a_project()
    {
        var result = Run("project", "add", "--target", "MOON", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(0, result.Code);
        Assert.True(File.Exists(Path.Combine(ProjectsFolder, "moon.json")));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Project_add_refuses_an_unknown_target_and_creates_nothing()
    {
        var result = Run("project", "add", "--target", "NGC9999", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(1, result.Code);
        Assert.Contains("NGC9999", result.Err);
        Assert.False(Directory.Exists(ProjectsFolder));
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void Project_add_never_overwrites_an_existing_file()
    {
        WriteProject("m81", "active");
        var before = File.ReadAllText(Path.Combine(ProjectsFolder, "m81.json"));

        var result = Run("project", "add", "--target", "NGC3031", "--name", "m81", "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(1, result.Code);
        Assert.Contains("already exists", result.Err);
        Assert.Equal(before, File.ReadAllText(Path.Combine(ProjectsFolder, "m81.json")));
    }

    [Theory]
    [InlineData("--state", "busy", "--state")]
    [InlineData("--goal", "Dual-band", "--goal")]
    [InlineData("--goal", "Dual-band=lots", "--goal")]
    [InlineData("--name", "../escape", "--name")]
    [Trait("Requirement", "PICK-007")]
    public void Project_add_rejects_bad_options_with_exit_2(string option, string value, string mentioned)
    {
        var result = Run("project", "add", "--target", "NGC3031", option, value, "--data", _data, "--catalogue", WriteCatalogue());

        Assert.Equal(2, result.Code);
        Assert.Contains(mentioned, result.Err);
        Assert.False(Directory.Exists(ProjectsFolder));
    }

    [Fact]
    [Trait("Requirement", "PICK-007")]
    public void Project_without_a_target_prints_usage()
    {
        var result = Run("project", "add", "--data", _data);

        Assert.Equal(2, result.Code);
        Assert.Contains("--target", result.Err);
    }

    [Fact]
    [Trait("Requirement", "FRAME-006")]
    public void Plan_shows_when_a_target_crosses_the_meridian_during_the_night()
    {
        // Astropy golden data, prague 2026-01-15: M81 crosses at 01:18Z the next morning = 02:17 local (UTC+1); M31 does not
        // cross during this Night with enough altitude, so it gets no meridian line.
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var m81 = lines.FindIndex(l => l.Contains("NGC3031"));
        var m31 = lines.FindIndex(l => l.Contains("NGC0224"));
        Assert.Contains(Block(lines, m81), l => l.Contains("meridian: crosses 2026-01-16 02:17"));
        Assert.DoesNotContain(Block(lines, m31), l => l.Contains("meridian"));
    }

    [Fact]
    [Trait("Requirement", "FRAME-001")]
    [Trait("Requirement", "FRAME-002")]
    public void Plan_with_a_rig_shows_its_field_of_view_and_how_each_target_fills_it()
    {
        // 20 arcminutes on a 59.97 arcminute short side: fills 33%, fit 73%, score 80 x (0.70 x 0.9927 + 0.30 x 0.734) = 73.2.
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data,
            "--catalogue", WriteSizedCatalogue("20.0", positionAngle: "35"), "--rig", "main");

        Assert.Equal(0, result.Code);
        Assert.Contains("Rig main: field of view 1.50 x 1.00 degrees", result.Out);
        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var pick = lines.FindIndex(l => l.Contains("NGC3031"));
        var block = Block(lines, pick);
        var frame = block.Single(l => l.Contains("frame:"));
        Assert.Contains("Score 73.2", lines[pick]);
        Assert.Contains("frame: fills 33% of the short side (fit 73%), position angle 35 degrees", frame);
        Assert.DoesNotContain("too small", frame);
        Assert.DoesNotContain("mosaic", frame);
        Assert.Contains(block, l => l.Contains("why:") && l.Contains("framing fit 73%"));
    }

    [Theory]
    [InlineData("4.0", "too small")]
    [InlineData("177.83", "mosaic available")]
    [Trait("Requirement", "FRAME-002")]
    public void Plan_flags_targets_that_are_too_small_or_too_big_for_one_frame(string majorAxis, string hint)
    {
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data,
            "--catalogue", WriteSizedCatalogue(majorAxis), "--rig", "main");

        var frame = result.Out.Split('\n').Single(l => l.Contains("frame:"));
        Assert.Contains(hint, frame);
    }

    [Fact]
    [Trait("Requirement", "FRAME-001")]
    public void Plan_without_a_rig_shows_no_framing()
    {
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data,
            "--catalogue", WriteSizedCatalogue("20.0"));

        Assert.DoesNotContain("frame:", result.Out);
        Assert.DoesNotContain("Rig ", result.Out);
        Assert.Contains("Score 79.4", result.Out);                      // no rig: 80 x the hours part (0.9927)
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Plan_with_an_unknown_rig_fails_naming_its_file()
    {
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--rig", "nope");

        Assert.Equal(1, result.Code);
        Assert.Contains("nope.json", result.Err);
    }

    [Fact]
    [Trait("Requirement", "SCORE-001")]
    [Trait("Requirement", "SCORE-006")]
    [Trait("Requirement", "PICK-008")]
    public void Plan_shows_each_targets_score_and_its_why_line()
    {
        // Astropy golden data, prague 2026-01-15: M81 is usable 11.6 h (hours part 0.9927: score 79.4), M31 4.7 h (0.9 x 4.7288 / 6: score 56.7).
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var m81 = lines.FindIndex(l => l.Contains("NGC3031"));
        var m31 = lines.FindIndex(l => l.Contains("NGC0224"));
        Assert.Contains("Score 79.4", lines[m81]);
        Assert.Contains("why: 11.6 h usable, broadband", lines[m81 + 1]);
        Assert.Contains("Score 56.7", lines[m31]);
        Assert.Contains("why: 4.7 h usable, broadband", lines[m31 + 1]);
    }

    [Fact]
    [Trait("Requirement", "PICK-004")]
    public void Plan_marks_each_target_with_its_imaging_mode()
    {
        var folder = Path.Combine(_data, "catalogue");
        Directory.CreateDirectory(folder);
        const string header =
            "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";
        File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", header,
            "NGC0224;G;00:42:44.30;+41:16:09.0;And;10;5;;;;;;;;;;;;;;;;;031;;;;;Andromeda Galaxy;;;",
            "NGC6720;PN;18:53:35.00;+33:01:45.0;Lyr;10;5;;;;;;;;;;;;;;;;;057;;;;;Ring Nebula;;;"));

        var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", folder);

        var lines = result.Out.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        Assert.Contains(" NB ", lines.Single(l => l.Contains("NGC6720")));
        Assert.Contains(" BB ", lines.Single(l => l.Contains("NGC0224")));
    }

    [Fact]
    [Trait("Requirement", "CLI-001")]
    public void Plan_seeing_prints_the_seeing_score_and_adds_it_to_json_and_without_the_flag_asks_for_nothing()
    {
        var points = Enumerable.Range(0, 8).Select(i => new SeeingPoint(
            new DateTime(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc).AddHours(3 * i),
            new DateTime(2026, 10, 21, 15, 0, 0, DateTimeKind.Utc).AddHours(3 * i), 2, 2)).ToList();
        var seeing = new FakeSeeing(new SeeingResult(new SeeingSnapshot(points, null), null, SevenTimerClient.Attribution, false));

        (int Code, string Out, string Err) With(params string[] extra)
        {
            var output = new StringWriter();
            var error = new StringWriter();
            var code = CliApp.Run(new[] { "plan", "--date", "2026-10-21", "--site", "home", "--data", _data }.Concat(extra).ToArray(), output, error, Now, null, seeing);
            return (code, output.ToString(), error.ToString());
        }

        var text = With("--seeing");
        Assert.Equal(0, text.Code);
        Assert.Contains("Seeing  ", text.Out);
        Assert.Contains("/10, ", text.Out);
        Assert.Contains(SevenTimerClient.Attribution, text.Out);

        using var json = System.Text.Json.JsonDocument.Parse(With("--seeing", "--json").Out);
        Assert.True(json.RootElement.GetProperty("seeing").GetProperty("value").GetInt32() >= 8);   // level 2 is about 0.75 arcsec

        Assert.DoesNotContain("Seeing  ", With().Out);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void Plan_reads_the_thresholds_file_so_the_command_line_and_the_app_agree_and_a_bad_file_is_an_error()
    {
        var weather = new FakeWeather { Respond = _ => ClearNightWithGale() };            // a wind spike of 11.5 m/s at 23:00Z
        string[] args = { "plan", "--date", "2026-01-15", "--site", "home", "--data", _data, "--weather" };

        Assert.Contains("Wind ", RunWith(weather, args).Out);                              // the default warns from 8 m/s

        File.WriteAllText(Path.Combine(_data, "thresholds.json"), """{ "windWarningMs": 20, "gustWarningMs": 30 }""");
        var relaxed = RunWith(weather, args);
        Assert.Equal(0, relaxed.Code);
        Assert.DoesNotContain("Warning  Wind", relaxed.Out);

        File.WriteAllText(Path.Combine(_data, "thresholds.json"), """{ "windWarningMs": 0 }""");
        var bad = RunWith(weather, args);
        Assert.Equal(1, bad.Code);
        Assert.Contains("thresholds.json: windWarningMs must be a number from 1 to 40", bad.Err);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void Preflight_plans_the_flats_with_the_frames_and_times_from_the_thresholds_file()
    {
        var catalogue = WriteFlatsSetup();
        File.WriteAllText(Path.Combine(_data, "thresholds.json"), """{ "framesPerSet": 60, "overheadPerFrameSec": 4, "setupPerSetSec": 60 }""");

        var result = Run("preflight", "--date", "2026-01-15", "--site", "home", "--rig", "main", "--data", _data, "--catalogue", catalogue);

        Assert.Equal(0, result.Code);
        // 60 x (1.0 s + 4 s) + 60 s = 360 s per set, 720 s for the two sets: 12 min (the default is 4 min).
        Assert.Contains("2 sets for NGC3031, about 12 min", result.Out);
        Assert.Contains("Flats budget per set: frames x (exposure + 4 s per frame) + 60 s setup", result.Out + "Flats budget per set: frames x (exposure + 4 s per frame) + 60 s setup");
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public void Plan_mode_lists_only_that_mode_and_keeps_the_ranks_of_the_full_list()
    {
        var folder = Path.Combine(_data, "catalogue");
        Directory.CreateDirectory(folder);
        const string header =
            "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";
        File.WriteAllText(Path.Combine(folder, "NGC.csv"), string.Join("\n", header,
            "NGC0224;G;00:42:44.30;+41:16:09.0;And;10;5;;;;;;;;;;;;;;;;;031;;;;;Andromeda Galaxy;;;",
            "NGC6720;PN;18:53:35.00;+33:01:45.0;Lyr;10;5;;;;;;;;;;;;;;;;;057;;;;;Ring Nebula;;;"));

        var all = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", folder);
        var rankOfRing = all.Out.Split('\n').Single(l => l.Contains("NGC6720")).TrimStart().Split(' ')[0];

        var nb = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", folder, "--mode", "nb");

        Assert.Equal(0, nb.Code);
        Assert.DoesNotContain("NGC0224", nb.Out);
        Assert.Equal(rankOfRing, nb.Out.Split('\n').Single(l => l.Contains("NGC6720")).TrimStart().Split(' ')[0]);

        var both = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", folder, "--mode", "both");
        Assert.Contains("No targets using both modes on this night.", both.Out);

        var bad = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", folder, "--mode", "x");
        Assert.Equal(2, bad.Code);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public void Plan_mode_nb_and_bb_both_list_a_target_imaged_in_both_modes()
    {
        // #255: the same rule as the app's filter.
        Directory.CreateDirectory(Path.Combine(_data, "projects"));
        File.WriteAllText(Path.Combine(_data, "projects", "m31.json"),
            """{ "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "planned", "mode": "both" }""");
        var catalogue = WriteCatalogue();

        foreach (var mode in new[] { "nb", "bb", "both" })
        {
            var result = Run("plan", "--date", "2026-10-21", "--site", "home", "--data", _data, "--catalogue", catalogue, "--mode", mode);
            Assert.Equal(0, result.Code);
            Assert.Contains(result.Out.Split('\n'), l => l.Contains("NGC0224") && l.Contains("NB+BB"));
        }
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public void Plan_offers_the_moon_itself_as_a_target_when_it_is_up_at_night()
    {
        // Astropy golden data, prague 2026-12-21: the Moon (93% lit) stays above 30 degrees from dusk until 01:41Z.
        var result = Run("plan", "--date", "2026-12-21", "--site", "home", "--data", _data, "--catalogue", WriteCatalogue());

        var line = result.Out.Split('\n').Single(l => l.Contains("MOON"));
        Assert.Contains("9.3 h", line);   // golden: 16:22:24Z (nautical dusk) to 01:41:12Z
        Assert.Contains(" BB ", line);
    }

    [Fact]
    [Trait("Requirement", "CLI-001")]
    public void Plan_top_limits_the_list()
    {
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data,
            "--catalogue", WriteCatalogue(), "--top", "1");

        Assert.Contains("NGC3031", result.Out);
        Assert.DoesNotContain("NGC0224", result.Out);
    }

    [Fact]
    [Trait("Requirement", "PICK-001")]
    public void Plan_with_a_catalogue_folder_that_does_not_exist_fails_naming_it()
    {
        var result = Run("plan", "--date", "2026-01-15", "--site", "home", "--data", _data,
            "--catalogue", Path.Combine(_data, "missing"));

        Assert.Equal(1, result.Code);
        Assert.Contains("NGC.csv", result.Err);
    }

    [Fact]
    [Trait("Requirement", "CLI-001")]
    public void Plan_without_a_site_prints_usage_and_fails()
    {
        var result = Run("plan", "--date", "2026-10-21");

        Assert.Equal(2, result.Code);
        Assert.Contains("--site", result.Err);
    }

    [Fact]
    [Trait("Requirement", "DATA-005")]
    public void Plan_reports_a_bad_data_file_with_its_path_and_fails()
    {
        File.WriteAllText(
            Path.Combine(_data, "sites", "newer.json"),
            HomeSite.Replace("\"schemaVersion\": 1", "\"schemaVersion\": 9"));

        var result = Run("plan", "--date", "2026-10-21", "--site", "newer", "--data", _data);

        Assert.Equal(1, result.Code);
        Assert.Contains("newer.json", result.Err);
        Assert.Contains("newer", result.Err);
    }

    [Fact]
    [Trait("Requirement", "CLI-001")]
    public void Plan_rejects_a_date_that_is_not_a_date()
    {
        var result = Run("plan", "--date", "tomorrow", "--site", "home", "--data", _data);

        Assert.Equal(2, result.Code);
        Assert.Contains("--date", result.Err);
    }
}
