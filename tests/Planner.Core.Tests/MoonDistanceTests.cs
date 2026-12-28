using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

public sealed class MoonDistanceTests
{
    [Theory]
    [Trait("Requirement", "PICK-002")]
    [InlineData(0.0, 0, SignalLevel.Red)]
    [InlineData(59.9, 3, SignalLevel.Red)]
    [InlineData(60.0, 5, SignalLevel.Yellow)]       // at the limit broadband is allowed, but only just
    [InlineData(89.9, 6, SignalLevel.Yellow)]
    [InlineData(90.0, 8, SignalLevel.Green)]
    [InlineData(180.0, 10, SignalLevel.Green)]
    public void The_distance_is_scored_against_the_broadband_limit(double separation, int score, SignalLevel level)
    {
        Assert.Equal(score, MoonDistance.Score(separation, 60.0));
        Assert.Equal(level, Favourability.Level(score));
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public void A_target_the_moon_never_could_block_or_a_narrowband_one_gets_no_level_and_the_moon_itself_no_chip()
    {
        var sky = new SkyProfile(Array.Empty<DateTime>(), Array.Empty<double>(), Array.Empty<double>(), Array.Empty<double>(),
            Array.Empty<UsableWindow>(), Array.Empty<double>(), ClosestMoonDeg: 41.7, ClosestBlockingMoonDeg: null);
        var pick = new Pick(new Target("NGC7000", 20.98, 44.3, "North America Nebula"), ImagingMode.Broadband, Array.Empty<UsableWindow>(),
            4, 60, "", 0, null, false, null, Array.Empty<FilterSegment>(), null, null, Array.Empty<UsableWindow>(), Sky: sky);

        var chip = MoonDistance.For(pick, Thresholds.Default)!;
        Assert.Equal("☾ 41°", chip.Label);
        Assert.Null(chip.Level);
        Assert.Null(chip.Value);

        Assert.Null(MoonDistance.For(pick with { Target = Target.Moon }, Thresholds.Default));

        // A narrowband target is not judged by the Moon's distance, however close it comes.
        var narrowband = pick with { Mode = ImagingMode.Narrowband, Sky = sky with { ClosestBlockingMoonDeg = 20 } };
        Assert.Null(MoonDistance.For(narrowband, Thresholds.Default)!.Level);
    }

    [Fact]
    [Trait("Requirement", "PICK-002")]
    public void The_strip_has_a_cell_only_while_the_moon_could_block_in_the_level_of_its_distance()
    {
        var start = new DateTime(2026, 10, 24, 16, 0, 0, DateTimeKind.Utc);
        var times = Enumerable.Range(0, 5).Select(h => start.AddHours(h)).ToArray();
        var none = new double[5];
        var sky = new SkyProfile(times, none, none, none, Array.Empty<UsableWindow>(), none,
            ClosestMoonDeg: 40, ClosestBlockingMoonDeg: 40, MoonSeparationDeg: new[] { 40.0, 40.0, 100.0, 100.0, double.NaN });
        var pick = new Pick(new Target("NGC7000", 20.98, 44.3), ImagingMode.Broadband, Array.Empty<UsableWindow>(),
            4, 60, "", 0, null, false, null, Array.Empty<FilterSegment>(), null, null, Array.Empty<UsableWindow>(), Sky: sky);

        var strip = MoonDistance.Strip(pick, Thresholds.Default)!;

        Assert.Equal(new[] { (0.0, 0.25, SignalLevel.Red), (0.25, 0.5, SignalLevel.Yellow), (0.5, 0.75, SignalLevel.Green) },
            strip.Cells.Select(c => (c.From, c.To, c.Level)));                       // the Moon sets before the last hour: no cell
    }
}
