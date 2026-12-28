using System.Net.Sockets;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// How the startup screen reads the active Site's devices (#448). Every read only reads: a switch or light is asked for its state and
/// never switched, a picture is fetched, and a camera gets one TCP connect to its RTSP or ONVIF port, closed at once, so no stream is
/// started (a stream at start is what #438 suspected behind the Windows Firewall prompt).
/// </summary>
public sealed class StartupDeviceReads
{
    /// <summary>A Shelly or zigbee2mqtt switch's state (on or off).</summary>
    public required Func<SiteDevice, DeviceLogin?, CancellationToken, Task<bool>> Switch { get; init; }

    /// <summary>One picture of an all-sky camera or a picture feed.</summary>
    public required Func<SiteDevice, DeviceLogin?, CancellationToken, Task> Picture { get; init; }

    /// <summary>A connect to the camera's port and nothing more.</summary>
    public Func<SiteDevice, CancellationToken, Task> Camera { get; init; } = ConnectAsync;

    public required ICredentialStore Credentials { get; init; }

    /// <summary>The reads the app uses: the same clients as the Site page, with their own short timeout.</summary>
    public static StartupDeviceReads ForNetwork(ICredentialStore credentials, TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        var shelly = new ShellyClient(http);
        var pictures = new PictureFeedClient(http, PictureFeedClient.Trusting(timeout));
        var zigbee = new Zigbee2MqttClient(timeout);
        return new StartupDeviceReads
        {
            Switch = (device, login, token) => device.ProtocolOrDefault == DeviceProtocol.Zigbee2Mqtt
                ? zigbee.GetAsync(device, login, token)
                : shelly.GetAsync(device, login, token),
            Picture = (device, login, token) => pictures.GetAsync(device, login, token),
            Credentials = credentials,
        };
    }

    /// <summary>The host and port a camera is reached on: the ONVIF device service (port 80 by default), else the RTSP stream's (554).</summary>
    public static (string Host, int Port) CameraEndpoint(SiteDevice device)
    {
        if (device.ProtocolOrDefault == DeviceProtocol.Onvif)
        {
            var root = DeviceAddress.Base(device.Address);
            return (root.Host, root.Port);
        }

        var rtsp = DeviceAddress.Rtsp(device);
        return (rtsp.Host, rtsp.Port > 0 ? rtsp.Port : 554);
    }

    /// <summary>Opens a TCP connection to the camera and closes it; nothing is sent, so no stream starts.</summary>
    public static async Task ConnectAsync(SiteDevice device, CancellationToken token)
    {
        var (host, port) = CameraEndpoint(device);
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, port, token);
        }
        catch (SocketException ex)
        {
            throw new DeviceException($"{host}:{port} did not answer ({ex.SocketErrorCode}).", ex);
        }
    }
}

/// <summary>
/// The Site device lines of the startup screen (#448), one per device place the active Site has: answering, no answer, no power (a
/// light behind pier power that is off, #429), or not configured. Optional: a device that does not answer never stops the start.
/// </summary>
public static class StartupDevices
{
    public const string NoneName = "Site devices";

    /// <summary>The order of the lines: the power first, as the light's line depends on it.</summary>
    public static readonly SiteDeviceRole[] Order = { SiteDeviceRole.Power, SiteDeviceRole.Light, SiteDeviceRole.Camera, SiteDeviceRole.AllSky };

    public static string NameOf(SiteDeviceRole role) => role switch
    {
        SiteDeviceRole.Power => "Site power",
        SiteDeviceRole.Light => "Site light",
        SiteDeviceRole.Camera => "Site camera",
        _ => "All-sky camera",
    };

    /// <summary>The one line for a Site that has no devices.</summary>
    public static StartupLine NotConfigured(string site) =>
        new(NoneName, false, StartupState.Off, $"None configured for {site}; added in Settings, Sites.", Chip: DeviceChip.Unchecked, Said: "not configured");

    public static StartupLine Answered(SiteDevice device, string detail) =>
        new(NameOf(device.Role), false, StartupState.Ready, $"{device.Name}: {detail}", Chip: new DeviceChip(DeviceLink.Answering), Said: "answering");

    public static StartupLine NoAnswer(SiteDevice device, string reason) =>
        new(NameOf(device.Role), false, StartupState.Missing, $"{device.Name}: {reason}", Chip: new DeviceChip(DeviceLink.NoAnswer), Said: "no answer");

    /// <summary>#429: the light hangs on the pier power, which is off, so its silence is expected: hollow, not a problem.</summary>
    public static StartupLine NoPower(SiteDevice device) =>
        new(NameOf(device.Role), false, StartupState.Off, $"{device.Name}: the Site power is off.", Chip: new DeviceChip(DeviceLink.NotChecked, null, "no power"), Said: "no power");

    /// <summary>No call without the password: a wrong login counts toward a device's lockout.</summary>
    public static StartupLine CannotCall(SiteDevice device, string problem) =>
        new(NameOf(device.Role), false, StartupState.Failed, $"{device.Name}: {problem}; not asked.", StartupFix.Settings, Chip: new DeviceChip(DeviceLink.NoAnswer), Said: problem);

