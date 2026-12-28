using System.Text;
using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>A target's best nights from the Season panel as an iCalendar file (#143, RFC 5545).</summary>
public sealed class SeasonCalendarTests
{
    private static readonly Site Prague = new("home", 50.08, 14.42, 300, "Europe/Prague");
    private static readonly Target M31 = new("NGC0224", 0.712, 41.27, "Andromeda Galaxy");
    private static readonly DateTime Stamp = new(2026, 10, 21, 14, 0, 0, DateTimeKind.Utc);

    private static UsableWindow Window(string start, string end) =>
        new(DateTime.Parse(start, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal),
            DateTime.Parse(end, null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal));

    private static Season SeasonOf(DateOnly first, params double[] hours)
    {
        var nights = hours.Select((_, n) => new SeasonNight(first.AddDays(n), 10, 5)).ToList();
        var windows = hours.Select((h, n) =>
        {
            var start = first.AddDays(n).ToDateTime(new TimeOnly(19, 0), DateTimeKind.Utc);
            return h > 0 ? new[] { new UsableWindow(start, start.AddHours(h)) } : Array.Empty<UsableWindow>();
        }).ToList<IReadOnlyList<UsableWindow>>();
        return new Season(nights, new[] { new SeasonRow(M31.Id, ImagingMode.Broadband, hours, windows) });
    }

    private static string[] Lines(string ics) => ics.Split("\r\n");

