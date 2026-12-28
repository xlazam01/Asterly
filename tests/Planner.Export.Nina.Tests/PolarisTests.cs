using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Planner.Engine;
using Planner.Export.Nina;
using Planner.Export.Polaris;

namespace Planner.Export.Nina.Tests;

public class PolarisTests
{
    private static readonly DateTime Dusk = new(2026, 10, 21, 17, 47, 0, DateTimeKind.Utc);
    private static readonly DateTime Now = new(2026, 10, 21, 12, 0, 0, DateTimeKind.Utc);
    private static readonly Site Home = new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    private static readonly Filter LPro = new("L-Pro", FilterKind.Broadband, FilterRole.LightPollution, 1.0);
    private static readonly Filter LExtreme = new("L-Extreme", FilterKind.Narrowband, FilterRole.DualBand, 3.0);
    private static readonly Rig Ed100 =
        new("ed100", new Scope("Esprit ED100", 550, null),
            new Camera("Poseidon-C PRO", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            new[] { LPro, LExtreme }, HasRotator: true, Mount: "german-equatorial", FlatsMethod.Panel);

    private static UsableWindow Window(double startMinutes, double minutes) => new(Dusk.AddMinutes(startMinutes), Dusk.AddMinutes(startMinutes + minutes));

    private static Pick Pick(Target target, ImagingMode mode, double positionAngle, params UsableWindow[] windows) =>
        new(target, mode, windows, windows.Sum(w => w.Duration.TotalHours), 85, "why", 0,
            new FramingInfo(2.4, 1.6, 1.0, 1.0, FramingHint.None, positionAngle),
            false, null, Array.Empty<FilterSegment>(), null, null, Array.Empty<UsableWindow>());

    private static readonly Target M31 = new("NGC0224", 0.7123055556, 41.2691666667, "M31 Andromeda Galaxy", ImagingMode.Broadband);
    private static readonly Target M81 = new("NGC3031", 9.9258333333, 69.0652777778, "M81 Bode's Galaxy", ImagingMode.Narrowband);

    private static PolarisRequest Request(FlatsPlacement flats = FlatsPlacement.None, bool backup = false) =>
        new(Home, Ed100, new DateOnly(2026, 10, 21), Dusk,
            Pick(M31, ImagingMode.Broadband, 35, Window(0, 328), Window(418, 182)),
            backup ? Pick(M81, ImagingMode.Narrowband, 157, Window(0, 600)) : null,
            flats, Now);

    private static IEnumerable<JsonObject> Walk(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                yield return o;
                foreach (var child in o.Select(p => p.Value).ToList())
                    foreach (var inner in Walk(child))
                        yield return inner;
                break;
            case JsonArray a:
                foreach (var child in a.ToList())
                    foreach (var inner in Walk(child))
                        yield return inner;
                break;
        }
    }

    private static List<JsonObject> OfType(JsonNode root, string type) => Walk(root).Where(n => n["$type"]?.GetValue<string>() == type).ToList();

    [Fact]
    [Trait("Requirement", "STN-003")]
    public void A_mosaic_project_gets_the_rotation_of_one_frame_not_the_grids_angle()
    {
        // #410: the grid's camera angle (104 + 90 = 194) is not written; the rotation is the one computed for the target (35 + 90).
        var grid = new MosaicPlan(null, 3, 2, 0.2, 1.5, 1.0, M31.RaHours, M31.DecDeg, 104.0, Array.Empty<MosaicPanel>());
        var request = Request() with { Primary = Request().Primary with { Mosaic = grid } };

        var node = OfType(JsonNode.Parse(PolarisExporter.Export(request).Json)!, "DeepSkyObject").First();

        Assert.Equal(125.0, node["rotation"]!.GetValue<double>());
    }

