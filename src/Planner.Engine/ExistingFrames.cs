using System.Globalization;
using System.Text;

namespace Planner.Engine;

/// <summary>
/// The header fields of one FITS or XISF file that a folder scan reads (#310): the frame type, filter, exposure in seconds, the start
/// of the exposure as written, the object name and the pointing in J2000 degrees. A field the header does not have is null.
/// </summary>
public sealed record FrameHeader(
    string? ImageType, string? Filter, double? ExposureSeconds, string? DateObs, string? Object, double? RaDeg, double? DecDeg);

/// <summary>
/// One light frame a folder scan counted (#310): when it started (DATE-OBS as UTC, to the whole second), its filter, its exposure in
/// seconds, and the file it came from, relative to the scanned folder. A frame is the same frame wherever its file lies when the
/// start, the filter and the exposure agree, so a rescan or a copy in a second folder is counted once.
/// </summary>
public sealed record LightFrame(DateTime StartUtc, string Filter, double ExposureSeconds, string File)
{
    public (DateTime, string, long) Key => (StartUtc, Filter, (long)Math.Round(ExposureSeconds * 1000.0));
}

/// <summary>A file a scan did not count, with the reason in plain words.</summary>
public sealed record SkippedFile(string File, string Reason);

/// <summary>The light frames of one filter after doubles are dropped: how many and how many hours.</summary>
public sealed record FilterFrames(string Filter, int Frames, double Hours);

/// <summary>
/// Where frames of a Project lie on the sky (#310): a circle round the Project's frame centre whose radius is half the diagonal of the
/// frame, or of the whole mosaic. A frame counts when its pointing lies inside.
/// </summary>
public sealed record FrameRegion(double RaHours, double DecDeg, double RadiusDeg);

/// <summary>
/// The rules of a folder scan of existing frames (#310, docs/project-management.md). Only light frames count. A frame belongs to the
/// Project when its RA/Dec lies inside the Project's frame or mosaic; a frame without coordinates (or when the frame's size is not
/// known) belongs when OBJECT names the target. Hours per filter are the sum over unique frames.
/// </summary>
public static class ExistingFrames
{
    /// <summary>The file endings a scan reads: FITS and XISF.</summary>
    public static readonly IReadOnlyList<string> Extensions = new[] { ".fits", ".fit", ".fts", ".xisf" };

    /// <summary>
    /// The region frames must lie in: a locked mosaic's whole grid; for a mosaic without a lock, the target's size plus the Rig's
    /// field; for a single frame, the Rig's field round the placed centre (or the target). Null when neither a lock nor a Rig gives a
    /// size, and for the Moon, which moves: then only the object name can match.
    /// </summary>
    public static FrameRegion? RegionFor(Project project, Target target, Rig? rig)
    {
        if (target.Kind == TargetKind.Moon)
            return null;

        if (project.FramingMode == FramingMode.Mosaic && project.FramingLock is { } locked)
            return new FrameRegion(locked.CenterRaHours, locked.CenterDecDeg,
                HalfDiagonal(locked.Columns * locked.PanelWidthDeg, locked.Rows * locked.PanelHeightDeg));

        if (rig is null)
            return null;

        var (width, height) = FieldOfView.For(rig);
        var field = HalfDiagonal(width, height);
        if (project.FramingMode == FramingMode.Mosaic)
            return new FrameRegion(target.RaHours, target.DecDeg, field + (target.MajorAxisArcmin ?? 0.0) / 120.0);

        var (ra, dec) = project.Placement is { } placement
            ? FrameAim.Offset(target, placement.OffsetEastArcmin, placement.OffsetNorthArcmin)
            : (target.RaHours, target.DecDeg);
        return new FrameRegion(ra, dec, field);
    }

