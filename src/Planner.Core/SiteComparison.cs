using System.Globalization;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>One target at both Sites tonight (#219): its row here and there, named, on one scale (the longer of the two darks).</summary>
public sealed record ComparisonRow(string Name, string HereName, HorizonCostRow Here, string ThereName, HorizonCostRow There);

/// <summary>
/// The Site page beside a second Site tonight (#219), a first step towards trip planning (#2): the other Site's limit (drawn over this
/// one's on the strip), its open sky, its dark, and the current and recent targets' hours clear of the limit at both, by the astronomy
/// alone (no weather, no Moon), on the same night's date.
/// </summary>
public sealed record SiteComparison(string Name, IReadOnlyList<HorizonPoint> Limit, TrafficScore OpenSky, string Summary, IReadOnlyList<ComparisonRow> Rows)
{
    public static SiteComparison From(PlanResult result, Site other, PickRow? picked = null, IReadOnlyList<string>? recent = null)
    {
        var number = CultureInfo.InvariantCulture;
        var date = result.Plan.Night.Night.LocalDate;
        var here = result.Plan.Night;
        var there = NightPlanner.Plan(other, NightClock.ForLocalDate(other, date)).Night;
        double Dark(NightSummary n) => n is { DuskUtc: { } dusk, DawnUtc: { } dawn } ? (dawn - dusk).TotalHours : 0;
        var scale = Math.Max(Dark(here), Dark(there));

        var picks = SitePage.CostPicks(result, picked, recent);
        var hereRows = SitePage.CostRows(result.Site, here, picks, picked?.Id, scale, result.Limits);
        var thereRows = SitePage.CostRows(other, there, picks, picked?.Id, scale, result.Limits);
        var open = SiteSky.OpenFraction(other, date, result.Limits);
        var score = SiteSky.OpenScore(open);

        return new SiteComparison(
            other.Name,
            Enumerable.Range(0, 361).Select(az => new HorizonPoint(az, SiteSky.LimitAt(other, date, az, result.Limits))).ToList(),
            new TrafficScore("Open sky", score, Favourability.Level(score), $"{(open * 100).ToString("0", number)} % of the sky is above the limit"),
            $"{other.Name}: open sky {score} / 10, {(open * 100).ToString("0", number)} % above its limit. Dark tonight: "
            + $"{result.Site.Name} {Dark(here).ToString("0.0", number)} h, {other.Name} {Dark(there).ToString("0.0", number)} h.",
            hereRows.Zip(thereRows, (a, b) => new ComparisonRow(a.Name, result.Site.Name, a, other.Name, b)).ToList());
    }
}
