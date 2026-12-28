using System.Globalization;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

public enum FolderState
{
    /// <summary>Read in this scan.</summary>
    Scanned,
    /// <summary>Not read in this scan; its last result stands.</summary>
    Kept,
    /// <summary>Cannot be reached on this machine; its last result stands.</summary>
    Unreachable,
    /// <summary>Cannot be reached and was never scanned: it is not added.</summary>
    NotAdded,
}

/// <summary>One folder in a scan preview: what it holds now (frames and skipped files) and whether that was read now or kept.</summary>
public sealed record FolderResult(
    string Path, FolderState State, DateOnly? ScannedOn, IReadOnlyList<LightFrame> Frames, IReadOnlyList<SkippedFile> Skipped, int FilesSeen)
{
    public string StateText => State switch
    {
        FolderState.Scanned => $"{Count(Frames.Count, "light frame")} read now from {Count(FilesSeen, "file")}"
            + (Skipped.Count > 0 ? $", {Skipped.Count} skipped" : ""),
        FolderState.Kept => $"{Count(Frames.Count, "light frame")}, as scanned on {ScannedOn:yyyy-MM-dd}",
        FolderState.Unreachable => $"Not reachable on this machine: keeps {Count(Frames.Count, "light frame")} from {ScannedOn:yyyy-MM-dd}",
        _ => "Not reachable on this machine and never scanned: not added",
    };

    internal static string Count(int n, string what) => $"{n.ToString(CultureInfo.InvariantCulture)} {what}{(n == 1 ? "" : "s")}";
}

/// <summary>
/// One filter in a scan preview: the unique frames and hours the scan found, the goal, and the hours in use now. A manual value stays
/// in use after the scan (ManualKept); a filter without a goal is counted in the frame list but adds no progress.
/// </summary>
public sealed record ScanFilterLine(string Filter, int Frames, double Hours, double? GoalHours, double HoursNow, Source? SourceNow)
{
    public bool HasGoal => GoalHours is > 0;

    public bool ManualKept => SourceNow == Source.Manual;

    /// <summary>The share of the goal the scan's hours fill, for the bar; 0 without a goal.</summary>
    public double Fill => GoalHours is > 0 and var goal ? Math.Clamp(Hours / goal, 0.0, 1.0) : 0.0;

    public string Text
    {
        get
        {
            var text = $"{FolderResult.Count(Frames, "frame")}, {SourceText.Number(Math.Round(Hours, 2))} h";
            if (!HasGoal)
                return text + "; no goal for this filter, so it adds no progress";
            text += $" of {SourceText.Number(GoalHours!.Value)} h";
            return ManualKept
                ? text + $"; the manual {SourceText.Number(HoursNow)} h stays in use (Reset to use the files value)"
                : text + $"; now {SourceText.Number(HoursNow)} h {SourceText.Tag(SourceNow ?? Source.Files)}";
        }
    }
}

/// <summary>What a scan found, before it is applied (#310): every remembered folder, the hours per filter over unique frames, and the doubles dropped.</summary>
public sealed record ScanPreview(string ProjectName, IReadOnlyList<FolderResult> Folders, IReadOnlyList<ScanFilterLine> Filters, int Doubles)
{
    public int Frames => Filters.Sum(f => f.Frames);

    public IReadOnlyList<SkippedFile> Skipped => Folders.SelectMany(f => f.Skipped).ToList();

    /// <summary>The skipped files counted by reason, most first: "12 not a light frame (IMAGETYP Dark)".</summary>
    public IReadOnlyList<string> SkippedByReason => Skipped
        .GroupBy(s => s.Reason, StringComparer.Ordinal)
        .OrderByDescending(g => g.Count()).ThenBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => $"{FolderResult.Count(g.Count(), "file")}: {g.Key}")
        .ToList();

    public string Summary
    {
        get
        {
            var text = $"{FolderResult.Count(Frames, "unique light frame")} in {FolderResult.Count(Folders.Count(f => f.State != FolderState.NotAdded), "folder")}";
            if (Doubles > 0)
                text += $" ({Doubles.ToString(CultureInfo.InvariantCulture)} found twice, counted once)";
            var skipped = Skipped.Count;
            return skipped > 0 ? text + $"; {FolderResult.Count(skipped, "file")} skipped" : text;
        }
    }
}

/// <summary>
/// Existing frames of a Project from folders (#310, docs/project-management.md): remembered folders, a scan that only reads headers,
/// a preview of what it found, and Apply, which writes the frame list. A scan never moves, renames, writes or deletes a file in a
/// folder it reads; the only file it writes is the Project's frame list in the data folder, and only on Apply.
/// </summary>
public sealed class ProjectScan(string dataFolder, IReadOnlyList<Target> candidates, Func<DateOnly>? today = null)
{
    private readonly string _data = DataFolder.Resolve(dataFolder);

    private DateOnly Today() => today?.Invoke() ?? DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>The Project's remembered folders with their last results; empty before a scan was applied.</summary>
    public IReadOnlyList<ScannedFolder> Folders(string name) => FrameListFile.Load(_data, name) ?? Array.Empty<ScannedFolder>();

