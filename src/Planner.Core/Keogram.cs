using System.Globalization;
using Planner.Engine;
using Planner.Weather;

namespace Planner.Core;

/// <summary>The rows in the order they are drawn, from the observer outward (#173): the nearest thing first, the target last.</summary>
public enum KeogramRowKind { Cloud, Seeing, Moon, Target }

/// <summary>
/// One stretch of a keogram row, as fractions (0 to 1) of the keogram's axis. Value (0 to 1) is the quantity itself (cloud cover,
/// altitude over 90 degrees, steadiness). Level is how favourable it is (docs/adr/0005) and Fill (0 to 1, more is better) how far the
/// cell is filled, so the ring does not rest on hue (#169).
/// </summary>
public sealed record KeogramCell(
    double From, double To, double Value, string Text, SignalLevel? Level = null, double Fill = 1.0, KeogramMoonStage? MoonStage = null,
    AvailabilityCause? Cause = null);

/// <summary>
/// What the Moon does to the night at one moment, for its ring on the dial: below the horizon, up but behind the Site's horizon in
/// its direction (it still brightens the sky, less), up, or blocking the picked broadband target (the engine's Moon rule).
/// </summary>
public enum KeogramMoonStage { Below, Hidden, Up, Blocks }

public sealed record KeogramSpan(double From, double To);

/// <summary>One line of the readout table beside the keogram: a ring's name, its value at that moment and how favourable it is.</summary>
public sealed record KeogramReadoutRow(string Name, string Value, SignalLevel? Level);

/// <summary>
/// The keogram at one moment in words: local time, one line per thing shown there, and the target's usability (empty without a
/// target). Table holds the same as rows for the readout beside the dial, from the observer outward.
/// </summary>
public sealed record KeogramInsight(string Time, IReadOnlyList<string> Lines, string Verdict, IReadOnlyList<KeogramReadoutRow>? Table = null, DateTime? AtUtc = null)
{
    public IReadOnlyList<KeogramReadoutRow> Rows => Table ?? Array.Empty<KeogramReadoutRow>();
}

/// <summary>A stretch of the night with a weather alert (Kind is "Gust" or "Dew"), as fractions of the 24 hours.</summary>
public sealed record KeogramAlert(string Kind, double From, double To, string Text);

/// <summary>A whole local hour on the 24-hour axis (At as a fraction), written as the Site's clock shows it.</summary>
public sealed record KeogramTick(double At, string Text);

/// <summary>
/// The centre of the dial (#168): the night's word (the engine's verdict, or "Dark" without a forecast) with its level, and the go
/// windows as local times, the first two and how many more.
/// </summary>
public sealed record KeogramSummary(string Word, SignalLevel? Level, IReadOnlyList<string> Windows, string Detail = "");

/// <summary>One strip of the keogram. Note replaces the cells when the row has nothing to show (for example no forecast).</summary>
public sealed record KeogramRow(
    KeogramRowKind Kind, string Label, IReadOnlyList<KeogramCell> Cells, IReadOnlyList<KeogramSpan> Highlights, string? Note,
    IReadOnlyList<KeogramCell>? RainCells = null, IReadOnlyList<KeogramCell>? LimitCells = null,
    IReadOnlyList<KeogramCell>? HorizonCells = null)
{
    /// <summary>On the target row, the real horizon in the target's direction (0 without a horizon file); the limit is drawn dotted over it.</summary>
    public IReadOnlyList<KeogramCell> Horizon => HorizonCells ?? Array.Empty<KeogramCell>();

    /// <summary>Hours of rain on the cloud row, strongest for the heaviest (2 mm an hour or more); empty on other rows.</summary>
    public IReadOnlyList<KeogramCell> Rain => RainCells ?? Array.Empty<KeogramCell>();

    /// <summary>
    /// On the target row, the limit in the target's direction through the night: the Site's horizon profile raised to the floor, or
    /// the minimum altitude without a profile (PICK-006, #244), as the pick chart draws it (Value is degrees over 90). On the Moon row, the horizon profile in
    /// the Moon's direction (0 without one), cell for cell, where the dial hides the Moon's path. Empty on other rows.
    /// </summary>
    public IReadOnlyList<KeogramCell> Limit => LimitCells ?? Array.Empty<KeogramCell>();
}

