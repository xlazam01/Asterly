using System.Net;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>#333: every state of the framing picture chip, as a value returned with the cutout result.</summary>
public sealed class PictureStatusTests : IDisposable
{
    private readonly string _cache = Path.Combine(Path.GetTempPath(), "asterly-status-" + Guid.NewGuid().ToString("N"));
    private static readonly CutoutRequest Sample = new(83.8, -5.4, 2.0, 600, 400, 0);

    public void Dispose()
    {
        if (Directory.Exists(_cache))
            Directory.Delete(_cache, recursive: true);
    }

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException("not reached");
        }
    }

    private HttpCutoutSource Source(HttpMessageHandler handler) =>
        new(new HttpClient(handler), _cache, "Asterly/0.1", TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50));

    private static HttpResponseMessage Image()
    {
        var content = new ByteArrayContent(new byte[] { 1, 2 });
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/jpeg");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_fresh_survey_picture_is_green_online_with_its_host()
    {
        var result = await Source(new FakeHandler(_ => Image())).GetAsync(Sample);

        var status = result.Status;
        Assert.Equal(PictureSource.Survey, status.Source);
        Assert.Equal(SignalLevel.Green, status.Level);
        Assert.Equal(10, status.Score);
        Assert.Equal("Online: DSS2 colour (CDS)", status.Label);
        Assert.Equal(CutoutRequest.PrimaryHost, status.Host);
        Assert.NotNull(status.Time);
        Assert.False(status.CanRetry);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_skyview_fallback_names_skyview()
    {
        var result = await Source(new FakeHandler(r => r.RequestUri!.Host == HttpCutoutSource.SkyViewHost ? Image() : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)))
            .GetAsync(Sample);

        Assert.Equal("Online: DSS2 red (SkyView)", result.Status.Label);
        Assert.Equal(HttpCutoutSource.SkyViewHost, result.Status.Host);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_picture_kept_from_an_earlier_fetch_is_saved_and_green_for_the_same_field()
    {
        var source = Source(new FakeHandler(_ => Image()));
        await source.GetAsync(Sample);

        var again = await source.GetAsync(Sample);

        Assert.Equal(PictureSource.Saved, again.Status.Source);
        Assert.Equal(SignalLevel.Green, again.Status.Level);
        Assert.Equal("Saved", again.Status.Label);
        Assert.NotNull(again.Status.Time);
    }

    [Fact]
    public void A_saved_picture_for_another_field_is_yellow()
    {
        var status = PictureStatus.Saved(sameField: false);

        Assert.Equal(SignalLevel.Yellow, status.Level);
        Assert.InRange(status.Score!.Value, 5, 7);
        Assert.NotNull(status.Reason);
    }

    [Fact]
    public void A_cache_that_holds_part_of_the_field_is_yellow_and_one_that_holds_all_is_green()
    {
        var whole = PictureStatus.NinaCache();
        var part = PictureStatus.NinaCachePartial(0.6);

        Assert.Equal((SignalLevel.Green, 10, "NINA cache"), (whole.Level!.Value, whole.Score!.Value, whole.Label));
        Assert.Equal(SignalLevel.Yellow, part.Level);
        Assert.InRange(part.Score!.Value, 5, 7);
        Assert.Contains("60%", part.Reason);
    }

    [Fact]
    public void Offline_with_nothing_for_the_field_is_yellow_and_names_the_missing_plate()
    {
        var status = PictureStatus.OfflineNoPicture();

        Assert.Equal(SignalLevel.Yellow, status.Level);
        Assert.Equal("Offline, no picture", status.Label);
        Assert.Equal(PictureFailure.NoCachePlate, status.Failure);
        Assert.False(status.CanRetry);
    }

    [Fact]
    public void Off_and_unavailable_are_grey_with_no_score()
    {
        foreach (var status in new[] { PictureStatus.Off(), PictureStatus.Unavailable("No Rig") })
        {
            Assert.Null(status.Level);
            Assert.Null(status.Score);
        }

        Assert.Equal("Off", PictureStatus.Off().Label);
    }

    [Theory]
    [InlineData(PictureFailure.Timeout, "Failed: timeout")]
    [InlineData(PictureFailure.Refused, "Failed: refused")]
    [InlineData(PictureFailure.NoNetwork, "Failed: no network")]
    [InlineData(PictureFailure.NoCachePlate, "Failed: no cache plate")]
    public void A_failure_is_red_with_its_word_and_a_low_score(PictureFailure failure, string label)
    {
        var status = PictureStatus.Failed(failure);

        Assert.Equal(SignalLevel.Red, status.Level);
        Assert.InRange(status.Score!.Value, 0, 4);
        Assert.Equal(label, status.Label);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_host_that_does_not_answer_is_a_red_timeout_with_retry()
    {
        var result = await Source(new HangingHandler()).GetAsync(Sample);

        Assert.Equal(PictureFailure.Timeout, result.Status.Failure);
        Assert.Equal(SignalLevel.Red, result.Status.Level);
        Assert.True(result.Status.CanRetry);
        Assert.Equal(HttpCutoutSource.SkyViewHost, result.Status.Host);
        Assert.Equal(result.Problem, result.Status.Reason);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_server_that_answers_with_an_error_is_refused()
    {
        var result = await Source(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable))).GetAsync(Sample);

        Assert.Equal(PictureFailure.Refused, result.Status.Failure);
        Assert.Equal("Failed: refused", result.Status.Label);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_connection_error_is_no_network_unless_the_socket_was_refused()
    {
        var offline = await Source(new FakeHandler(_ => throw new HttpRequestException("no route to host"))).GetAsync(Sample);
        var refused = await Source(new FakeHandler(_ => throw new HttpRequestException(
            "refused", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused)))).GetAsync(Sample);

        Assert.Equal(PictureFailure.NoNetwork, offline.Status.Failure);
        Assert.Equal(PictureFailure.Refused, refused.Status.Failure);
    }

    [Fact]
    public void A_result_without_a_given_status_still_has_one()
    {
        Assert.Equal(PictureFailure.Other, new CutoutResult(null, "boom").Status.Failure);
        Assert.Equal(SignalLevel.Green, new CutoutResult("x.jpg", null).Status.Level);
    }

    [Fact]
    public void The_level_follows_the_score_bands_of_adr_0005()
    {
        var statuses = new[]
        {
            PictureStatus.NinaCache(), PictureStatus.NinaCachePartial(0.5), PictureStatus.Online("DSS (CDS)", "h"), PictureStatus.Saved(true),
            PictureStatus.Saved(false), PictureStatus.OfflineNoPicture(), PictureStatus.Failed(PictureFailure.Timeout),
        };
        foreach (var s in statuses)
        {
            var expected = s.Score!.Value >= 8 ? SignalLevel.Green : s.Score.Value >= 5 ? SignalLevel.Yellow : SignalLevel.Red;
            Assert.Equal(expected, s.Level);
        }
    }
}
