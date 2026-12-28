namespace Planner.Engine;

internal static class UsableWindows
{
    public static readonly TimeSpan MinimumLength = TimeSpan.FromMinutes(60);

    /// <summary>
    /// Continuous spans where altitude is at or above the limit at that sample, with edges interpolated linearly
    /// between samples. Short spans are kept here; apply <see cref="KeepLong"/> last.
    /// </summary>
    public static List<UsableWindow> Find(DateTime[] times, double[] altitudes, double[] limits)
    {
        var windows = new List<UsableWindow>();
        DateTime? start = altitudes[0] >= limits[0] ? times[0] : null;

        for (var i = 0; i < altitudes.Length - 1; i++)
        {
            var before = altitudes[i] - limits[i];
            var after = altitudes[i + 1] - limits[i + 1];

            if (before < 0 && after >= 0)
            {
                start = Interpolate(times[i], times[i + 1], -before / (after - before));
            }
            else if (before >= 0 && after < 0 && start is { } begun)
            {
                windows.Add(new UsableWindow(begun, Interpolate(times[i], times[i + 1], before / (before - after))));
                start = null;
            }
        }

        if (start is { } open)
            windows.Add(new UsableWindow(open, times[^1]));

        return windows;
    }

    /// <summary>
    /// The stretches where the mask is true, sample by sample: a run lasts from its first sample to the first
    /// sample after it that is false (or the last sample).
    /// </summary>
    public static List<UsableWindow> Runs(DateTime[] times, bool[] mask)
    {
        var runs = new List<UsableWindow>();
        for (var i = 0; i < mask.Length; i++)
        {
            if (!mask[i])
                continue;

            var j = i;
            while (j < mask.Length && mask[j])
                j++;
            runs.Add(new UsableWindow(times[i], j < mask.Length ? times[j] : times[^1]));
            i = j;
        }

        return runs;
    }

    public static List<UsableWindow> Subtract(List<UsableWindow> windows, List<UsableWindow> blocked)
    {
        var result = new List<UsableWindow>();
        foreach (var window in windows)
        {
            var pieces = new List<UsableWindow> { window };
            foreach (var block in blocked)
            {
                var next = new List<UsableWindow>();
                foreach (var piece in pieces)
                {
                    if (block.EndUtc <= piece.StartUtc || block.StartUtc >= piece.EndUtc)
                    {
                        next.Add(piece);
                        continue;
                    }

                    if (block.StartUtc > piece.StartUtc)
                        next.Add(new UsableWindow(piece.StartUtc, block.StartUtc));
                    if (block.EndUtc < piece.EndUtc)
                        next.Add(new UsableWindow(block.EndUtc, piece.EndUtc));
                }

                pieces = next;
            }

            result.AddRange(pieces);
        }

        return result;
    }

    /// <summary>The spans merged where they overlap or touch, in time order.</summary>
    public static List<UsableWindow> Union(IEnumerable<UsableWindow> spans)
    {
        var merged = new List<UsableWindow>();
        foreach (var span in spans.OrderBy(s => s.StartUtc))
        {
            if (merged.Count > 0 && span.StartUtc <= merged[^1].EndUtc)
            {
                var last = merged[^1];
                merged[^1] = last with { EndUtc = span.EndUtc > last.EndUtc ? span.EndUtc : last.EndUtc };
            }
            else
                merged.Add(span);
        }

        return merged;
    }

    /// <summary>Drops spans shorter than the minimum usable length (PICK-003).</summary>
    public static List<UsableWindow> KeepLong(IEnumerable<UsableWindow> windows, TimeSpan? minimum = null) =>
        windows.Where(w => w.Duration >= (minimum ?? MinimumLength)).ToList();

    private static DateTime Interpolate(DateTime from, DateTime to, double fraction) =>
        from + TimeSpan.FromTicks((long)((to - from).Ticks * fraction));
}
