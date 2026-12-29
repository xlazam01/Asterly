using System.Net;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Engine;
using Xunit;

namespace Planner.App.Tests;

/// <summary>The Site page's live devices (#227) against a fake network: the pier is only ever switched by the fake.</summary>
public class SiteDevicesAppTests
{
    private sealed class FakeShelly : HttpMessageHandler
    {
        public bool On = true;
        public int Switches;
        public int Requests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.PathAndQuery;
            Requests++;
            if (path.StartsWith("/rpc/Switch.Set", StringComparison.Ordinal))
            {
                Switches++;
                On = path.EndsWith("on=true", StringComparison.Ordinal);
            }

            var text = path == "/shelly" ? """{"gen":3}""" : $$"""{"output":{{(On ? "true" : "false")}}}""";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }
    }

    private static (SiteDevicesViewModel Devices, FakeShelly Shelly) Make(ICredentialStore? store = null, string? user = null)
    {
        var shelly = new FakeShelly();
        var http = new HttpClient(shelly);
        var devices = new SiteDevicesViewModel(new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), store ?? new MemoryCredentialStore()));
        devices.Show("home", new[] { new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual, User: user) });
        return (devices, shelly);
    }

    [Theory]
    [Trait("Requirement", "CRED-003")]
    [InlineData(false, "password missing")]
    [InlineData(true, "credential store unavailable")]
    public async Task A_device_whose_password_cannot_be_read_is_not_called_and_says_why(bool storeFails, string expected)
    {
        ICredentialStore store = storeFails ? new UnavailableCredentialStore("none") : new MemoryCredentialStore();
        var (devices, shelly) = Make(store, user: "admin");

        devices.Active = true;
        await Task.Delay(100);

        Assert.Equal(expected, devices.Power!.State);
        Assert.Equal(SignalLevel.Red, devices.Power.Level);
        Assert.Equal(0, shelly.Requests);                              // no call: a wrong login counts toward a device's lockout
        Assert.False(devices.Power.CanSwitchOn);
    }

    [Fact]
    public async Task Nothing_is_asked_until_the_page_is_shown_and_switching_off_asks_first()
    {
        var (devices, shelly) = Make();
        var power = devices.Power!;
        Assert.Null(power.IsOn);
        Assert.Equal("not connected", power.State);
        Assert.Null(devices.Camera);

        devices.Active = true;
        await Task.Delay(100);
        Assert.True(power.IsOn);
        Assert.Equal(SignalLevel.Green, power.Level);
        Assert.True(power.CanSwitchOff);

        power.AskSwitchOffCommand.Execute(null);
        Assert.True(power.ConfirmingOff);
        Assert.Equal(0, shelly.Switches);
        power.CancelCommand.Execute(null);
        Assert.False(power.ConfirmingOff);
        Assert.True(shelly.On);

        power.AskSwitchOffCommand.Execute(null);
        power.SwitchOffCommand.Execute(null);
        await power.SwitchOffCommand.WaitAsync();
        Assert.Equal(1, shelly.Switches);
        Assert.False(power.IsOn);
        Assert.True(power.CanSwitchOn);

        devices.Active = false;
        Assert.Equal("not connected", power.State);
        Assert.Null(power.IsOn);
    }

    /// <summary>An ONVIF camera with pan and tilt: capabilities, one profile with PTZ, a stream, and the moves it was sent, with their times.</summary>
    private sealed class FakeOnvif : HttpMessageHandler
    {
        public readonly List<(string Call, DateTime At)> Calls = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            const string Envelope = """<s:Envelope xmlns:s="http://www.w3.org/2003/05/soap-envelope" xmlns:tt="http://www.onvif.org/ver10/schema" xmlns:trt="http://www.onvif.org/ver10/media/wsdl"><s:Body>{0}</s:Body></s:Envelope>""";
            var answer = body.Contains("GetCapabilities") ? """<tt:Capabilities><tt:Media><tt:XAddr>http://192.0.2.51/onvif/media</tt:XAddr></tt:Media><tt:PTZ><tt:XAddr>http://192.0.2.51/onvif/ptz</tt:XAddr></tt:PTZ></tt:Capabilities>"""
                : body.Contains("GetProfiles") ? """<trt:GetProfilesResponse><trt:Profiles token="main"><tt:PTZConfiguration token="ptz" /></trt:Profiles></trt:GetProfilesResponse>"""
                : body.Contains("GetStreamUri") ? """<trt:GetStreamUriResponse><trt:MediaUri><tt:Uri>rtsp://192.0.2.51/main</tt:Uri></trt:MediaUri></trt:GetStreamUriResponse>"""
                : "";
            if (body.Contains("ContinuousMove"))
                Calls.Add(("move", DateTime.UtcNow));
            if (body.Contains("<Stop") || body.Contains(":Stop"))
                Calls.Add(("stop", DateTime.UtcNow));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(string.Format(Envelope, answer)) };
        }
    }

    [Fact]
    public async Task A_click_on_the_pad_moves_the_camera_long_enough_to_see_and_the_stop_follows_the_move()
    {
        var onvif = new FakeOnvif();
        var http = new HttpClient(onvif);
        var camera = new CameraDeviceViewModel("home",
            new SiteDevice(SiteDeviceRole.Camera, "Site camera", "Reolink", "192.0.2.51", null, Source.Manual, DeviceProtocol.Onvif),
            new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), new MemoryCredentialStore()));
        var shortest = CameraDeviceViewModel.ShortestMove;
        CameraDeviceViewModel.ShortestMove = TimeSpan.FromMilliseconds(300);
        try
        {
            camera.SetActiveForTests(true);
            for (var i = 0; i < 50 && !camera.CanMove; i++)
                await Task.Delay(20);
            Assert.True(camera.CanMove);

            // A click: the press and the release a few milliseconds apart.
            var move = camera.MoveAsync(-0.5, 0, 0);
            Assert.Equal("moving left", camera.Moving);
            var stop = camera.StopAsync();
            await Task.WhenAll(move, stop);

            Assert.Equal(new[] { "move", "stop" }, onvif.Calls.Select(c => c.Call));
            Assert.True(onvif.Calls[1].At - onvif.Calls[0].At >= TimeSpan.FromMilliseconds(280),
                $"the stop came {(onvif.Calls[1].At - onvif.Calls[0].At).TotalMilliseconds:0} ms after the move");
            Assert.Null(camera.Moving);
        }
        finally
        {
            CameraDeviceViewModel.ShortestMove = shortest;
            camera.SetActiveForTests(false);
        }
    }

    [Fact]
    public void The_chip_says_live_while_frames_arrive_and_no_answer_when_they_stop()
    {
        var camera = new CameraDeviceViewModel("home", new SiteDevice(SiteDeviceRole.Camera, "Site camera", "Reolink", "192.0.2.51", null, Source.Manual), null);

        camera.Playing(true);
        Assert.True(camera.IsLive);
        Assert.Equal("● live", camera.ChipText);       // #429: the chip alone says it; no second mark on the picture
        camera.Playing(false, "no new frames");
        Assert.False(camera.IsLive);
        Assert.Equal("no new frames", camera.State);
        Assert.Equal(DeviceLink.NoAnswer, camera.Chip.Link);
    }

    [Fact]
    [Trait("Requirement", "DEV-002")]
    public async Task Details_say_the_output_its_state_since_when_and_the_last_switch_from_asterly()
    {
        var shelly = new FakeShelly();
        var http = new HttpClient(shelly);
        var clock = new DateTime(2026, 11, 16, 21, 4, 0);
        var power = new PowerDeviceViewModel("home", new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual),
            new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http), new MemoryCredentialStore()))
        {
            Now = () => clock,
        };
        Assert.False(power.ShowDetails);
        power.ToggleDetailsCommand.Execute(null);
        Assert.True(power.ShowDetails);
        Assert.Equal("Output: relay 0 of the Shelly at 192.0.2.131", power.Details[0]);
        Assert.Equal("State: not connected", power.Details[1]);
        Assert.Equal("Not switched from Asterly since it started", power.Details[2]);

        power.SetActiveForTests(true);
        await Task.Delay(100);
        Assert.Equal("On since unknown", power.Details[1]);            // the first reading says the state, not when it began

        clock = new DateTime(2026, 11, 16, 22, 30, 0);
        power.AskSwitchOffCommand.Execute(null);
        power.SwitchOffCommand.Execute(null);
        await power.SwitchOffCommand.WaitAsync();
        Assert.Equal("Off since 22:30 (as Asterly has seen it)", power.Details[1]);
        Assert.Equal("Last switched from Asterly at 22:30", power.Details[2]);
        power.SetActiveForTests(false);
    }

    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task The_light_shows_on_the_power_tile_and_switches_off_without_a_second_step()
    {
        await using var broker = await Planner.Core.Tests.FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");
        broker.On = true;
        var http = new HttpClient(new FakeShelly());
        var devices = new SiteDevicesViewModel(new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http),
            new MemoryCredentialStore(), new Zigbee2MqttClient(TimeSpan.FromSeconds(15))));
        devices.Show("home", new[]
        {
            new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual),
            new SiteDevice(SiteDeviceRole.Light, "Pier LED", "IKEA LED", $"mqtt://127.0.0.1:{broker.Port}", null, Source.Manual),
        });
        var light = devices.Light!;
        Assert.Equal("Site light", light.Title);
        Assert.Equal("Site power", devices.Power!.Title);

        devices.Active = true;
        for (var i = 0; i < 300 && light.IsOn is null; i++)    // a loaded machine: up to 30 s for the first answer
            await Task.Delay(100);
        Assert.True(light.IsOn == true, $"the light says '{light.State}'");
        Assert.Equal("Output: IKEA LED, zigbee2mqtt/Pier LED on mqtt://127.0.0.1:" + broker.Port, light.Details[0]);

        light.AskSwitchOffCommand.Execute(null);                        // a light: no "Switch the pier off?" step
        Assert.False(light.ConfirmingOff);
        await light.SwitchOffCommand.WaitAsync();
        for (var i = 0; i < 300 && light.IsOn != false; i++)
            await Task.Delay(100);
        Assert.False(light.IsOn);
        Assert.False(broker.On);
        devices.Active = false;
    }

    private static readonly TimeSpan Quick = TimeSpan.FromMilliseconds(150);

    private static async Task Until(Func<bool> done, string what, Func<string> state)
    {
        for (var i = 0; i < 300 && !done(); i++)    // a loaded machine: up to 30 s
            await Task.Delay(100);
        Assert.True(done(), $"{what}: the light says '{state()}'");
    }

    /// <summary>The pier power (a fake Shelly) and a light behind it on an in-process broker, both asked every 150 ms.</summary>
    private static (PowerDeviceViewModel Power, PowerDeviceViewModel Light, FakeShelly Shelly) BehindPower(int port, bool poweredBy, TimeSpan? grace = null)
    {
        var shelly = new FakeShelly();
        var http = new HttpClient(shelly);
        var clients = new SiteDeviceClients(new ShellyClient(http), new PictureFeedClient(http, http), new OnvifClient(http),
            new MemoryCredentialStore(), new Zigbee2MqttClient(TimeSpan.FromSeconds(2)));   // each silent check takes this long; a loaded machine needs more than 0.5 s to connect
        var power = new PowerDeviceViewModel("home", new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual),
            clients) { CheckInterval = Quick };
        var device = new SiteDevice(SiteDeviceRole.Light, "Pier LED", "IKEA LED", $"mqtt://127.0.0.1:{port}", null, Source.Manual,
            PoweredBy: poweredBy ? SiteDeviceRole.Power : null);
        var light = new PowerDeviceViewModel("home", device, clients)
        {
            FedBy = poweredBy ? power : null, CheckInterval = Quick, WakeUpGrace = grace ?? PowerDeviceViewModel.DefaultWakeUpGrace,
        };
        return (power, light, shelly);
    }

    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task A_light_behind_the_pier_power_says_no_power_while_it_is_off_and_comes_back_by_itself()
    {
        await using var broker = await Planner.Core.Tests.FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");
        broker.Answers = false;                                        // no power, no answer
        var (power, light, shelly) = BehindPower(broker.Port, poweredBy: true);
        shelly.On = false;
        try
        {
            power.SetActiveForTests(true);
            await Until(() => power.IsOn == false, "the power reads off", () => power.State);
            light.SetActiveForTests(true);
            await Until(() => light.NoPower, "no power", () => light.State);

            Assert.Equal("Site power is off", light.State);
            Assert.Null(light.Level);                                  // neutral, not red
            Assert.Equal("○ no power", light.ChipText);
            Assert.False(light.Chip.IsProblem);
            Assert.Null(light.IsOn);
            Assert.Equal("off (no power)", light.SwitchWord);          // not "unknown" beside "no power"
            Assert.False(light.CanSwitchOn);
            Assert.EndsWith("asked again every 0 s", light.Details[1]);
            var asked = broker.Asked;
            await Until(() => broker.Asked >= asked + 2, "asked again", () => light.State);   // it keeps checking

            power.SwitchOnCommand.Execute(null);
            await power.SwitchOnCommand.WaitAsync();             // the fake Shelly only
            Assert.True(power.IsOn);
            await Until(() => light.State.Contains("waiting for the light", StringComparison.Ordinal), "waiting after power on", () => light.State);
            Assert.True(light.NoPower);                                // within the grace: still not a fault
            Assert.Equal("unknown", light.SwitchWord);                 // powered, not answered yet

            broker.On = true;
            broker.Answers = true;                                     // the light woke up and answers
            await Until(() => light.IsOn == true, "back on its own", () => light.State);
            Assert.False(light.NoPower);
            Assert.Equal(SignalLevel.Green, light.Level);
            Assert.Equal(DeviceLink.Answering, light.Chip.Link);

            power.AskSwitchOffCommand.Execute(null);
            power.SwitchOffCommand.Execute(null);                      // the second step: the fake Shelly only
            await power.SwitchOffCommand.WaitAsync();
            Assert.False(power.IsOn);
            Assert.True(light.NoPower);                                // at once, without waiting for the light's next check
            Assert.Equal("Site power is off", light.State);
            Assert.Equal("off (no power)", light.SwitchWord);
        }
        finally
        {
            light.SetActiveForTests(false);
            power.SetActiveForTests(false);
        }
    }

    [Theory]
    [Trait("Requirement", "DEV-001")]
    [InlineData(false, false)]   // not marked as behind the power: a silent light is a fault even with the power off
    [InlineData(true, true)]     // behind the power, the power on for long (past the grace): a silent light is a fault
    public async Task A_silent_light_is_a_red_failure_unless_the_power_it_hangs_on_is_off(bool poweredBy, bool powerOn)
    {
        await using var broker = await Planner.Core.Tests.FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");
        broker.Answers = false;
        var (power, light, shelly) = BehindPower(broker.Port, poweredBy, grace: TimeSpan.Zero);
        shelly.On = powerOn;
        try
        {
            power.SetActiveForTests(true);
            await Until(() => power.IsOn == powerOn, "the power reads", () => power.State);
            light.SetActiveForTests(true);
            await Until(() => light.Level == SignalLevel.Red, "red", () => light.State);

            Assert.False(light.NoPower);
            Assert.Contains("did not answer", light.State);
            Assert.Equal(DeviceLink.NoAnswer, light.Chip.Link);
        }
        finally
        {
            light.SetActiveForTests(false);
            power.SetActiveForTests(false);
        }
    }

    [Fact]
    public void The_Site_page_hangs_the_light_on_the_pier_power_only_when_the_Site_file_says_so()
    {
        var devices = new SiteDevicesViewModel(null);
        var power = new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual);
        var light = new SiteDevice(SiteDeviceRole.Light, "Pier LED", "IKEA LED", "mqtt://192.0.2.10", null, Source.Manual);

        devices.Show("home", new[] { power, light });
        Assert.Null(devices.Light!.FedBy);

        devices.Show("home", new[] { power, light with { PoweredBy = SiteDeviceRole.Power } });
        Assert.Same(devices.Power, devices.Light!.FedBy);
    }

    [Fact]
    public void The_camera_stream_comes_over_the_RTSP_connection_so_no_UDP_port_is_opened()
    {
        var camera = new CameraDeviceViewModel("home", new SiteDevice(SiteDeviceRole.Camera, "Site camera", "Reolink", "192.0.2.51", null, Source.Manual), null);
        Assert.Contains(":rtsp-tcp", camera.StreamOptions);
    }
}
