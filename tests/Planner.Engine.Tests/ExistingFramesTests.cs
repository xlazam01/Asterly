namespace Planner.Engine.Tests;

/// <summary>The rules of a folder scan of existing frames (#310): which headers count, how they match the target, and unique hours.</summary>
public sealed class ExistingFramesTests
{
    private static readonly Target M31 = new("NGC0224", 0.712305, 41.269167, "M31 Andromeda Galaxy", MajorAxisArcmin: 177.83);

    private static readonly Project Project = new("m31", "NGC0224", ProjectState.Active, null, FramingMode.SingleFrame,
        new[] { new HourGoal("L-Pro", 10), new HourGoal("Ha", 5) }, Array.Empty<ProgressHours>());

    private static readonly Rig Rig = new("main", new Scope("Refractor", 900, null),
        new Camera("Colour camera", 23.5, 15.7, 3.76, false, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
        new[] { new Filter("L-Pro", FilterKind.Broadband) }, HasRotator: false, Mount: null, FlatsMethod.Panel);

    private static FrameHeader Light(string? filter = "L-Pro", double? exposure = 300, string? date = "2025-10-05T21:33:12.345",
        string? obj = null, double? ra = 10.684583, double? dec = 41.269167, string? type = "LIGHT") =>
        new(type, filter, exposure, date, obj, ra, dec);

    private static readonly FrameRegion Region = ExistingFrames.RegionFor(Project, M31, Rig)!;
    private static readonly IReadOnlyList<string> Names = ExistingFrames.NamesFor(Project, M31);

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void Only_light_frames_with_filter_exposure_and_start_count_and_every_other_says_why()
    {
        Assert.NotNull(ExistingFrames.Classify("a.fits", Light(), Region, Names).Frame);
        Assert.NotNull(ExistingFrames.Classify("a.fits", Light(type: "Light Frame"), Region, Names).Frame);

        string? Why(FrameHeader h) => ExistingFrames.Classify("a.fits", h, Region, Names).Skipped;
        Assert.Equal("not a light frame (IMAGETYP DARK)", Why(Light(type: "DARK")));
        Assert.Equal("no IMAGETYP in the header", Why(Light(type: null)));
        Assert.Equal("no FILTER in the header", Why(Light(filter: null)));
        Assert.Equal("no exposure time (EXPTIME or EXPOSURE) in the header", Why(Light(exposure: null)));
        Assert.Equal("no exposure time (EXPTIME or EXPOSURE) in the header", Why(Light(exposure: 0)));
        Assert.Equal("no DATE-OBS in the header", Why(Light(date: null)));
        Assert.Equal("DATE-OBS 'yesterday' is not a date and time", Why(Light(date: "yesterday")));
    }

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void A_frame_with_coordinates_counts_inside_the_projects_frame_and_is_skipped_outside_whatever_its_name()
    {
        // The Rig's field is 1.50 x 1.00 degrees, so the circle reaches 0.90 degrees from the centre.
        Assert.Equal(0.90, Region.RadiusDeg, 2);
        Assert.NotNull(ExistingFrames.Classify("a.fits", Light(ra: 10.684583 + 0.8 / Math.Cos(41.27 * Math.PI / 180)), Region, Names).Frame);

        var outside = ExistingFrames.Classify("a.fits", Light(dec: 43.0, obj: "M31"), Region, Names);
        Assert.Null(outside.Frame);
        Assert.Equal("outside the project's frame (1.7° from its centre)", outside.Skipped);
    }

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void Without_coordinates_OBJECT_must_name_the_target_by_its_name_identifier_or_an_alias()
    {
        foreach (var name in new[] { "M31", "M 31", "NGC 224", "ngc0224", "Andromeda Galaxy", "m31" })
            Assert.NotNull(ExistingFrames.Classify("a.fits", Light(ra: null, dec: null, obj: name), Region, Names).Frame);

        Assert.Equal("OBJECT 'M33' is not the target", ExistingFrames.Classify("a.fits", Light(ra: null, dec: null, obj: "M33"), Region, Names).Skipped);
        Assert.Equal("no coordinates and no OBJECT to match the target", ExistingFrames.Classify("a.fits", Light(ra: null, dec: null), Region, Names).Skipped);
        // Without a Rig or a lock the frame's size is unknown, so coordinates cannot be judged and the name decides.
        Assert.NotNull(ExistingFrames.Classify("a.fits", Light(dec: 43.0, obj: "M31"), null, Names).Frame);
    }

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void A_locked_mosaic_counts_frames_over_its_whole_grid_and_a_mosaic_without_one_over_the_target()
    {
        var locked = Project with
        {
            FramingMode = FramingMode.Mosaic,
            FramingLock = new FramingLock(new DateOnly(2025, 10, 1), 0.712305, 41.269167, 35, 0.1, 3, 2, 1.5, 1.0),
        };
        Assert.Equal(Math.Sqrt(4.5 * 4.5 + 2.0 * 2.0) / 2, ExistingFrames.RegionFor(locked, M31, null)!.RadiusDeg, 6);

        var computed = ExistingFrames.RegionFor(Project with { FramingMode = FramingMode.Mosaic }, M31, Rig)!;
        Assert.Equal(0.90 + 177.83 / 120.0, computed.RadiusDeg, 2);
        Assert.Null(ExistingFrames.RegionFor(Project, M31, null));
    }

    [Fact]
    [Trait("Requirement", "PROJ-003")]
    public void A_frame_is_identified_by_start_filter_and_exposure_so_copies_count_once()
    {
        var frames = new[]
        {
            new LightFrame(new DateTime(2025, 10, 5, 21, 33, 12, DateTimeKind.Utc), "L-Pro", 300, "night1/a.fits"),
            new LightFrame(new DateTime(2025, 10, 5, 21, 33, 12, DateTimeKind.Utc), "L-Pro", 300, "copy/a.xisf"),
            new LightFrame(new DateTime(2025, 10, 5, 21, 38, 20, DateTimeKind.Utc), "L-Pro", 300, "night1/b.fits"),
            new LightFrame(new DateTime(2025, 10, 5, 21, 33, 12, DateTimeKind.Utc), "Ha", 300, "night1/c.fits"),
        };

        var totals = ExistingFrames.Totals(frames);

        Assert.Equal(new[] { ("Ha", 1, 300 / 3600.0), ("L-Pro", 2, 600 / 3600.0) }, totals.Select(t => (t.Filter, t.Frames, t.Hours)));
        Assert.Equal("night1/a.fits", ExistingFrames.Unique(frames).First(f => f.Filter == "L-Pro").File);
        // DATE-OBS with and without fractions of the same second is the same start.
        Assert.Equal(ExistingFrames.StartOf("2025-10-05T21:33:12"), ExistingFrames.StartOf("2025-10-05T21:33:12.999"));
    }

    [Fact]
    [Trait("Requirement", "PROJ-001")]
    public void A_scan_replaces_the_files_hours_of_every_goal_filter_and_never_a_manual_value()
    {
        var filed = Project with
        {
            Progress = new[]
            {
                new ProgressHours("L-Pro", new Sourced<double>(3, Source.Files)),
                new ProgressHours("Ha", new Sourced<double>(4, Source.Manual)),
            },
        };

        var scanned = ExistingFrames.WithScan(filed, new[] { new FilterFrames("L-Pro", 120, 10.0), new FilterFrames("OIII", 5, 0.4) });

        Assert.Equal(new[] { ("L-Pro", 10.0, Source.Files), ("Ha", 4.0, Source.Manual) }, scanned.Progress.Select(p => (p.Filter, p.Hours.Value, p.Hours.Source)));
        Assert.Equal(new[] { ("L-Pro", 10.0), ("Ha", 0.0) }, scanned.Scanned!.Select(p => (p.Filter, p.Hours.Value)));
        Assert.Same(filed, ExistingFrames.WithScan(filed, null));
    }
}
