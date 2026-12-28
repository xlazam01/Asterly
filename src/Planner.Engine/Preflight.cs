using System.Globalization;

namespace Planner.Engine;

public enum CheckStatus { Pass, Warn, Fail, NotChecked }

/// <summary>What the NINA template file turned out to be; the data layer looks at the file, the engine only judges.</summary>
public enum TemplateState { NotProvided, NotFound, Invalid, Valid }

/// <param name="Short">The check's value in a few words for the compact grid (#261), "ed100" or "1.0 h old"; null falls back to the status.</param>
/// <param name="Mark">The level a check not done is drawn with (#378): yellow when it is open but nothing is wrong, red when the thing it waits on does not answer; null leaves the grey ring.</param>
public sealed record PreflightCheck(string Id, string Title, CheckStatus Status, string Detail, string? Short = null, SignalLevel? Mark = null);

/// <summary>Ready means no check failed. Warnings and checks not yet possible do not block the Night.</summary>
public sealed record PreflightReport(IReadOnlyList<PreflightCheck> Checks)
{
    public bool Ready => Checks.All(c => c.Status != CheckStatus.Fail);
}

/// <summary>
/// Everything Preflight looks at: files and the clock, never live equipment (PREF-001). The exported sequence is checked on
/// Export, once the file is written (#254), so it is not one of these checks.
/// </summary>
/// <summary>The UTC offsets, in minutes, of the PC and of the Site on the Night; plain numbers, the engine looks up no zones.</summary>
public sealed record ClockOffsets(int PcMinutes, int SiteMinutes);

public sealed record PreflightInputs(
    Site Site,
    Rig? Rig,
    ConditionsSnapshot? Conditions,
    DateTime NowUtc,
    TemplateState Template,
    FlatsPlan? FlatsPlan = null,
    ClockOffsets? Clock = null,
    IReadOnlyList<string>? StationFilters = null,
    Thresholds? Thresholds = null,
    IReadOnlyList<string>? TemplateProblems = null,
    StationInfo? Station = null,
    StationReach StationReach = StationReach.Unknown,
    FilterKind? NeedsFilter = null);

/// <summary>How old a forecast may be (docs/v1-thresholds.md). Not user-editable in v1.</summary>
public static class PreflightRules
{
    public const double ForecastCurrentHours = 3.0;
    public const double ForecastUsableHours = 12.0;
}

public static class Preflight
{
    /// <summary>
    /// The checks for the active station (#340): the NINA template is a check only when the export fills it in (a NINA station, or
    /// no station at all, which exports the NINA sequence as before); a Polaris station builds its document from the plan.
    /// </summary>
    public static PreflightReport Run(PreflightInputs inputs) => new(new[]
    {
        RigCheck(inputs.Rig, inputs.NeedsFilter),
        SiteCheck(inputs.Site),
        ClockCheck(inputs.Clock),
        ForecastCheck(inputs.Conditions, inputs.NowUtc, inputs.Thresholds ?? Thresholds.Default),
        inputs.Station is { UsesNinaTemplate: false } ? null : TemplateCheck(inputs.Template, inputs.TemplateProblems),
        StationFiltersCheck(inputs.Rig, inputs.StationFilters, inputs.Station, inputs.StationReach),
        FlatsCheck(inputs.FlatsPlan),
    }.OfType<PreflightCheck>().ToList());

    /// <summary>
    /// The Rig's filters against the names on the active station's filter wheel, once the station listed them. A missing name would
    /// make the exported sequence ask the station for a filter it does not have. Names are compared without regard to case.
    /// </summary>
    private static PreflightCheck StationFiltersCheck(Rig? rig, IReadOnlyList<string>? wheel, StationInfo? station, StationReach reach)
    {
        const string Id = "stationfilters";
        var title = station is null ? "Station filters" : $"{StationInfo.TypeName(station.Type)} filters";
        if (wheel is null)
        {
            if (station is null)
                return new PreflightCheck(Id, title, CheckStatus.NotChecked, "No station is set up, so the Rig's filters were not compared with a filter wheel.", "no station");
            // #378: a station that answered but listed no filter wheel is not a station that did not answer. The first is open (yellow,
            // nothing to connect); the second is red, and only it offers to connect.
            return reach switch
            {
                StationReach.Answering => new PreflightCheck(Id, title, CheckStatus.NotChecked,
                    $"{station.Label} is connected but has not listed a filter wheel, so the Rig's filters were not compared with it.", "no filter wheel listed", SignalLevel.Yellow),
                StationReach.NoAnswer => new PreflightCheck(Id, title, CheckStatus.NotChecked,
                    $"{station.Label} did not answer, so the Rig's filters were not compared with its filter wheel.", "no answer", SignalLevel.Red),
                _ => new PreflightCheck(Id, title, CheckStatus.NotChecked,
                    $"{station.Label} is not connected (the connection is off, or it was not asked yet), so the Rig's filters were not compared with it.", "not connected"),
            };
        }
        var whose = station is null ? "the station's filter wheel" : $"the filter wheel of {station.Label}";
        if (rig is null)
            return new PreflightCheck(Id, title, CheckStatus.NotChecked, $"There is no Rig to compare with {whose}.", "no Rig");

        // Each filter by its name on the station (#125), so a Rig name that differs from the wheel's can be mapped instead of renamed.
        var missing = rig.Filters.Select(f => f.SequenceName)
            .Where(name => !wheel.Contains(name, StringComparer.OrdinalIgnoreCase))
            .ToList();
        return missing.Count == 0
            ? new PreflightCheck(Id, title, CheckStatus.Pass, $"All {rig.Filters.Count} filters of the Rig are on {whose}.", $"{rig.Filters.Count} of {rig.Filters.Count}")
            : new PreflightCheck(Id, title, CheckStatus.Warn,
                $"{char.ToUpperInvariant(whose[0])}{whose[1..]} has no filter named {string.Join(", ", missing)} (it has {string.Join(", ", wheel)}); an exported sequence would ask for a filter the station does not have. Give each filter its name on the station in Settings, Rigs.",
                $"{rig.Filters.Count - missing.Count} of {rig.Filters.Count}");
    }

