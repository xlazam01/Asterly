using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class OverrideFileTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-overrides-" + Guid.NewGuid().ToString("N"));

    public OverrideFileTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Site SiteWith(Sourced<SkyDarkness>? darkness) =>
        new("home", 50.0, 14.4, 250, "Europe/Prague", SkyDarkness: darkness);

    private static Project ProjectWith(params (string Filter, double Hours, Source Source)[] progress) =>
        new("andromeda", "NGC0224", ProjectState.Active, null, FramingMode.SingleFrame,
            new[] { new HourGoal("L-Pro", 10), new HourGoal("Dual-band", 20) },
            progress.Select(p => new ProgressHours(p.Filter, new Sourced<double>(p.Hours, p.Source))).ToList());

    // ---- sky darkness ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void A_manual_sky_darkness_replaces_the_files_value_and_reset_brings_the_file_value_back()
    {
        var fromFile = new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.ModelledSqm, 20.1), Source.Files);

        OverrideFile.SetSkyDarkness(_folder, "home", SkyDarknessKind.ManualBortle, 6);
        var overridden = OverrideFile.ApplyToSite(_folder, "home", SiteWith(fromFile));

        Assert.Equal(Source.Manual, overridden.SkyDarkness!.Source);
        Assert.Equal(new SkyDarkness(SkyDarknessKind.ManualBortle, 6), overridden.SkyDarkness.Value);

        OverrideFile.ResetSkyDarkness(_folder, "home");
        var reset = OverrideFile.ApplyToSite(_folder, "home", SiteWith(fromFile));

        Assert.Equal(fromFile, reset.SkyDarkness);
        Assert.False(File.Exists(Path.Combine(_folder, "overrides", "sites", "home.json")));
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void A_manual_sky_darkness_also_applies_when_the_file_has_none()
    {
        OverrideFile.SetSkyDarkness(_folder, "home", SkyDarknessKind.MeasuredSqm, 21.4);

        var site = OverrideFile.ApplyToSite(_folder, "home", SiteWith(null));

        Assert.Equal(new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.MeasuredSqm, 21.4), Source.Manual), site.SkyDarkness);
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void With_no_override_file_the_site_is_returned_as_it_is()
    {
        var site = SiteWith(new Sourced<SkyDarkness>(new SkyDarkness(SkyDarknessKind.ModelledSqm, 20.1), Source.Files));

        Assert.Same(site, OverrideFile.ApplyToSite(_folder, "home", site));
    }

    [Theory]
    [Trait("Requirement", "DATA-003")]
    [InlineData(SkyDarknessKind.ManualBortle, 0)]
    [InlineData(SkyDarknessKind.ManualBortle, 10)]
    [InlineData(SkyDarknessKind.MeasuredSqm, -1)]
    [InlineData(SkyDarknessKind.ModelledSqm, 31)]
    public void Values_out_of_range_are_refused_and_nothing_is_written(SkyDarknessKind kind, double value)
    {
        var error = Assert.Throws<DataFileException>(() => OverrideFile.SetSkyDarkness(_folder, "home", kind, value));

        Assert.Contains("sky darkness", error.Message);
        Assert.False(Directory.Exists(Path.Combine(_folder, "overrides")));
    }

    [Theory]
    [Trait("Requirement", "DATA-003")]
    [InlineData("../evil")]
    [InlineData("a b")]
    [InlineData("")]
    public void A_name_that_is_not_a_plain_file_name_is_refused(string name)
    {
        Assert.Throws<DataFileException>(() => OverrideFile.SetSkyDarkness(_folder, name, SkyDarknessKind.ManualBortle, 5));
    }

    // ---- progress hours --------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void Manual_progress_replaces_one_filter_and_leaves_the_others_and_reset_restores_it()
    {
        var project = ProjectWith(("L-Pro", 4, Source.Files), ("Dual-band", 3, Source.Files));

        OverrideFile.SetProgress(_folder, "andromeda", "L-Pro", 7.5);
        var overridden = OverrideFile.ApplyToProject(_folder, project);

        Assert.Equal(new Sourced<double>(7.5, Source.Manual), overridden.Progress.Single(p => p.Filter == "L-Pro").Hours);
        Assert.Equal(new Sourced<double>(3, Source.Files), overridden.Progress.Single(p => p.Filter == "Dual-band").Hours);

        OverrideFile.ResetProgress(_folder, "andromeda", "L-Pro");

        Assert.Equal(project.Progress, OverrideFile.ApplyToProject(_folder, project).Progress);
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void Manual_progress_is_added_for_a_filter_the_file_has_no_progress_for()
    {
        OverrideFile.SetProgress(_folder, "andromeda", "Dual-band", 2);

        var project = OverrideFile.ApplyToProject(_folder, ProjectWith(("L-Pro", 4, Source.Files)));

        Assert.Equal(2.0, project.Progress.Single(p => p.Filter == "Dual-band").Hours.Value);
        Assert.Equal(Source.Manual, project.Progress.Single(p => p.Filter == "Dual-band").Hours.Source);
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void Progress_for_a_filter_with_no_goal_is_ignored_when_applied()
    {
        OverrideFile.SetProgress(_folder, "andromeda", "Old filter", 5);

        var project = OverrideFile.ApplyToProject(_folder, ProjectWith());

        Assert.Empty(project.Progress);
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void Negative_hours_are_refused()
    {
        var error = Assert.Throws<DataFileException>(() => OverrideFile.SetProgress(_folder, "andromeda", "L-Pro", -1));

        Assert.Contains("hours", error.Message);
    }

    // ---- frame placement -------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    [Trait("Requirement", "DATA-003")]
    public void A_placed_frame_is_kept_with_the_project_and_reset_brings_the_computed_framing_back()
    {
        OverrideFile.SetFramePlacement(_folder, "andromeda", new FramePlacement(-12.5, 20.0, 300.0));

        Assert.Equal(new FramePlacement(-12.5, 20.0, 300.0), OverrideFile.ApplyToProject(_folder, ProjectWith()).Placement);

        OverrideFile.ResetFramePlacement(_folder, "andromeda");

        Assert.Null(OverrideFile.ApplyToProject(_folder, ProjectWith()).Placement);
        Assert.False(File.Exists(Path.Combine(_folder, "overrides", "projects", "andromeda.json")));
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    [Trait("Requirement", "DATA-003")]
    public void A_placed_frame_and_manual_progress_share_the_file_and_resetting_one_keeps_the_other()
    {
        OverrideFile.SetProgress(_folder, "andromeda", "L-Pro", 4);
        OverrideFile.SetFramePlacement(_folder, "andromeda", new FramePlacement(5, 0, 90));

        OverrideFile.ResetFramePlacement(_folder, "andromeda");
        var project = OverrideFile.ApplyToProject(_folder, ProjectWith());

        Assert.Null(project.Placement);
        Assert.Equal(4, project.Progress.Single(p => p.Filter == "L-Pro").Hours.Value);

        OverrideFile.SetFramePlacement(_folder, "andromeda", new FramePlacement(5, 0, 90));
        OverrideFile.ResetProgress(_folder, "andromeda", "L-Pro");

        Assert.Equal(new FramePlacement(5, 0, 90), OverrideFile.ApplyToProject(_folder, ProjectWith()).Placement);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public void A_camera_angle_is_stored_from_0_up_to_360()
    {
        OverrideFile.SetFramePlacement(_folder, "andromeda", new FramePlacement(0, 0, -90));

        Assert.Equal(270.0, OverrideFile.ApplyToProject(_folder, ProjectWith()).Placement!.CameraAngleDeg);
    }

    [Theory]
    [InlineData(601, 0, 0)]
    [InlineData(0, -601, 0)]
    [InlineData(double.NaN, 0, 0)]
    [InlineData(0, 0, double.NaN)]
    [InlineData(0, 0, double.PositiveInfinity)]
    [Trait("Requirement", "FRAME-007")]
    public void A_placement_out_of_range_is_refused_and_nothing_is_written(double east, double north, double angle)
    {
        var error = Assert.Throws<DataFileException>(() =>
            OverrideFile.SetFramePlacement(_folder, "andromeda", new FramePlacement(east, north, angle)));

        Assert.Contains("frame", error.Message);
        Assert.False(File.Exists(Path.Combine(_folder, "overrides", "projects", "andromeda.json")));
    }

    // ---- the file itself -------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void Fields_in_the_override_file_that_Asterly_does_not_know_are_kept_and_the_other_section_survives_a_reset()
    {
        var path = Path.Combine(_folder, "overrides", "sites", "home.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "schemaVersion": 1, "note": "mine", "skyDarkness": { "kind": "manualBortle", "value": 5 } }""");

        OverrideFile.SetSkyDarkness(_folder, "home", SkyDarknessKind.ManualBortle, 7);
        Assert.Contains("\"note\"", File.ReadAllText(path));

        OverrideFile.ResetSkyDarkness(_folder, "home");

        Assert.True(File.Exists(path));                          // "note" is still there, so the file stays
        Assert.DoesNotContain("skyDarkness", File.ReadAllText(path));
    }

    [Fact]
    [Trait("Requirement", "DATA-005")]
    public void An_override_file_with_a_newer_schema_is_rejected_with_its_path()
    {
        var path = Path.Combine(_folder, "overrides", "sites", "home.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, """{ "schemaVersion": 9 }""");

        var error = Assert.Throws<DataFileException>(() => OverrideFile.ApplyToSite(_folder, "home", SiteWith(null)));

        Assert.Contains("home.json", error.Message);
        Assert.Contains("newer", error.Message);
        Assert.Throws<DataFileException>(() => OverrideFile.SetSkyDarkness(_folder, "home", SkyDarknessKind.ManualBortle, 5));   // never overwritten blindly
    }

    [Fact]
    [Trait("Requirement", "DATA-003")]
    public void A_corrupt_override_file_is_reported_and_not_replaced()
    {
        var path = Path.Combine(_folder, "overrides", "projects", "andromeda.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "{ not json");

        Assert.Throws<DataFileException>(() => OverrideFile.ApplyToProject(_folder, ProjectWith()));
        Assert.Throws<DataFileException>(() => OverrideFile.SetProgress(_folder, "andromeda", "L-Pro", 1));
        Assert.Equal("{ not json", File.ReadAllText(path));
    }
}
