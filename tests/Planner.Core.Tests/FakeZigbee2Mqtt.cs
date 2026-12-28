using System.Net;
using System.Net.Sockets;
using MQTTnet;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace Planner.Core.Tests;

/// <summary>
/// An MQTT broker on a free local port with zigbee2mqtt's part played for one device (#233): a message on <c>&lt;topic&gt;/get</c> is
/// answered with the state on the topic, one on <c>&lt;topic&gt;/set</c> switches it first. Optionally asks for a login.
/// </summary>
public sealed class FakeZigbee2Mqtt : IAsyncDisposable
{
    private readonly MqttServer _server;
    private readonly string _topic;

    public bool On { get; set; }

    public int Switches { get; private set; }

    public int Asked { get; private set; }

    /// <summary>When false, the device never answers (the broker is up, the LED is not paired).</summary>
    public bool Answers { get; set; } = true;

    public int Port { get; }

    private FakeZigbee2Mqtt(MqttServer server, string topic, int port)
    {
        _server = server;
        _topic = topic;
        Port = port;
    }

    public static async Task<FakeZigbee2Mqtt> StartAsync(string topic, (string User, string Password)? login = null)
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var factory = new MqttFactory();
        var server = factory.CreateMqttServer(factory.CreateServerOptionsBuilder()
            .WithDefaultEndpoint().WithDefaultEndpointBoundIPAddress(IPAddress.Loopback).WithDefaultEndpointBoundIPV6Address(IPAddress.IPv6Loopback)
            .WithDefaultEndpointPort(port).Build());
        var fake = new FakeZigbee2Mqtt(server, topic, port);
        server.ValidatingConnectionAsync += e =>
        {
            if (login is { } l && (e.UserName != l.User || e.Password != l.Password))
                e.ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword;
            return Task.CompletedTask;
        };
        server.InterceptingPublishAsync += e =>
        {
            var topicOf = e.ApplicationMessage.Topic;
            if (topicOf != topic + "/get" && topicOf != topic + "/set")
                return Task.CompletedTask;

            fake.Asked++;
            if (topicOf.EndsWith("/set", StringComparison.Ordinal))
            {
                fake.Switches++;
                fake.On = e.ApplicationMessage.ConvertPayloadToString().Contains("\"ON\"", StringComparison.Ordinal);
            }

            if (fake.Answers)
                _ = Task.Run(() => fake.PublishStateAsync());
            return Task.CompletedTask;
        };
        await server.StartAsync();
        return fake;
    }

    /// <summary>Leaves the state on the broker as a retained message, as zigbee2mqtt does for a device set to retain (#429).</summary>
    public Task PublishRetainedAsync(bool on) =>
        _server.InjectApplicationMessage(new InjectedMqttApplicationMessage(
            new MqttApplicationMessageBuilder().WithTopic(_topic).WithPayload(on ? "{\"state\":\"ON\"}" : "{\"state\":\"OFF\"}").WithRetainFlag().Build())
        {
            SenderClientId = "zigbee2mqtt",
        });

    private Task PublishStateAsync() =>
        _server.InjectApplicationMessage(new InjectedMqttApplicationMessage(
            new MqttApplicationMessageBuilder().WithTopic(_topic).WithPayload(On ? "{\"state\":\"ON\",\"brightness\":254}" : "{\"state\":\"OFF\"}").Build())
        {
            SenderClientId = "zigbee2mqtt",
        });

    public async ValueTask DisposeAsync()
    {
        await _server.StopAsync();
        _server.Dispose();
    }
}
