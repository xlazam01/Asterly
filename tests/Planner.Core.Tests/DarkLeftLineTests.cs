using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>#142: the status bar's dark time left, in the Site's local time.</summary>
public class DarkLeftLineTests
{
    private static readonly DateTime Dusk = new(2026, 10, 21, 17, 47, 0, DateTimeKind.Utc);   // 19:47 in Prague (CEST)
    private static readonly DateTime Dawn = new(2026, 10, 22, 3, 47, 0, DateTimeKind.Utc);    // 05:47

    private static DarkTimeLeft Dark(DarkPhase phase, TimeSpan left, double fraction) =>
        new(phase, Dusk, Dawn, left, fraction, Source.Computed);

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void Before_dusk_on_the_same_day_it_gives_the_local_start()
    {
        var line = DarkLeftLine.For(Dark(DarkPhase.Before, TimeSpan.FromHours(10), 1.0), "Europe/Prague", Dusk.AddHours(-3));

        Assert.Equal("Dark from 19:47", line.Text);
        Assert.Equal(1.0, line.Fill);
        Assert.Equal("Dark 19:47 to 05:47 (10 h), Sun below -12°; broadband needs -18°. Computed.", line.Tip);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void Before_dusk_on_another_day_it_adds_the_date()
    {
        var line = DarkLeftLine.For(Dark(DarkPhase.Before, TimeSpan.FromHours(10), 1.0), "Europe/Prague", Dusk.AddDays(-2));

        Assert.Equal("Dark from Wed 21 Oct 19:47", line.Text);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void In_the_dark_it_gives_the_time_left_and_the_local_end()
    {
        var line = DarkLeftLine.For(Dark(DarkPhase.During, new TimeSpan(7, 21, 0), 0.736), "Europe/Prague", Dawn.AddMinutes(-441));

        Assert.Equal("Dark left 7 h 21 min, to 05:47", line.Text);
        Assert.Equal(0.736, line.Fill);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void Under_an_hour_it_gives_minutes_only()
    {
        var line = DarkLeftLine.For(Dark(DarkPhase.During, TimeSpan.FromMinutes(42), 0.07), "Europe/Prague", Dawn.AddMinutes(-42));

        Assert.Equal("Dark left 42 min, to 05:47", line.Text);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void After_dawn_it_says_the_dark_is_over()
    {
        var line = DarkLeftLine.For(Dark(DarkPhase.Over, TimeSpan.Zero, 0.0), "Europe/Prague", Dawn.AddHours(1));

        Assert.Equal("Dark over at 05:47", line.Text);
        Assert.Equal(0.0, line.Fill);
    }

    [Fact]
    [Trait("Requirement", "COND-007")]
    public void Without_any_dark_it_says_so()
    {
        var none = new DarkTimeLeft(DarkPhase.None, null, null, TimeSpan.Zero, 0.0, Source.Computed);

        var line = DarkLeftLine.For(none, "Europe/Prague", Dusk);

        Assert.Equal("No dark", line.Text);
        Assert.Equal("The Sun stays above -12° this night. Computed.", line.Tip);
    }
}
