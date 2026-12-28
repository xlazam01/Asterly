using CsCheck;
using Planner.Engine;

namespace Planner.Engine.Tests;

/// <summary>
/// Rules the time-window operations must keep for any input, checked on random nights. Spans start and end on whole
/// minutes of a short night, so shared and touching edges come up often and a span is exactly a set of minutes.
/// A failure prints the smallest case found and a seed; pass it as <c>seed:</c> to Sample to repeat it.
/// </summary>
[Trait("Requirement", "PICK-003")]
public class UsableWindowPropertyTests
{
    private const int NightMinutes = 240;
    private const int SampleMinutes = 5;
    private const long Cases = 10_000;

    private static readonly DateTime Dusk = new(2026, 12, 20, 16, 0, 0, DateTimeKind.Utc);

    private static readonly Gen<UsableWindow> Span =
        from start in Gen.Int[0, NightMinutes - 1]
        from length in Gen.Int[1, 90]
        select new UsableWindow(At(start), At(Math.Min(start + length, NightMinutes)));

    private static readonly Gen<List<UsableWindow>> Spans = Span.List[0, 8];

    /// <summary>Spans in time order with a gap between them, as <see cref="UsableWindows.Find"/> returns them.</summary>
    private static readonly Gen<List<UsableWindow>> Windows =
        from lengths in Gen.Select(Gen.Int[1, 30], Gen.Int[1, 90]).List[0, 6]
        select Laid(lengths);

    /// <summary>Altitude and limit at each sample, in whole degrees so that "exactly at the limit" comes up often.</summary>
    private static readonly Gen<(int Altitude, int Limit, bool Blocked)[]> Samples =
        Gen.Select(Gen.Int[0, 12], Gen.Int[4, 8], Gen.Bool).Array[2, 49];

    [Fact]
    public void Subtract_leaves_exactly_the_window_time_that_is_not_blocked() =>
        Gen.Select(Windows, Spans).Sample((windows, blocked) =>
        {
            var left = UsableWindows.Subtract(windows, blocked);

            var expected = Minutes(windows);
            expected.ExceptWith(Minutes(blocked));
            Assert.Equal(expected.Order(), Minutes(left).Order());
            AssertSeparate(left);
        }, iter: Cases);

    [Fact]
    public void Union_covers_exactly_the_time_of_its_spans_in_separate_stretches() =>
        Spans.Sample(spans =>
        {
            var merged = UsableWindows.Union(spans);

            Assert.Equal(Minutes(spans).Order(), Minutes(merged).Order());
            AssertSeparate(merged);
        }, iter: Cases);

    [Fact]
    public void KeepLong_drops_the_short_windows_and_leaves_the_others_unchanged_in_order() =>
        Gen.Select(Windows, Gen.Int[1, 90]).Sample((windows, minutes) =>
        {
            var minimum = TimeSpan.FromMinutes(minutes);
            var kept = UsableWindows.KeepLong(windows, minimum);

            Assert.All(kept, w => Assert.True(w.EndUtc - w.StartUtc >= minimum));
            Assert.All(windows.Except(kept), w => Assert.True(w.EndUtc - w.StartUtc < minimum));
            Assert.Equal(windows.Intersect(kept), kept);
        }, iter: Cases);

    [Fact]
    public void Find_holds_every_sample_at_or_above_the_limit_and_no_other() =>
        Samples.Sample(samples =>
        {
            var times = TimesOf(samples.Length);
            var windows = FindIn(samples);

            for (var i = 0; i < samples.Length; i++)
                Assert.Equal(
                    samples[i].Altitude >= samples[i].Limit,
                    windows.Any(w => w.StartUtc <= times[i] && times[i] <= w.EndUtc));
            AssertInOrder(windows, times[^1]);
        }, iter: Cases);

    [Fact]
    public void Find_puts_an_edge_inside_the_night_where_the_altitude_meets_the_limit() =>
        Samples.Sample(samples =>
        {
            var last = TimesOf(samples.Length)[^1];
            var edges = FindIn(samples).SelectMany(w => new[] { w.StartUtc, w.EndUtc }).Where(t => t > Dusk && t < last);

            Assert.All(edges, t => Assert.InRange(ClearanceAt(samples, t), -1e-6, 1e-6));
        }, iter: Cases);

