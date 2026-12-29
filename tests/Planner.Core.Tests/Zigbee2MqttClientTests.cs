using Planner.Core;
using Planner.Engine;

namespace Planner.Core.Tests;

/// <summary>
/// The tests that talk to the in-process MQTT broker run alone, after the parallel tests of this assembly. Run in parallel with the
/// other ~400 tests, a loaded machine left the client's continuations queued on xUnit's shared test threads and the first connect
/// alone took 7 to 13 s, past the client's timeout, though it takes ~40 ms when nothing else runs.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MqttBrokerCollection
{
    public const string Name = "MQTT broker";
}

/// <summary>The pier light through zigbee2mqtt (#233), against an MQTT broker on this machine playing zigbee2mqtt.</summary>
[Collection(MqttBrokerCollection.Name)]
public sealed class Zigbee2MqttClientTests
{
    private static SiteDevice Light(int port, string? feed = null) =>
        new(SiteDeviceRole.Light, "Pier LED", "IKEA LED", $"mqtt://127.0.0.1:{port}", null, Source.Manual, Feed: feed);

    /// <summary>A listener on any other address makes Windows Firewall ask about every new testhost.exe (one per worktree and build).</summary>
    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task The_fake_broker_listens_on_loopback_only()
    {
        await using var broker = await FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");

        var listening = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners()
            .Where(e => e.Port == broker.Port).ToList();

        Assert.NotEmpty(listening);
        Assert.All(listening, e => Assert.True(System.Net.IPAddress.IsLoopback(e.Address), $"the fake broker listens on {e}"));
    }

    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task The_state_is_read_and_switched_on_the_devices_topic()
    {
        await using var broker = await FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");
        var client = new Zigbee2MqttClient(TimeSpan.FromSeconds(5));
        var light = Light(broker.Port);

        Assert.False(await client.GetAsync(light, null, CancellationToken.None));
        Assert.True(await client.SetAsync(light, null, true, CancellationToken.None));
        Assert.True(broker.On);
        Assert.Equal(1, broker.Switches);
        Assert.True(await client.GetAsync(light, null, CancellationToken.None));
    }

    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task A_feed_names_the_topic_and_a_login_is_sent()
    {
        await using var broker = await FakeZigbee2Mqtt.StartAsync("home/z2m/led", ("asterly", "secret"));
        var client = new Zigbee2MqttClient(TimeSpan.FromSeconds(5));
        var light = Light(broker.Port, feed: "home/z2m/led/");

        Assert.False(await client.GetAsync(light, new DeviceLogin("asterly", "secret"), CancellationToken.None));

        var refused = await Assert.ThrowsAsync<DeviceException>(() => client.GetAsync(light, new DeviceLogin("asterly", "wrong"), CancellationToken.None));
        Assert.Contains("refused the login", refused.Message);
    }

    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task A_device_that_does_not_answer_says_so_in_time()
    {
        await using var broker = await FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");
        broker.Answers = false;
        var client = new Zigbee2MqttClient(TimeSpan.FromSeconds(1));

        var silent = await Assert.ThrowsAsync<DeviceException>(() => client.GetAsync(Light(broker.Port), null, CancellationToken.None));
        Assert.Contains("did not answer", silent.Message);
    }

    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task A_retained_state_on_the_broker_is_not_taken_as_the_light_answering()
    {
        await using var broker = await FakeZigbee2Mqtt.StartAsync("zigbee2mqtt/Pier LED");
        await broker.PublishRetainedAsync(true);    // what the broker kept from before the pier power went off
        broker.Answers = false;
        var client = new Zigbee2MqttClient(TimeSpan.FromSeconds(1));

        var silent = await Assert.ThrowsAsync<DeviceException>(() => client.GetAsync(Light(broker.Port), null, CancellationToken.None));
        Assert.Contains("did not answer", silent.Message);
    }

    [Fact]
    [Trait("Requirement", "DEV-001")]
    public async Task A_broker_that_is_not_there_says_so()
    {
        int port;
        await using (var gone = await FakeZigbee2Mqtt.StartAsync("x"))
            port = gone.Port;

        await Assert.ThrowsAsync<DeviceException>(() => new Zigbee2MqttClient(TimeSpan.FromSeconds(2)).GetAsync(Light(port), null, CancellationToken.None));
    }

    [Theory]
    [Trait("Requirement", "DEV-001")]
    [InlineData("silent", "did not answer")]
    [InlineData("hangs up", "closed the connection without an answer")]
    [InlineData("refuses", "refused the connection")]
    public async Task Only_a_broker_that_said_no_is_reported_as_refusing(string broker, string expected)
    {
        using var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        var port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
        var asking = new Zigbee2MqttClient(TimeSpan.FromSeconds(broker == "silent" ? 1 : 15)).GetAsync(Light(port), null, CancellationToken.None);

        using var connection = await listener.AcceptTcpClientAsync();
        if (broker == "hangs up")
            connection.Close();
        else if (broker == "refuses")
        {
            Assert.True(await connection.GetStream().ReadAsync(new byte[256]) > 0);
            await connection.GetStream().WriteAsync(new byte[] { 0x20, 0x02, 0x00, 0x03 });   // MQTT CONNACK: server unavailable
        }

        var failed = await Assert.ThrowsAsync<DeviceException>(() => asking);
        Assert.Contains(expected, failed.Message);
    }

    [Theory]
    [Trait("Requirement", "DEV-001")]
    [InlineData("192.0.2.10", "192.0.2.10", 1883)]
    [InlineData("mqtt://broker.local:1884", "broker.local", 1884)]
    [InlineData("mqtt://broker.local", "broker.local", 1883)]
    public void The_broker_comes_from_the_address(string address, string host, int port)
    {
        var device = new SiteDevice(SiteDeviceRole.Light, "Pier LED", "LED", address, null, Source.Manual);

        Assert.Equal((host, port), Zigbee2MqttClient.Broker(device));
        Assert.Equal("zigbee2mqtt/Pier LED", Zigbee2MqttClient.Topic(device));
    }

    [Theory]
    [Trait("Requirement", "DEV-001")]
    [InlineData("{\"state\":\"ON\",\"brightness\":200}", true)]
    [InlineData("{\"state\":\"off\"}", false)]
    [InlineData("{\"brightness\":200}", null)]
    [InlineData("online", null)]
    public void The_state_is_read_from_the_message(string payload, bool? expected)
    {
        Assert.Equal(expected, Zigbee2MqttClient.StateOf(payload));
    }
}
