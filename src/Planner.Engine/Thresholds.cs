namespace Planner.Engine;

/// <summary>
/// The numbers the engine judges with that the owner may change (Settings, Expert). Every value defaults to the constant in the
/// v1 rules (<see cref="ConditionsRules"/>, <see cref="ScoreRules"/>, <see cref="PreflightRules"/>, docs/v1-thresholds.md), so a plan
/// made without a <c>thresholds.json</c> is the plan the golden tests describe. A value is passed down as an argument, never read
/// from a global, so the engine stays deterministic: the same inputs and the same thresholds give the same plan.
/// </summary>
public sealed record Thresholds
{
    public static readonly Thresholds Default = new();

    // ---- weather (Conditions) ----
    public double ClearCloudMaxPercent { get; init; } = ConditionsRules.ClearCloudMaxPercent;
    public double GoClearHours { get; init; } = ConditionsRules.GoClearHours;
    public double MarginalClearHours { get; init; } = ConditionsRules.MarginalClearHours;
    public double WindWarningMs { get; init; } = ConditionsRules.WindWarningMs;
    public double GustWarningMs { get; init; } = ConditionsRules.GustWarningMs;
    public double RainNotClearMm { get; init; } = ConditionsRules.RainNotClearMm;
    public double DewSpreadWarningC { get; init; } = ConditionsRules.DewSpreadWarningC;
    public double DewHumidityPercent { get; init; } = ConditionsRules.DewHumidityPercent;
    public int OutlookAfterDays { get; init; } = ConditionsRules.OutlookAfterDays;

    // ---- Preflight ----
    public double ForecastCurrentHours { get; init; } = PreflightRules.ForecastCurrentHours;
    public double ForecastUsableHours { get; init; } = PreflightRules.ForecastUsableHours;

    // ---- Score ----
    public double SaturationHours { get; init; } = ScoreRules.SaturationHours;
    public double FullHours { get; init; } = ScoreRules.FullHours;
    public double HoursWeight { get; init; } = ScoreRules.HoursWeight;
    public double BaseScale { get; init; } = ScoreRules.BaseScale;
    public double ProgressBoostMax { get; init; } = ScoreRules.ProgressBoostMax;
    public double FavouritePoints { get; init; } = ScoreRules.FavouritePoints;
    public double RecentPointsMax { get; init; } = ScoreRules.RecentPointsMax;
    public double MosaicFramingFactor { get; init; } = ScoreRules.MosaicFramingFactor;

    // ---- planning ----
    public double HorizonFloorDeg { get; init; } = Site.DefaultHorizonFloorDeg;
    public double MinimumWindowMinutes { get; init; } = UsableWindows.MinimumLength.TotalMinutes;
    public int UrgencyLookAheadDays { get; init; } = ScoreRules.UrgencyLookAheadDays;
    public double MoonMinIlluminationPercent { get; init; } = MoonRules.MinIlluminationPercent;
    public double MoonAvoidanceAtFullDeg { get; init; } = MoonRules.AvoidanceAtFullDeg;
    public double MoonAvoidanceWidthDays { get; init; } = MoonRules.AvoidanceWidthDays;

    // ---- framing and mosaics ----
    public double BestFitFrom { get; init; } = FramingRules.BestFitFrom;
    public double TooSmallBelow { get; init; } = FramingRules.TooSmallBelow;
    public double MosaicAbove { get; init; } = FramingRules.MosaicAbove;
    public double MosaicOverlapFraction { get; init; } = MosaicRules.OverlapFraction;

    // ---- flats ----
    public int FramesPerSet { get; init; } = FlatsRules.FramesPerSet;
    public double OverheadPerFrameSec { get; init; } = FlatsRules.OverheadPerFrameSec;
    public double SetupPerSetSec { get; init; } = FlatsRules.SetupPerSetSec;

    // ---- backup target ----
    public double BackupMinStartMinutes { get; init; } = BackupRules.MinStartMinutes;
    public double BackupMinSeparationDeg { get; init; } = BackupRules.MinSeparationDeg;

    public TimeSpan MinimumWindow => TimeSpan.FromMinutes(MinimumWindowMinutes);

    /// <summary>The share of the base score that comes from framing: what the hours weight leaves.</summary>
    public double FramingWeight => 1.0 - HoursWeight;

    public bool IsDefault => this == Default;

    /// <summary>What is wrong with the set as a whole, in plain words; empty when it can be used. Each value's own range is checked where it is read.</summary>
    public IReadOnlyList<string> Problems()
    {
        var problems = new List<string>();
        if (GoClearHours <= MarginalClearHours)
            problems.Add("Clear hours for Go must be more than for Marginal.");
        if (ForecastCurrentHours >= ForecastUsableHours)
            problems.Add("The forecast age that passes must be less than the age that fails.");
        if (FullHours <= SaturationHours)
            problems.Add("The hours at which the hours part is full must be more than the hours at which it reaches 0.9.");
        if (TooSmallBelow >= BestFitFrom)
            problems.Add("The size below which a target is too small must be less than the size that fits best.");
        if (MosaicAbove <= BestFitFrom)
            problems.Add("The size above which a mosaic is offered must be more than the size that fits best.");
        if (GustWarningMs < WindWarningMs)
            problems.Add("The gust warning must not be lower than the wind warning.");
        return problems;
    }
}
