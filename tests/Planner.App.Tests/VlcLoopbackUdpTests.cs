using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using LibVLCSharp.Shared;
using Planner.App.Controls;
using Xunit;

namespace Planner.App.Tests;

/// <summary>
/// The site camera's player opens no UDP port on the network (#438): one there brings up a Windows Firewall prompt for each new copy of the
/// app. The real LibVLC plays from a fake camera on 127.0.0.1 that answers SETUP late, because VLC closes these ports once TCP is agreed.
/// </summary>
public class VlcLoopbackUdpTests
{
    [Theory]
    [InlineData("0200C0DE00000000", "0200C0DE7F000001")]
    [InlineData("0200C0DEC0000233", null)]
    [InlineData("1700C0DE000000000000000000000000000000000000000000000000", "1700C0DE000000000000000000000000000000000000000100000000")]
    [InlineData("1700C0DE00000000FE80000000000000000000000000000100000000", null)]
    [InlineData("0200", null)]
    public void Only_a_port_on_every_address_moves_to_loopback(string asked, string? opened)
    {
        Assert.Equal(opened, VlcLoopbackUdp.Loopback(Convert.FromHexString(asked)) is { } changed ? Convert.ToHexString(changed) : null);
    }

    [Fact]
    public async Task The_camera_stream_opens_its_UDP_ports_on_loopback_only()
    {
        // Loopback seen proves the ports were there to be found; anything else would reach the Firewall.
        if (OperatingSystem.IsWindows())
            Assert.Equal(new[] { IPAddress.Loopback }, await Task.Run(() => UdpAddressesWhilePlayingAsync(describes: true)));
    }

    [Fact]
    public async Task A_camera_that_refuses_the_stream_ends_with_an_error_and_no_UDP_port()
    {
        // Another VLC module would try the address next, open UDP ports on every address and hang; the app leaves it out.
        if (OperatingSystem.IsWindows())
            Assert.Empty(await Task.Run(() => UdpAddressesWhilePlayingAsync(describes: false)));
    }

    /// <summary>Plays until the camera answered SETUP, or refused the stream and VLC said so; returns where this process had UDP ports.</summary>
    private static async Task<IEnumerable<IPAddress>> UdpAddressesWhilePlayingAsync(bool describes)
    {
        var vlc = CameraLiveView.Vlc();
        Assert.NotNull(vlc);

        using var camera = new FakeCamera(describes);
        var seen = new ConcurrentDictionary<IPAddress, bool>();
        using var player = new MediaPlayer(vlc);
        using var media = new Media(vlc, new Uri($"rtsp://127.0.0.1:{camera.Port}/main"), ":rtsp-tcp");
        var refused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.EncounteredError += (_, _) => refused.TrySetResult();
        var end = describes ? camera.SetupAnswered : refused.Task;
        player.Play(media);

        var until = DateTime.UtcNow.AddSeconds(20);
        while (DateTime.UtcNow < until && !end.IsCompleted)
        {
            foreach (var address in OwnUdpAddresses())
                seen[address] = true;
            await Task.Delay(10);
        }

        Assert.True(end.IsCompleted, describes ? "VLC never asked the camera for a transport." : "VLC did not say that the stream was refused.");
        await Task.Run(player.Stop).WaitAsync(TimeSpan.FromSeconds(10));
        return seen.Keys;
    }

    /// <summary>The local addresses of this process's IPv4 UDP ports.</summary>
    private static IEnumerable<IPAddress> OwnUdpAddresses()
    {
        var size = 1 << 20;
        var table = Marshal.AllocHGlobal(size);
        try
        {
            Assert.Equal(0u, GetExtendedUdpTable(table, ref size, false, 2, 1, 0)); // AF_INET, UDP_TABLE_OWNER_PID
            var rows = Marshal.ReadInt32(table);
            return Enumerable.Range(0, rows).Select(i => 4 + i * 12)
                .Where(row => Marshal.ReadInt32(table, row + 8) == Environment.ProcessId)
                .Select(row => new IPAddress((uint)Marshal.ReadInt32(table, row))).ToList();
        }
        finally
        {
            Marshal.FreeHGlobal(table);
        }
    }

    [DllImport("iphlpapi.dll")]
    private static extern uint GetExtendedUdpTable(nint table, ref int size, bool sorted, int family, int kind, uint reserved);

    /// <summary>Answers RTSP on 127.0.0.1 as far as the first SETUP, which waits half a second.</summary>
    private sealed class FakeCamera : IDisposable
    {
        private const string Sdp = "v=0\r\no=- 1 1 IN IP4 127.0.0.1\r\ns=x\r\nc=IN IP4 0.0.0.0\r\nt=0 0\r\nm=video 0 RTP/AVP 96\r\na=rtpmap:96 H264/90000\r\na=control:track1\r\n";
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly TaskCompletionSource _setup = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly bool _describes;

        public FakeCamera(bool describes)
        {
            _describes = describes;
            _listener.Start();
            // On the thread pool: xUnit's own few threads can all be held by other tests, and VLC would wait for an answer.
            _ = Task.Run(AcceptAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public Task SetupAnswered => _setup.Task;

        public void Dispose() => _listener.Stop();

        private async Task AcceptAsync()
        {
            try
            {
                while (true)
                    _ = AnswerAsync(await _listener.AcceptTcpClientAsync());
            }
            catch (Exception ex) when (ex is SocketException or ObjectDisposedException)
            {
            }
        }

        private async Task AnswerAsync(TcpClient client)
        {
            try
            {
                using var _ = client;
                using var reader = new StreamReader(client.GetStream(), Encoding.ASCII);
                while (await reader.ReadLineAsync() is { } request)
                {
                    var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    while (await reader.ReadLineAsync() is { Length: > 0 } line)
                        headers[line.Split(':')[0]] = line[(line.IndexOf(':') + 1)..].Trim();
                    var setup = request.StartsWith("SETUP", StringComparison.Ordinal);
                    if (setup)
                        await Task.Delay(500);
                    var describe = request.StartsWith("DESCRIBE", StringComparison.Ordinal);
                    var answer = $"RTSP/1.0 {(describe && !_describes ? "404 Not Found" : "200 OK")}\r\nCSeq: {headers.GetValueOrDefault("CSeq")}\r\n"
                        + (setup ? $"Transport: {headers.GetValueOrDefault("Transport")}\r\nSession: 1\r\n" : "")
                        + (describe && _describes ? $"Content-Type: application/sdp\r\nContent-Length: {Sdp.Length}\r\n\r\n{Sdp}" : "\r\n");
                    await client.GetStream().WriteAsync(Encoding.ASCII.GetBytes(answer));
                    if (setup)
                        _setup.TrySetResult();
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or ObjectDisposedException)
            {
            }
        }
    }
}
