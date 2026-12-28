using Planner.Data;

namespace Planner.Data.Tests;

/// <summary>Renaming a Rig (#330): the file, its name and every reference move together, listed first; an unsafe reference refuses. Temp folders only.</summary>
public sealed class RigRenameTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-rename-" + Guid.NewGuid().ToString("N"));

    public RigRenameTests()
    {
        Directory.CreateDirectory(Path.Combine(_data, "rigs"));
        Directory.CreateDirectory(Path.Combine(_data, "projects"));
        Directory.CreateDirectory(Path.Combine(_data, "sites"));
        File.WriteAllText(Path.Combine(_data, "rigs", "main.json"), """
            { "schemaVersion": 1, "name": "main", "keep": "unknown field",
              "scope": { "name": "Refractor", "focalLengthMm": 900 },
              "camera": { "name": "Cam", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
              "filters": [ { "name": "L-Pro", "kind": "broadband" } ], "flatsMethod": "panel" }
            """);
    }

    public void Dispose() => Directory.Delete(_data, recursive: true);

    private string Path_(string folder, string file) => Path.Combine(_data, folder, file);

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void The_plan_lists_the_changes_and_changes_nothing()
    {
        File.WriteAllText(Path_("projects", "m31.json"), """{ "name": "m31", "rig": "main", "notes": "main" }""");
        var before = File.ReadAllText(Path_("projects", "m31.json"));

        var plan = RigRename.Plan(_data, "main", "refractor");

        Assert.True(plan.CanApply);
        Assert.Equal(2, plan.Changes.Count);
        Assert.Contains("rigs/main.json to rigs/refractor.json", plan.Changes[0]);
        Assert.Contains("projects/m31.json: 1 reference to main become refractor", plan.Changes[1]);
        Assert.True(File.Exists(Path_("rigs", "main.json")));
        Assert.False(File.Exists(Path_("rigs", "refractor.json")));
        Assert.Equal(before, File.ReadAllText(Path_("projects", "m31.json")));
    }

    [Fact]
    public void A_name_may_hold_single_spaces_inside_it()
    {
        File.WriteAllText(Path_("projects", "m31.json"), """{ "name": "m31", "rig": "main" }""");

        RigRename.Plan(_data, "main", "Esprit 100 ED").Apply();

        Assert.True(File.Exists(Path_("rigs", "Esprit 100 ED.json")));
        Assert.Equal("Esprit 100 ED", RigFile.Load(_data, "Esprit 100 ED").Name);
        Assert.Contains("\"rig\": \"Esprit 100 ED\"", File.ReadAllText(Path_("projects", "m31.json")));
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void Apply_renames_the_file_rewrites_the_name_and_the_references_and_keeps_other_fields()
    {
        File.WriteAllText(Path_("projects", "m31.json"), """{ "name": "m31", "rig": "main", "notes": "main", "other": [ { "defaultRig": "main" }, { "rig": "second" } ] }""");

        RigRename.Plan(_data, "main", "refractor").Apply();

        Assert.False(File.Exists(Path_("rigs", "main.json")));
        Assert.False(File.Exists(Path_("rigs", "main.json.renaming")));
        var rig = RigFile.Load(_data, "refractor");
        Assert.Equal("refractor", rig.Name);
        Assert.Contains("unknown field", File.ReadAllText(Path_("rigs", "refractor.json")));
        var project = File.ReadAllText(Path_("projects", "m31.json"));
        Assert.Contains("\"rig\": \"refractor\"", project);
        Assert.Contains("\"defaultRig\": \"refractor\"", project);
        Assert.Contains("\"rig\": \"second\"", project);      // another Rig's reference stays
        Assert.Contains("\"notes\": \"main\"", project);       // a string that is not under a Rig key is not a reference
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_file_that_cannot_be_read_refuses_the_rename_and_names_the_file()
    {
        File.WriteAllText(Path_("projects", "broken.json"), "{ not json");

        var plan = RigRename.Plan(_data, "main", "refractor");

        Assert.False(plan.CanApply);
        Assert.Contains("projects/broken.json", plan.Refusal);
        Assert.Throws<DataFileException>(() => plan.Apply());
        Assert.True(File.Exists(Path_("rigs", "main.json")));
        Assert.False(File.Exists(Path_("rigs", "refractor.json")));
    }

    [Theory]
    [InlineData("main", "The new name is the same")]
    [InlineData("bad/name", "cannot be used")]
    [InlineData(" leading", "cannot be used")]
    [InlineData("two  spaces", "cannot be used")]
    [InlineData("", "cannot be used")]
    [InlineData("second", "already a Rig named second")]
    public void A_bad_new_name_refuses(string newName, string reason)
    {
        File.WriteAllText(Path_("rigs", "second.json"), File.ReadAllText(Path_("rigs", "main.json")));

        var plan = RigRename.Plan(_data, "main", newName);

        Assert.False(plan.CanApply);
        Assert.Contains(reason, plan.Refusal);
    }

    [Fact]
    [Trait("Requirement", "DATA-011")]
    public void A_missing_rig_refuses_and_a_change_of_letter_case_is_allowed()
    {
        Assert.Contains("was not found", RigRename.Plan(_data, "nothere", "x").Refusal);

        RigRename.Plan(_data, "main", "Main").Apply();

        Assert.Equal(new[] { "Main.json" }, Directory.GetFiles(Path.Combine(_data, "rigs")).Select(Path.GetFileName));
        Assert.Equal("Main", RigFile.Load(_data, "Main").Name);
    }
}
