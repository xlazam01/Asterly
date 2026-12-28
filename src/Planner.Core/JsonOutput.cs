using System.Text.Json;
using System.Text.Json.Serialization;
using Planner.Engine;

namespace Planner.Core;

public sealed record WindowJson(DateTime StartUtc, DateTime EndUtc);

public sealed record SegmentJson(string Mode, DateTime StartUtc, DateTime EndUtc, string Filter, string Reason);

/// <summary>
/// One ranked pick. FramingFit is the raw fit of the target in one frame (0 to 1); FramingPart is the value the Score and the why
/// line use, the fit with the mosaic factor applied to a target larger than the frame (#239). Both are null without a framing.
/// NeedsFilter is "narrowband" or "broadband" when the Rig has no filter of the kind the target needs (#487), else null.
/// </summary>
public sealed record PickJson(
    int Rank,
    string Id,
    string Name,
    double Score,
    string Mode,
    double UsableHours,
    string Why,
    IReadOnlyList<WindowJson> Windows,
    DateTime? MeridianCrossingUtc,
    double? FramingFit,
    double? FramingPart,
    double? PositionAngleDeg,
    IReadOnlyList<SegmentJson> Segments,
    IReadOnlyList<string> Detail,
    string? NeedsFilter = null);

/// <summary>The plan for one Night as data: the same numbers and texts as the screens, in UTC where times are concerned.</summary>
public sealed record PlanJson(
    int SchemaVersion,
    string Site,
    string? Rig,
    string Date,
    string TimeZone,
    DateTime? DuskUtc,
    DateTime? DawnUtc,
    ConditionsScreen Conditions,
    IReadOnlyList<PickJson> Picks,
    IReadOnlyList<string> Warnings,
    TrafficScore? Seeing = null,
    DateTime? AstronomicalDuskUtc = null,
    DateTime? AstronomicalDawnUtc = null)
{
    public const int Version = 1;

    public static PlanJson From(PlanResult result, int top = PickScreen.DefaultTop, ModeFilter filter = ModeFilter.All)
    {
        var screen = PickScreen.From(result, top, filter);
        var picks = screen.Rows.Select(row =>
        {
            var pick = result.Plan.Picks.First(p => p.Target.Id == row.Id);
            return new PickJson(
                row.Rank,
                row.Id,
                row.Name,
                Math.Round(pick.Score, 4),
                PickText.ModeLabel(pick),
                Math.Round(pick.UsableHours, 4),
                pick.Why,
                pick.Windows.Select(w => new WindowJson(w.StartUtc, w.EndUtc)).ToList(),
                pick.MeridianCrossingUtc,
                pick.Framing?.Fit,
                pick.Framing is null ? null : pick.Breakdown?.FramingPart,
                pick.Framing?.PositionAngleDeg,
                pick.Segments.Select(s => new SegmentJson(
                    s.Mode == ImagingMode.Narrowband ? "NB" : "BB", s.StartUtc, s.EndUtc,
                    s.FilterName ?? FilterRoles.DisplayName(s.Role), s.Reason)).ToList(),
                row.Detail,
                pick.NeedsFilter is { } kind ? FilterRoles.KindName(kind) : null);
        }).ToList();

        var night = result.Plan.Night;
        return new PlanJson(
            Version,
            result.Site.Name,
            result.Rig?.Name,
            night.Night.LocalDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            result.Site.TimeZone,
            night.DuskUtc,
            night.DawnUtc,
            ConditionsScreen.From(result),
            picks,
            result.ProjectWarnings,
            result.Seeing is null ? null : Tonight.Scores(result, null)[1],
            night.AstronomicalDuskUtc,
            night.AstronomicalDawnUtc);
    }
}

public sealed record CheckJson(string Id, string Title, string Status, string Detail);

public sealed record PreflightJson(
    int SchemaVersion,
    string Heading,
    bool Ready,
    IReadOnlyList<CheckJson> Checks,
    IReadOnlyList<string> Flats)
{
    public static PreflightJson From(PreflightScreen screen) => new(
        PlanJson.Version,
        screen.Heading,
        screen.Report.Ready,
        screen.Report.Checks.Select(c => new CheckJson(c.Id, c.Title, c.Status switch
        {
            CheckStatus.Pass => "pass",
            CheckStatus.Warn => "warn",
            CheckStatus.Fail => "fail",
            _ => "notChecked",
        }, c.Detail)).ToList(),
        screen.Flats);
}

public static class JsonOutput
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options);
}
