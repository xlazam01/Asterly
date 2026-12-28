using System.Net;
using System.Text;
using Planner.Export.Nina;

namespace Planner.Export.Nina.Tests;

public sealed class NinaApiTests
{
    private static readonly DateTime Now = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Url, string? Authorization)> Calls { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString()));
            return Task.FromResult(respond(request));
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>What a NINA 3.2 with Advanced API 2.2.15.2 answers on the v2 routes (the wrapper is {Response, Error, StatusCode, Success}).</summary>
    private static HttpResponseMessage V2(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
    {
        "/v2/api/version" => Json("""{"Response":"2.2.15.2","Error":"","StatusCode":200,"Success":true,"Type":"API"}"""),
        "/v2/api/version/nina" => Json("""{"Response":"3.2.0.9001","Error":"","StatusCode":200,"Success":true,"Type":"API"}"""),
        "/v2/api/equipment/filterwheel/info" => Json("""{"Response":{"Connected":true,"AvailableFilters":[{"Name":"L-Pro","Id":0},{"Name":"L-Extreme","Id":1}]},"Success":true}"""),
        _ => Json("{}", HttpStatusCode.NotFound),
    };

    [Fact]
    [Trait("Requirement", "NINA-001")]
    public async Task A_v2_check_reads_versions_and_the_filter_list_and_only_from_the_read_only_routes()
    {
        var handler = new Handler(V2);

        var status = await new NinaApiClient(new HttpClient(handler)).CheckAsync(new NinaInstance("local", "localhost"), null, Now);

        Assert.True(status.Connected);
        Assert.Equal("2.2.15.2", status.PluginVersion);
        Assert.Equal("3.2.0.9001", status.NinaVersion);
        Assert.True(status.FilterWheelConnected);
        Assert.Equal(new[] { "L-Pro", "L-Extreme" }, status.Filters);
        Assert.Null(status.Reason);
        Assert.Equal(Now, status.CheckedUtc);
        Assert.All(handler.Calls, c => Assert.Equal(HttpMethod.Get, c.Method));
        Assert.Equal(
            new[] { "http://localhost:1888/v2/api/version", "http://localhost:1888/v2/api/version/nina", "http://localhost:1888/v2/api/equipment/filterwheel/info" },
            handler.Calls.Select(c => c.Url));
    }

    [Fact]
    [Trait("Requirement", "NINA-001")]
    public async Task A_v3_check_uses_the_v3_routes_and_the_unwrapped_answers()
    {
        var handler = new Handler(request => request.RequestUri!.AbsolutePath switch
        {
            "/v3/api/version" => Json("""{"Version":"3.0.0.4"}"""),
            "/v3/api/version/nina" => Json("""{"Version":"3.2.0.9001"}"""),
            "/v3/api/equipment/filterwheel" => Json("""{"Connected":false,"AvailableFilters":[{"Name":"Ha","Position":0}]}"""),
            _ => Json("{}", HttpStatusCode.NotFound),
        });

        var status = await new NinaApiClient(new HttpClient(handler)).CheckAsync(new NinaInstance("scope", "192.168.1.20", 1888, "v3"), null, Now);

        Assert.True(status.Connected);
        Assert.Equal("3.0.0.4", status.PluginVersion);
        Assert.False(status.FilterWheelConnected);
        Assert.Equal(new[] { "Ha" }, status.Filters);
    }

    [Fact]
    [Trait("Requirement", "NINA-001")]
    public async Task Credentials_are_sent_as_basic_auth_only_when_a_user_is_set()
    {
        var withUser = new Handler(V2);
        await new NinaApiClient(new HttpClient(withUser)).CheckAsync(new NinaInstance("a", "localhost", User: "martin"), "s3cret", Now);
        Assert.All(withUser.Calls, c => Assert.Equal("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("martin:s3cret")), c.Authorization));

        var without = new Handler(V2);
        await new NinaApiClient(new HttpClient(without)).CheckAsync(new NinaInstance("a", "localhost"), "ignored", Now);
        Assert.All(without.Calls, c => Assert.Null(c.Authorization));
    }

    [Theory]
    [Trait("Requirement", "NINA-001")]
    [InlineData(HttpStatusCode.Unauthorized, "wrong credentials")]
    [InlineData(HttpStatusCode.NotFound, "not supported")]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    public async Task A_failed_check_says_why_in_plain_words(HttpStatusCode code, string expected)
    {
        var status = await new NinaApiClient(new HttpClient(new Handler(_ => Json("{}", code)))).CheckAsync(new NinaInstance("a", "localhost"), null, Now);

        Assert.False(status.Connected);
        Assert.Contains(expected, status.Reason);
        Assert.Empty(status.Filters);
    }

    [Fact]
    [Trait("Requirement", "NINA-001")]
    public async Task A_refused_connection_a_timeout_and_a_page_that_is_not_the_API_each_have_their_own_reason()
    {
        var refused = new HttpClient(new Handler(_ => throw new HttpRequestException("x", new System.Net.Sockets.SocketException((int)System.Net.Sockets.SocketError.ConnectionRefused))));
        Assert.Contains("connection refused", (await new NinaApiClient(refused).CheckAsync(new NinaInstance("a", "localhost"), null, Now)).Reason);

        var slow = new HttpClient(new SlowHandler());
        var timedOut = await new NinaApiClient(slow, TimeSpan.FromMilliseconds(200)).CheckAsync(new NinaInstance("a", "localhost"), null, Now);
        Assert.Contains("timed out after 0.2 s", timedOut.Reason);
        Assert.Equal(TimeSpan.FromSeconds(5), NinaApiClient.DefaultTimeout);

        var html = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("<html></html>") }));
        Assert.Contains("not the Advanced API", (await new NinaApiClient(html).CheckAsync(new NinaInstance("a", "localhost"), null, Now)).Reason);
    }

    private sealed class SlowHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(TimeSpan.FromSeconds(60), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Theory]
    [Trait("Requirement", "NINA-001")]
    [InlineData("", "localhost", 1888, "v2", "name")]
    [InlineData("a", "", 1888, "v2", "host")]
    [InlineData("a", "bad host", 1888, "v2", "host")]
    [InlineData("a", "http://x", 1888, "v2", "host")]
    [InlineData("a", "localhost", 0, "v2", "port")]
    [InlineData("a", "localhost", 70000, "v2", "port")]
    [InlineData("a", "localhost", 1888, "v9", "API version")]
    public async Task Bad_fields_are_refused_before_anything_is_sent(string name, string host, int port, string version, string expected)
    {
        var handler = new Handler(V2);

        var status = await new NinaApiClient(new HttpClient(handler)).CheckAsync(new NinaInstance(name, host, port, version), null, Now);

        Assert.False(status.Connected);
        Assert.Contains(expected, status.Reason);
        Assert.Empty(handler.Calls);
    }

    [Fact]
    [Trait("Requirement", "NINA-001")]
    public void Only_read_only_routes_are_on_the_list_and_none_of_the_risky_ones()
    {
        Assert.Equal(new[] { "version", "version/nina", "equipment/filterwheel/info", "equipment/filterwheel" }, NinaApiClient.Allowed);
        Assert.DoesNotContain(NinaApiClient.Allowed, r => r.Contains("profile") || r.Contains("sequence") || r.Contains("solve") || r.Contains("mount"));
    }

    [Theory]
    [Trait("Requirement", "NINA-001")]
    [InlineData("localhost", true)]
    [InlineData("127.0.0.1", true)]
    [InlineData("::1", true)]
    [InlineData("astropc", false)]
    [InlineData("192.168.1.20", false)]
    public void A_local_instance_is_told_from_one_on_the_network(string host, bool local) =>
        Assert.Equal(local, new NinaInstance("a", host).IsLocal);

    [Fact]
    [Trait("Requirement", "NINA-001")]
    public void An_IPv6_host_is_bracketed_in_the_address() =>
        Assert.Equal("http://[fe80::1]:1888/v2/api", new NinaInstance("a", "fe80::1").BaseAddress);

    [Fact]
    [Trait("Requirement", "NINA-004")]
    public async Task A_v2_upload_posts_the_json_to_sequence_load_and_reports_the_load()
    {
        string? sent = null;
        var handler = new Handler(r => { sent = new StreamReader(r.Content!.ReadAsStream()).ReadToEnd(); return Json("""{"Response":"Sequence loaded","Error":"","StatusCode":200,"Success":true,"Type":"API"}"""); });

        var result = await new NinaApiClient(new HttpClient(handler)).UploadSequenceAsync(new NinaInstance("local", "localhost"), null, "{\"a\":1}");

        Assert.True(result.Loaded);
        Assert.Equal((HttpMethod.Post, "http://localhost:1888/v2/api/sequence/load", (string?)null), handler.Calls.Single());
        Assert.Equal("{\"a\":1}", sent);
    }

    [Fact]
    [Trait("Requirement", "NINA-004")]
    public async Task A_v2_refusal_inside_a_200_answer_is_not_reported_as_loaded()
    {
        var handler = new Handler(_ => Json("""{"Response":"","Error":"Sequence is running","StatusCode":409,"Success":false,"Type":"API"}"""));

        var result = await new NinaApiClient(new HttpClient(handler)).UploadSequenceAsync(new NinaInstance("local", "localhost"), null, "{}");

        Assert.False(result.Loaded);
        Assert.Equal("Sequence is running", result.Reason);
    }

    [Fact]
    [Trait("Requirement", "NINA-004")]
    public async Task A_v3_upload_puts_the_json_to_sequence_and_an_error_status_is_reported()
    {
        var handler = new Handler(_ => Json("{}", HttpStatusCode.BadRequest));

        var result = await new NinaApiClient(new HttpClient(handler)).UploadSequenceAsync(new NinaInstance("scope", "192.168.1.20", 1888, "v3"), null, "{}");

        Assert.False(result.Loaded);
        Assert.Contains("400", result.Reason);
        Assert.Equal((HttpMethod.Put, "http://192.168.1.20:1888/v3/api/sequence", (string?)null), handler.Calls.Single());
    }

    [Fact]
    [Trait("Requirement", "NINA-005")]
    public async Task The_loaded_sequence_is_read_with_a_get_and_says_what_it_holds_and_whether_it_runs()
    {
        var idle = new Handler(_ => Json("""{"Response":[{"Name":"Start","Status":"CREATED","Items":[]},{"Name":"Targets","Status":"CREATED","Items":[{"Name":"M81","Status":"CREATED"},{"Name":"Backup","Status":"CREATED"}]},{"Name":"End","Status":"CREATED","Items":[]}],"Success":true}"""));
        var info = await new NinaApiClient(new HttpClient(idle)).ReadSequenceAsync(new NinaInstance("local", "localhost"), null);

        Assert.True(info.Reached);
        Assert.False(info.Running);
        Assert.Equal(new[] { "M81", "Backup" }, info.Targets);
        Assert.Equal((HttpMethod.Get, "http://localhost:1888/v2/api/sequence/state", (string?)null), idle.Calls.Single());

        var running = new Handler(_ => Json("""{"Response":[{"Name":"Targets","Status":"RUNNING","Items":[{"Name":"M81","Status":"RUNNING"}]}],"Success":true}"""));
        Assert.True((await new NinaApiClient(new HttpClient(running)).ReadSequenceAsync(new NinaInstance("local", "localhost"), null)).Running);

        var v3 = new Handler(_ => Json("""[{"Name":"Targets","Status":"FINISHED","Items":[]}]"""));
        var third = await new NinaApiClient(new HttpClient(v3)).ReadSequenceAsync(new NinaInstance("scope", "astropc", 1888, "v3"), null);
        Assert.False(third.Running);
        Assert.Equal("http://astropc:1888/v3/api/sequence", v3.Calls.Single().Url);

        var refused = new Handler(_ => Json("{}", HttpStatusCode.Unauthorized));
        var denied = await new NinaApiClient(new HttpClient(refused)).ReadSequenceAsync(new NinaInstance("a", "localhost"), null);
        Assert.False(denied.Reached);
        Assert.Equal("wrong credentials", denied.Reason);
    }
}