    [Fact]
    [Trait("Requirement", "STN-003")]
    public void The_Rigs_light_frames_set_exposure_gain_offset_and_binning_and_an_override_wins()
    {
        var rig = Ed100 with { Light = new LightFrames(240, 100, 30, 2) };
        var request = Request() with { Rig = rig };

        var light = OfType(JsonNode.Parse(PolarisExporter.Export(request).Json)!, "TakeExposure").First(e => e["imageType"]!.GetValue<string>() == "Light");
        Assert.Equal((240.0, 100, 30, 2), (light["exposureSeconds"]!.GetValue<double>(), light["gain"]!.GetValue<int>(), light["offset"]!.GetValue<int>(), light["binning"]!.GetValue<int>()));

        var overridden = PolarisExporter.Export(request with { LightOverride = new LightFrames(ExposureSec: 60) });
        var first = OfType(JsonNode.Parse(overridden.Json)!, "TakeExposure").First(e => e["imageType"]!.GetValue<string>() == "Light");
        Assert.Equal((60.0, 100), (first["exposureSeconds"]!.GetValue<double>(), first["gain"]!.GetValue<int>()));
        Assert.Contains("60 s", overridden.Summary.Single(l => l.StartsWith("Light frames")));
    }

    [Fact]
    [Trait("Requirement", "POL-001")]
    public void The_document_is_a_Polaris_sequence_with_one_target_container_that_holds_the_position_filters_and_triggers()
    {
        var doc = JsonNode.Parse(PolarisExporter.Export(Request()).Json)!.AsObject();

        Assert.Equal(1, doc["version"]!.GetValue<int>());
        Assert.Equal("Sequential", doc["root"]!["$type"]!.GetValue<string>());
        var dso = Assert.Single(OfType(doc, "DeepSkyObject"));
        Assert.Equal("M31 Andromeda Galaxy", dso["target"]!.GetValue<string>());
        Assert.Equal(0.71231, dso["raHours"]!.GetValue<double>(), 5);
        Assert.Equal(41.2692, dso["decDeg"]!.GetValue<double>(), 4);
        Assert.False(dso["hasNextTarget"]!.GetValue<bool>());
        Assert.Single(OfType(dso["triggers"]!, "MeridianFlip"));

        var lights = OfType(dso, "TakeExposure");
        Assert.NotEmpty(lights);
        Assert.All(lights, l =>
        {
            Assert.Equal("Light", l["imageType"]!.GetValue<string>());
            Assert.Equal("L-Pro", l["filter"]!.GetValue<string>());
            Assert.Equal(180.0, l["exposureSeconds"]!.GetValue<double>());
        });
        Assert.All(OfType(dso, "LoopUntilTime"), c => Assert.Matches(@"^\d\d:\d\d$", c["timeOfDayUtc"]!.GetValue<string>()));
    }