    private static string Offset(int minutes) =>
        $"UTC{(minutes < 0 ? "-" : "+")}{Math.Abs(minutes) / 60:00}:{Math.Abs(minutes) % 60:00}";

    /// <summary>
    /// Clock times in an exported sequence are times on the PC that runs NINA, so the PC has to be on the Site's time.
    /// </summary>
    private static PreflightCheck ClockCheck(ClockOffsets? clock)
    {
        const string Id = "clock", Title = "PC clock";
        if (clock is null)
            return new PreflightCheck(Id, Title, CheckStatus.NotChecked, "The PC's time zone was not compared with the Site's.", "not compared");
        if (clock.PcMinutes == clock.SiteMinutes)
            return new PreflightCheck(Id, Title, CheckStatus.Pass,
                $"This PC's clock is on the Site's time ({Offset(clock.SiteMinutes)}); segment times in the export are clock times on this PC.", Offset(clock.SiteMinutes));

        var difference = Math.Abs(clock.PcMinutes - clock.SiteMinutes);
        return new PreflightCheck(Id, Title, CheckStatus.Warn,
            $"This PC is on {Offset(clock.PcMinutes)} but the Site is on {Offset(clock.SiteMinutes)}: clock times in an exported sequence would be "
            + $"{difference / 60} h {difference % 60} min off. Set the PC to the Site's time zone before running it.",
            $"{difference / 60} h {difference % 60} min off");
    }

    private static PreflightCheck FlatsCheck(FlatsPlan? plan)
    {
        const string Id = "flats", Title = "Flats plan";
        if (plan is null)
            return new PreflightCheck(Id, Title, CheckStatus.NotChecked, "No flats plan: no target was chosen to plan flats for.", "no target");
        if (plan.Sets.Count == 0)
            return new PreflightCheck(Id, Title, CheckStatus.NotChecked, $"{plan.TargetId} has nothing to image tonight, so there are no flats to plan.", "nothing to image");

        var minutes = Math.Round(plan.TotalSeconds / 60.0).ToString("0", CultureInfo.InvariantCulture);
        var detail = $"{plan.Sets.Count} set{(plan.Sets.Count == 1 ? "" : "s")} for {plan.TargetId}, about {minutes} min"
            + (plan.BudgetComplete ? "" : " (the time budget is incomplete)")
            + (plan.Warnings.Count > 0 ? $"; {plan.Warnings.Count} warning{(plan.Warnings.Count == 1 ? "" : "s")}" : "")
            + ".";
        return new PreflightCheck(Id, Title, plan.BudgetComplete && plan.Warnings.Count == 0 ? CheckStatus.Pass : CheckStatus.Warn, detail,
            $"{plan.Sets.Count} set{(plan.Sets.Count == 1 ? "" : "s")}, {minutes} min");
    }