    /// <summary>The content lines with the folding undone (RFC 5545 3.1).</summary>
    private static string[] Unfolded(string ics) => ics.Replace("\r\n ", "").Split("\r\n");

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void The_best_nights_are_the_most_usable_ones_from_the_chosen_night_on_in_date_order()
    {
        var season = SeasonOf(new DateOnly(2026, 10, 19), 9, 8, 1, 0, 3, 5, 2, 4);

        var best = SeasonCalendar.BestNights(season, M31.Id, new DateOnly(2026, 10, 21), count: 3);

        // 19 and 20 Oct are before the chosen night; 22 Oct has no usable time.
        Assert.Equal(new[] { new DateOnly(2026, 10, 23), new DateOnly(2026, 10, 24), new DateOnly(2026, 10, 26) }, best.Select(n => n.LocalDate));
        Assert.Equal(new[] { 3.0, 5.0, 4.0 }, best.Select(n => n.Hours));
    }

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void Without_usable_nights_ahead_there_are_no_best_nights_and_another_target_has_none()
    {
        var season = SeasonOf(new DateOnly(2026, 12, 30), 4, 0);

        Assert.Empty(SeasonCalendar.BestNights(season, M31.Id, new DateOnly(2026, 12, 31)));
        Assert.Empty(SeasonCalendar.BestNights(season, "NGC3031", new DateOnly(2026, 12, 30)));
    }

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void The_file_is_an_icalendar_with_crlf_lines_of_at_most_75_octets_and_one_event_per_usable_window()
    {
        var nights = new[]
        {
            new CalendarNight(new DateOnly(2026, 11, 5), new[] { Window("2026-11-05T17:40:00Z", "2026-11-06T00:15:00Z") }),
            new CalendarNight(new DateOnly(2026, 11, 6), new[] { Window("2026-11-06T17:40:00Z", "2026-11-06T20:00:00Z"), Window("2026-11-07T01:00:00Z", "2026-11-07T03:30:00Z") }),
        };

        var ics = SeasonCalendar.Ics(Prague, M31, nights, Stamp);

        Assert.EndsWith("\r\n", ics);
        Assert.DoesNotContain("\n", ics.Replace("\r\n", ""));
        Assert.All(Lines(ics), l => Assert.True(Encoding.UTF8.GetByteCount(l) <= 75, $"{Encoding.UTF8.GetByteCount(l)} octets: {l}"));
        var lines = Unfolded(ics);
        Assert.Equal(new[] { "BEGIN:VCALENDAR", "VERSION:2.0" }, lines[..2]);
        Assert.Contains(lines, l => l.StartsWith("PRODID:"));
        Assert.Equal("END:VCALENDAR", lines[^2]);
        Assert.Equal(3, lines.Count(l => l == "BEGIN:VEVENT"));
        Assert.Equal(3, lines.Count(l => l == "END:VEVENT"));
        Assert.Equal(3, lines.Count(l => l == "DTSTAMP:20261021T140000Z"));
        Assert.Equal(3, lines.Where(l => l.StartsWith("UID:")).Distinct().Count());
        Assert.Equal(new[] { "DTSTART:20261106T174000Z", "DTSTART:20261107T010000Z" }, lines.Where(l => l.StartsWith("DTSTART:2026110")).Skip(1));
        Assert.Contains("DTEND:20261106T001500Z", lines);
        Assert.Contains("TRANSP:TRANSPARENT", lines);
    }

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void Each_event_names_the_target_and_says_it_is_geometry_and_moon_only_with_no_weather()
    {
        var nights = new[] { new CalendarNight(new DateOnly(2026, 11, 5), new[] { Window("2026-11-05T17:40:00Z", "2026-11-06T00:15:00Z") }) };

        var lines = Unfolded(SeasonCalendar.Ics(Prague, M31, nights, Stamp));

        Assert.Contains(@"SUMMARY:NGC0224 Andromeda Galaxy: usable 18:40–01:15 (6.6 h)", lines);
        var description = lines.Single(l => l.StartsWith("DESCRIPTION:"));
        Assert.Contains(@"geometry and Moon only\, no weather", description);
        Assert.Contains("from home", description);
        Assert.Contains("Europe/Prague", description);
        Assert.Contains(@"\n", description);
    }

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void Text_values_escape_commas_semicolons_backslashes_and_line_breaks()
    {
        var target = new Target("X1", 0, 0, @"A, B; C\D");
        var nights = new[] { new CalendarNight(new DateOnly(2026, 11, 5), new[] { Window("2026-11-05T18:00:00Z", "2026-11-05T20:00:00Z") }) };

        var lines = Unfolded(SeasonCalendar.Ics(Prague with { Name = "Hill\nTop" }, target, nights, Stamp));

        Assert.Contains(lines, l => l.StartsWith(@"SUMMARY:X1 A\, B\; C\\D: usable"));
        Assert.Contains(lines, l => l.StartsWith("DESCRIPTION:") && l.Contains(@"from Hill\nTop"));
    }

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void Times_are_utc_and_the_local_clock_follows_prague_summer_and_winter_time_through_the_change()
    {
        // The clocks go back at 01:00 UTC on 25 Oct 2026 (03:00 CEST becomes 02:00 CET).
        var nights = new[]
        {
            new CalendarNight(new DateOnly(2026, 7, 10), new[] { Window("2026-07-10T21:00:00Z", "2026-07-11T01:00:00Z") }),
            new CalendarNight(new DateOnly(2026, 10, 24), new[] { Window("2026-10-24T22:00:00Z", "2026-10-25T03:00:00Z") }),
            new CalendarNight(new DateOnly(2026, 12, 1), new[] { Window("2026-12-01T17:00:00Z", "2026-12-02T04:00:00Z") }),
        };

        var lines = Unfolded(SeasonCalendar.Ics(Prague, M31, nights, Stamp));

        Assert.Equal(new[] { "DTSTART:20260710T210000Z", "DTSTART:20261024T220000Z", "DTSTART:20261201T170000Z" }, lines.Where(l => l.StartsWith("DTSTART")));
        Assert.Equal(new[] { "DTEND:20260711T010000Z", "DTEND:20261025T030000Z", "DTEND:20261202T040000Z" }, lines.Where(l => l.StartsWith("DTEND")));
        var summaries = lines.Where(l => l.StartsWith("SUMMARY:")).ToList();
        Assert.Contains("usable 23:00–03:00 (4.0 h)", summaries[0]);   // CEST, UTC+2
        Assert.Contains("usable 00:00–04:00 (5.0 h)", summaries[1]);   // starts in CEST, ends in CET
        Assert.Contains("usable 18:00–05:00 (11.0 h)", summaries[2]);  // CET, UTC+1
    }

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void Event_times_are_whole_minutes_and_the_uid_stays_the_same_for_the_same_night_and_target()
    {
        var nights = new[] { new CalendarNight(new DateOnly(2026, 11, 5), new[] { Window("2026-11-05T17:40:29Z", "2026-11-06T00:15:31Z") }) };

        var first = Unfolded(SeasonCalendar.Ics(Prague, M31, nights, Stamp));
        var again = Unfolded(SeasonCalendar.Ics(Prague, M31, nights, Stamp.AddDays(3)));

        Assert.Contains("DTSTART:20261105T174000Z", first);
        Assert.Contains("DTEND:20261106T001600Z", first);
        Assert.Equal(first.Single(l => l.StartsWith("UID:")), again.Single(l => l.StartsWith("UID:")));
    }

    [Fact]
    [Trait("Requirement", "PICK-011")]
    public void The_file_goes_in_the_exports_folder_named_by_the_first_night_and_the_target()
    {
        var path = SeasonCalendar.PathFor(Path.Combine("data"), new DateOnly(2026, 10, 21), "NGC 224/x");

        Assert.Equal(Path.Combine("data", "exports", "2026-10-21-NGC224x-best-nights.ics"), path);
    }
}
