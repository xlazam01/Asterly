using System.Security.Cryptography;
using Planner.Engine;
using Planner.Tests.Shared;

namespace Planner.Data.Tests;

/// <summary>Headers of synthetic FITS and XISF files (#310), and the frame list kept beside the project file.</summary>
public sealed class FrameHeaderReaderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-frames-" + Guid.NewGuid().ToString("N"));

    public FrameHeaderReaderTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void A_fits_header_gives_type_filter_exposure_start_object_and_pointing()
    {
        var path = SyntheticFrames.Fits(_folder, "a.fits", filter: "Ha 7nm", obj: "M 31");

        var header = FrameHeaderReader.Read(path);

        Assert.Equal(new FrameHeader("LIGHT", "Ha 7nm", 300, "2025-10-05T21:33:12.345", "M 31", SyntheticFrames.M31RaDeg, SyntheticFrames.M31DecDeg), header);
    }

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void Sexagesimal_OBJCTRA_and_OBJCTDEC_stand_in_for_RA_and_DEC_and_quotes_inside_strings_are_kept()
    {
        var path = SyntheticFrames.Fits(_folder, "b.fit", obj: "Bode's Galaxy", raDeg: null, decDeg: null,
            extra: new[] { ("OBJCTRA", "'00 42 44.30'"), ("OBJCTDEC", "'+41 16 09.0'") });

        var header = FrameHeaderReader.Read(path);

        Assert.Equal("Bode's Galaxy", header.Object);
        Assert.Equal(SyntheticFrames.M31RaDeg, header.RaDeg!.Value, 4);
        Assert.Equal(SyntheticFrames.M31DecDeg, header.DecDeg!.Value, 4);
        Assert.Equal(-5.391111, FrameHeaderReader.Sexagesimal("-05:23:28")!.Value, 5);
    }

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void An_xisf_header_is_read_from_its_fits_keywords_or_else_its_properties()
    {
        var keywords = FrameHeaderReader.Read(SyntheticFrames.Xisf(_folder, "c.xisf", filter: "OIII", exposure: 600));
        Assert.Equal(("LIGHT", "OIII", 600.0, "2025-10-05T21:33:12.345"), (keywords.ImageType, keywords.Filter, keywords.ExposureSeconds!.Value, keywords.DateObs));
        Assert.Equal(SyntheticFrames.M31RaDeg, keywords.RaDeg!.Value, 5);

        var properties = FrameHeaderReader.Read(SyntheticFrames.Xisf(_folder, "d.xisf", filter: "SII", exposure: 120, obj: "M31", asProperties: true));
        Assert.Equal(("LIGHT", "SII", 120.0, "M31"), (properties.ImageType, properties.Filter, properties.ExposureSeconds!.Value, properties.Object));
        Assert.Equal(SyntheticFrames.M31DecDeg, properties.DecDeg!.Value, 5);
    }

    [Fact]
    [Trait("Requirement", "PROJ-004")]
    public void A_file_that_is_not_a_readable_header_says_why()
    {
        File.WriteAllText(Path.Combine(_folder, "short.fits"), "SIMPLE  =                    T");
        File.WriteAllBytes(Path.Combine(_folder, "text.fits"), new byte[2880]);
        File.WriteAllText(Path.Combine(_folder, "bad.xisf"), "not an xisf file at all");

        Assert.Equal("not a FITS file (too short)", Assert.Throws<DataFileException>(() => FrameHeaderReader.Read(Path.Combine(_folder, "short.fits"))).Message);
        Assert.Equal("not a FITS file (no SIMPLE card)", Assert.Throws<DataFileException>(() => FrameHeaderReader.Read(Path.Combine(_folder, "text.fits"))).Message);
        Assert.Equal("not an XISF file (no XISF0100 signature)", Assert.Throws<DataFileException>(() => FrameHeaderReader.Read(Path.Combine(_folder, "bad.xisf"))).Message);
    }

    [Fact]
    [Trait("Requirement", "PROJ-006")]
    public void Reading_a_header_changes_nothing_and_works_while_another_program_has_the_file_open_for_writing()
    {
        var path = SyntheticFrames.Fits(_folder, "open.fits");
        (string, DateTime, FileAttributes) State() => (Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))), File.GetLastWriteTimeUtc(path), File.GetAttributes(path));
        var before = State();

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            Assert.Equal("LIGHT", FrameHeaderReader.Read(path).ImageType);

        Assert.Equal(before, State());
    }

    [Fact]
    [Trait("Requirement", "PROJ-007")]
    public void The_frame_list_keeps_each_folder_with_its_frames_and_reads_back_as_written()
    {
        var data = Path.Combine(_folder, "data");
        var start = new DateTime(2025, 10, 5, 21, 33, 12, DateTimeKind.Utc);
        var folders = new[]
        {
            new ScannedFolder(@"D:\astro\M31", new DateOnly(2026, 11, 16), new[] { new LightFrame(start, "L-Pro", 300, @"2025-10-05\a.fits") }),
            new ScannedFolder(@"\\server\astro\M31 old", new DateOnly(2026, 11, 1), Array.Empty<LightFrame>()),
        };

        var path = FrameListFile.Save(data, "m31", folders);

        Assert.Equal(Path.Combine(data, "projects", "frames", "m31.json"), path);
        Assert.False(File.Exists(path + ".tmp"));
        var loaded = FrameListFile.Load(data, "m31")!;
        Assert.Equal(folders.Select(f => (f.Path, f.ScannedOn)), loaded.Select(f => (f.Path, f.ScannedOn)));
        Assert.Equal(folders[0].Frames, loaded[0].Frames);
        Assert.Null(FrameListFile.Load(data, "other"));
        Assert.Equal(new[] { ("L-Pro", 1, 300 / 3600.0) }, FrameListFile.Totals(data, "m31")!.Select(t => (t.Filter, t.Frames, t.Hours)));
    }
}
