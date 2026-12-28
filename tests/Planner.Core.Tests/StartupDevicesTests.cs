using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>
/// #448: the startup screen's Site device lines and its pace, against fakes on loopback only (no real network). They run alone, with the
/// broker tests: in parallel with the rest of the assembly a loopback connect's continuation waited past the 5 s cap.
/// </summary>
[Collection(MqttBrokerCollection.Name)]
public sealed class StartupDevicesTests
{
    /// <summary>Generous for a read that answers: a loaded CI machine can take seconds for a loopback connect.</summary>
    private static readonly TimeSpan Cap = TimeSpan.FromSeconds(5);

    private static Site SiteWith(params SiteDevice[] devices) =>
        new("home", 50.08, 14.44, 250, "Europe/Prague", Devices: devices);

    private static SiteDevice Power(string address = "127.0.0.1:9") =>
        new(SiteDeviceRole.Power, "Pier switch", "Shelly 1 Gen3", address, null, Source.Manual);

    private static SiteDevice Light(SiteDeviceRole? poweredBy = null) =>
        new(SiteDeviceRole.Light, "Pier LED", "IKEA LED", "mqtt://127.0.0.1:9", null, Source.Manual, PoweredBy: poweredBy);

    private static SiteDevice Camera(int port) =>
        new(SiteDeviceRole.Camera, "Pier cam", "Reolink", "127.0.0.1", null, Source.Manual, Feed: $"rtsp://127.0.0.1:{port}/h264Preview_01_main");

    private static SiteDevice AllSky() =>
        new(SiteDeviceRole.AllSky, "All-sky", "indi-allsky", "127.0.0.1", null, Source.Manual, Feed: "http://127.0.0.1:9/latest.jpg");

    private sealed class Reads
    {
        public int Switches, Pictures;
        public Func<SiteDevice, bool> SwitchState = _ => true;
        public Func<SiteDevice, Task>? Hang;
        public HashSet<SiteDeviceRole> Silent = new();
        public ICredentialStore Store = new MemoryCredentialStore();

        public StartupDeviceReads Build() => new()
        {
            Switch = async (device, _, token) =>
            {
                Interlocked.Increment(ref Switches);
                if (Hang is { } hang)
                    await hang(device);
                if (Silent.Contains(device.Role))
                    throw new DeviceException($"{device.Address} did not answer.");
                return SwitchState(device);
            },
            Picture = (device, _, _) =>
            {
                Interlocked.Increment(ref Pictures);
                return Silent.Contains(device.Role) ? Task.FromException(new DeviceException("no picture")) : Task.CompletedTask;
            },
            Credentials = Store,
        };
    }

    private static async Task<IReadOnlyList<StartupLine>> RunAsync(Site site, StartupDeviceReads reads, TimeSpan? cap = null) =>
        await Task.WhenAll(StartupDevices.Start(site, reads, cap ?? Cap));

    [Fact]
    public async Task A_Site_without_devices_gives_one_not_configured_line_that_never_stops_the_start()
    {
        var line = Assert.Single(await RunAsync(SiteWith(), new Reads().Build()));

        Assert.Equal("Site devices", line.Name);
        Assert.Equal(StartupState.Off, line.State);
        Assert.Null(line.Level);
        Assert.Equal("not configured", line.Word);
        Assert.Equal("○", line.Chip!.Glyph);
        Assert.False(line.Blocks);
    }

