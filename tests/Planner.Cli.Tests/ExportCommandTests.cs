using System.Text.Json.Nodes;
using Planner.Cli;
using Planner.Core.Tests;

namespace Planner.Cli.Tests;

public sealed class ExportCommandTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");
    private static readonly string Template = Path.Combine(AppContext.BaseDirectory, "Fixtures", "template.asterly.json");
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        _data.WriteCatalogue();
        var output = new StringWriter();
        var error = new StringWriter();
        var all = new[] { "export", "--site", "home", "--rig", "main", "--date", "2026-10-21", "--data", _data.Folder, "--catalogue", _data.Catalogue }
            .Concat(args).ToArray();
        var code = CliApp.Run(all, output, error, Now);
        return (code, output.ToString(), error.ToString());
    }

    private string ExportPath(string name) => Path.Combine(_data.Folder, "exports", name);

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public void Export_writes_one_night_for_the_top_pick_and_says_what_it_holds()
    {
        var result = Run("--template", Template);

        Assert.Equal(0, result.Code);
        Assert.Equal("", result.Err);
        Assert.Contains("Night of 2026-10-21 at home", result.Out);
        Assert.Contains("Primary: M31 Andromeda Galaxy", result.Out);
        Assert.Contains("Wrote " + ExportPath("2026-10-21-NGC0224.json"), result.Out);
        Assert.Contains("[pass] NINA sequence: The written file reads back as a NINA sequence", result.Out);   // #254
        Assert.Contains("Warning: The angle written is NINA's camera angle", result.Out);

        var root = JsonNode.Parse(File.ReadAllText(ExportPath("2026-10-21-NGC0224.json")))!.AsObject();
        Assert.Equal("Asterly 2026-10-21 M31 Andromeda Galaxy", root["Name"]!.GetValue<string>());
    }

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void The_backup_is_chosen_by_the_rules_and_can_be_named_or_left_out()
    {
        // M81 is far enough from M31 but is not usable at dusk in Prague (it rises into the Usable window later), so by the rule there is none.
        Assert.DoesNotContain("Backup:", Run("--template", Template, "--target", "NGC0224").Out);
        Assert.DoesNotContain("Backup:", Run("--template", Template, "--no-backup").Out);
        Assert.Contains("Backup: M81 Bode's Galaxy", Run("--template", Template, "--target", "NGC0224", "--backup", "NGC3031").Out);
    }

    [Theory]
    [Trait("Requirement", "EXP-003")]
    [InlineData("start", "Flats at the start of the night")]
    [InlineData("after", "Flats after capture")]
    [InlineData("none", "No flats")]
    public void The_flats_placement_can_be_chosen(string choice, string line)
    {
        var result = Run("--template", Template, "--flats", choice);

        Assert.Equal(0, result.Code);
        Assert.Contains(line, result.Out);
    }

    [Fact]
    [Trait("Requirement", "EXP-003")]
    public void Without_a_choice_the_default_follows_the_rule()
    {
        // M31 is usable at dusk and the test Rig has a panel, so the default is after capture.
        Assert.Contains("Flats after capture", Run("--template", Template).Out);
    }

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public void An_out_option_chooses_the_file()
    {
        var path = Path.Combine(_data.Folder, "tonight.json");

        var result = Run("--template", Template, "--out", path);

        Assert.Equal(0, result.Code);
        Assert.True(File.Exists(path));
        Assert.Contains("Wrote " + path, result.Out);
    }

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public void A_template_that_is_not_there_is_refused_with_its_path()
    {
        var gone = Path.Combine(_data.Folder, "gone.json");
        var result = Run("--template", gone);

        Assert.Equal(1, result.Code);
        Assert.Equal("", result.Out);
        Assert.Contains(gone, result.Err);
        Assert.False(Directory.Exists(Path.Combine(_data.Folder, "exports")));
    }

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public void Without_a_template_of_the_owners_the_simple_one_builds_the_export()
    {
        var path = Path.Combine(_data.Folder, "tonight.json");
        var result = Run("--out", path);

        Assert.Equal(0, result.Code);
        Assert.Contains("Asterly: finish", File.ReadAllText(path));          // a group only the simple template has
    }

    [Fact]
    [Trait("Requirement", "EXP-006")]
    public void A_template_without_the_asterly_groups_is_refused_with_each_missing_group()
    {
        var plain = Path.Combine(_data.Folder, "plain.json");
        File.WriteAllText(plain, Template.Length > 0 ? """
            { "$id": "1", "$type": "NINA.Sequencer.Container.SequenceRootContainer, NINA.Sequencer",
              "Items": { "$id": "2", "$values": [ { "$id": "3", "$type": "NINA.Sequencer.Container.StartAreaContainer, NINA.Sequencer" },
                { "$id": "4", "$type": "NINA.Sequencer.Container.TargetAreaContainer, NINA.Sequencer",
                  "Items": { "$id": "5", "$values": [] } },
                { "$id": "6", "$type": "NINA.Sequencer.Container.EndAreaContainer, NINA.Sequencer" } ] } }
            """ : "");

        var result = Run("--template", plain);

        Assert.Equal(1, result.Code);
        Assert.Contains("The template has no group named 'Asterly: target'.", result.Err);
        Assert.Contains("The template has no group named 'Asterly: wait for target'.", result.Err);
    }

    [Theory]
    [Trait("Requirement", "EXP-001")]
    [InlineData(new[] { "--target", "NOPE" }, "is not a candidate")]
    [InlineData(new[] { "--flats", "sometimes" }, "--flats must be")]
    [InlineData(new[] { "--backup", "NOPE" }, "is not a candidate")]
    public void Bad_options_say_what_is_wrong(string[] extra, string message)
    {
        var result = Run(new[] { "--template", Template }.Concat(extra).ToArray());

        Assert.NotEqual(0, result.Code);
        Assert.Contains(message, result.Err);
    }
}
