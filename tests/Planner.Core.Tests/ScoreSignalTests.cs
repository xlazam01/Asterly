using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>#245: the 0 to 10 meter is the base score (hours and framing) scaled to 10; project and interest points are a separate mark.</summary>
public sealed class ScoreSignalTests
{
    private static Pick PickWith(double hours, double? fit, double remaining = 0.0, bool favourite = false, double recent = 0.0, Thresholds? limits = null)
    {
        var breakdown = ScoreFormula.Compute(hours, fit, remaining, favourite, recent, thresholds: limits);
        return new Pick(new Target("NGC7000", 20.98, 44.3), ImagingMode.Narrowband, Array.Empty<UsableWindow>(), hours, breakdown.Total, "",
            0.0, null, false, null, Array.Empty<FilterSegment>(), null, null, Array.Empty<UsableWindow>(), breakdown);
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void The_best_target_without_a_project_reads_green_on_hours_and_framing_alone()
    {
        // The #245 case: 10.6 h and a perfect fit is 78.7 points of the 80 base, which showed 7 (yellow) as Score / 10.
        var meter = ScoreSignal.For(PickWith(10.6, 1.0));

        Assert.Equal(9, meter.Value);
        Assert.Equal(SignalLevel.Green, meter.Level);
        Assert.Null(ScoreSignal.Extra(PickWith(10.6, 1.0)));
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void Project_and_favourite_points_do_not_move_the_meter_and_show_as_a_separate_mark()
    {
        var plain = PickWith(4.0, 0.8);
        var boosted = PickWith(4.0, 0.8, remaining: 0.5, favourite: true);     // +5 progress, +6 favourite

        Assert.Equal(ScoreSignal.For(plain).Value, ScoreSignal.For(boosted).Value);
        Assert.Equal(ScoreSignal.For(plain).Level, ScoreSignal.For(boosted).Level);
        Assert.Equal("+1.1", ScoreSignal.Extra(boosted));
        Assert.Contains("+1.1", ScoreSignal.For(boosted).Detail);
        Assert.True(boosted.Score > plain.Score);                                // the Score and so the order still count them
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void The_base_maximum_is_read_from_the_thresholds()
    {
        var limits = Thresholds.Default with { BaseScale = 50.0 };
        var pick = PickWith(12.0, 1.0, limits: limits);                          // the whole base: 50 of 50

        Assert.Equal(50.0, pick.Breakdown!.BasePoints, 6);
        Assert.Equal(10, ScoreSignal.For(pick, limits).Value);
        Assert.Equal(6, ScoreSignal.For(pick).Value);                            // read against the default 80 it would be 50 / 80
    }

    [Fact]
    [Trait("Requirement", "SCORE-007")]
    public void A_pick_without_a_breakdown_keeps_the_score_divided_by_ten()
    {
        var pick = PickWith(4.0, 0.8) with { Breakdown = null, Score = 57.0 };

        Assert.Equal(5, ScoreSignal.For(pick).Value);
        Assert.Null(ScoreSignal.Extra(pick));
    }
}
