using System.Security.Cryptography;
using Planner.Data;
using Planner.Engine;
using Planner.Tests.Shared;

namespace Planner.Core.Tests;

/// <summary>Existing frames from folders (#310): preview, apply, remembered folders and the files-sourced hours beside manual ones.</summary>
public sealed class ProjectScanTests : IDisposable
{
    private readonly TestData _fixture = new();
    private readonly string _frames;
    private readonly DateOnly _today = new(2026, 11, 16);

    public ProjectScanTests()
    {
        _frames = Path.Combine(_fixture.Folder, "..", Path.GetFileName(_fixture.Folder) + "-frames");
        Directory.CreateDirectory(_frames);
        Service().Start("NGC0224", name: "m31", state: ProjectState.Active, goals: new[] { new HourGoal("L-Pro", 10), new HourGoal("Ha", 5) });
    }

    public void Dispose()
    {
        _fixture.Dispose();
        Directory.Delete(_frames, recursive: true);
    }

    private IReadOnlyList<Target> Catalogue() => PlanService.Catalogue(_fixture.WriteCatalogue(), out _, out _);

    private ProjectService Service() => new(_fixture.Folder, Catalogue(), () => _today);

    private ProjectScan Scan() => new(_fixture.Folder, Catalogue(), () => _today);