    private static PreflightCheck RigCheck(Rig? rig, FilterKind? needsFilter)
    {
        const string Id = "rig", Title = "Rig";
        if (rig is null)
            return new PreflightCheck(Id, Title, CheckStatus.Fail, "No Rig selected; Preflight needs it to judge the equipment.", "none");

        var missing = new List<string>();
        if (rig.Scope.FocalLengthMm <= 0) missing.Add("focal length");
        if (rig.Camera.SensorWidthMm <= 0) missing.Add("sensor width");
        if (rig.Camera.SensorHeightMm <= 0) missing.Add("sensor height");
        if (rig.Camera.PixelSizeUm <= 0) missing.Add("pixel size");
        if (rig.Filters.Count == 0) missing.Add("filters");
        if (missing.Count > 0)
            return new PreflightCheck(Id, Title, CheckStatus.Fail, $"Rig {rig.Name} is incomplete: missing {string.Join(", ", missing)}.", "incomplete");
        if (needsFilter is { } kind)
            return new PreflightCheck(Id, Title, CheckStatus.Fail,
                $"Rig {rig.Name} has no {FilterRoles.KindName(kind)} filter, and this target needs one. Add the filter to the Rig, or choose another target.",
                $"no {FilterRoles.KindName(kind)} filter");

        return new PreflightCheck(Id, Title, CheckStatus.Pass,
            $"Rig {rig.Name}: {rig.Scope.Name} at {rig.Scope.FocalLengthMm.ToString("0", CultureInfo.InvariantCulture)} mm, "
            + $"{rig.Camera.Name}, {rig.Filters.Count} filter(s), flats by {(rig.FlatsMethod == FlatsMethod.Panel ? "panel" : "sky")}.", rig.Name);
    }

    private static PreflightCheck SiteCheck(Site site)
    {
        const string Id = "site", Title = "Site";
        var problems = new List<string>();
        if (site.LatitudeDeg is < -90 or > 90) problems.Add("latitude is out of range");
        if (site.LongitudeDeg is < -180 or > 180) problems.Add("longitude is out of range");
        if (string.IsNullOrWhiteSpace(site.TimeZone)) problems.Add("time zone is missing");
        if (problems.Count > 0)
            return new PreflightCheck(Id, Title, CheckStatus.Fail, $"Site {site.Name}: {string.Join("; ", problems)}.", site.Name);

        var notes = new List<string>();
        if (site.SkyDarkness is null)
            notes.Add("sky darkness is not set (the broadband filter assumes a bright sky)");
        if (site.Horizons is null || site.Horizons.Count == 0)
            notes.Add($"no horizon profile (a flat {site.MinAltitudeDeg.ToString("0", CultureInfo.InvariantCulture)} degree minimum altitude is used)");

        return notes.Count == 0
            ? new PreflightCheck(Id, Title, CheckStatus.Pass, $"Site {site.Name}: coordinates, time zone, sky darkness and horizon present.", site.Name)
            : new PreflightCheck(Id, Title, CheckStatus.Warn, $"Site {site.Name}: {string.Join("; ", notes)}.", site.Name);
    }

    private static PreflightCheck ForecastCheck(ConditionsSnapshot? snapshot, DateTime nowUtc, Thresholds t)
    {
        // #180: it measures the forecast's age, not the sky; the night's verdict is shown beside the heading.
        const string Id = "forecast", Title = "Forecast age";
        if (snapshot is null)
            return new PreflightCheck(Id, Title, CheckStatus.Warn, "No forecast: the plan rests on astronomy alone.", "none");
        if (snapshot.IssuedAtUtc is not { } issued)
            return new PreflightCheck(Id, Title, CheckStatus.Warn, "The forecast age is unknown (no issue time).", "age unknown");

        var age = (nowUtc - issued).TotalHours;
        if (age < -0.1)
            return new PreflightCheck(Id, Title, CheckStatus.Warn, "The forecast issue time is in the future; check the clock.", "in the future");

        age = Math.Max(0.0, age);
        var status = age <= t.ForecastCurrentHours ? CheckStatus.Pass
            : age <= t.ForecastUsableHours ? CheckStatus.Warn
            : CheckStatus.Fail;
        return new PreflightCheck(Id, Title, status, $"Forecast {age.ToString("0.0", CultureInfo.InvariantCulture)} h old.", $"{age.ToString("0.0", CultureInfo.InvariantCulture)} h old");
    }

    /// <summary>
    /// The template file, and whether it can build this target's sequence (#114): the problems are those the export itself finds, so
    /// Preflight never says the template is fine when Export would refuse it.
    /// </summary>
    private static PreflightCheck TemplateCheck(TemplateState state, IReadOnlyList<string>? problems) => state switch
    {
        TemplateState.Valid when problems is { Count: > 0 } => new PreflightCheck("template", "NINA template", CheckStatus.Fail,
            "The template cannot build this sequence: " + string.Join(" ", problems), "cannot build"),
        TemplateState.Valid => new PreflightCheck("template", "NINA template", CheckStatus.Pass,
            problems is null ? "Template found and readable." : "Template found; it builds this sequence.", "found"),
        TemplateState.NotFound => new PreflightCheck("template", "NINA template", CheckStatus.Fail, "The template file was not found.", "not found"),
        TemplateState.Invalid => new PreflightCheck("template", "NINA template", CheckStatus.Fail, "The template is not valid JSON.", "not valid JSON"),
        _ => new PreflightCheck("template", "NINA template", CheckStatus.Fail,
            "No NINA template is set up; the export needs one.", "none"),
    };
}