    [Fact]
    public async Task Each_device_place_gets_its_line_with_the_device_chip_in_order_power_light_camera_all_sky()
    {
        using var camera = new TcpListener(IPAddress.Loopback, 0);
        camera.Start();
        var port = ((IPEndPoint)camera.LocalEndpoint).Port;
        var reads = new Reads { SwitchState = d => d.Role == SiteDeviceRole.Power };

        var lines = await RunAsync(SiteWith(AllSky(), Camera(port), Light(), Power()), reads.Build());

        Assert.Equal(new[] { "Site power", "Site light", "Site camera", "All-sky camera" }, lines.Select(l => l.Name));
        Assert.All(lines, l => Assert.Equal(StartupState.Ready, l.State));
        Assert.All(lines, l => Assert.Equal("answering", l.Word));
        Assert.All(lines, l => Assert.Equal("●", l.Chip!.Glyph));
        Assert.All(lines, l => Assert.Equal(SignalLevel.Green, l.Level));
        Assert.Equal("Pier switch: on", lines[0].Detail);
        Assert.Equal("Pier LED: off", lines[1].Detail);
        Assert.Equal(2, reads.Switches);
        Assert.Equal(1, reads.Pictures);
    }

    /// <summary>#438: the camera check opens a connection and sends nothing, so no RTSP stream is ever started at start.</summary>
    [Fact]
    public async Task The_camera_check_only_connects_and_sends_nothing()
    {
        using var camera = new TcpListener(IPAddress.Loopback, 0);
        camera.Start();
        var port = ((IPEndPoint)camera.LocalEndpoint).Port;
        var accepted = camera.AcceptTcpClientAsync();

        var line = Assert.Single(await RunAsync(SiteWith(Camera(port)), new Reads().Build()));

        Assert.True(line.Word == "answering", line.Detail);
        using var client = await accepted.WaitAsync(TimeSpan.FromSeconds(5));
        var buffer = new byte[64];
        using var read = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Assert.Equal(0, await client.GetStream().ReadAsync(buffer, read.Token));
    }

    [Fact]
    public async Task A_camera_port_that_is_closed_is_no_answer()
    {
        var free = new TcpListener(IPAddress.Loopback, 0);
        free.Start();
        var port = ((IPEndPoint)free.LocalEndpoint).Port;
        free.Stop();

        var line = Assert.Single(await RunAsync(SiteWith(Camera(port)), new Reads().Build()));

        Assert.Equal("no answer", line.Word);
        Assert.Equal("✕", line.Chip!.Glyph);
        Assert.Equal(SignalLevel.Yellow, line.Level);
        Assert.False(line.Blocks);
    }