/// <summary>
/// The Conditions graphic for one Night, as rings of a dial that runs from an hour before dusk to an hour after dawn (#131). Sky
/// (day, twilight stages, night) is the background; the rows go from the observer outward: cloud, seeing, the Moon and, when a
/// target is picked, its altitude with its Usable windows (#168). DarkFrom and DarkTo bound the night's dark (the nautical dark, #243). Every level,
/// window and word comes from the engine's rules; the keogram only places them on the axis.
/// </summary>
public sealed record Keogram(
    string DateLabel, string DarkLabel, IReadOnlyList<TwilightBand> Sky, IReadOnlyList<KeogramRow> Rows,
    IReadOnlyList<KeogramTick> Ticks, double DarkFrom, double DarkTo, IReadOnlyList<KeogramAlert> Alerts,
    DateTime StartUtc = default, string? TimeZoneId = null, double Hours = 24.0,
    IReadOnlyList<KeogramSpan>? GoWindows = null, KeogramSummary? Summary = null)
{
    public const string NoForecastNote = "No forecast (tick Use MET Norway forecast)";

    /// <summary>
    /// The stretches the dial marks as the time to image (#170): the picked target's Usable windows, which the engine already cuts to
    /// the clear forecast hours (#77); without a target, the dark hours that are clear by the forecast, or all the dark hours without one.
    /// </summary>
    public IReadOnlyList<KeogramSpan> Go => GoWindows ?? Array.Empty<KeogramSpan>();

    /// <summary>
    /// What the go windows mean at this moment, for the centre of the dial (#168): inside one, until when; otherwise when the next one
    /// starts, or that none is left. Null when the moment is not on the dial (another night, or daytime).
    /// </summary>
    public string? NowLine(DateTime utcNow)
    {
        if (FractionAt(utcNow) is not { } now || TimeZoneId is null)
            return null;
        return Go.FirstOrDefault(w => now >= w.From && now < w.To) is { } inside ? $"now: go until {ClockAt(inside.To)}"
            : Go.FirstOrDefault(w => w.From > now) is { } next ? $"now: wait, go at {ClockAt(next.From)}"
            : "now: no window left";
    }

    /// <summary>The axis position of a moment, or null when it is not on the dial.</summary>
    public double? FractionAt(DateTime utc)
    {
        var fraction = (utc - StartUtc).TotalHours / Hours;
        return StartUtc == default || fraction < 0 || fraction > 1 ? null : fraction;
    }

    /// <summary>
    /// What the keogram shows at one moment, in words, for the hover card (#99): the local time, what each ring shows there, any
    /// weather alert, and whether the picked target is usable then. Cloud is a line of its own; the usable windows already leave out
    /// the hours that are not clear (#77).
    /// </summary>
    public KeogramInsight InsightAt(double fraction)
    {
        var time = TimeZoneId is { } zone
            ? TimeZoneInfo.ConvertTimeFromUtc(ToMinute(StartUtc.AddHours(Hours * fraction)), TimeZoneInfo.FindSystemTimeZoneById(zone)).ToString("HH:mm", CultureInfo.InvariantCulture)
            : "";
        static bool Inside(double from, double to, double at) => at >= from && at < to;

        var lines = new List<string>();
        foreach (var row in Rows)
        {
            if (row.Cells.FirstOrDefault(c => Inside(c.From, c.To, fraction)) is { } cell)
                lines.Add(cell.Text);
            if (row.Rain.FirstOrDefault(c => Inside(c.From, c.To, fraction)) is { } rain)
                lines.Add(rain.Text);
        }
        lines.AddRange(Alerts.Where(a => Inside(a.From, a.To, fraction)).Select(a => a.Text));

        var target = Rows.FirstOrDefault(r => r.Kind == KeogramRowKind.Target);
        var verdict = target is null ? ""
            : fraction < DarkFrom || fraction >= DarkTo ? "Not usable: outside the dark night"
            : target.Highlights.Any(h => Inside(h.From, h.To, fraction)) ? "Usable"
            : target.Cells.FirstOrDefault(c => Inside(c.From, c.To, fraction)) is { Cause: { } cause } && cause != AvailabilityCause.Usable
                ? "Not usable: " + new AvailabilityCell(0, 0, SignalLevel.Red, cause).CauseText(target.Limit.FirstOrDefault()?.Text)
            : "Not usable";

        // The table beside the dial: the rings from the observer outward, each value without the ring's name in front.
        var table = new List<KeogramReadoutRow>();
        var alerts = Alerts.Where(a => Inside(a.From, a.To, fraction)).Select(a => a.Text).ToList();
        // Green when nothing is wrong, yellow for a warning, and no level (a grey mark) where no forecast reaches, as nothing is known there.
        var forecast = Rows.FirstOrDefault(r => r.Kind == KeogramRowKind.Cloud)?.Cells.Any(c => Inside(c.From, c.To, fraction)) == true;
        table.Add(alerts.Count > 0 ? new KeogramReadoutRow("Warnings", string.Join(", ", alerts), SignalLevel.Yellow)
            : forecast ? new KeogramReadoutRow("Warnings", "none", SignalLevel.Green)
            : new KeogramReadoutRow("Warnings", "no forecast", null));
        foreach (var row in Rows)
        {
            var name = row.Kind == KeogramRowKind.Target ? "Target" : row.Kind.ToString();
            if (row.Cells.FirstOrDefault(c => Inside(c.From, c.To, fraction)) is not { } cell)
            {
                table.Add(new KeogramReadoutRow(name, row.Note ?? "no forecast", null));
                continue;
            }

            var prefix = row.Kind == KeogramRowKind.Target ? row.Label.Split(' ')[0] + " " : name + " ";
            var value = cell.Text.StartsWith(prefix) ? cell.Text[prefix.Length..] : cell.Text;
            if (row.Rain.FirstOrDefault(c => Inside(c.From, c.To, fraction)) is { } wet)
                value += ", " + char.ToLowerInvariant(wet.Text[0]) + wet.Text[1..];
            if (row.Kind == KeogramRowKind.Target && verdict.Length > 0)
                value += ", " + char.ToLowerInvariant(verdict[0]) + verdict[1..];
            table.Add(new KeogramReadoutRow(name, value, cell.Level));
        }

        var window = Go.FirstOrDefault(w => Inside(w.From, w.To, fraction));
        table.Add(new KeogramReadoutRow("Go window", window is null ? "no" : $"yes, until {ClockAt(window.To)}", window is null ? SignalLevel.Red : SignalLevel.Green));
        return new KeogramInsight(time, lines, verdict, table, StartUtc == default ? null : StartUtc.AddHours(Hours * fraction));
    }

    /// <summary>The Site's clock at a fraction of the axis, to the minute; empty without a time zone.</summary>
    private string ClockAt(double fraction) =>
        TimeZoneId is null ? "" : new LocalTime(TimeZoneId).Clock(ToMinute(StartUtc.AddHours(Hours * fraction)));

    /// <summary>Null when the Sun never gets low enough for a night, as there is then no axis to draw.</summary>
    public static Keogram? For(PlanResult result, PickRow? pick)
    {
        var night = result.Plan.Night;
        if (night.Twilight is not { } twilight || night.MoonTrack is not { } moonTrack)
            return null;

        var local = new LocalTime(result.Site.TimeZone);
        // #131: the dial shows the night, dusk to dawn with an hour either side, instead of 24 hours of which half was daytime.
        var start = (night.DuskUtc ?? twilight.SunsetUtc).AddHours(-1);
        var end = (night.DawnUtc ?? twilight.SunriseUtc).AddHours(1);
        double At(DateTime utc) => Math.Clamp((utc - start).TotalSeconds / (end - start).TotalSeconds, 0.0, 1.0);
        var number = CultureInfo.InvariantCulture;

        // The pick's chart runs from sunset to sunrise; its fractions are moved onto the keogram's axis.
        double OnClock(double x) => At(twilight.SunsetUtc + (twilight.SunriseUtc - twilight.SunsetUtc) * x);
        var timeline = pick?.Timeline;
        var moonBlocked = timeline?.Bands.Where(b => b.Kind == BandKind.MoonBlocked).Select(b => new KeogramSpan(OnClock(b.From), OnClock(b.To))).ToList()
            ?? new List<KeogramSpan>();

        var rows = new List<KeogramRow> { CloudRow(result, start, end, At) };
        if (result.Seeing is not null)
            rows.Add(SeeingRow(result.Seeing, start, end, At));

        // The Moon in four stages (owner, 2026-10-31): below the horizon (green), up but behind the Site's horizon in its direction
        // (yellow: it still brightens the sky), up (yellow), and blocking the picked broadband target (red). Blocking wins over hidden,
        // as the engine counts a Moon behind a hill near the target as blocking too. Under the blocking illumination it never blocks.
        var moonHorizon = moonTrack.HorizonDeg?.Zip(moonTrack.HorizonDeg.Skip(1), (a, b) => (a + b) / 2).ToList();
        rows.Add(new KeogramRow(
            KeogramRowKind.Moon,
            $"Moon {night.Moon.IlluminationPercent.ToString("0", number)}% lit",
            moonTrack.AltitudeDeg.Zip(moonTrack.AltitudeDeg.Skip(1), (a, b) => (a + b) / 2)
                .Select((altitude, i) =>
                {
                    var (from, to) = (At(moonTrack.TimesUtc[i]), At(moonTrack.TimesUtc[i + 1]));
                    var degrees = altitude.ToString("0", number);
                    var stage = altitude <= 0 ? KeogramMoonStage.Below
                        : moonBlocked.Any(b => (from + to) / 2 >= b.From && (from + to) / 2 < b.To) ? KeogramMoonStage.Blocks
                        : moonHorizon is not null && altitude <= moonHorizon[i] ? KeogramMoonStage.Hidden
                        : KeogramMoonStage.Up;
                    var (level, text) = stage switch
                    {
                        KeogramMoonStage.Below => (SignalLevel.Green, "Moon below the horizon"),
                        KeogramMoonStage.Blocks => (SignalLevel.Red, $"Moon {degrees} degrees up, blocks {pick?.Id} (broadband)"),
                        KeogramMoonStage.Hidden => (SignalLevel.Yellow, $"Moon {degrees} degrees up, behind the local horizon"),
                        _ => (SignalLevel.Yellow, $"Moon {degrees} degrees up"),
                    };
                    return new KeogramCell(from, to, AltitudeValue(altitude), text, level, 1.0 - AltitudeValue(altitude), stage);
                })
                .ToList(),
            Array.Empty<KeogramSpan>(),
            null,
            LimitCells: moonHorizon?
                .Select((limit, i) => new KeogramCell(At(moonTrack.TimesUtc[i]), At(moonTrack.TimesUtc[i + 1]), AltitudeValue(limit), "Horizon in the Moon's direction"))
                .ToList()));

        if (pick is not null && timeline is not null)
        {
            // Each stretch is green while usable and red while not (owner, 2026-10-31): the line answers "can I image it now?", and the
            // readout names why not. Yellow is not used, as the engine has no "maybe". A dark hour the forecast does not call clear is
            // named cloud, as on the strip and in the hourly table (#251), rather than falling through to "window too short".
            var target = timeline.Chart.Target;
            var clouded = Tonight.NotClear(result.Forecast?.Snapshot, result.Limits, result.Plan.Night);
            AvailabilityCause CauseOf(double x, double altitude)
            {
                var utc = twilight.SunsetUtc + (twilight.SunriseUtc - twilight.SunsetUtc) * x;
                return Tonight.WithForecast(Tonight.CauseAt(timeline, x, altitude), clouded(utc));
            }

            rows.Add(new KeogramRow(
                KeogramRowKind.Target,
                $"{pick.Id} {pick.Name}".TrimEnd(),
                target.Zip(target.Skip(1), (a, b) => (From: OnClock(a.X), To: OnClock(b.X), X: (a.X + b.X) / 2, Altitude: (a.Y + b.Y) / 2))
                    .Select(s => (Cell: s, Cause: CauseOf(s.X, s.Altitude)))
                    .Select(c => new KeogramCell(
                        c.Cell.From, c.Cell.To, AltitudeValue(c.Cell.Altitude),
                        c.Cell.Altitude > 0 ? $"{pick.Id} {c.Cell.Altitude.ToString("0", number)} degrees up" : $"{pick.Id} below the horizon",
                        c.Cause == AvailabilityCause.Usable ? SignalLevel.Green : SignalLevel.Red, AltitudeValue(c.Cell.Altitude), Cause: c.Cause))
                    .ToList(),
                timeline.Bands.Where(b => b.Kind == BandKind.Usable).Select(b => new KeogramSpan(OnClock(b.From), OnClock(b.To))).ToList(),
                null,
                LimitCells: timeline.Chart.Limit.Zip(timeline.Chart.Limit.Skip(1), (a, b) => new KeogramCell(
                        OnClock(a.X), OnClock(b.X), AltitudeValue((a.Y + b.Y) / 2), timeline.Chart.LimitLabel))
                    .ToList(),
                HorizonCells: (timeline.Chart.Horizon ?? timeline.Chart.Limit).Zip((timeline.Chart.Horizon ?? timeline.Chart.Limit).Skip(1), (a, b) => new KeogramCell(
                        OnClock(a.X), OnClock(b.X), AltitudeValue((a.Y + b.Y) / 2), "Horizon"))
                    .ToList()));
        }

        var sky = new List<TwilightBand> { new("Day", 0.0, At(twilight.SunsetUtc)) };
        sky.AddRange(PickTimeline.TwilightBands(night, At));
        sky.Add(new TwilightBand("Day", At(twilight.SunriseUtc), 1.0));

        var darkFrom = night.DuskUtc is { } from ? At(from) : 0.0;
        var darkTo = night.DawnUtc is { } to ? At(to) : 1.0;
        var go = GoFor(result, rows, darkFrom, darkTo, start, end, At);

        return new Keogram(
            $"{local.DateTime(start)} to {local.DateTime(end)}",
            night is { DuskUtc: { } dusk, DawnUtc: { } dawn } ? $"Dark {local.Clock(dusk)}-{local.Clock(dawn)}" : "",
            sky, rows, HourTicks(result.Site.TimeZone, start, end, At), darkFrom, darkTo,
            AlertsFor(result, start, end, At), start, result.Site.TimeZone, (end - start).TotalHours,
            go, SummaryFor(result, go, rows.Any(r => r.Kind == KeogramRowKind.Target), local, start, end));
    }

    /// <summary>
    /// A moment taken back off the axis, to its minute: rounded to the second first, as a fraction does not return the exact second it
    /// came from, then the seconds dropped, as every other clock in the app does (#179).
    /// </summary>
    private static DateTime ToMinute(DateTime utc) =>
        new((utc.Ticks + TimeSpan.TicksPerSecond / 2) / TimeSpan.TicksPerSecond * TimeSpan.TicksPerSecond / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute, DateTimeKind.Utc);

    /// <summary>
    /// See <see cref="Go"/>. Forecast hours that are not clear are taken out, and so are the dark hours a forecast that reaches the night
    /// does not cover (#178); a night it does not reach at all counts by the dark alone.
    /// </summary>
    private static List<KeogramSpan> GoFor(
        PlanResult result, List<KeogramRow> rows, double darkFrom, double darkTo, DateTime start, DateTime end, Func<DateTime, double> at)
    {
        if (rows.FirstOrDefault(r => r.Kind == KeogramRowKind.Target) is { } target)
            return target.Highlights.ToList();
        if (result.Plan.Night.DuskUtc is null)
            return new List<KeogramSpan>();

        var spans = new List<KeogramSpan> { new(darkFrom, darkTo) };
        if (result.Forecast?.Snapshot is not { } snapshot)
            return spans;
        void Cut(double cutFrom, double cutTo) =>
            spans = spans.SelectMany(s => cutTo <= s.From || cutFrom >= s.To
                    ? new[] { s }
                    : new[] { new KeogramSpan(s.From, cutFrom), new KeogramSpan(cutTo, s.To) }.Where(p => p.To - p.From > 1e-9))
                .ToList();

        var hours = snapshot.Hours.Where(h => h.HourStartUtc.AddHours(1) > start && h.HourStartUtc < end).OrderBy(h => h.HourStartUtc).ToList();
        foreach (var hour in hours.Where(h => !ConditionsRules.IsClear(h, result.Limits)))
            Cut(at(hour.HourStartUtc), at(hour.HourStartUtc.AddHours(1)));

        var covered = hours.Select(h => (From: at(h.HourStartUtc), To: at(h.HourStartUtc.AddHours(1)))).Where(c => c.To > darkFrom && c.From < darkTo).ToList();
        if (covered.Count > 0)
        {
            var from = darkFrom;
            foreach (var (coverFrom, coverTo) in covered)
            {
                if (coverFrom > from)
                    Cut(from, coverFrom);
                from = Math.Max(from, coverTo);
            }

            if (from < darkTo)
                Cut(from, darkTo);
        }

        return spans;
    }

    private static KeogramSummary SummaryFor(PlanResult result, List<KeogramSpan> go, bool hasTarget, LocalTime local, DateTime start, DateTime end)
    {
        string Clock(double fraction) => local.Clock(ToMinute(start + (end - start) * fraction));
        var windows = go.Take(2).Select(w => $"{Clock(w.From)} – {Clock(w.To)}").ToList();
        if (go.Count > 2)
            windows.Add($"and {go.Count - 2} more");
        if (go.Count == 0)
            windows.Add("no window");

        var hours = go.Sum(w => w.To - w.From) * (end - start).TotalHours;
        var detail = $"{hours.ToString("0.0", CultureInfo.InvariantCulture)} h "
            + (hasTarget ? "usable" : result.Plan.Conditions.Verdict is not null ? "clear and dark" : "dark");

        // The word is the engine's call for the night, so the dial never disagrees with it.
        return result.Plan.Conditions.Verdict is { } verdict
            ? new KeogramSummary(
                verdict.Level switch { VerdictLevel.Go => "Go", VerdictLevel.Marginal => "Marginal", _ => "No-go" },
                verdict.Level switch { VerdictLevel.Go => SignalLevel.Green, VerdictLevel.Marginal => SignalLevel.Yellow, _ => SignalLevel.Red },
                windows, detail)
            : result.Plan.Conditions.ForecastOld ? new KeogramSummary(OldForecast.Word, null, windows, detail)
            : new KeogramSummary(result.Plan.Night switch { { DuskUtc: null } => "No dark", { NarrowbandOnly: true } => "Nautical dark", _ => "Dark" }, null, windows, detail);
    }

    private static List<KeogramTick> HourTicks(string timeZoneId, DateTime start, DateTime end, Func<DateTime, double> at)
    {
        // Stepped in UTC through LocalTime, so the hour the clocks go back through is drawn twice and marked (#118).
        var local = new LocalTime(timeZoneId);
        return local.WholeHours(start, end).Where(h => h.Utc < end).Select(h => new KeogramTick(at(h.Utc), local.HourLabel(h.Utc, "HH:mm"))).ToList();
    }

    private static double AltitudeValue(double altitudeDeg) => Math.Clamp(altitudeDeg / 90.0, 0.0, 1.0);

    private static KeogramRow CloudRow(PlanResult result, DateTime start, DateTime end, Func<DateTime, double> at)
    {
        KeogramRow Empty(string note) =>
            new(KeogramRowKind.Cloud, "Cloud", Array.Empty<KeogramCell>(), Array.Empty<KeogramSpan>(), note);

        if (result.Forecast is null)
            return Empty(NoForecastNote);
        if (result.Forecast.Snapshot is not { } snapshot)
            return Empty($"Forecast not available: {result.Forecast.Problem ?? "no forecast"}");

        var cells = snapshot.Hours
            .Where(h => h.HourStartUtc.AddHours(1) > start && h.HourStartUtc < end)
            .OrderBy(h => h.HourStartUtc)
            .Select(h => new KeogramCell(
                at(h.HourStartUtc), at(h.HourStartUtc.AddHours(1)), Math.Clamp(h.CloudCoverPercent / 100.0, 0.0, 1.0),
                $"Cloud {h.CloudCoverPercent.ToString("0", CultureInfo.InvariantCulture)}%",
                Tonight.CloudLevel(h.CloudCoverPercent, result.Limits), 1.0 - Math.Clamp(h.CloudCoverPercent / 100.0, 0.0, 1.0)))
            .ToList();

        var rain = snapshot.Hours
            .Where(h => h.HourStartUtc.AddHours(1) > start && h.HourStartUtc < end && h.PrecipitationMm >= result.Limits.RainNotClearMm)
            .OrderBy(h => h.HourStartUtc)
            .Select(h => new KeogramCell(
                at(h.HourStartUtc), at(h.HourStartUtc.AddHours(1)), Math.Clamp(h.PrecipitationMm / 2.0, 0.0, 1.0),
                $"Rain {h.PrecipitationMm.ToString("0.0", CultureInfo.InvariantCulture)} mm an hour"))
            .ToList();

        return cells.Count == 0
            ? Empty("The forecast does not cover this night")
            : new KeogramRow(KeogramRowKind.Cloud, "Cloud", cells, Array.Empty<KeogramSpan>(), null, rain);
    }

    /// <summary>
    /// Seeing per 3-hour block, scored in arcseconds as the Seeing signal is (#102): the score sets the level and the fill. Value stays
    /// the steadiness, level 1 (steadiest air) 1 and level 8 0. The row only holds what 7Timer! forecast (about 3 days), clipped to the axis.
    /// </summary>
    private static KeogramRow SeeingRow(SeeingResult seeing, DateTime start, DateTime end, Func<DateTime, double> at)
    {
        KeogramRow Empty(string note) =>
            new(KeogramRowKind.Seeing, "Seeing", Array.Empty<KeogramCell>(), Array.Empty<KeogramSpan>(), note);

        if (seeing.Snapshot is not { } snapshot)
            return Empty($"Seeing not available: {seeing.Problem ?? "no forecast"}");

        var cells = snapshot.Points
            .Where(p => p.EndUtc > start && p.StartUtc < end)
            .Select(p => new KeogramCell(
                at(p.StartUtc), at(p.EndUtc), (8 - p.Seeing) / 7.0,
                $"Seeing {SevenTimerScale.Arcsec(p.Seeing)} (level {p.Seeing} of 8), transparency level {p.Transparency} of 8",
                Favourability.Level(Favourability.Seeing(p.Seeing)), Favourability.Seeing(p.Seeing) / 10.0))
            .ToList();

        return cells.Count == 0
            ? Empty("The seeing forecast does not cover this night")
            : new KeogramRow(KeogramRowKind.Seeing, "Seeing", cells, Array.Empty<KeogramSpan>(), null);
    }

    /// <summary>Hours with gusts or a dew risk by the engine's rules, neighbouring hours joined into one stretch each.</summary>
    private static List<KeogramAlert> AlertsFor(PlanResult result, DateTime start, DateTime end, Func<DateTime, double> at)
    {
        var alerts = new List<KeogramAlert>();
        if (result.Forecast?.Snapshot is not { } snapshot)
            return alerts;

        var hours = snapshot.Hours.Where(h => h.HourStartUtc.AddHours(1) > start && h.HourStartUtc < end).OrderBy(h => h.HourStartUtc).ToList();
        void Join(string kind, Func<HourlyConditions, bool> hit, Func<IEnumerable<HourlyConditions>, string> text)
        {
            var run = new List<HourlyConditions>();
            void Flush()
            {
                if (run.Count > 0)
                    alerts.Add(new KeogramAlert(kind, at(run[0].HourStartUtc), at(run[^1].HourStartUtc.AddHours(1)), text(run)));
                run = new List<HourlyConditions>();
            }

            foreach (var hour in hours)
            {
                if (!hit(hour) || (run.Count > 0 && run[^1].HourStartUtc.AddHours(1) != hour.HourStartUtc))
                    Flush();
                if (hit(hour))
                    run.Add(hour);
            }

            Flush();
        }

        Join("Gust", h => h.GustMs >= result.Limits.GustWarningMs,
            run => $"Gusts {run.Max(h => h.GustMs!.Value).ToString("0.0", CultureInfo.InvariantCulture)} m/s");
        Join("Dew",
            h => h.DewPointC is { } dew ? h.TemperatureC - dew <= result.Limits.DewSpreadWarningC
                : h.HumidityPercent >= result.Limits.DewHumidityPercent,
            _ => "Dew risk");
        return alerts;
    }
}
