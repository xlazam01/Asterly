using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Planner.Core.Tests;

/// <summary>
/// A tiny HTTP/1.1 server standing in for GitHub's release API and its asset downloads (#447). It listens on loopback only, on
/// 127.0.0.1 or ::1, so no firewall prompt and no real GitHub call. Each path answers with a fixed status and body; every request's
/// path and headers are kept for the test to look at.
/// </summary>
public sealed class FakeReleaseServer : IDisposable
{
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, (int Status, byte[] Body, string Type)> _routes = new();

    public FakeReleaseServer(bool ipv6 = false)
    {
        _listener = new TcpListener(ipv6 ? IPAddress.IPv6Loopback : IPAddress.Loopback, 0);
        _listener.Start();
        var port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        BaseUri = new Uri(ipv6 ? $"http://[::1]:{port}/" : $"http://127.0.0.1:{port}/");
        _ = Task.Run(AcceptAsync);
    }

    public Uri BaseUri { get; }

    public ConcurrentQueue<(string Path, IReadOnlyDictionary<string, string> Headers)> Requests { get; } = new();

    public void Answer(string path, int status, string body, string type = "application/json") =>
        _routes[path] = (status, Encoding.UTF8.GetBytes(body), type);

    public void Answer(string path, byte[] body) => _routes[path] = (200, body, "application/octet-stream");

    public Uri Url(string path) => new(BaseUri, path.TrimStart('/'));

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }

            _ = Task.Run(() => ServeAsync(client));
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var head = new StringBuilder();
                var one = new byte[1];
                while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal) && await stream.ReadAsync(one) == 1)
                    head.Append((char)one[0]);
                var lines = head.ToString().Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
                if (lines.Length == 0)
                    return;
                var target = lines[0].Split(' ')[1];
                var path = target.Split('?')[0];
                var headers = lines.Skip(1).Select(l => l.Split(':', 2)).Where(p => p.Length == 2)
                    .ToDictionary(p => p[0].Trim(), p => p[1].Trim(), StringComparer.OrdinalIgnoreCase);
                Requests.Enqueue((target, headers));
                var (status, body, type) = _routes.TryGetValue(path, out var route) ? route : (404, Encoding.UTF8.GetBytes("{}"), "application/json");
                var answer = Encoding.ASCII.GetBytes(
                    $"HTTP/1.1 {status} X\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n");
                await stream.WriteAsync(answer);
                await stream.WriteAsync(body);
                await stream.FlushAsync();
            }
            catch (IOException)
            {
            }
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
    }
}
