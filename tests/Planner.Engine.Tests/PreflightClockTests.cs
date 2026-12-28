using Planner.Engine;

namespace Planner.Engine.Tests;

public class PreflightClockTests
{
    private static PreflightCheck ClockCheck(ClockOffsets? clock)
    {
        var site = new Site("home", 50.0, 14.4, 250, "Europe/Prague");
        var report = Preflight.Run(new PreflightInputs(site, null, null, DateTime.UtcNow, TemplateState.Valid, null, clock));
        return report.Checks.Single(c => c.Id == "clock");
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_clock_check_passes_when_the_pc_and_the_site_are_on_the_same_time()
    {
        var check = ClockCheck(new ClockOffsets(120, 120));

        Assert.Equal(CheckStatus.Pass, check.Status);
        Assert.Equal("This PC's clock is on the Site's time (UTC+02:00); segment times in the export are clock times on this PC.", check.Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_clock_check_warns_when_they_differ_and_says_by_how_much()
    {
        var check = ClockCheck(new ClockOffsets(0, 120));

        Assert.Equal(CheckStatus.Warn, check.Status);
        Assert.Equal(
            "This PC is on UTC+00:00 but the Site is on UTC+02:00: clock times in an exported sequence would be 2 h 0 min off. Set the PC to the Site's time zone before running it.",
            check.Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Offsets_with_minutes_and_negative_signs_are_written_plainly()
    {
        Assert.Contains("UTC-03:30", ClockCheck(new ClockOffsets(-210, -210)).Detail);
        Assert.Contains("1 h 30 min off", ClockCheck(new ClockOffsets(330, 240)).Detail);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void Without_offsets_the_clock_check_is_not_possible()
    {
        Assert.Equal(CheckStatus.NotChecked, ClockCheck(null).Status);
    }
}
