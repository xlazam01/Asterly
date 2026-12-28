using System.Net;
using Planner.Core;
using Planner.Engine;
using Xunit;

namespace Planner.Core.Tests;

/// <summary>The Site's devices (#227) against a fake network: no test ever reaches a real device.</summary>
public class SiteDeviceClientsTests
{
    private sealed class FakeNetwork : HttpMessageHandler
    {
        public readonly List<HttpRequestMessage> Requests = new();
        public Func<HttpRequestMessage, HttpResponseMessage> Answer = _ => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Answer(request));
        }
    }

    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text) };

    private static readonly SiteDevice Pier = new(SiteDeviceRole.Power, "Pier power", "Shelly", "http://192.0.2.31/#/", null, Source.Manual);

    [Fact]
    public async Task A_Gen3_Shelly_is_read_and_switched_over_RPC()
    {
        var network = new FakeNetwork();
        var on = true;
        network.Answer = request => request.RequestUri!.PathAndQuery switch
        {
            "/shelly" => Json("""{"gen":3,"auth_en":false}"""),
            "/rpc/Switch.GetStatus?id=0" => Json($$"""{"id":0,"output":{{(on ? "true" : "false")}}}"""),
            "/rpc/Switch.Set?id=0&on=false" => Json(Set(false)),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        };
        string Set(bool value)
        {
            on = value;
            return """{"was_on":true}""";
        }

        var shelly = new ShellyClient(new HttpClient(network));

        Assert.True(await shelly.GetAsync(Pier, null, CancellationToken.None));
        Assert.False(await shelly.SetAsync(Pier, null, false, CancellationToken.None));
        Assert.Equal(1, network.Requests.Count(r => r.RequestUri!.AbsolutePath == "/shelly"));
        Assert.All(network.Requests, r => Assert.Equal("192.0.2.31", r.RequestUri!.Host));
    }

    [Fact]
    public async Task A_Gen1_Shelly_uses_relay_0_with_basic_login()
    {
        var network = new FakeNetwork
        {
            Answer = request => request.RequestUri!.AbsolutePath switch
            {
                "/shelly" => Json("""{"type":"SHSW-1","auth":true}"""),
                "/relay/0" when request.Headers.Authorization is null => new HttpResponseMessage(HttpStatusCode.Unauthorized),
                "/relay/0" => Json("""{"ison":false}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NotFound),
            },
        };

        var state = await new ShellyClient(new HttpClient(network)).GetAsync(Pier, new DeviceLogin("admin", "secret"), CancellationToken.None);

        Assert.False(state);
        Assert.Equal("Basic", network.Requests.Last().Headers.Authorization!.Scheme);
    }

    [Fact]
    public async Task A_device_that_refuses_the_login_says_so()
    {
        var network = new FakeNetwork
        {
            Answer = request => request.RequestUri!.AbsolutePath == "/shelly"
                ? Json("""{"gen":2}""")
                : new HttpResponseMessage(HttpStatusCode.Unauthorized),
        };

        var ex = await Assert.ThrowsAsync<DeviceException>(() => new ShellyClient(new HttpClient(network)).GetAsync(Pier, null, CancellationToken.None));

        Assert.Equal("192.0.2.31 refused the login.", ex.Message);
    }

    [Fact]
    public void The_digest_login_matches_the_SHA256_example_of_RFC_7616()
    {
        var answer = DeviceHttp.Digest(
            """realm="http-auth@example.org", qop="auth, auth-int", algorithm=SHA-256, nonce="7ypf/xlj9XXwfDPEoM4URrv/xwf94BcCAzFZH4GiTo0v", opaque="FQhe/qaU925kfnzjCev0ciny7QMkPqMAFRtzCUYo5tdS" """,
            new DeviceLogin("Mufasa", "Circle of Life"), "GET", "/dir/index.html", "f2/wE4q74E6zIJEtWaHKaf5wv/H5QzzpXusqGemxURZJ");

        Assert.Contains("response=\"753927fa0e85d155564e2e272a28d1802ca10daf4496794697cf8db5856cb6c1\"", answer);
        Assert.Contains("opaque=\"FQhe/qaU925kfnzjCev0ciny7QMkPqMAFRtzCUYo5tdS\"", answer);
    }

    [Fact]
    public void The_web_page_is_the_web_address_or_indi_allskys_page_or_the_address_root()
    {
        var allSky = new SiteDevice(SiteDeviceRole.AllSky, "All-sky", "indi-allsky", "192.0.2.158", null, Source.Manual);
        var other = new SiteDevice(SiteDeviceRole.AllSky, "All-sky", "ZWO", "http://192.0.2.7:8080/live/latest.jpg", null, Source.Manual);

        Assert.Equal("https://192.0.2.158/indi-allsky/", DeviceAddress.WebPage(allSky)!.ToString());
        Assert.Equal("http://192.0.2.7:8080/", DeviceAddress.WebPage(other)!.ToString());
        Assert.Equal("https://sky.example/page", DeviceAddress.WebPage(allSky with { WebAddress = "https://sky.example/page" })!.ToString());
        Assert.Null(DeviceAddress.WebPage(allSky with { Address = "http://" }));
    }

    [Theory]   // #488: what the button hands to the system can only be a web page
    [InlineData("file:///calc.exe")]
    [InlineData("FILE://server/share/x.exe")]
    [InlineData("\\\\server\\share\\x.exe")]
    [InlineData(@"C:\Windows\System32\calc.exe")]
    [InlineData("ms-settings:display")]
    [InlineData("javascript:alert(1)")]
    public void Only_a_web_page_is_ever_opened(string bad)
    {
        var allSky = new SiteDevice(SiteDeviceRole.AllSky, "All-sky", "ZWO", "192.0.2.7", bad, Source.Manual);

        Assert.Equal("http://192.0.2.7/", DeviceAddress.WebPage(allSky)!.ToString());           // the bad one is left out
        Assert.True(DeviceAddress.WebPage(allSky with { WebAddress = null, Address = bad }) is null or { Scheme: "http" or "https" });
        Assert.Throws<DeviceException>(() => DeviceAddress.Picture(allSky with { Feed = bad }));
        Assert.Throws<DeviceException>(() => DeviceAddress.Rtsp(allSky with { Feed = bad }));
        Assert.Throws<DeviceException>(() => DeviceAddress.Stream(bad));
    }

    [Fact]
    public void A_file_address_has_no_web_page_and_a_stream_address_has_none_either()
    {
        var camera = new SiteDevice(SiteDeviceRole.Camera, "Camera", "ZWO", "file://server/share", null, Source.Manual);

        Assert.Null(DeviceAddress.WebPage(camera));
        Assert.Throws<DeviceException>(() => DeviceAddress.Picture(camera));
        Assert.Null(DeviceAddress.WebPage(camera with { Address = "rtsp://192.0.2.7/" }));
        Assert.Equal("rtsp://192.0.2.7:8554/live", DeviceAddress.Rtsp(camera with { Feed = "rtsp://192.0.2.7:8554/live" }).ToString());
    }

    [Fact]
    public void Feed_addresses_come_from_the_feed_or_the_kind()
    {
        var allSky = new SiteDevice(SiteDeviceRole.AllSky, "All-sky", "indi-allsky", "192.0.2.58", null, Source.Manual);
        var reolink = new SiteDevice(SiteDeviceRole.Camera, "Camera", "Reolink", "192.0.2.51", null, Source.Manual);

        Assert.Equal("https://192.0.2.58/indi-allsky/images/latest.jpg", DeviceAddress.Picture(allSky).ToString());
        Assert.Equal("https://a/b.jpg", DeviceAddress.Picture(allSky with { Feed = "https://a/b.jpg" }).ToString());
        Assert.Equal("rtsp://192.0.2.51:554/h264Preview_01_main", DeviceAddress.Rtsp(reolink).ToString());
        Assert.Equal(DeviceProtocol.Rtsp, reolink.ProtocolOrDefault);
        Assert.Equal(DeviceProtocol.Image, allSky.ProtocolOrDefault);
    }

    [Fact]
    [Trait("Requirement", "CRED-003")]
    public async Task A_login_is_the_user_of_the_Site_file_and_the_password_of_the_store_per_site_and_place()
    {
        var store = new MemoryCredentialStore();
        var camera = new SiteDevice(SiteDeviceRole.Camera, "Cam", "Reolink", "192.0.2.20", null, Source.Manual, User: "admin");
        store.Secrets[DeviceLogin.Key("home", SiteDeviceRole.Camera)] = "pa\"ss";

        Assert.Equal("Asterly device home Camera", DeviceLogin.Key("home", SiteDeviceRole.Camera));
        Assert.Equal(new DeviceLoginRead(DeviceLoginState.Ready, new DeviceLogin("admin", "pa\"ss")), await DeviceLogin.ReadAsync(store, "home", camera));
        Assert.Equal(DeviceLoginState.PasswordMissing, (await DeviceLogin.ReadAsync(store, "other", camera)).State);
    }

    [Fact]
    [Trait("Requirement", "CRED-003")]
    public async Task A_device_without_a_user_needs_no_login_and_a_failing_store_is_told_from_a_missing_password()
    {
        var open = new SiteDevice(SiteDeviceRole.Power, "Pier", "Shelly", "192.0.2.30", null, Source.Manual);
        var locked = open with { User = "admin" };
        var none = new UnavailableCredentialStore("none");

        var noLogin = await DeviceLogin.ReadAsync(none, "home", open);
        var unavailable = await DeviceLogin.ReadAsync(none, "home", locked);
        var missing = await DeviceLogin.ReadAsync(new MemoryCredentialStore(), "home", locked);

        Assert.True(noLogin.CanCall);
        Assert.Null(noLogin.Login);
        Assert.False(unavailable.CanCall);
        Assert.Equal("credential store unavailable", unavailable.Problem);
        Assert.False(missing.CanCall);
        Assert.Equal("password missing", missing.Problem);
    }

    [Fact]
    public void The_ONVIF_password_digest_is_SHA1_of_nonce_created_and_password()
    {
        var nonce = new byte[16];
        var header = OnvifClient.SecurityHeader(new DeviceLogin("admin", "secret"), nonce, new DateTime(2026, 10, 31, 21, 0, 0, DateTimeKind.Utc));

        var expected = Convert.ToBase64String(System.Security.Cryptography.SHA1.HashData(
            nonce.Concat(System.Text.Encoding.UTF8.GetBytes("2026-10-31T21:00:00.000Zsecret")).ToArray()));
        Assert.Contains(expected, header.ToString());
        Assert.DoesNotContain(">secret<", header.ToString());
    }
}
