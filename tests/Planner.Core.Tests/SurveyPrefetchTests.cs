using Planner.Engine;

namespace Planner.Core.Tests;

public sealed class SurveyPrefetchTests : IDisposable
{
    private readonly TestData _fixture = new();

    public void Dispose() => _fixture.Dispose();

    private sealed class FakeSource(Func<CutoutRequest, CutoutResult> answer, Func<CutoutRequest, bool>? cached = null) : ICutoutSource
    {
        public List<CutoutRequest> Asked { get; } = new();

        public bool IsCached(CutoutRequest request) => cached?.Invoke(request) ?? false;

        public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default)
        {
            Asked.Add(request);
            return Task.FromResult(answer(request));
        }
    }

    private async Task<Rig> RigAsync()
    {
        var request = new PlanRequest(_fixture.Folder, "home", TestData.Now, new DateOnly(2026, 10, 21), "main", _fixture.WriteCatalogue());
        return (await new PlanService().RunAsync(request)).Rig!;
    }

    private static Project ProjectOn(string targetId, FramingMode mode = FramingMode.SingleFrame) =>
        new("p-" + targetId, targetId, ProjectState.Active, null, mode, Array.Empty<HourGoal>(), Array.Empty<ProgressHours>());

    private static readonly Target[] Catalogue =
    {
        new("M31", 0.712, 41.27), new("M42", 5.588, -5.39), new("M45", 3.79, 24.1), Target.Moon,
    };

    [Fact]
    public async Task The_shortlist_is_favourites_and_project_targets_once_each_without_the_moon_or_mosaics()
    {
        var rig = await RigAsync();

        var requests = SurveyPrefetch.Requests(
            rig, new[] { "M31", "M42", "MOON", "NGC9999" }, new[] { ProjectOn("M31"), ProjectOn("M45", FramingMode.Mosaic) }, Catalogue, out var skipped);

        // M31 once (favourite and project), M42; the Moon, the unknown id and the mosaic Project's target are skipped.
        Assert.Equal(2, requests.Count);
        Assert.Equal(3, skipped);
        Assert.Equal(CutoutPlan.SingleFrameRequest(rig, Catalogue[0]), requests[0]);
    }

    [Fact]
    public void Without_a_rig_there_is_nothing_to_fetch()
    {
        Assert.Empty(SurveyPrefetch.Requests(null, new[] { "M31" }, Array.Empty<Project>(), Catalogue, out _));
    }

    [Fact]
    public async Task A_run_fetches_only_what_is_not_on_disk()
    {
        var rig = await RigAsync();
        var requests = SurveyPrefetch.Requests(rig, new[] { "M31", "M42" }, Array.Empty<Project>(), Catalogue, out _);
        var source = new FakeSource(_ => new CutoutResult("x.jpg", null), r => r == requests[0]);

        var report = await SurveyPrefetch.RunAsync(source, requests, delay: TimeSpan.Zero);

        Assert.Equal(new PrefetchReport(1, 1, 0, null), report);
        Assert.Equal(new[] { requests[1] }, source.Asked);
    }

    [Fact]
    public async Task The_first_failure_stops_the_run()
    {
        var rig = await RigAsync();
        var requests = SurveyPrefetch.Requests(rig, new[] { "M31", "M42", "M45" }, Array.Empty<Project>(), Catalogue, out _);
        var source = new FakeSource(_ => new CutoutResult(null, "The survey service did not answer."));

        var report = await SurveyPrefetch.RunAsync(source, requests, delay: TimeSpan.Zero);

        Assert.Single(source.Asked);
        Assert.Equal(0, report.Fetched);
        Assert.Equal("The survey service did not answer.", report.Stopped);
    }

    [Fact]
    public async Task A_cancelled_run_throws_rather_than_reporting()
    {
        var rig = await RigAsync();
        var requests = SurveyPrefetch.Requests(rig, new[] { "M31" }, Array.Empty<Project>(), Catalogue, out _);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            SurveyPrefetch.RunAsync(new FakeSource(_ => new CutoutResult("x.jpg", null)), requests, cancellationToken: cancel.Token));
    }
}
