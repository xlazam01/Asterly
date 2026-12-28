using Planner.Engine;

namespace Planner.Engine.Tests;

public class BackupTargetTests
{
    private static readonly DateTime Dusk = new(2026, 10, 21, 17, 47, 0, DateTimeKind.Utc);

    private static Pick Make(string id, double raHours, double decDeg, params (double StartMinutes, double Minutes)[] windows)
    {
        var list = windows.Select(w => new UsableWindow(Dusk.AddMinutes(w.StartMinutes), Dusk.AddMinutes(w.StartMinutes + w.Minutes))).ToList();
        return new Pick(
            new Target(id, raHours, decDeg), ImagingMode.Narrowband, list, list.Sum(w => w.Duration.TotalHours), 80, "why", 0,
            null, false, null, Array.Empty<FilterSegment>(), null, null, Array.Empty<UsableWindow>());
    }

    // The primary is at RA 0 h, Dec 0. Others sit 90, 15 and exactly 30 degrees away along the equator.
    private static readonly Pick Primary = Make("A", 0, 0, (0, 600));

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void The_backup_is_the_highest_ranked_other_target_that_is_usable_at_dusk_and_far_enough_from_the_primary()
    {
        var ranked = new[] { Primary, Make("NEAR", 1, 0, (0, 600)), Make("FAR", 6, 0, (0, 600)), Make("ALSO", 8, 0, (0, 600)) };

        Assert.Equal("FAR", BackupTarget.Choose(ranked, Primary, Dusk)!.Target.Id);
    }

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void Exactly_thirty_degrees_away_is_far_enough_and_the_primary_itself_is_never_chosen()
    {
        var thirty = Make("THIRTY", 2, 0, (0, 120));

        Assert.Equal("THIRTY", BackupTarget.Choose(new[] { Primary, thirty }, Primary, Dusk)!.Target.Id);
        Assert.Null(BackupTarget.Choose(new[] { Primary }, Primary, Dusk));
    }

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void A_target_must_have_a_full_hour_of_usable_time_at_the_start_of_the_night()
    {
        var shortStart = Make("SHORT", 6, 0, (0, 59));            // 59 minutes at dusk: too short
        var laterOnly = Make("LATER", 7, 0, (180, 400));          // up, but not at the start of the Night
        var justEnough = Make("OK", 8, 0, (0, 60));

        var chosen = BackupTarget.Choose(new[] { Primary, shortStart, laterOnly, justEnough }, Primary, Dusk);

        Assert.Equal("OK", chosen!.Target.Id);
    }

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void A_window_that_began_before_dusk_counts_as_usable_at_the_start()
    {
        var up = Make("UP", 6, 0, (-30, 200));

        Assert.Equal("UP", BackupTarget.Choose(new[] { Primary, up }, Primary, Dusk)!.Target.Id);
    }

    [Fact]
    [Trait("Requirement", "EXP-004")]
    public void With_no_candidate_there_is_no_backup()
    {
        var ranked = new[] { Primary, Make("NEAR", 1, 0, (0, 600)), Make("LATE", 6, 0, (240, 300)) };

        Assert.Null(BackupTarget.Choose(ranked, Primary, Dusk));
    }

    [Theory]
    [Trait("Requirement", "EXP-004")]
    [InlineData(0, 0, 6, 0, 90)]
    [InlineData(0, 0, 1, 0, 15)]
    [InlineData(0, 90, 12, 90, 0)]            // the same point at the pole
    [InlineData(0, 90, 0, -90, 180)]
    public void The_separation_is_the_angle_on_the_sky(double ra1, double dec1, double ra2, double dec2, double expected)
    {
        Assert.Equal(expected, BackupTarget.SeparationDeg(new Target("a", ra1, dec1), new Target("b", ra2, dec2)), 6);
    }
}