    /// <summary>
    /// The names OBJECT may carry for the target: the Project's name, the catalogue identifier, the display name and its parts (the
    /// Messier number and the common name). Compared without case, spaces, punctuation or leading zeros, so "NGC 224" is "NGC0224".
    /// </summary>
    public static IReadOnlyList<string> NamesFor(Project project, Target target)
    {
        var names = new List<string> { project.Name, target.Id };
        if (target.Name is { } name)
        {
            names.Add(name);
            var first = name.Split(' ', 2);
            if (first.Length == 2 && first[0].Length > 1 && first[0][0] == 'M' && first[0][1..].All(char.IsDigit))
                names.AddRange(first);
        }

        return names.Select(Normalise).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>A header as a counted frame, or the reason it is skipped.</summary>
    public static (LightFrame? Frame, string? Skipped) Classify(string file, FrameHeader header, FrameRegion? region, IReadOnlyList<string> names)
    {
        if (string.IsNullOrWhiteSpace(header.ImageType))
            return (null, "no IMAGETYP in the header");
        if (!header.ImageType.Contains("light", StringComparison.OrdinalIgnoreCase))
            return (null, $"not a light frame (IMAGETYP {header.ImageType.Trim()})");
        if (string.IsNullOrWhiteSpace(header.Filter))
            return (null, "no FILTER in the header");
        if (header.ExposureSeconds is not { } exposure || !(exposure > 0) || !double.IsFinite(exposure))
            return (null, "no exposure time (EXPTIME or EXPOSURE) in the header");
        if (StartOf(header.DateObs) is not { } start)
            return (null, header.DateObs is null ? "no DATE-OBS in the header" : $"DATE-OBS '{header.DateObs}' is not a date and time");

        if (header.RaDeg is { } ra && header.DecDeg is { } dec && region is not null)
        {
            var away = SeparationDeg(ra / 15.0, dec, region.RaHours, region.DecDeg);
            if (away > region.RadiusDeg)
                return (null, $"outside the project's frame ({away.ToString("0.0", CultureInfo.InvariantCulture)}° from its centre)");
        }
        else
        {
            var named = header.Object is { } obj && names.Contains(Normalise(obj), StringComparer.Ordinal);
            if (!named)
                return (null, header.Object is null
                    ? "no coordinates and no OBJECT to match the target"
                    : $"OBJECT '{header.Object.Trim()}' is not the target");
        }

        return (new LightFrame(start, header.Filter.Trim(), exposure, file), null);
    }

    /// <summary>The frames once each, in start order: the first file found for a frame is the one kept.</summary>
    public static IReadOnlyList<LightFrame> Unique(IEnumerable<LightFrame> frames) =>
        frames.DistinctBy(f => f.Key).OrderBy(f => f.StartUtc).ThenBy(f => f.Filter, StringComparer.Ordinal).ToList();

    /// <summary>Frames and hours per filter over unique frames, in filter order.</summary>
    public static IReadOnlyList<FilterFrames> Totals(IEnumerable<LightFrame> frames) =>
        Unique(frames)
            .GroupBy(f => f.Filter, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new FilterFrames(g.Key, g.Count(), g.Sum(f => f.ExposureSeconds) / 3600.0))
            .ToList();

    /// <summary>
    /// The Project with the scan's hours as its files-sourced progress: once a Project has a frame list, every goal filter's hours
    /// are the scan's (0 where it found none) and replace what the project file says, except a value the file marks manual, which is
    /// never overwritten. <see cref="Project.Scanned"/> keeps the scan's hours, so a screen can show them beside a manual value.
    /// Null totals (no frame list) leave the Project as it is.
    /// </summary>
    public static Project WithScan(Project project, IReadOnlyList<FilterFrames>? totals)
    {
        if (totals is null)
            return project;

        var scanned = project.Goals
            .Select(g => new ProgressHours(g.Filter, new Sourced<double>(totals.FirstOrDefault(t => t.Filter == g.Filter)?.Hours ?? 0.0, Source.Files)))
            .ToList();
        var progress = project.Goals.Select(goal =>
            project.Progress.FirstOrDefault(p => p.Filter == goal.Filter) is { Hours.Source: Source.Manual } manual
                ? manual
                : scanned.First(s => s.Filter == goal.Filter)).ToList();
        return project with { Progress = progress, Scanned = scanned };
    }

    /// <summary>DATE-OBS (ISO 8601, UTC, with or without fractions) to the whole second; null when it is not one.</summary>
    public static DateTime? StartOf(string? dateObs)
    {
        if (string.IsNullOrWhiteSpace(dateObs))
            return null;

        var text = dateObs.Trim().TrimEnd('Z');
        if (!DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            return null;

        return new DateTime(parsed.Ticks - parsed.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
    }

    /// <summary>Upper case, letters and digits only, leading zeros of a number dropped: "NGC 0224" and "ngc224" are the same.</summary>
    public static string Normalise(string name)
    {
        var text = new StringBuilder();
        var previousDigit = false;
        foreach (var c in name.ToUpperInvariant())
        {
            if (!char.IsLetterOrDigit(c))
                continue;
            if (c == '0' && !previousDigit)
                continue;   // a leading zero of a number
            text.Append(c);
            previousDigit = char.IsDigit(c);
        }

        return text.ToString();
    }

    private static double HalfDiagonal(double widthDeg, double heightDeg) => Math.Sqrt(widthDeg * widthDeg + heightDeg * heightDeg) / 2.0;

    private static double SeparationDeg(double ra1Hours, double dec1, double ra2Hours, double dec2)
    {
        const double Degrees = Math.PI / 180.0;
        double a1 = ra1Hours * 15.0 * Degrees, a2 = ra2Hours * 15.0 * Degrees, d1 = dec1 * Degrees, d2 = dec2 * Degrees;
        var cosine = Math.Sin(d1) * Math.Sin(d2) + Math.Cos(d1) * Math.Cos(d2) * Math.Cos(a1 - a2);
        return Math.Acos(Math.Clamp(cosine, -1.0, 1.0)) / Degrees;
    }
}
