namespace Planner.Engine;

/// <summary>One editable threshold: where it belongs on the Settings page, how to word it, its allowed range, and how to read and change it.</summary>
public sealed record ThresholdSpec(
    string Key, string Group, string Label, string Hint, string Unit, double Min, double Max,
    Func<Thresholds, double> Get, Func<Thresholds, double, Thresholds> With)
{
    public double DefaultValue => Get(Thresholds.Default);
}

/// <summary>Every threshold the owner can change, grouped as the Expert settings page shows them (docs/v1-thresholds.md says what each does).</summary>
public static class ThresholdCatalogue
{
    public static readonly IReadOnlyList<ThresholdSpec> All = new[]
    {
        new ThresholdSpec("clearCloudMaxPercent", "Weather", "Clear sky up to cloud cover", "An hour is clear when the cloud cover is at most this.", "%", 0, 100,
            t => t.ClearCloudMaxPercent, (t, v) => t with { ClearCloudMaxPercent = v }),
        new ThresholdSpec("rainNotClearMm", "Weather", "Rain that spoils an hour", "An hour with at least this much rain is not clear, whatever the cloud.", "mm per hour", 0, 20,
            t => t.RainNotClearMm, (t, v) => t with { RainNotClearMm = v }),
        new ThresholdSpec("goClearHours", "Weather", "Clear stretch for Go", "The longest clear stretch of the night that makes the verdict Go.", "h", 0.5, 24,
            t => t.GoClearHours, (t, v) => t with { GoClearHours = v }),
        new ThresholdSpec("marginalClearHours", "Weather", "Clear stretch for Marginal", "The longest clear stretch that makes it Marginal; less is No-go.", "h", 0.25, 24,
            t => t.MarginalClearHours, (t, v) => t with { MarginalClearHours = v }),
        new ThresholdSpec("windWarningMs", "Weather", "Wind warning from", "A wind warning is shown from this speed.", "m/s", 1, 40,
            t => t.WindWarningMs, (t, v) => t with { WindWarningMs = v }),
        new ThresholdSpec("gustWarningMs", "Weather", "Gust warning from", "A gust warning is shown from this speed.", "m/s", 1, 60,
            t => t.GustWarningMs, (t, v) => t with { GustWarningMs = v }),
        new ThresholdSpec("dewSpreadWarningC", "Weather", "Dew risk within", "Air temperature this close to the dew point or closer is a dew risk.", "°C", 0, 10,
            t => t.DewSpreadWarningC, (t, v) => t with { DewSpreadWarningC = v }),
        new ThresholdSpec("dewHumidityPercent", "Weather", "Dew risk from humidity", "Without a dew point, this humidity or more is a dew risk.", "%", 50, 100,
            t => t.DewHumidityPercent, (t, v) => t with { DewHumidityPercent = v }),
        new ThresholdSpec("outlookAfterDays", "Weather", "Outlook after", "A night whose dusk is more than this many days after the forecast was issued is an outlook in the week strip (a whole number).", "days", 0, 10,
            t => t.OutlookAfterDays, (t, v) => t with { OutlookAfterDays = (int)Math.Round(v) }),

        new ThresholdSpec("forecastCurrentHours", "Preflight", "Forecast counts as current up to", "Preflight passes a forecast up to this age.", "h", 0.5, 48,
            t => t.ForecastCurrentHours, (t, v) => t with { ForecastCurrentHours = v }),
        new ThresholdSpec("forecastUsableHours", "Preflight", "Forecast fails after", "Preflight warns up to this age. Beyond it Preflight fails and the forecast no longer rates a night.", "h", 1, 96,
            t => t.ForecastUsableHours, (t, v) => t with { ForecastUsableHours = v }),

        new ThresholdSpec("saturationHours", "Score", "Hours part reaches 0.9 at", "Usable hours at which the hours part of the Score is 0.9.", "h", 1, 24,
            t => t.SaturationHours, (t, v) => t with { SaturationHours = v }),
        new ThresholdSpec("fullHours", "Score", "Hours part is full at", "Usable hours at which the hours part reaches 1.0.", "h", 2, 48,
            t => t.FullHours, (t, v) => t with { FullHours = v }),
        new ThresholdSpec("hoursWeight", "Score", "Weight of the hours part", "Share of the base score from usable hours; framing gets the rest (0 to 1).", "", 0, 1,
            t => t.HoursWeight, (t, v) => t with { HoursWeight = v }),
        new ThresholdSpec("baseScale", "Score", "Base score at most", "The most a target can score on hours and framing alone.", "points", 10, 100,
            t => t.BaseScale, (t, v) => t with { BaseScale = v }),
        new ThresholdSpec("progressBoostMax", "Score", "Project progress boost at most", "The most an Active Project with all its hours still to do adds.", "points", 0, 30,
            t => t.ProgressBoostMax, (t, v) => t with { ProgressBoostMax = v }),
        new ThresholdSpec("favouritePoints", "Score", "Favourite adds", "What a favourite target adds to its Score.", "points", 0, 30,
            t => t.FavouritePoints, (t, v) => t with { FavouritePoints = v }),
        new ThresholdSpec("recentPointsMax", "Score", "Recent project adds at most", "A project worked on today adds this, falling to nothing over 30 days.", "points", 0, 30,
            t => t.RecentPointsMax, (t, v) => t with { RecentPointsMax = v }),
        new ThresholdSpec("mosaicFramingFactor", "Score", "Mosaic counts as", "A mosaic target counts this share of its framing fit (0 to 1).", "", 0, 1,
            t => t.MosaicFramingFactor, (t, v) => t with { MosaicFramingFactor = v }),

        new ThresholdSpec("horizonFloorDeg", "Planning", "Horizon floor", "With a horizon profile, a target must also be at least this high: the limit is the higher of the two. A Site without a profile keeps its own minimum altitude.", "°", 0, 60,
            t => t.HorizonFloorDeg, (t, v) => t with { HorizonFloorDeg = v }),
        new ThresholdSpec("minimumWindowMinutes", "Planning", "Shortest usable window", "A stretch above the horizon shorter than this is not counted as usable time.", "min", 10, 240,
            t => t.MinimumWindowMinutes, (t, v) => t with { MinimumWindowMinutes = v }),
        new ThresholdSpec("urgencyLookAheadDays", "Planning", "Urgency looks ahead", "How many nights ahead the hours a target is losing are compared (breaks ties on Score).", "nights", 5, 90,
            t => t.UrgencyLookAheadDays, (t, v) => t with { UrgencyLookAheadDays = (int)Math.Round(v) }),
        new ThresholdSpec("moonMinIlluminationPercent", "Planning", "Moon blocks broadband from", "The Moon blocks a broadband target when it is lit at least this much.", "%", 0, 100,
            t => t.MoonMinIlluminationPercent, (t, v) => t with { MoonMinIlluminationPercent = v }),
        new ThresholdSpec("moonAvoidanceAtFullDeg", "Planning", "Moon avoidance at full Moon", "...and the target is closer to the Moon than the avoidance angle: this at full Moon, less as the Moon wanes or waxes.", "°", 5, 180,
            t => t.MoonAvoidanceAtFullDeg, (t, v) => t with { MoonAvoidanceAtFullDeg = v }),
        new ThresholdSpec("moonAvoidanceWidthDays", "Planning", "Moon avoidance width", "This many days before or after full Moon the avoidance angle is half of its full-Moon value.", "days", 1, 14,
            t => t.MoonAvoidanceWidthDays, (t, v) => t with { MoonAvoidanceWidthDays = v }),

        new ThresholdSpec("bestFitFrom", "Framing", "Target fits best from", "A target this share of the short side of the frame or more gets the full framing fit.", "of short side", 0.1, 1,
            t => t.BestFitFrom, (t, v) => t with { BestFitFrom = v }),
        new ThresholdSpec("tooSmallBelow", "Framing", "Target too small below", "Below this share of the short side the target is too small for the frame.", "of short side", 0.01, 0.9,
            t => t.TooSmallBelow, (t, v) => t with { TooSmallBelow = v }),
        new ThresholdSpec("mosaicAbove", "Framing", "Mosaic offered above", "Above this share of the short side a mosaic is offered.", "of short side", 0.5, 5,
            t => t.MosaicAbove, (t, v) => t with { MosaicAbove = v }),
        new ThresholdSpec("mosaicOverlapFraction", "Framing", "Mosaic panels overlap by", "Neighbouring panels overlap by this share of a panel side.", "of a side", 0.05, 0.5,
            t => t.MosaicOverlapFraction, (t, v) => t with { MosaicOverlapFraction = v }),

        new ThresholdSpec("framesPerSet", "Flats", "Frames per flats set", "Flat frames taken for each filter and orientation (a whole number).", "frames", 5, 200,
            t => t.FramesPerSet, (t, v) => t with { FramesPerSet = (int)Math.Round(v) }),
        new ThresholdSpec("overheadPerFrameSec", "Flats", "Time added per frame", "Download and settling time counted for every flat frame.", "s", 0, 60,
            t => t.OverheadPerFrameSec, (t, v) => t with { OverheadPerFrameSec = v }),
        new ThresholdSpec("setupPerSetSec", "Flats", "Time added per set", "Filter wheel, rotator move and settling, counted once per set.", "s", 0, 600,
            t => t.SetupPerSetSec, (t, v) => t with { SetupPerSetSec = v }),

        new ThresholdSpec("backupMinStartMinutes", "Backup target", "Backup needs usable time at the start", "A backup target needs this much usable time starting at dusk.", "min", 10, 240,
            t => t.BackupMinStartMinutes, (t, v) => t with { BackupMinStartMinutes = v }),
        new ThresholdSpec("backupMinSeparationDeg", "Backup target", "Backup at least this far from the primary", "The least angle on the sky between the backup and the primary target.", "°", 5, 120,
            t => t.BackupMinSeparationDeg, (t, v) => t with { BackupMinSeparationDeg = v }),
    };

    public static IReadOnlyList<string> Groups { get; } = All.Select(s => s.Group).Distinct().ToList();
}
