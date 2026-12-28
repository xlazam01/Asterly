using System.Text.Json;
using Planner.Cli;
using Planner.Core.Tests;

namespace Planner.Cli.Tests;

public sealed class JsonOutputTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = CliApp.Run(args, output, error, Now);
        return (code, output.ToString(), error.ToString());
    }

    private JsonDocument Plan(params string[] extra)
    {
        _data.WriteCatalogue();
        var args = new[] { "plan", "--site", "home", "--rig", "main", "--date", "2026-10-21", "--data", _data.Folder, "--catalogue", _data.Catalogue, "--json" }
            .Concat(extra).ToArray();
        var result = Run(args);
        Assert.Equal(0, result.Code);
        Assert.Equal("", result.Err);
        return JsonDocument.Parse(result.Out);
    }

    [Fact]
    [Trait("Requirement", "CLI-002")]
    public void Plan_json_is_one_versioned_object_with_the_night_and_the_ranked_picks()
    {
        using var json = Plan();
        var root = json.RootElement;

        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.Equal("home", root.GetProperty("site").GetString());
        Assert.Equal("main", root.GetProperty("rig").GetString());
        Assert.Equal("2026-10-21", root.GetProperty("date").GetString());
        Assert.Equal("Europe/Prague", root.GetProperty("timeZone").GetString());
        // The night is the nautical dark (#243); the astronomical dark, broadband's, is given beside it.
        Assert.StartsWith("2026-10-21T17:09", root.GetProperty("duskUtc").GetString());
        Assert.StartsWith("2026-10-22T04:24", root.GetProperty("dawnUtc").GetString());
        Assert.StartsWith("2026-10-21T17:47", root.GetProperty("astronomicalDuskUtc").GetString());
        Assert.StartsWith("2026-10-22T03:47", root.GetProperty("astronomicalDawnUtc").GetString());

        var picks = root.GetProperty("picks");
        Assert.Equal(2, picks.GetArrayLength());
        var first = picks[0];
        Assert.Equal(1, first.GetProperty("rank").GetInt32());
        Assert.Equal("NGC0224", first.GetProperty("id").GetString());
        Assert.InRange(first.GetProperty("score").GetDouble(), 74.5, 74.6);          // M31: 10.0 h, a mosaic-sized target: 80 x (0.70 x 0.967 + 0.30 x 0.85)
        Assert.Equal("BB", first.GetProperty("mode").GetString());
        Assert.Equal(10.0, first.GetProperty("usableHours").GetDouble(), 1);
        Assert.StartsWith("10.0 h usable, broadband", first.GetProperty("why").GetString());
        var windows = first.GetProperty("windows");
        Assert.Equal(1, windows.GetArrayLength());      // the whole astronomical dark: the 80% Moon never blocks M31 (#250)
        Assert.StartsWith("2026-10-21T17:47", windows[0].GetProperty("startUtc").GetString());
        Assert.NotNull(first.GetProperty("meridianCrossingUtc").GetString());
    }

    [Fact]
    [Trait("Requirement", "CLI-002")]
    public void Plan_json_gives_a_mosaic_sized_target_its_raw_fit_and_the_scored_framing_part_the_why_line_shows()
    {
        // #239: M31 overflows the frame. framingFit is the raw fit, framingPart the value the Score and the why line use.
        using var json = Plan();
        var m31 = json.RootElement.GetProperty("picks").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "NGC0224");

        Assert.Equal(1.0, m31.GetProperty("framingFit").GetDouble(), 6);
        Assert.Equal(0.85, m31.GetProperty("framingPart").GetDouble(), 6);
        Assert.Contains("framing fit 85%", m31.GetProperty("why").GetString());
    }

    [Fact]
    [Trait("Requirement", "CLI-002")]
    public void Plan_json_keeps_the_conditions_lines_and_respects_top()
    {
        using var json = Plan("--top", "1");
        var root = json.RootElement;

        Assert.Equal(1, root.GetProperty("picks").GetArrayLength());
        var lines = root.GetProperty("conditions").GetProperty("lines");
        Assert.Contains(lines.EnumerateArray(), l => l.GetProperty("label").GetString() == "Moon");
        Assert.Equal(JsonValueKind.Null, root.GetProperty("conditions").GetProperty("verdict").ValueKind);
    }

    [Fact]
    [Trait("Requirement", "CLI-002")]
    public void Preflight_json_has_the_checks_and_the_flats_and_no_checklist()
    {
        _data.WriteCatalogue();
        var result = Run("preflight", "--site", "home", "--rig", "main", "--date", "2026-10-21", "--data", _data.Folder,
            "--catalogue", _data.Catalogue, "--json", "--template", Path.Combine(_data.Folder, "gone.json"));
        Assert.Equal(0, result.Code);

        using var json = JsonDocument.Parse(result.Out);
        var root = json.RootElement;
        Assert.Equal(1, root.GetProperty("schemaVersion").GetInt32());
        Assert.False(root.GetProperty("ready").GetBoolean());           // the template given is not there
        Assert.Contains(root.GetProperty("checks").EnumerateArray(), c => c.GetProperty("id").GetString() == "template" && c.GetProperty("status").GetString() == "fail");
        Assert.False(root.TryGetProperty("checklist", out _));
        Assert.Equal(JsonValueKind.Array, root.GetProperty("flats").ValueKind);
    }

    [Fact]
    [Trait("Requirement", "CLI-002")]
    public void Errors_stay_plain_text_on_the_error_stream_and_leave_the_output_empty()
    {
        var result = Run("plan", "--site", "nowhere", "--data", _data.Folder, "--json");

        Assert.NotEqual(0, result.Code);
        Assert.Equal("", result.Out);
        Assert.Contains("nowhere", result.Err);
    }
}