    [Fact]
    public void Runs_cover_exactly_the_steps_that_begin_with_a_true_sample() =>
        Samples.Sample(samples =>
        {
            var times = TimesOf(samples.Length);
            var runs = UsableWindows.Runs(times, samples.Select(s => s.Blocked).ToArray());

            for (var i = 0; i < samples.Length - 1; i++)
                Assert.Equal(samples[i].Blocked, runs.Any(r => r.StartUtc <= times[i] && times[i + 1] <= r.EndUtc));
            AssertInOrder(runs, times[^1]);
        }, iter: Cases);

    /// <summary>The steps in the order the planner uses them.</summary>
    [Fact]
    public void A_planned_window_is_long_enough_never_blocked_and_above_the_limit() =>
        Samples.Sample(samples =>
        {
            var times = TimesOf(samples.Length);
            var minimum = TimeSpan.FromMinutes(15);
            var blocked = UsableWindows.Runs(times, samples.Select(s => s.Blocked).ToArray());
            var windows = UsableWindows.KeepLong(UsableWindows.Subtract(FindIn(samples), blocked), minimum);

            AssertInOrder(windows, times[^1]);
            foreach (var window in windows)
            {
                Assert.True(window.EndUtc - window.StartUtc >= minimum);
                Assert.DoesNotContain(blocked, b => b.StartUtc < window.EndUtc && window.StartUtc < b.EndUtc);
                for (var i = 0; i < samples.Length; i++)
                    if (window.StartUtc <= times[i] && times[i] <= window.EndUtc)
                        Assert.True(samples[i].Altitude >= samples[i].Limit);
            }
        }, iter: Cases);

    private static DateTime At(int minute) => Dusk.AddMinutes(minute);

    private static DateTime[] TimesOf(int count) =>
        Enumerable.Range(0, count).Select(i => At(i * SampleMinutes)).ToArray();

    private static List<UsableWindow> FindIn((int Altitude, int Limit, bool Blocked)[] samples) =>
        UsableWindows.Find(
            TimesOf(samples.Length),
            samples.Select(s => (double)s.Altitude).ToArray(),
            samples.Select(s => (double)s.Limit).ToArray());

    private static List<UsableWindow> Laid(List<(int Gap, int Length)> parts)
    {
        var windows = new List<UsableWindow>();
        var minute = 0;
        foreach (var (gap, length) in parts)
        {
            windows.Add(new UsableWindow(At(minute + gap), At(minute + gap + length)));
            minute += gap + length;
        }

        return windows;
    }

    /// <summary>Degrees above the limit at a moment, on the straight line between the samples around it.</summary>
    private static double ClearanceAt((int Altitude, int Limit, bool Blocked)[] samples, DateTime time)
    {
        var position = (time - Dusk).TotalMinutes / SampleMinutes;
        var i = Math.Min((int)position, samples.Length - 2);
        double before = samples[i].Altitude - samples[i].Limit;
        double after = samples[i + 1].Altitude - samples[i + 1].Limit;
        return before + (after - before) * (position - i);
    }

    /// <summary>Every whole minute inside the spans, counted from dusk.</summary>
    private static HashSet<int> Minutes(IEnumerable<UsableWindow> spans) =>
        spans.SelectMany(s => Enumerable.Range(
            (int)(s.StartUtc - Dusk).TotalMinutes, (int)(s.EndUtc - s.StartUtc).TotalMinutes)).ToHashSet();

    /// <summary>In time order, none empty, with a gap between neighbours.</summary>
    private static void AssertSeparate(List<UsableWindow> spans)
    {
        Assert.All(spans, s => Assert.True(s.StartUtc < s.EndUtc));
        for (var i = 1; i < spans.Count; i++)
            Assert.True(spans[i - 1].EndUtc < spans[i].StartUtc);
    }

    /// <summary>In time order, without overlap and inside the night. A span may be empty: one sample at the limit.</summary>
    private static void AssertInOrder(List<UsableWindow> spans, DateTime last)
    {
        Assert.All(spans, s => Assert.True(Dusk <= s.StartUtc && s.StartUtc <= s.EndUtc && s.EndUtc <= last));
        for (var i = 1; i < spans.Count; i++)
            Assert.True(spans[i - 1].EndUtc <= spans[i].StartUtc);
    }
}