    [Fact]
    public async Task A_device_that_never_answers_ends_at_the_cap_even_when_it_ignores_the_cancel()
    {
        var reads = new Reads { Hang = _ => new TaskCompletionSource().Task };
        var clock = Stopwatch.StartNew();

        var line = Assert.Single(await RunAsync(SiteWith(Power()), reads.Build(), TimeSpan.FromMilliseconds(300)));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(3), $"took {clock.Elapsed}");
        Assert.Equal(StartupState.Missing, line.State);
        Assert.Equal("Pier switch: no answer within 0.3 s", line.Detail);
        Assert.False(line.Blocks);
    }

    /// <summary>#429: a light behind the pier power that is off is expected to be silent: "no power", hollow, not a failure.</summary>
    [Fact]
    public async Task A_light_behind_power_that_is_off_says_no_power()
    {
        var reads = new Reads { SwitchState = _ => false, Silent = { SiteDeviceRole.Light } };

        var lines = await RunAsync(SiteWith(Power(), Light(SiteDeviceRole.Power)), reads.Build());

        Assert.Equal("Pier switch: off", lines[0].Detail);
        Assert.Equal("no power", lines[1].Word);
        Assert.Equal(StartupState.Off, lines[1].State);
        Assert.Null(lines[1].Level);

        // The power's "off" ends the light's wait at once, without its cap.
        var hanging = new Reads { SwitchState = _ => false, Hang = d => d.Role == SiteDeviceRole.Light ? new TaskCompletionSource().Task : Task.CompletedTask };
        var clock = Stopwatch.StartNew();
        var quick = await RunAsync(SiteWith(Power(), Light(SiteDeviceRole.Power)), hanging.Build(), TimeSpan.FromSeconds(20));
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5), $"took {clock.Elapsed}");
        Assert.Equal("no power", quick[1].Word);

        // A light on its own power that is silent is no answer.
        var alone = await RunAsync(SiteWith(Power(), Light()), reads.Build());
        Assert.Equal("no answer", alone[1].Word);
    }

    [Fact]
    public async Task A_device_whose_password_is_missing_is_not_called()
    {
        var reads = new Reads();
        var power = Power() with { User = "admin" };

        var line = Assert.Single(await RunAsync(SiteWith(power), reads.Build()));

        Assert.Equal(0, reads.Switches);
        Assert.Equal("password missing", line.Word);
        Assert.Equal(StartupState.Failed, line.State);
        Assert.False(line.Blocks);
    }

    [Fact]
    public void The_camera_is_reached_on_its_RTSP_or_ONVIF_port()
    {
        var reolink = new SiteDevice(SiteDeviceRole.Camera, "cam", "Reolink E1", "192.0.2.50", null, Source.Manual);
        Assert.Equal(("192.0.2.50", 554), StartupDeviceReads.CameraEndpoint(reolink));
        Assert.Equal(("192.0.2.50", 554), StartupDeviceReads.CameraEndpoint(reolink with { Kind = "other" }));
        Assert.Equal(("192.0.2.50", 8554), StartupDeviceReads.CameraEndpoint(reolink with { Feed = "rtsp://192.0.2.50:8554/live" }));
        Assert.Equal(("192.0.2.50", 80), StartupDeviceReads.CameraEndpoint(reolink with { Protocol = DeviceProtocol.Onvif }));
        Assert.Equal(("192.0.2.50", 8000), StartupDeviceReads.CameraEndpoint(reolink with { Protocol = DeviceProtocol.Onvif, Address = "http://192.0.2.50:8000/" }));
    }

    [Fact]
    public void The_pace_holds_the_screen_to_the_minimum_and_the_devices_to_their_cap()
    {
        var pace = StartupPace.Default;

        Assert.Equal(TimeSpan.FromSeconds(3), pace.Minimum);
        Assert.Equal(TimeSpan.FromSeconds(6), pace.DeviceCap);
        Assert.Equal(TimeSpan.FromSeconds(2.2), pace.Hold(TimeSpan.FromSeconds(0.8)));
        Assert.Equal(TimeSpan.Zero, pace.Hold(TimeSpan.FromSeconds(4)));
        Assert.Equal(TimeSpan.FromSeconds(5), pace.DeviceWait(TimeSpan.FromSeconds(1)));
        Assert.Equal(TimeSpan.Zero, pace.DeviceWait(TimeSpan.FromSeconds(7)));
    }
}

/// <summary>#448: the startup read of the light against the loopback broker, alone as the other broker tests run.</summary>
[Collection(MqttBrokerCollection.Name)]
public sealed class StartupDevicesBrokerTests
{
    /// <summary>The real reads against zigbee2mqtt on a loopback broker: the light is asked for its state, never switched.</summary>
    [Fact]
    public async Task The_network_reads_ask_the_lights_state_and_never_switch_it()
    {
        await using var broker = await FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");
        broker.On = true;
        var light = new SiteDevice(SiteDeviceRole.Light, "Pier LED", "IKEA LED", $"mqtt://127.0.0.1:{broker.Port}", null, Source.Manual);
        var site = new Site("home", 50.08, 14.44, 250, "Europe/Prague", Devices: new[] { light });
        var reads = StartupDeviceReads.ForNetwork(new MemoryCredentialStore(), TimeSpan.FromSeconds(5));

        var line = Assert.Single(await Task.WhenAll(StartupDevices.Start(site, reads, TimeSpan.FromSeconds(5))));

        Assert.Equal("answering", line.Word);
        Assert.Equal("Pier LED: on", line.Detail);
        Assert.Equal(0, broker.Switches);
        Assert.True(broker.On);
    }
}
