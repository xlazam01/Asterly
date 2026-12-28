using Planner.Cli;
using Planner.Data;
using Planner.Tests.Shared;

namespace Planner.Cli.Tests;

/// <summary>asterly project scan (#310): a preview by default, --apply keeps the frame list, and the folders are only read.</summary>
public sealed class ProjectScanCommandTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-cli-scan-" + Guid.NewGuid().ToString("N"));
    private readonly string _frames = Path.Combine(Path.GetTempPath(), "asterly-cli-frames-" + Guid.NewGuid().ToString("N"));
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-16T14:00:00Z");

    public ProjectScanCommandTests()
    {
        Directory.CreateDirectory(Path.Combine(_data, "projects"));
        File.WriteAllText(Path.Combine(_data, "projects", "m31.json"),
            """{ "schemaVersion": 1, "name": "m31", "target": "NGC0224", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 4 } ] }""");
        Directory.CreateDirectory(Path.Combine(_data, "catalogue"));
        File.WriteAllText(Path.Combine(_data, "catalogue", "NGC.csv"), string.Join('\n',
            "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources",
            "NGC0224;G;00:42:44.30;+41:16:09.0;And;177.83;69.66;35;;;;;;;;;;;;;;;;031;;;;;Andromeda Galaxy;;;"));
        Directory.CreateDirectory(_frames);
        for (var i = 0; i < 6; i++)
            SyntheticFrames.Fits(_frames, $"L_{i}.fits", obj: "M31", raDeg: null, decDeg: null,
                dateObs: new DateTime(2025, 10, 5, 21, 0, 0).AddMinutes(i * 5).ToString("s"));
        File.WriteAllText(Path.Combine(_frames, "log.txt"), "x");
    }

    public void Dispose()
    {
        Directory.Delete(_data, recursive: true);
        Directory.Delete(_frames, recursive: true);
    }

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = CliApp.Run(args.Concat(new[] { "--data", _data, "--catalogue", Path.Combine(_data, "catalogue") }).ToArray(), output, error, Now);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    [Trait("Requirement", "PROJ-005")]
    public void Scan_previews_by_default_and_apply_keeps_the_frame_list()
    {
        var preview = Run("project", "scan", "--name", "m31", "--add", _frames);

        Assert.Equal(0, preview.Code);
        Assert.Contains("6 unique light frames in 1 folder; 1 file skipped.", preview.Out);
        Assert.Contains("  L-Pro: 6 frames, 0.5 h of 4 h; now 0 h (files)", preview.Out);
        Assert.Contains("  Skipped 1 file: not a FITS or XISF file", preview.Out);
        Assert.Contains("Nothing applied", preview.Out);
        Assert.Null(FrameListFile.Load(_data, "m31"));

        var applied = Run("project", "scan", "--name", "m31", "--add", _frames, "--apply");

        Assert.Equal(0, applied.Code);
        Assert.Contains("No file in the folders was changed.", applied.Out);
        Assert.Equal(6, FrameListFile.Load(_data, "m31")!.Single().Frames.Count);
        Assert.Equal(1, Run("project", "scan", "--name", "nope").Code);
    }
}