    /// <summary>
    /// Reads the given folders that <paramref name="rescan"/> picks (all of them when null) and keeps the last result of the others,
    /// and of any that cannot be reached. Nothing is written. <paramref name="seen"/> is told the number of files read so far.
    /// </summary>
    public ScanPreview Preview(string name, IReadOnlyList<string> folders, string? rigName = null, Func<string, bool>? rescan = null,
        IProgress<int>? seen = null, CancellationToken cancellation = default)
    {
        var asFiled = ProjectFile.Load(_data, name);
        var target = candidates.FirstOrDefault(c => c.Id == asFiled.TargetId);
        var rig = rigName is null ? null : RigFile.Load(_data, rigName);
        var region = target is null ? null : ExistingFrames.RegionFor(OverrideFile.ApplyToProject(_data, asFiled), target, rig);
        var names = target is null
            ? new[] { asFiled.Name, asFiled.TargetId }.Select(ExistingFrames.Normalise).ToList()
            : ExistingFrames.NamesFor(asFiled, target);
        var stored = Folders(name);
        var count = 0;

        var results = new List<FolderResult>();
        foreach (var folder in folders.Select(f => f.Trim()).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellation.ThrowIfCancellationRequested();
            var last = stored.FirstOrDefault(s => string.Equals(s.Path, folder, StringComparison.OrdinalIgnoreCase));
            if (last is not null && rescan is not null && !rescan(folder))
            {
                results.Add(new FolderResult(folder, FolderState.Kept, last.ScannedOn, last.Frames, Array.Empty<SkippedFile>(), 0));
                continue;
            }

            var read = Read(folder, region, names, () => seen?.Report(++count), cancellation);
            results.Add(read ?? (last is null
                ? new FolderResult(folder, FolderState.NotAdded, null, Array.Empty<LightFrame>(), Array.Empty<SkippedFile>(), 0)
                : new FolderResult(folder, FolderState.Unreachable, last.ScannedOn, last.Frames, Array.Empty<SkippedFile>(), 0)));
        }

        var all = results.SelectMany(r => r.Frames).ToList();
        var totals = ExistingFrames.Totals(all);
        var now = OverrideFile.ApplyToProject(_data, FrameListFile.ApplyToProject(_data, asFiled));
        var filters = totals.Select(t => t.Filter).Concat(asFiled.Goals.Select(g => g.Filter)).Distinct(StringComparer.Ordinal)
            .Select(filter =>
            {
                var found = totals.FirstOrDefault(t => t.Filter == filter);
                var inUse = now.Progress.FirstOrDefault(p => p.Filter == filter);
                return new ScanFilterLine(filter, found?.Frames ?? 0, found?.Hours ?? 0.0,
                    asFiled.Goals.FirstOrDefault(g => g.Filter == filter)?.Hours, inUse?.Hours.Value ?? 0.0, inUse?.Hours.Source);
            })
            .ToList();
        return new ScanPreview(name, results, filters, all.Count - ExistingFrames.Unique(all).Count);
    }

    /// <summary>
    /// Keeps what the preview shows as the Project's frame list: the folders read now with today's date, the others with their last
    /// result. A folder that was never reachable is not added. Returns the file written.
    /// </summary>
    public string Apply(ScanPreview preview)
    {
        var folders = preview.Folders
            .Where(f => f.State != FolderState.NotAdded)
            .Select(f => new ScannedFolder(f.Path, f.State == FolderState.Scanned ? Today() : f.ScannedOn!.Value, f.Frames))
            .ToList();
        var path = FrameListFile.Save(_data, preview.ProjectName, folders);
        ProjectFile.Update(_data, preview.ProjectName, new ProjectChange(UpdatedOn: Today()));   // a write to the project counts as activity
        return path;
    }

    /// <summary>
    /// Every file under the folder, read only for its header. Null when the folder cannot be reached (missing, offline or refused);
    /// a single file that cannot be read is skipped with the reason.
    /// </summary>
    private static FolderResult? Read(string folder, FrameRegion? region, IReadOnlyList<string> names, Action fileSeen, CancellationToken cancellation)
    {
        var frames = new List<LightFrame>();
        var skipped = new List<SkippedFile>();
        var files = 0;
        try
        {
            if (!Directory.Exists(folder))
                return null;

            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var path in Directory.EnumerateFiles(folder, "*", options).OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
            {
                cancellation.ThrowIfCancellationRequested();
                files++;
                fileSeen();
                var relative = Path.GetRelativePath(folder, path);
                if (!ExistingFrames.Extensions.Contains(Path.GetExtension(path).ToLowerInvariant()))
                {
                    skipped.Add(new SkippedFile(relative, "not a FITS or XISF file"));
                    continue;
                }

                try
                {
                    var (frame, reason) = ExistingFrames.Classify(relative, FrameHeaderReader.Read(path), region, names);
                    if (frame is not null)
                        frames.Add(frame);
                    else
                        skipped.Add(new SkippedFile(relative, reason!));
                }
                catch (DataFileException ex)
                {
                    skipped.Add(new SkippedFile(relative, ex.Message));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }

        return new FolderResult(folder, FolderState.Scanned, null, frames, skipped, files);
    }
}
