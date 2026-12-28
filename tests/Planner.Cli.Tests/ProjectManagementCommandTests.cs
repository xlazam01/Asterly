using Planner.Cli;
using Planner.Data;
using Planner.Engine;

namespace Planner.Cli.Tests;

public sealed class ProjectManagementCommandTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-cli-pm-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");
    private const string Header =
        "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";

    public ProjectManagementCommandTests()
    {
        Directory.CreateDirectory(Path.Combine(_data, "rigs"));
        File.WriteAllText(Path.Combine(_data, "rigs", "main.json"), """
            { "schemaVersion": 1, "name": "main", "scope": { "name": "Refractor", "focalLengthMm": 900 },
              "camera": { "name": "Cam", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
              "filters": [ { "name": "L-Pro", "kind": "broadband" } ], "flatsMethod": "panel" }
            """);
        Directory.CreateDirectory(Path.Combine(_data, "catalogue"));
        File.WriteAllText(Path.Combine(_data, "catalogue", "NGC.csv"), string.Join("\n", Header,
            "NGC0224;G;00:42:44.30;+41:16:09.0;And;177.83;69.66;35;;;;;;;;;;;;;;;;031;;;;;Andromeda Galaxy;;;",
            "NGC3031;G;09:55:33.00;+69:03:55.0;UMa;20;10;;;;;;;;;;;;;;;;;081;;;;;Bode's Galaxy;;;"));
    }

    public void Dispose() => Directory.Delete(_data, recursive: true);

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = CliApp.Run(args.Concat(new[] { "--data", _data, "--catalogue", Path.Combine(_data, "catalogue") }).ToArray(), output, error, Now);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Project_start_is_add_with_mode_framing_and_a_rig_to_check_the_filters()
    {
        var result = Run("project", "start", "--target", "NGC0224", "--state", "active", "--goal", "L-Pro=10,Ha=5", "--mode", "both", "--framing", "mosaic", "--rig", "main");

        Assert.Equal(0, result.Code);
        Assert.Contains("Warning: Filter 'Ha' is not a filter of rig main (L-Pro).", result.Out);
        var project = ProjectFile.Load(_data, "ngc0224");
        Assert.Equal((ImagingModeChoice.Both, FramingMode.Mosaic, ProjectState.Active), (project.ModeOverride, project.FramingMode, project.State));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Project_list_shows_each_project_and_can_print_json()
    {
        Run("project", "add", "--target", "NGC0224", "--state", "active", "--goal", "L-Pro=10");
        Run("project", "add", "--target", "NGC3031", "--state", "paused");
        Run("project", "progress", "--name", "ngc0224", "--filter", "L-Pro", "--hours", "4");

        var text = Run("project", "list");

        Assert.Equal(0, text.Code);
        Assert.Contains("ngc0224  active  NGC0224 M31 Andromeda Galaxy", text.Out);
        Assert.Contains("L-Pro 4 of 10 h", text.Out);
        Assert.Contains("ngc3031", text.Out);

        var json = Run("project", "list", "--json");
        Assert.Equal(0, json.Code);
        using var document = System.Text.Json.JsonDocument.Parse(json.Out);
        var first = document.RootElement[0];
        Assert.Equal("ngc0224", first.GetProperty("name").GetString());
        Assert.Equal(0.4, first.GetProperty("doneFraction").GetDouble(), 6);
        Assert.Equal(2, document.RootElement.GetArrayLength());
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Project_set_changes_only_the_named_fields_and_refuses_a_second_active_project()
    {
        Run("project", "add", "--target", "NGC0224", "--state", "active", "--goal", "L-Pro=10");
        Run("project", "add", "--target", "NGC0224", "--name", "m31-ha", "--state", "planned");

        var change = Run("project", "set", "--name", "ngc0224", "--mode", "narrowband", "--framing", "mosaic", "--goal", "L-Pro=12");
        Assert.Equal(0, change.Code);
        var project = ProjectFile.Load(_data, "ngc0224");
        Assert.Equal((ImagingModeChoice.Narrowband, FramingMode.Mosaic, ProjectState.Active), (project.ModeOverride, project.FramingMode, project.State));
        Assert.Equal(12.0, project.Goals[0].Hours);

        var second = Run("project", "state", "--name", "m31-ha", "--state", "active");
        Assert.Equal(1, second.Code);
        Assert.Contains("already Active", second.Err);

        Assert.Equal(0, Run("project", "set", "--name", "ngc0224", "--mode", "none").Code);
        Assert.Null(ProjectFile.Load(_data, "ngc0224").ModeOverride);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Project_archive_keeps_the_file_and_progress_needs_a_goal()
    {
        Run("project", "add", "--target", "NGC0224", "--goal", "L-Pro=10");

        Assert.Equal(0, Run("project", "archive", "--name", "ngc0224").Code);
        Assert.Equal(ProjectState.Archived, ProjectFile.Load(_data, "ngc0224").State);

        var noGoal = Run("project", "progress", "--name", "ngc0224", "--filter", "Ha", "--hours", "1");
        Assert.Equal(1, noGoal.Code);
        Assert.Contains("no goal for filter 'Ha'", noGoal.Err);

        Assert.Equal(0, Run("project", "progress", "--name", "ngc0224", "--filter", "L-Pro", "--hours", "2").Code);
        Assert.Equal(0, Run("project", "progress", "--name", "ngc0224", "--filter", "L-Pro", "--reset").Code);
    }

    [Theory]
    [InlineData("set", "--mode", "everything")]
    [InlineData("set", "--framing", "panorama")]
    [InlineData("set", "--goal", "Dual-band")]
    [InlineData("state", "--state", "busy")]
    [Trait("Requirement", "DATA-007")]
    public void Bad_options_are_exit_2_and_leave_the_file_alone(string command, string option, string value)
    {
        Run("project", "add", "--target", "NGC0224", "--goal", "L-Pro=10");
        var before = File.ReadAllText(Path.Combine(_data, "projects", "ngc0224.json"));

        var result = Run("project", command, "--name", "ngc0224", option, value);

        Assert.Equal(2, result.Code);
        Assert.Contains(option, result.Err);
        Assert.Equal(before, File.ReadAllText(Path.Combine(_data, "projects", "ngc0224.json")));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void An_unknown_project_is_exit_1_and_creates_nothing()
    {
        var result = Run("project", "set", "--name", "nope", "--state", "active");

        Assert.Equal(1, result.Code);
        Assert.Contains("nope.json", result.Err);
        Assert.False(File.Exists(Path.Combine(_data, "projects", "nope.json")));
    }
}
