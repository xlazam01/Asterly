using Planner.Engine;

namespace Planner.Core;

/// <summary>What a prefetch did: how many pictures it fetched, how many were already on disk, and why it stopped early, if it did.</summary>
public sealed record PrefetchReport(int Fetched, int AlreadyCached, int Skipped, string? Stopped);

/// <summary>
/// Fetches the survey picture of every shortlist target (favourites and Project targets) ahead of time, so framing works at the
/// telescope without a network. The survey is the one chosen on Framing (#326). One request at a time with a pause between real fetches, pictures already on disk cost nothing,
/// and the first failure stops the run so a service that is down is not asked again and again. Mosaic Projects and the Moon are
/// skipped: their pictures depend on the grid or move.
/// </summary>
public static class SurveyPrefetch
{
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromSeconds(1.5);

    /// <summary>The single-frame requests for the shortlist, in a stable order, one per target.</summary>
    public static IReadOnlyList<CutoutRequest> Requests(
        Rig? rig, IEnumerable<string> favouriteIds, IEnumerable<Project> projects, IReadOnlyList<Target> catalogue, out int skipped,
        SkySurvey? survey = null)
    {
        survey ??= SkySurveys.Dss2Colour;
        skipped = 0;
        if (rig is null)
            return Array.Empty<CutoutRequest>();

        var mosaicTargets = projects.Where(p => p.FramingMode == FramingMode.Mosaic).Select(p => p.TargetId).ToHashSet(StringComparer.Ordinal);
        var ids = favouriteIds.Concat(projects.Select(p => p.TargetId)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var byId = catalogue.GroupBy(t => t.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var requests = new List<CutoutRequest>();
        var missed = 0;
        foreach (var id in ids)
        {
            // A target outside the survey's sky (Pan-STARRS south of -30 degrees) would only fetch an empty picture.
            if (mosaicTargets.Contains(id) || !byId.TryGetValue(id, out var target) || target.Kind == TargetKind.Moon || !survey.Covers(target.DecDeg))
                missed++;
            else
                requests.Add(CutoutPlan.SingleFrameRequest(rig, target, survey));
        }

        skipped = missed;
        return requests;
    }

    public static async Task<PrefetchReport> RunAsync(
        ICutoutSource source, IReadOnlyList<CutoutRequest> requests, int skipped = 0, TimeSpan? delay = null, CancellationToken cancellationToken = default)
    {
        int fetched = 0, cached = 0;
        var pause = delay ?? DefaultDelay;
        foreach (var request in requests)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (source.IsCached(request))
            {
                cached++;
                continue;
            }

            var result = await source.GetAsync(request, cancellationToken);
            if (result.Path is null)
                return new PrefetchReport(fetched, cached, skipped, result.Problem ?? "The survey service did not answer.");

            fetched++;
            if (pause > TimeSpan.Zero)
                await Task.Delay(pause, cancellationToken);
        }

        return new PrefetchReport(fetched, cached, skipped, null);
    }
}
