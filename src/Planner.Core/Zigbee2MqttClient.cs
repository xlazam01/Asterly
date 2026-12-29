using System.Text.Json;
using System.Text.Json.Nodes;
using MQTTnet;
using MQTTnet.Client;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// A Zigbee switch or light through zigbee2mqtt on an MQTT broker (#233): the pier LED. The device's address is the broker
/// (<c>mqtt://192.0.2.10:1883</c>, or a host name; port 1883 when none is given), its feed the device's topic (<c>zigbee2mqtt/Pier LED</c>;
/// without one, <c>zigbee2mqtt/</c> and the device's name). zigbee2mqtt publishes the device's state as JSON on that topic
/// (<c>{"state":"ON"}</c>), answers <c>&lt;topic&gt;/get</c> with it and switches on <c>&lt;topic&gt;/set</c>. Each call connects, asks and
/// disconnects, so nothing stays open while the Site page is not shown.
/// </summary>
public sealed class Zigbee2MqttClient(TimeSpan? timeout = null)
{
    public const int DefaultPort = 1883;
    public const string DefaultBaseTopic = "zigbee2mqtt";

    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(6);
    private readonly MqttFactory _factory = new();

    /// <summary>The broker's host and port from the device's address.</summary>
    public static (string Host, int Port) Broker(SiteDevice device)
    {
        var text = device.Address.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "mqtt://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
            throw new DeviceException($"'{device.Address}' is not a broker address.");
        return (uri.Host, uri.IsDefaultPort || uri.Port <= 0 ? DefaultPort : uri.Port);
    }

    /// <summary>The device's zigbee2mqtt topic: the feed when given, else the base topic and the device's name.</summary>
    public static string Topic(SiteDevice device) =>
        device.Feed is { Length: > 0 } feed ? feed.Trim().TrimEnd('/') : $"{DefaultBaseTopic}/{device.Name.Trim()}";

    /// <summary>Whether the device is on, as zigbee2mqtt reports it.</summary>
    public Task<bool> GetAsync(SiteDevice device, DeviceLogin? login, CancellationToken token) =>
        AskAsync(device, login, "get", "{\"state\":\"\"}", token);

    /// <summary>Switches the device and returns the state it reports afterwards.</summary>
    public Task<bool> SetAsync(SiteDevice device, DeviceLogin? login, bool on, CancellationToken token) =>
        AskAsync(device, login, "set", on ? "{\"state\":\"ON\"}" : "{\"state\":\"OFF\"}", token);

    private async Task<bool> AskAsync(SiteDevice device, DeviceLogin? login, string verb, string payload, CancellationToken token)
    {
        var (host, port) = Broker(device);
        var topic = Topic(device);
        using var client = _factory.CreateMqttClient();
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.ApplicationMessageReceivedAsync += e =>
        {
            // A retained state is what the broker kept from earlier, not an answer: a light without power must not look as if it answered (#429).
            if (e.ApplicationMessage.Topic == topic && !e.ApplicationMessage.Retain && StateOf(e.ApplicationMessage.ConvertPayloadToString()) is { } state)
                answer.TrySetResult(state);
            return Task.CompletedTask;
        };

        var options = new MqttClientOptionsBuilder()
            .WithTcpServer(host, port)
            .WithClientId("asterly-" + Guid.NewGuid().ToString("N")[..12])
            .WithTimeout(_timeout);
        if (login is not null)
            options = options.WithCredentials(login.User, login.Password);

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(_timeout);
        try
        {
            var connected = await client.ConnectAsync(options.Build(), limit.Token);
            if (connected.ResultCode != MqttClientConnectResultCode.Success)
                throw new DeviceException(connected.ResultCode is MqttClientConnectResultCode.BadUserNameOrPassword or MqttClientConnectResultCode.NotAuthorized
                    ? $"The broker {host} refused the login."
                    : $"The broker {host} refused the connection ({connected.ResultCode}).");
            await client.SubscribeAsync(_factory.CreateSubscribeOptionsBuilder().WithTopicFilter(topic).Build(), limit.Token);
            await client.PublishAsync(new MqttApplicationMessageBuilder().WithTopic($"{topic}/{verb}").WithPayload(payload).Build(), limit.Token);
            using (limit.Token.Register(() => answer.TrySetCanceled()))
                return await answer.Task;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new DeviceException($"{topic} did not answer on {host} within {_timeout.TotalSeconds:0} s.");
        }
        catch (MQTTnet.Adapter.MqttConnectingFailedException ex) when (ex.Result is null)
        {
            // The broker took the connection but sent no reply: too slow, or it hung up. That is not a refusal.
            throw new DeviceException(limit.IsCancellationRequested
                ? $"The broker {host}:{port} did not answer within {_timeout.TotalSeconds:0} s."
                : $"The broker {host}:{port} closed the connection without an answer.", ex);
        }
        catch (MQTTnet.Adapter.MqttConnectingFailedException ex)
        {
            throw new DeviceException(ex.ResultCode is MqttClientConnectResultCode.BadUserNameOrPassword or MqttClientConnectResultCode.NotAuthorized
                ? $"The broker {host} refused the login." : $"The broker {host} refused the connection.", ex);
        }
        catch (MQTTnet.Exceptions.MqttCommunicationException ex)
        {
            throw new DeviceException($"The broker {host}:{port} did not answer.", ex);
        }
        finally
        {
            if (client.IsConnected)
            {
                try
                {
                    await client.DisconnectAsync();
                }
                catch (MQTTnet.Exceptions.MqttCommunicationException)
                {
                }
            }
        }
    }

    /// <summary>The state in a zigbee2mqtt message: true for "ON", false for "OFF", null for a message without one.</summary>
    public static bool? StateOf(string payload)
    {
        try
        {
            return JsonNode.Parse(payload)?["state"]?.GetValue<string>()?.ToUpperInvariant() switch
            {
                "ON" => true,
                "OFF" => false,
                _ => null,
            };
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return null;
        }
    }
}
