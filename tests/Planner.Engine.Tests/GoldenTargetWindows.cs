using System.Text.Json;
using Planner.Engine;

namespace Planner.Engine.Tests;

public sealed record GoldenTarget(string Id, double RaHours, double DecDeg);

public sealed record GoldenWindow(DateTime StartUtc, DateTime EndUtc);

public sealed record GoldenWindowCase(
    string Site,
    string LocalDate,
    string Target,
    double MinAltitudeDeg,
    GoldenWindow[] Windows,
    double UsableHours,
    GoldenWindow[] HorizonWindows,
    GoldenWindow[] BroadbandWindows,
    GoldenWindow[] BroadbandHorizonWindows,
    double MoonAvoidanceDeg,
    int HorizonHidesMoonMinutes,
    DateTime? MeridianCrossingUtc,
    double? AltitudeAtCrossingDeg,
    double ClosestMoonDeg)
{
    public override string ToString() => $"{Site} {LocalDate} {Target}";
}

public sealed record GoldenHorizonPoint(double AzimuthDeg, double AltitudeDeg);

public sealed record GoldenHorizon(string EffectiveFrom, GoldenHorizonPoint[] Points, double FloorDeg);

public sealed record GoldenMoonSample(DateTime Utc, double AltitudeDeg, double AzimuthDeg, double HorizonDeg);

public sealed record GoldenMoonCase(
    string Site, string LocalDate, GoldenWindow[] Windows, DateTime? MeridianCrossingUtc, double? AltitudeAtCrossingDeg,
    GoldenMoonSample[] Track)
{
    public override string ToString() => $"{Site} {LocalDate} Moon";
}

public sealed record GoldenWindowFile(
    GoldenTarget[] Targets, GoldenHorizon Horizon, GoldenMoonCase[] MoonTarget, GoldenWindowCase[] Cases);

/// <summary>Astropy golden data from tools/golden/target_windows.py (same sites and dates as the Night summary).</summary>
public static class GoldenTargetWindows
{
    private static readonly Lazy<GoldenWindowFile> File = new(() =>
        JsonSerializer.Deserialize<GoldenWindowFile>(
            System.IO.File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "golden", "target_windows.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!);

    public static IEnumerable<object[]> Cases() => File.Value.Cases.Select(c => new object[] { c });

    public static IEnumerable<object[]> MoonCases() => File.Value.MoonTarget.Select(c => new object[] { c });

    /// <summary>Narrowband by default, so the Moon plays no part unless a test asks for broadband.</summary>
    public static Target TargetFor(GoldenWindowCase c, ImagingMode mode = ImagingMode.Narrowband)
    {
        var t = File.Value.Targets.Single(x => x.Id == c.Target);
        return new Target(t.Id, t.RaHours, t.DecDeg, Mode: mode);
    }

    /// <summary>The floor the golden horizon windows were made with (#244).</summary>
    public static double Floor() => File.Value.Horizon.FloorDeg;

    public static Horizon Horizon()
    {
        var h = File.Value.Horizon;
        return new Horizon(
            DateOnly.Parse(h.EffectiveFrom),
            h.Points.Select(p => new HorizonPoint(p.AzimuthDeg, p.AltitudeDeg)).ToList());
    }

    public static IReadOnlyList<Target> AllTargets(ImagingMode mode = ImagingMode.Narrowband) =>
        File.Value.Targets.Select(t => new Target(t.Id, t.RaHours, t.DecDeg, Mode: mode)).ToList();
}