    /// <summary>
    /// Starts every device read of the Site at once, each with its own <paramref name="cap"/>. The tasks never throw: a read that fails or
    /// takes longer than the cap gives its "no answer" line. A Site without devices gives the one "not configured" line.
    /// </summary>
    public static IReadOnlyList<Task<StartupLine>> Start(Site site, StartupDeviceReads reads, TimeSpan cap, CancellationToken cancellationToken = default)
    {
        var devices = (site.Devices ?? Array.Empty<SiteDevice>())
            .GroupBy(d => d.Role).Select(g => g.First())
            .OrderBy(d => Array.IndexOf(Order, d.Role)).ToList();
        if (devices.Count == 0)
            return new[] { Task.FromResult(NotConfigured(site.Name)) };

        Task<bool?> powerOn = Task.FromResult<bool?>(null);
        var lines = new List<Task<StartupLine>>();
        foreach (var device in devices)
        {
            if (device.Role == SiteDeviceRole.Power)
            {
                var read = ReadAsync(site.Name, device, reads, cap, null, cancellationToken);
                powerOn = OnOf(read);
                lines.Add(read.ContinueWith(t => t.Result.Line, TaskScheduler.Default));
            }
            else
            {
                var behindPower = device.PoweredBy == SiteDeviceRole.Power ? powerOn : null;
                lines.Add(ReadAsync(site.Name, device, reads, cap, behindPower, cancellationToken).ContinueWith(t => t.Result.Line, TaskScheduler.Default));
            }
        }

        return lines;
    }

    private static async Task<bool?> OnOf(Task<(StartupLine Line, bool? On)> read) => (await read).On;

    private static async Task<(StartupLine Line, bool? On)> ReadAsync(string site, SiteDevice device, StartupDeviceReads reads, TimeSpan cap,
        Task<bool?>? powerOn, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(cap);
        // #429: once the power the device hangs on answers "off", its silence is expected: it is not waited for to its cap.
        var powerOff = powerOn is null ? null : PowerOffAsync(powerOn);
        try
        {
            var login = await DeviceLogin.ReadAsync(reads.Credentials, site, device, limit.Token);
            if (!login.CanCall)
                return (CannotCall(device, login.Problem!), null);

            switch (device.ProtocolOrDefault)
            {
                case DeviceProtocol.Shelly or DeviceProtocol.Zigbee2Mqtt:
                    var on = await WithinAsync(reads.Switch(device, login.Login, limit.Token), limit.Token, powerOff);
                    return (Answered(device, on ? "on" : "off"), on);
                case DeviceProtocol.Image:
                    await WithinAsync(reads.Picture(device, login.Login, limit.Token), limit.Token, powerOff);
                    return (Answered(device, "picture received"), null);
                default:
                    await WithinAsync(reads.Camera(device, limit.Token), limit.Token, powerOff);
                    return (Answered(device, "port open; the stream starts on the Site page"), null);
            }
        }
        catch (Exception ex)
        {
            if (ex is PowerOffException || (powerOn is not null && await powerOn == false))
                return (NoPower(device), null);
            var reason = ex is OperationCanceledException ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"no answer within {cap.TotalSeconds:0.#} s") : ex is DeviceException ? ex.Message : "did not answer";
            return (NoAnswer(device, reason), null);
        }
    }

    /// <summary>Completes only when the power answered "off"; otherwise never.</summary>
    private static async Task PowerOffAsync(Task<bool?> powerOn)
    {
        if (await powerOn != false)
            await new TaskCompletionSource().Task;
    }

    private sealed class PowerOffException : Exception;

    /// <summary>A read that ignores its token still ends at the cap: the screen never waits on it longer.</summary>
    private static async Task<T> WithinAsync<T>(Task<T> task, CancellationToken token, Task? powerOff)
    {
        await WithinAsync((Task)task, token, powerOff);
        return await task;
    }

    private static async Task WithinAsync(Task task, CancellationToken token, Task? powerOff)
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using (token.Register(() => cancelled.TrySetResult()))
        {
            var first = await Task.WhenAny(new[] { task, cancelled.Task, powerOff ?? cancelled.Task });
            if (first != task)
            {
                _ = task.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                if (first == powerOff)
                    throw new PowerOffException();
                throw new OperationCanceledException(token);
            }
        }

        await task;
    }
}

/// <summary>
/// The startup screen's pace (#448): it stays at least <see cref="Minimum"/>, so the lines can be read, and never waits on a device longer
/// than <see cref="DeviceCap"/> from the start of the device reads. The time is used for the real checks; there is no fake progress.
/// </summary>
public sealed record StartupPace(TimeSpan Minimum, TimeSpan DeviceCap)
{
    /// <summary>3 s to read the lines; 6 s for a device, as the station and the zigbee2mqtt read.</summary>
    public static readonly StartupPace Default = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6));

    /// <summary>How much longer the screen stays after the required checks passed, <paramref name="elapsed"/> since it started.</summary>
    public TimeSpan Hold(TimeSpan elapsed) => elapsed >= Minimum ? TimeSpan.Zero : Minimum - elapsed;

    /// <summary>How much longer the devices are waited for, <paramref name="sinceDevices"/> since their reads started.</summary>
    public TimeSpan DeviceWait(TimeSpan sinceDevices) => sinceDevices >= DeviceCap ? TimeSpan.Zero : DeviceCap - sinceDevices;
}