    private string Folder(string name)
    {
        var path = Path.Combine(_frames, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static string At(int minute) => new DateTime(2025, 10, 5, 21, 0, 0).AddMinutes(minute).ToString("yyyy-MM-dd'T'HH:mm:ss.fff");

    private ProjectGoalSummary Goal(string filter) => Service().List().Single(p => p.Name == "m31").Goals.Single(g => g.Filter == filter);

    [Fact]
    [Trait("Requirement", "PROJ-005")]
    public void The_preview_shows_frames_and_hours_per_filter_and_every_skipped_file_with_its_reason_and_writes_nothing()
    {
        var folder = Folder("m31");
        for (var i = 0; i < 12; i++)
            SyntheticFrames.Fits(folder, $"2025-10-05/L_{i:00}.fits", dateObs: At(i * 5));
        SyntheticFrames.Xisf(folder, "2025-10-06/Ha_01.xisf", filter: "Ha", exposure: 600, dateObs: At(1000));
        SyntheticFrames.Fits(folder, "darks/dark_01.fits", imageType: "DARK", dateObs: At(2000));
        SyntheticFrames.Fits(folder, "m33/L_01.fits", obj: "M33", raDeg: 23.4621, decDeg: 30.66, dateObs: At(3000));
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "seeing was poor");

        var preview = Scan().Preview("m31", new[] { folder }, "main");

        Assert.Equal(new[] { ("Ha", 1, 600 / 3600.0), ("L-Pro", 12, 1.0) }, preview.Filters.OrderBy(f => f.Filter).Select(f => (f.Filter, f.Frames, f.Hours)));
        Assert.Equal("13 unique light frames in 1 folder; 3 files skipped", preview.Summary);
        Assert.Equal(
            new[] { ("darks" + Path.DirectorySeparatorChar + "dark_01.fits", "not a light frame (IMAGETYP DARK)"), ("m33" + Path.DirectorySeparatorChar + "L_01.fits", "outside the project's frame (14.8° from its centre)"), ("notes.txt", "not a FITS or XISF file") },
            preview.Skipped.Select(s => (s.File, s.Reason)).OrderBy(s => s.File));
        Assert.Equal("13 light frames read now from 16 files, 3 skipped", preview.Folders.Single().StateText);
        Assert.Equal("12 frames, 1 h of 10 h; now 0 h (files)", preview.Filters.Single(f => f.Filter == "L-Pro").Text);

        Assert.False(Directory.Exists(Path.Combine(_fixture.Folder, "projects", "frames")));
        Assert.Equal(0.0, Goal("L-Pro").Hours);
    }

    [Fact]
    [Trait("Requirement", "PROJ-002")]
    [Trait("Requirement", "PROJ-003")]
    [Trait("Requirement", "PROJ-007")]
    public void Applying_keeps_the_folders_and_frame_list_and_a_frame_in_two_folders_or_a_rescan_counts_once()
    {
        var night1 = Folder("night1");
        var copies = Folder("copies");
        for (var i = 0; i < 6; i++)
            SyntheticFrames.Fits(night1, $"L_{i}.fits", dateObs: At(i * 5));
        SyntheticFrames.Fits(copies, "L_0.fits", dateObs: At(0));   // the same frame, copied
        SyntheticFrames.Xisf(copies, "L_0.xisf", dateObs: At(0));   // and converted
        SyntheticFrames.Fits(copies, "L_9.fits", dateObs: At(100));

        var scan = Scan();
        var preview = scan.Preview("m31", new[] { night1, copies }, "main");
        Assert.Equal(2, preview.Doubles);
        scan.Apply(preview);

        Assert.Equal(new[] { night1, copies }, scan.Folders("m31").Select(f => f.Path));
        Assert.All(scan.Folders("m31"), f => Assert.Equal(_today, f.ScannedOn));
        Assert.Equal(9, scan.Folders("m31").Sum(f => f.Frames.Count));
        Assert.Equal((7 * 300 / 3600.0, false, (double?)(7 * 300 / 3600.0)), (Goal("L-Pro").Hours, Goal("L-Pro").Manual, Goal("L-Pro").FilesHours));
        Assert.Equal(0.0, Goal("Ha").FilesHours);

        scan.Apply(scan.Preview("m31", scan.Folders("m31").Select(f => f.Path).ToList(), "main"));   // Rescan replaces, it never adds
        Assert.Equal(7 * 300 / 3600.0, Goal("L-Pro").Hours, 9);
        Assert.Equal(_today, ProjectFile.Load(_fixture.Folder, "m31").LastActivity);
    }

    [Fact]
    [Trait("Requirement", "PROJ-002")]
    public void A_folder_that_cannot_be_reached_keeps_its_last_result_and_says_so_and_a_new_one_is_not_added()
    {
        var away = Folder("usb");
        for (var i = 0; i < 4; i++)
            SyntheticFrames.Fits(away, $"L_{i}.fits", dateObs: At(i * 5));
        var scan = Scan();
        scan.Apply(scan.Preview("m31", new[] { away }, "main"));
        Directory.Delete(away, recursive: true);   // the drive is unplugged
        var never = Path.Combine(_frames, "never-there");

        var preview = scan.Preview("m31", new[] { away, never }, "main");

        Assert.Equal(new[] { FolderState.Unreachable, FolderState.NotAdded }, preview.Folders.Select(f => f.State));
        Assert.Equal("Not reachable on this machine: keeps 4 light frames from 2026-11-16", preview.Folders[0].StateText);
        Assert.Equal("Not reachable on this machine and never scanned: not added", preview.Folders[1].StateText);
        Assert.Equal(4, preview.Filters.Single(f => f.Filter == "L-Pro").Frames);
        scan.Apply(preview);
        Assert.Equal(new[] { away }, scan.Folders("m31").Select(f => f.Path));
        Assert.Equal(1.0 / 3, Goal("L-Pro").Hours, 9);
    }

    [Fact]
    [Trait("Requirement", "PROJ-002")]
    public void Removing_a_folder_keeps_the_others_last_results_without_reading_them_again()
    {
        var a = Folder("a");
        var b = Folder("b");
        SyntheticFrames.Fits(a, "L_1.fits", dateObs: At(0));
        SyntheticFrames.Fits(b, "L_2.fits", dateObs: At(5));
        var scan = Scan();
        scan.Apply(scan.Preview("m31", new[] { a, b }, "main"));
        SyntheticFrames.Fits(a, "L_3.fits", dateObs: At(10));   // new on disk, not read when only b is removed

        var preview = scan.Preview("m31", new[] { a }, "main", rescan: _ => false);

        Assert.Equal(FolderState.Kept, preview.Folders.Single().State);
        Assert.Equal(1, preview.Frames);
    }

    [Fact]
    [Trait("Requirement", "PROJ-001")]
    public void A_manual_value_wins_over_the_scan_shows_the_files_value_beside_it_and_Reset_returns_to_it()
    {
        var folder = Folder("m31");
        for (var i = 0; i < 24; i++)
            SyntheticFrames.Fits(folder, $"L_{i}.fits", dateObs: At(i * 5));
        var service = Service();
        service.SetProgress("m31", "L-Pro", 3);

        var scan = Scan();
        var preview = scan.Preview("m31", new[] { folder }, "main");
        Assert.True(preview.Filters.Single(f => f.Filter == "L-Pro").ManualKept);
        Assert.Equal("24 frames, 2 h of 10 h; the manual 3 h stays in use (Reset to use the files value)", preview.Filters.Single(f => f.Filter == "L-Pro").Text);
        scan.Apply(preview);

        Assert.Equal((3.0, true, (double?)2.0), (Goal("L-Pro").Hours, Goal("L-Pro").Manual, Goal("L-Pro").FilesHours));
        service.ResetProgress("m31", "L-Pro");
        Assert.Equal((2.0, false), (Goal("L-Pro").Hours, Goal("L-Pro").Manual));
    }

    [Fact]
    [Trait("Requirement", "PROJ-001")]
    public void A_manual_value_written_in_the_project_file_stays_until_Reset_takes_it_out_of_the_file()
    {
        var path = Path.Combine(_fixture.Folder, "projects", "m31.json");
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        root["note"] = "mine";
        root["progress"] = System.Text.Json.Nodes.JsonNode.Parse("""[ { "filter": "L-Pro", "hours": 5, "source": "manual" } ]""");
        File.WriteAllText(path, root.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        var folder = Folder("m31");
        SyntheticFrames.Fits(folder, "L_1.fits", dateObs: At(0));
        var scan = Scan();
        scan.Apply(scan.Preview("m31", new[] { folder }, "main"));

        Assert.Equal((5.0, true, (double?)(300 / 3600.0)), (Goal("L-Pro").Hours, Goal("L-Pro").Manual, Goal("L-Pro").FilesHours));
        Service().ResetProgress("m31", "L-Pro");

        Assert.Equal(300 / 3600.0, Goal("L-Pro").Hours, 9);
        Assert.Contains("\"note\": \"mine\"", File.ReadAllText(path));   // only the progress entry left the file
    }

    [Fact]
    [Trait("Requirement", "PROJ-006")]
    public void A_scan_and_its_apply_change_no_file_in_the_folders_it_reads()
    {
        var folder = Folder("m31");
        SyntheticFrames.Fits(folder, "L_1.fits", dateObs: At(0));
        SyntheticFrames.Xisf(folder, "sub/L_2.xisf", dateObs: At(5));
        SyntheticFrames.Fits(folder, "dark.fits", imageType: "DARK", dateObs: At(9));
        File.WriteAllText(Path.Combine(folder, "notes.txt"), "x");
        string State() => string.Join("\n", Directory.EnumerateFileSystemEntries(folder, "*", SearchOption.AllDirectories).OrderBy(p => p)
            .Select(p => File.Exists(p)
                ? $"{p} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))} {File.GetLastWriteTimeUtc(p):O} {File.GetAttributes(p)}"
                : $"{p} folder {Directory.GetLastWriteTimeUtc(p):O}"));
        var before = State();

        var scan = Scan();
        scan.Apply(scan.Preview("m31", new[] { folder }, "main"));
        scan.Apply(scan.Preview("m31", new[] { folder }, "main"));

        Assert.Equal(before, State());
    }

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void Plan_progress_counts_the_scanned_hours_as_files_sourced()
    {
        var folder = Folder("m31");
        for (var i = 0; i < 12; i++)
            SyntheticFrames.Fits(folder, $"L_{i}.fits", dateObs: At(i * 5));
        var scan = Scan();
        scan.Apply(scan.Preview("m31", new[] { folder }, "main"));

        var project = ExistingFrames.WithScan(ProjectFile.Load(_fixture.Folder, "m31"), FrameListFile.Totals(_fixture.Folder, "m31"));

        Assert.Equal(new[] { ("L-Pro", 1.0, Source.Files), ("Ha", 0.0, Source.Files) }, project.Progress.Select(p => (p.Filter, p.Hours.Value, p.Hours.Source)));
        Assert.Equal(1.0 / 15, 1.0 - project.RemainingFraction, 9);
    }
}
