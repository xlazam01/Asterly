using Planner.Core;

namespace Planner.Core.Tests;

public sealed class LocalTimeTests
{
    // Prague, night of 24 to 25 Oct 2026: the clocks go back at 03:00 CEST (01:00 UTC) to 02:00 CET.
    private static readonly LocalTime Prague = new("Europe/Prague");
    private static readonly DateTime Dusk = new(2026, 10, 24, 17, 41, 0, DateTimeKind.Utc);
    private static readonly DateTime Dawn = new(2026, 10, 25, 3, 51, 0, DateTimeKind.Utc);

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_hour_the_clocks_go_back_through_comes_twice_and_the_second_is_marked()
    {
        var hours = Prague.WholeHours(Dusk, Dawn);

        Assert.Equal(new[] { 20, 21, 22, 23, 0, 1, 2, 2, 3, 4 }, hours.Select(h => h.Hour));
        Assert.Equal(new[] { "02", "02′" }, hours.Where(h => h.Hour == 2).Select(h => Prague.HourLabel(h.Utc)));
        Assert.Equal("03:00", Prague.HourLabel(hours.Single(h => h.Hour == 3).Utc, "HH:mm"));
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void A_night_with_a_clock_change_says_so_and_another_night_does_not()
    {
        Assert.Equal("Clocks go back at 03:00: 02:00–03:00 comes twice, the second time marked 02′", Prague.ClockChange(Dusk, Dawn));
        Assert.Null(Prague.ClockChange(Dusk.AddDays(1), Dawn.AddDays(1)));
        Assert.Equal("Clocks go forward at 02:00: the hour to 03:00 is skipped",
            Prague.ClockChange(new DateTime(2026, 3, 28, 18, 0, 0, DateTimeKind.Utc), new DateTime(2026, 3, 29, 4, 0, 0, DateTimeKind.Utc)));
    }
}