    [Fact]
    [Trait("Requirement", "POL-001")]
    public void The_same_plan_gives_the_same_file_and_every_id_is_unique()
    {
        var first = PolarisExporter.Export(Request(FlatsPlacement.StartOfNight, backup: true)).Json;
        var second = PolarisExporter.Export(Request(FlatsPlacement.StartOfNight, backup: true)).Json;

        Assert.Equal(first, second);
        var ids = Walk(JsonNode.Parse(first)).Select(n => n["id"]?.GetValue<string>()).Where(i => i is not null).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    [Trait("Requirement", "POL-001")]
    public void A_backup_follows_the_primary_which_then_knows_a_target_follows()
    {
        var doc = JsonNode.Parse(PolarisExporter.Export(Request(backup: true)).Json)!;

        var targets = OfType(doc, "DeepSkyObject");
        Assert.Equal(new[] { "M31 Andromeda Galaxy", "Backup: M81 Bode's Galaxy" }, targets.Select(t => t["name"]!.GetValue<string>()));
        Assert.True(targets[0]["hasNextTarget"]!.GetValue<bool>());
        Assert.NotNull(targets[0]["nextTargetStartUtc"]);
        Assert.Equal("L-Extreme", OfType(targets[1], "TakeExposure").First()["filter"]!.GetValue<string>());
    }

    [Fact]
    [Trait("Requirement", "POL-001")]
    public void Flats_are_exposures_with_the_Rigs_flat_time_and_say_that_the_panel_is_the_owners()
    {
        var result = PolarisExporter.Export(Request(FlatsPlacement.StartOfNight));

        var flats = OfType(JsonNode.Parse(result.Json)!, "TakeExposure").Where(e => e["imageType"]!.GetValue<string>() == "Flat").ToList();
        var flat = Assert.Single(flats);
        Assert.Equal("L-Pro", flat["filter"]!.GetValue<string>());
        Assert.Equal(1.0, flat["exposureSeconds"]!.GetValue<double>());
        Assert.Equal(30, flat["count"]!.GetValue<int>());
        Assert.Contains(result.Notes, n => n.Contains("flat panel"));
    }

    [Fact]
    [Trait("Requirement", "POL-001")]
    public void A_night_that_runs_past_midnight_UTC_carries_a_warning_and_a_target_without_time_is_refused()
    {
        Assert.Contains(PolarisExporter.Export(Request()).Warnings, w => w.Contains("midnight UTC"));

        var empty = Request() with { Primary = Pick(M31, ImagingMode.Broadband, 35) };
        Assert.Throws<ExportException>(() => PolarisExporter.Export(empty));
    }

    // ---- the station -----------------------------------------------------------------------------------------------------------

    private sealed class Handler(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Call, string? Authorization, string Body)> Calls { get; } = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Calls.Add(($"{request.Method} {request.RequestUri!.AbsolutePath}", request.Headers.Authorization?.ToString(), body));
            return respond(request, body);
        }
    }

    private static HttpResponseMessage Json(string body, HttpStatusCode code = HttpStatusCode.OK) =>
        new(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Station(HttpRequestMessage request, string body, string state = "Idle") =>
        $"{request.Method} {request.RequestUri!.AbsolutePath}" switch
        {
            "POST /api/auth/login" => body.Contains("\"password\":\"secret\"") ? Json("{\"token\":\"tok123\"}") : Json("{\"error\":\"invalid password\"}", HttpStatusCode.Unauthorized),
            "GET /api/sequencer/document" => Json("{\"document\":{},\"state\":\"" + state + "\"}"),
            "POST /api/sequencer/document/json" => Json("{\"loaded\":true,\"validation\":[\"Target name is empty\"]}"),
            "POST /api/auth/logout" => Json("{\"ok\":true}"),
            _ => Json("{}", HttpStatusCode.NotFound),
        };

    private static readonly PolarisInstance Polaris = new("station", "192.0.2.45");

    [Fact]
    [Trait("Requirement", "POL-002")]
    public async Task A_load_logs_in_checks_that_the_sequencer_is_idle_posts_the_document_and_logs_out_and_never_starts()
    {
        var handler = new Handler((r, b) => Station(r, b));

        var result = await new PolarisApiClient(new HttpClient(handler)).LoadAsync(Polaris, "secret", "{\"version\":1}");

        Assert.True(result.Loaded);
        Assert.Equal(new[] { "Target name is empty" }, result.Validation);
        Assert.Equal(
            new[] { "POST /api/auth/login", "GET /api/sequencer/document", "POST /api/sequencer/document/json", "POST /api/auth/logout" },
            handler.Calls.Select(c => c.Call));
        Assert.Equal("{\"version\":1}", handler.Calls[2].Body);
        Assert.Equal("Bearer tok123", handler.Calls[2].Authorization);
        Assert.DoesNotContain(handler.Calls, c => c.Call.Contains("start"));
    }

    [Fact]
    [Trait("Requirement", "POL-002")]
    public async Task A_running_sequencer_and_a_wrong_password_load_nothing()
    {
        var running = new Handler((r, b) => Station(r, b, "Running"));
        var busy = await new PolarisApiClient(new HttpClient(running)).LoadAsync(Polaris, "secret", "{}");
        Assert.False(busy.Loaded);
        Assert.Contains("Running", busy.Reason);
        Assert.DoesNotContain(running.Calls, c => c.Call == "POST /api/sequencer/document/json");
        Assert.Equal("POST /api/auth/logout", running.Calls[^1].Call);

        var wrong = new Handler((r, b) => Station(r, b));
        var denied = await new PolarisApiClient(new HttpClient(wrong)).LoadAsync(Polaris, "nope", "{}");
        Assert.False(denied.Loaded);
        Assert.Equal(PolarisFailure.PasswordRefused, denied.Failure);
        Assert.Single(wrong.Calls);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_read_logs_in_reports_the_state_and_what_is_loaded_logs_out_and_changes_nothing()
    {
        var handler = new Handler((r, b) => r.RequestUri!.AbsolutePath == "/api/sequencer/document"
            ? Json("{\"document\":{\"name\":\"Asterly 2026-11-20 M81\",\"root\":{\"items\":[{\"items\":[{}, {}]}, {}]}},\"state\":\"Idle\"}")
            : Station(r, b));

        var status = await new PolarisApiClient(new HttpClient(handler)).ReadAsync(Polaris, "secret", Now);

        Assert.True(status.Connected);
        Assert.True(status.Idle);
        Assert.Equal(("Asterly 2026-11-20 M81", 5), (status.DocumentName, status.Nodes));
        Assert.Equal(new[] { "POST /api/auth/login", "GET /api/sequencer/document", "GET /api/filterwheel/status", "POST /api/auth/logout" }, handler.Calls.Select(c => c.Call));
        // A station that does not answer the filter wheel route is still connected; its wheel is only not reported.
        Assert.Null(status.FilterWheelConnected);
        Assert.Null(status.Filters);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_read_reports_the_filter_names_of_the_station_s_wheel()
    {
        var wheel = new Handler((r, b) => r.RequestUri!.AbsolutePath == "/api/filterwheel/status"
            ? Json("{\"connected\":true,\"name\":\"OpenWheel\",\"position\":0,\"filters\":[\"L\",\"R\",\"G\",\"B\",\"Ha\",\"\"],\"moving\":false}")
            : Station(r, b));
        var status = await new PolarisApiClient(new HttpClient(wheel)).ReadAsync(Polaris, "secret", Now);
        Assert.True(status.FilterWheelConnected);
        Assert.Equal(new[] { "L", "R", "G", "B", "Ha" }, status.Filters);
        Assert.Equal("Bearer tok123", wheel.Calls.Single(c => c.Call == "GET /api/filterwheel/status").Authorization);

        var none = new Handler((r, b) => r.RequestUri!.AbsolutePath == "/api/filterwheel/status" ? Json("{\"connected\":false}") : Station(r, b));
        var without = await new PolarisApiClient(new HttpClient(none)).ReadAsync(Polaris, "secret", Now);
        Assert.True(without.Connected);
        Assert.False(without.FilterWheelConnected);
        Assert.Empty(without.Filters!);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_refused_password_is_flagged_so_that_no_timer_retries_it_and_a_running_sequencer_is_reported()
    {
        var wrong = new Handler((r, b) => Station(r, b));
        var denied = await new PolarisApiClient(new HttpClient(wrong)).ReadAsync(Polaris, "nope", Now);
        Assert.False(denied.Connected);
        Assert.True(denied.AuthFailed);
        Assert.Single(wrong.Calls);

        var locked = new Handler((_, _) => Json("{}", HttpStatusCode.TooManyRequests));
        Assert.True((await new PolarisApiClient(new HttpClient(locked)).ReadAsync(Polaris, "secret", Now)).AuthFailed);

        var running = await new PolarisApiClient(new HttpClient(new Handler((r, b) => Station(r, b, "Running")))).ReadAsync(Polaris, "secret", Now);
        Assert.True(running.Connected);
        Assert.False(running.Idle);
        Assert.Equal("Running", running.State);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_certificate_that_is_not_the_pinned_one_is_reported_with_its_fingerprint_to_pin()
    {
        var refused = new RefusingHandler();
        var client = new PolarisApiClient(new HttpClient(refused));

        var status = await client.ReadAsync(Polaris, "secret", Now, () => "AB12CD", pinnedSha256: null);
        Assert.True(status.CertificateUntrusted);
        Assert.Equal("AB12CD", status.CertificateSha256);

        var matching = await client.ReadAsync(Polaris, "secret", Now, () => "AB12CD", pinnedSha256: "ab:12:cd");
        Assert.False(matching.CertificateUntrusted);       // the pin matches, so the failure is something else
        Assert.Equal(PolarisFailure.Unreachable, matching.Failure);
    }

    private sealed class RefusingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException("The SSL connection could not be established", new System.Security.Authentication.AuthenticationException("The remote certificate is invalid"));
    }

    // ---- failures are told apart (#332) ----------------------------------------------------------------------------------------

    private static PolarisApiClient Client(HttpMessageHandler handler, int connectMs = 5000, int workMs = 5000) =>
        new(new HttpClient(handler), TimeSpan.FromMilliseconds(workMs), TimeSpan.FromMilliseconds(connectMs));

    private sealed class Hang(string hangOn, int delayMs = -1) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            if (request.RequestUri!.AbsolutePath == hangOn)
                await Task.Delay(delayMs < 0 ? Timeout.Infinite : delayMs, cancellationToken);
            return Station(request, body);
        }
    }

    private sealed class Throwing(Exception ex) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => throw ex;
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_station_that_does_not_answer_the_login_is_timed_out_with_its_own_message_not_a_refused_password()
    {
        var status = await Client(new Hang("/api/auth/login"), connectMs: 80).ReadAsync(Polaris, "secret", Now);

        Assert.Equal((false, PolarisFailure.TimedOut, false), (status.Connected, status.Failure, status.AuthFailed));
        Assert.Contains("timed out signing in", status.Reason);
        Assert.Equal(StatusState.Failed, status.Report.State);

        var load = await Client(new Hang("/api/auth/login"), connectMs: 80).LoadAsync(Polaris, "secret", "{}");
        Assert.Equal((false, PolarisFailure.TimedOut), (load.Loaded, load.Failure));
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task The_first_connect_has_a_longer_budget_than_the_read_and_the_load_after_it()
    {
        // The login takes longer than the work budget but fits the connect budget: it succeeds.
        var slowLogin = await Client(new Hang("/api/auth/login", delayMs: 400), connectMs: 5000, workMs: 100).ReadAsync(Polaris, "secret", Now);
        Assert.True(slowLogin.Connected);

        // A slow read after a fast login is cut by the work budget, and says it was the read.
        var slowRead = await Client(new Hang("/api/sequencer/document"), connectMs: 5000, workMs: 80).ReadAsync(Polaris, "secret", Now);
        Assert.Equal(PolarisFailure.TimedOut, slowRead.Failure);
        Assert.Contains("reading the station", slowRead.Reason);

        var slowLoad = await Client(new Hang("/api/sequencer/document/json"), workMs: 80).LoadAsync(Polaris, "secret", "{}");
        Assert.Equal(PolarisFailure.TimedOut, slowLoad.Failure);
        Assert.Contains("loading the sequence", slowLoad.Reason);

        Assert.True(PolarisApiClient.DefaultConnectTimeout > PolarisApiClient.DefaultTimeout);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_call_the_caller_cancelled_is_not_reported_as_a_timeout()
    {
        using var cancel = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(new Hang("/api/auth/login")).ReadAsync(Polaris, "secret", Now, cancellationToken: cancel.Token));
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_refused_password_and_a_lockout_are_told_apart_and_neither_is_tried_twice()
    {
        var wrong = new Handler((r, b) => Station(r, b));
        var refused = await Client(wrong).ReadAsync(Polaris, "nope", Now);
        Assert.Equal((PolarisFailure.PasswordRefused, true), (refused.Failure, refused.AuthFailed));
        Assert.Contains("password refused", refused.Reason);
        // Polaris answers a lockout with the same 401, so the sentence has to name it too
        Assert.Contains("locked after repeated failed logins", refused.Reason);
        Assert.Single(wrong.Calls);

        var locked = new Handler((_, _) => Json("{}", HttpStatusCode.TooManyRequests));
        var lockedOut = await Client(locked).ReadAsync(Polaris, "secret", Now);
        Assert.Equal((PolarisFailure.LockedOut, true), (lockedOut.Failure, lockedOut.AuthFailed));
        Assert.Contains("wait a minute", lockedOut.Reason);
        Assert.Single(locked.Calls);

        var load = await Client(new Handler((_, _) => Json("{}", HttpStatusCode.TooManyRequests))).LoadAsync(Polaris, "secret", "{}");
        Assert.Equal(PolarisFailure.LockedOut, load.Failure);
        var loadRefused = await Client(new Handler((r, b) => Station(r, b))).LoadAsync(Polaris, "nope", "{}");
        Assert.Equal(PolarisFailure.PasswordRefused, loadRefused.Failure);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task A_changed_certificate_differs_from_one_not_pinned_yet_and_from_a_plain_connection_error()
    {
        var tls = new Throwing(new HttpRequestException("ssl", new System.Security.Authentication.AuthenticationException("invalid")));

        var changed = await Client(tls).ReadAsync(Polaris, "secret", Now, () => "AB12CD", pinnedSha256: "FF00FF");
        Assert.Equal((PolarisFailure.CertificateChanged, true, "AB12CD"), (changed.Failure, changed.CertificateUntrusted, changed.CertificateSha256));
        Assert.Contains("not the pinned one", changed.Reason);
        Assert.Equal(StatusState.Failed, changed.Report.State);

        var unpinned = await Client(tls).ReadAsync(Polaris, "secret", Now, () => "AB12CD", pinnedSha256: null);
        Assert.Equal(PolarisFailure.CertificateNotPinned, unpinned.Failure);
        Assert.Equal(StatusState.Warning, unpinned.Report.State);

        // The same on a load: Send must not say "could not connect" for a certificate.
        var load = await Client(tls).LoadAsync(Polaris, "secret", "{}", () => "AB12CD", pinnedSha256: "FF00FF");
        Assert.Equal(PolarisFailure.CertificateChanged, load.Failure);

        // A pin that matches in another notation (colons, lower case) is the same certificate: the failure is then not about the certificate.
        var same = await Client(tls).ReadAsync(Polaris, "secret", Now, () => "AB12CD", pinnedSha256: "ab:12:cd");
        Assert.Equal(PolarisFailure.Unreachable, same.Failure);

        // A connection error without a certificate problem is not blamed on the certificate even though a certificate was seen.
        var reset = await Client(new Throwing(new HttpRequestException("reset"))).ReadAsync(Polaris, "secret", Now, () => "AB12CD", pinnedSha256: null);
        Assert.Equal(PolarisFailure.Unreachable, reset.Failure);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task An_unreachable_station_names_the_address_it_tried()
    {
        var refused = new Throwing(new HttpRequestException("connect failed", new System.Net.Sockets.SocketException(10061)));

        var status = await Client(refused).ReadAsync(Polaris, "secret", Now);
        Assert.Equal(PolarisFailure.Unreachable, status.Failure);
        Assert.Contains($"{Polaris.Host}:{Polaris.Port}", status.Reason);
        Assert.Contains("address may have changed", status.Reason);
        Assert.False(status.AuthFailed);

        var load = await Client(refused).LoadAsync(Polaris, "secret", "{}");
        Assert.Equal(PolarisFailure.Unreachable, load.Failure);
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task Other_answers_are_rejected_not_blamed_on_the_password_and_a_good_read_is_Ok()
    {
        var server = await Client(new Handler((_, _) => Json("{}", HttpStatusCode.InternalServerError))).ReadAsync(Polaris, "secret", Now);
        Assert.Equal((PolarisFailure.Rejected, false), (server.Failure, server.AuthFailed));
        Assert.Contains("500", server.Reason);

        var running = await Client(new Handler((r, b) => Station(r, b, "Running"))).LoadAsync(Polaris, "secret", "{}");
        Assert.Equal(PolarisFailure.Rejected, running.Failure);

        var ok = await Client(new Handler((r, b) => Station(r, b))).ReadAsync(Polaris, "secret", Now);
        Assert.Equal((PolarisFailure.None, StatusState.Ok, ""), (ok.Failure, ok.Report.State, ok.Report.Reason));
    }

    [Fact]
    [Trait("Requirement", "POL-003")]
    public async Task Every_call_logs_in_for_itself_so_no_token_is_shared_between_calls()
    {
        var logins = 0;
        var handler = new Handler((r, b) =>
            r.RequestUri!.AbsolutePath == "/api/auth/login" ? Json("{\"token\":\"t" + ++logins + "\"}") : Station(r, b));
        var client = Client(handler);

        await client.ReadAsync(Polaris, "secret", Now);
        await client.ReadAsync(Polaris, "secret", Now);

        // Per read: the document, the filter wheel and the logout.
        Assert.Equal(new[] { "Bearer t1", "Bearer t1", "Bearer t1", "Bearer t2", "Bearer t2", "Bearer t2" },
            handler.Calls.Where(c => c.Call != "POST /api/auth/login").Select(c => c.Authorization));
    }
}
