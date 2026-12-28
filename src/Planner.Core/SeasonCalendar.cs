using System.Globalization;
using System.Text;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One of a target's best nights: its date and the usable windows of that night.</summary>
public sealed record CalendarNight(DateOnly LocalDate, IReadOnlyList<UsableWindow> Windows)
{
    public double Hours => Windows.Sum(w => w.Duration.TotalHours);
}

/// <summary>
/// A target's best nights from the Season panel as an iCalendar file (#143, RFC 5545): one event per usable window, by the
/// astronomy alone like the Season itself. Times are written in UTC, so no VTIMEZONE is needed and every calendar shows them in
/// its own zone across the clock changes; the summary and the description give the Site's local clock as well.
/// </summary>
public static class SeasonCalendar
{
    /// <summary>How many nights go into the file at most.</summary>
    public const int NightCount = 14;

    /// <summary>
    /// The <paramref name="count"/> nights with the most usable hours from <paramref name="from"/> to the end of the Season, in date
    /// order; on equal hours the earlier night wins. Nights without usable time are never chosen.
    /// </summary>
    public static IReadOnlyList<CalendarNight> BestNights(Season season, string targetId, DateOnly from, int count = NightCount)
    {
        if (season.Rows.FirstOrDefault(r => r.TargetId == targetId) is not { } row)
            return Array.Empty<CalendarNight>();

        return season.Nights.Select((night, n) => new CalendarNight(night.LocalDate, row.Windows[n]))
            .Where(night => night.LocalDate >= from && night.Windows.Count > 0)
            .OrderByDescending(night => night.Hours).ThenBy(night => night.LocalDate)
            .Take(count)
            .OrderBy(night => night.LocalDate)
            .ToList();
    }

    public static string Ics(Site site, Target target, IReadOnlyList<CalendarNight> nights, DateTime stampUtc)
    {
        var number = CultureInfo.InvariantCulture;
        var local = new LocalTime(site.TimeZone);
        var title = $"{target.Id} {target.Name}".TrimEnd();
        var text = new StringBuilder();
        void Line(string line) => Fold(text, line);

        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//Asterly//Season best nights//EN");
        Line("CALSCALE:GREGORIAN");
        Line("METHOD:PUBLISH");
        Line("X-WR-CALNAME:" + Escape($"{title}: best nights"));
        foreach (var night in nights)
            for (var w = 0; w < night.Windows.Count; w++)
            {
                var start = ToMinute(night.Windows[w].StartUtc);
                var end = ToMinute(night.Windows[w].EndUtc);
                var hours = (end - start).TotalHours.ToString("0.0", number);
                Line("BEGIN:VEVENT");
                Line($"UID:{night.LocalDate:yyyyMMdd}-{w + 1}-{Safe(target.Id)}-{Safe(site.Name)}@asterly");
                Line("DTSTAMP:" + Utc(ToMinute(stampUtc)));
                Line("DTSTART:" + Utc(start));
                Line("DTEND:" + Utc(end));
                Line("SUMMARY:" + Escape($"{title}: usable {local.Clock(start)}–{local.Clock(end)} ({hours} h)"));
                Line("DESCRIPTION:" + Escape(
                    $"{title} is usable {local.Clock(start)}–{local.Clock(end)} {site.TimeZone} time on the night of {LocalTime.Date(night.LocalDate)}, "
                    + $"from {site.Name}.\n"
                    + "By geometry and Moon only, no weather: above the minimum altitude or the horizon, in astronomical darkness, and clear of "
                    + "the Moon for broadband. Check the forecast on the day.\n"
                    + "From the Season panel in Asterly."));
                Line("TRANSP:TRANSPARENT");
                Line("END:VEVENT");
            }

        Line("END:VCALENDAR");
        return text.ToString();
    }

    /// <summary>The file for a target's best nights: &lt;data&gt;/exports/&lt;first night&gt;-&lt;target&gt;-best-nights.ics, beside the NINA exports (#126).</summary>
    public static string PathFor(string dataFolder, DateOnly from, string targetId) =>
        Path.Combine(dataFolder, "exports", $"{from:yyyy-MM-dd}-{Safe(targetId)}-best-nights.ics");

    public static string Save(string path, string ics)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        File.WriteAllText(path, ics, new UTF8Encoding(false));
        return path;
    }

    private static string Safe(string text) => string.Concat(text.Where(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));

    private static DateTime ToMinute(DateTime utc) =>
        new DateTime((utc.Ticks + TimeSpan.TicksPerMinute / 2) / TimeSpan.TicksPerMinute * TimeSpan.TicksPerMinute, DateTimeKind.Utc);

    private static string Utc(DateTime utc) => utc.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    /// <summary>A TEXT value (RFC 5545 3.3.11): backslash, semicolon and comma escaped, line breaks as \n.</summary>
    private static string Escape(string value) =>
        value.Replace(@"\", @"\\").Replace(";", @"\;").Replace(",", @"\,").Replace("\r\n", @"\n").Replace("\n", @"\n");

    /// <summary>A content line folded at 75 octets without splitting a character, each piece ended by CRLF (RFC 5545 3.1).</summary>
    private static void Fold(StringBuilder text, string line)
    {
        var octets = 0;
        foreach (var rune in line.EnumerateRunes())
        {
            if (octets + rune.Utf8SequenceLength > 75)
            {
                text.Append("\r\n ");
                octets = 1;
            }

            text.Append(rune.ToString());
            octets += rune.Utf8SequenceLength;
        }

        text.Append("\r\n");
    }
}
