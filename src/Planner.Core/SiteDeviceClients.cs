using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Planner.Engine;

namespace Planner.Core;

/// <summary>
/// A device's login as the clients send it. The user name comes from the Site file, the password from the system's credential store of
/// this machine (never the Site file or the data repo).
/// </summary>
public sealed record DeviceLogin(string User, string Password)
{
    /// <summary>One key per Site and device place, so two Sites can name devices with different logins.</summary>
    public static string Key(string site, SiteDeviceRole role) => CredentialKeys.Of("device", $"{site} {role}");

    /// <summary>
    /// The device's login: none when the Site names no user for it, otherwise the user with the stored password, or why there is none
    /// (no password stored on this machine, or the store could not be asked).
    /// </summary>
    public static async Task<DeviceLoginRead> ReadAsync(ICredentialStore store, string site, SiteDevice device, CancellationToken cancellationToken = default)
    {
        if (device.User is not { Length: > 0 } user)
            return new DeviceLoginRead(DeviceLoginState.NotNeeded, null);

        var read = await store.GetAsync(Key(site, device.Role), cancellationToken);
        return read.State switch
        {
            SecretState.Stored => new DeviceLoginRead(DeviceLoginState.Ready, new DeviceLogin(user, read.Value!)),
            SecretState.Missing => new DeviceLoginRead(DeviceLoginState.PasswordMissing, null),
            _ => new DeviceLoginRead(DeviceLoginState.StoreUnavailable, null),
        };
    }
}

public enum DeviceLoginState
{
    NotNeeded,
    Ready,
    PasswordMissing,
    StoreUnavailable,
}

/// <summary>What a device card may do: call the device (<see cref="CanCall"/>) with the login or without one, or show why not.</summary>
public sealed record DeviceLoginRead(DeviceLoginState State, DeviceLogin? Login)
{
    public bool CanCall => State is DeviceLoginState.NotNeeded or DeviceLoginState.Ready;

    /// <summary>The card's state in words when the device cannot be called.</summary>
    public string? Problem => State switch
    {
        DeviceLoginState.PasswordMissing => "password missing",
        DeviceLoginState.StoreUnavailable => "credential store unavailable",
        _ => null,
    };
}

/// <summary>A device that did not answer, refused the login, or answered with something Asterly cannot read.</summary>
public sealed class DeviceException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Where a device lives and the addresses derived from what was typed in Settings, Sites.</summary>
public static class DeviceAddress
{
    /// <summary>The device's base address: "192.0.2.31" and "http://192.0.2.31/#/" both give http://192.0.2.31/.</summary>
    public static Uri Base(string address)
    {
        var text = address.Trim();
        if (!text.Contains("://", StringComparison.Ordinal))
            text = "http://" + text;
        if (DeviceSchemes.Read(text, DeviceSchemes.Address) is not { } uri)
            throw new DeviceException($"'{address}' is not a network address.");
        return new Uri(uri.GetLeftPart(UriPartial.Authority) + "/");
    }

    /// <summary>
    /// The picture of an all-sky camera: the feed when given, indi-allsky's latest.jpg when the kind names indi-allsky, otherwise the
    /// address itself.
    /// </summary>
    public static Uri Picture(SiteDevice device) =>
        device.Feed is { Length: > 0 } feed ? Allowed(feed, DeviceSchemes.Web)
        : device.Kind.Contains("indi-allsky", StringComparison.OrdinalIgnoreCase) ? new Uri(new Uri("https://" + Base(device.Address).Authority + "/"), "indi-allsky/images/latest.jpg")
        : Allowed(device.Address.Contains("://", StringComparison.Ordinal) ? device.Address : "http://" + device.Address, DeviceSchemes.Web);

    /// <summary>The stream a camera named itself (ONVIF), held to the same schemes as one from the Site file.</summary>
    public static Uri Stream(string address) => Allowed(address, DeviceSchemes.Stream);

    private static Uri Allowed(string address, IReadOnlyList<string> schemes) =>
        DeviceSchemes.Read(address, schemes)
        ?? throw new DeviceException($"'{address}' is not an address Asterly opens (use {string.Join(", ", schemes.Select(s => s + "://"))}).");

    /// <summary>
    /// The device's own web page (#449): the web address when set; for indi-allsky its web UI (https://host/indi-allsky/, where the
    /// picture comes from); otherwise the address's root. Always http or https, because the system opens it (#488): any other web address is
    /// left out, and it is null when the address has no web page either.
    /// </summary>
    public static Uri? WebPage(SiteDevice device)
    {
        if (device.WebAddress is { Length: > 0 } web && DeviceSchemes.Read(web, DeviceSchemes.Web) is { } page)
            return page;
        try
        {
            var root = Base(device.Address);
            return device.Kind.Contains("indi-allsky", StringComparison.OrdinalIgnoreCase)
                ? new Uri($"https://{root.Authority}/indi-allsky/")
                : DeviceSchemes.Read(root.AbsoluteUri, DeviceSchemes.Web);
        }
        catch (DeviceException)
        {
            return null;
        }
    }

    /// <summary>The RTSP stream of a camera: the feed when given; Reolink's main stream when the kind names Reolink; else rtsp://host/.</summary>
    public static Uri Rtsp(SiteDevice device) =>
        device.Feed is { Length: > 0 } feed ? Stream(feed)
        : device.Kind.Contains("Reolink", StringComparison.OrdinalIgnoreCase) ? new Uri($"rtsp://{Base(device.Address).Host}:554/h264Preview_01_main")
        : new Uri($"rtsp://{Base(device.Address).Host}/");
}

/// <summary>
/// A Shelly relay: its state and switching it. Gen2 and later (the pier's Shelly 1 Gen3) speak RPC (<c>/rpc/Switch.GetStatus</c>,
/// <c>/rpc/Switch.Set</c>) with HTTP digest login (SHA-256, user admin) when protection is on; Gen1 speaks <c>/relay/0</c> with basic login.
/// The generation is asked once from <c>/shelly</c>. Relay 0 only: a pier switch has one.
/// </summary>
public sealed class ShellyClient(HttpClient http)
{
    private readonly Dictionary<string, int> _generations = new();

    public async Task<bool> GetAsync(SiteDevice device, DeviceLogin? login, CancellationToken token)
    {
        var root = DeviceAddress.Base(device.Address);
        var json = await GenerationAsync(root, token) >= 2
            ? await GetJsonAsync(new Uri(root, "rpc/Switch.GetStatus?id=0"), login, token)
            : await GetJsonAsync(new Uri(root, "relay/0"), login, token);
        return json["output"]?.GetValue<bool>() ?? json["ison"]?.GetValue<bool>()
               ?? throw new DeviceException("The Shelly answered without the relay's state.");
    }

    /// <summary>Switches relay 0 and returns the state it reports afterwards.</summary>
    public async Task<bool> SetAsync(SiteDevice device, DeviceLogin? login, bool on, CancellationToken token)
    {
        var root = DeviceAddress.Base(device.Address);
        if (await GenerationAsync(root, token) >= 2)
            await GetJsonAsync(new Uri(root, $"rpc/Switch.Set?id=0&on={(on ? "true" : "false")}"), login, token);
        else
            await GetJsonAsync(new Uri(root, $"relay/0?turn={(on ? "on" : "off")}"), login, token);
        return await GetAsync(device, login, token);
    }

    private async Task<int> GenerationAsync(Uri root, CancellationToken token)
    {
        if (_generations.TryGetValue(root.Authority, out var known))
            return known;
        var info = await GetJsonAsync(new Uri(root, "shelly"), null, token);
        var generation = info["gen"]?.GetValue<int>() ?? 1;
        _generations[root.Authority] = generation;
        return generation;
    }

    private async Task<JsonNode> GetJsonAsync(Uri uri, DeviceLogin? login, CancellationToken token)
    {
        var text = await DeviceHttp.GetStringAsync(http, uri, login, token);
        try
        {
            return JsonNode.Parse(text) ?? throw new DeviceException($"{uri.Authority} answered with nothing.");
        }
        catch (JsonException ex)
        {
            throw new DeviceException($"{uri.Authority} answered with something that is not JSON.", ex);
        }
    }
}

/// <summary>
/// The latest picture of an all-sky camera, fetched again every <see cref="SiteDevice.RefreshSeconds"/>. A device whose address is on
/// the home network often has a self-signed certificate: it is accepted only for a device marked <see cref="SiteDevice.TrustSelfSigned"/>.
/// </summary>
public sealed class PictureFeedClient(HttpClient http, HttpClient trustingHttp)
{
    /// <summary>The picture's bytes and, when the server says, when it was taken (Last-Modified).</summary>
    public async Task<(byte[] Bytes, DateTimeOffset? Taken)> GetAsync(SiteDevice device, DeviceLogin? login, CancellationToken token)
    {
        var uri = DeviceAddress.Picture(device);
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (login is not null)
            request.Headers.Authorization = DeviceHttp.Basic(login);
        try
        {
            using var response = await (device.TrustSelfSigned ? trustingHttp : http).SendAsync(request, token);
            DeviceHttp.Check(response, uri);
            return (await response.Content.ReadAsByteArrayAsync(token), response.Content.Headers.LastModified);
        }
        catch (HttpRequestException ex)
        {
            throw new DeviceException(DeviceHttp.Unreachable(uri, ex), ex);
        }
    }

    /// <summary>An HttpClient that accepts any server certificate: only for devices the owner marked as trusted on the home network.</summary>
    public static HttpClient Trusting(TimeSpan timeout) =>
        new(new HttpClientHandler { ServerCertificateCustomValidationCallback = (_, _, _, _) => true }) { Timeout = timeout };
}

/// <summary>What an ONVIF camera offers: its RTSP stream and, when it has pan and tilt (and zoom), the profile that moves it.</summary>
public sealed record OnvifCamera(Uri DeviceService, Uri? Media, Uri? Ptz, string Profile, Uri Stream, bool CanMove);

/// <summary>
/// The few ONVIF calls the site camera needs (Profile S): capabilities, profiles and stream address from the media service, and
/// continuous moves and stop on the PTZ service. SOAP 1.2 with a WS-Security user token (password digest). Reolink answers on port 8000;
/// a camera address with a port uses that port, otherwise 80 is tried first and 8000 after it.
/// </summary>
public sealed class OnvifClient(HttpClient http)
{
    private static readonly XNamespace Soap = "http://www.w3.org/2003/05/soap-envelope";
    private static readonly XNamespace Tds = "http://www.onvif.org/ver10/device/wsdl";
    private static readonly XNamespace Trt = "http://www.onvif.org/ver10/media/wsdl";
    private static readonly XNamespace Tptz = "http://www.onvif.org/ver20/ptz/wsdl";
    private static readonly XNamespace Tt = "http://www.onvif.org/ver10/schema";

    public async Task<OnvifCamera> ConnectAsync(SiteDevice device, DeviceLogin? login, CancellationToken token)
    {
        var root = DeviceAddress.Base(device.Address);
        var ports = device.Address.Contains("://", StringComparison.Ordinal) || device.Address.Contains(':') ? new[] { root.Port } : new[] { 80, 8000 };
        DeviceException? last = null;
        foreach (var port in ports)
        {
            var service = new UriBuilder(root) { Port = port, Path = "onvif/device_service" }.Uri;
            try
            {
                var capabilities = await CallAsync(service, login,
                    new XElement(Tds + "GetCapabilities", new XElement(Tds + "Category", "All")), token);
                var media = Address(capabilities, "Media") ?? service;
                var ptz = Address(capabilities, "PTZ");
                var profiles = await CallAsync(media, login, new XElement(Trt + "GetProfiles"), token);
                var profile = profiles.Descendants(Trt + "Profiles").FirstOrDefault()
                              ?? throw new DeviceException("The camera has no media profile.");
                var profileToken = (string?)profile.Attribute("token") ?? throw new DeviceException("The camera's profile has no token.");
                var streamAnswer = await CallAsync(media, login, new XElement(Trt + "GetStreamUri",
                    new XElement(Trt + "StreamSetup",
                        new XElement(Tt + "Stream", "RTP-Unicast"),
                        new XElement(Tt + "Transport", new XElement(Tt + "Protocol", "RTSP"))),
                    new XElement(Trt + "ProfileToken", profileToken)), token);
                var stream = streamAnswer.Descendants(Tt + "Uri").FirstOrDefault()?.Value is { Length: > 0 } uri
                    ? DeviceAddress.Stream(uri)
                    : throw new DeviceException("The camera gave no stream address.");
                var canMove = ptz is not null && profile.Element(Tt + "PTZConfiguration") is not null;
                return new OnvifCamera(service, media, ptz, profileToken, stream, canMove);
            }
            catch (DeviceException ex)
            {
                last = ex;
            }
        }

        throw last ?? new DeviceException("The camera did not answer ONVIF.");
    }

    /// <summary>Starts a continuous move: pan and tilt from -1 to 1 (right and up positive), zoom from -1 to 1 (in positive).</summary>
    public Task MoveAsync(OnvifCamera camera, DeviceLogin? login, double pan, double tilt, double zoom, CancellationToken token)
    {
        if (!camera.CanMove || camera.Ptz is null)
            throw new DeviceException("This camera cannot pan, tilt or zoom.");
        var velocity = new XElement(Tptz + "Velocity");
        if (pan != 0 || tilt != 0)
            velocity.Add(new XElement(Tt + "PanTilt", new XAttribute("x", Num(pan)), new XAttribute("y", Num(tilt))));
        if (zoom != 0)
            velocity.Add(new XElement(Tt + "Zoom", new XAttribute("x", Num(zoom))));
        return CallAsync(camera.Ptz, login,
            new XElement(Tptz + "ContinuousMove", new XElement(Tptz + "ProfileToken", camera.Profile), velocity), token);
    }

    public Task StopAsync(OnvifCamera camera, DeviceLogin? login, CancellationToken token) =>
        camera.Ptz is null
            ? Task.CompletedTask
            : CallAsync(camera.Ptz, login, new XElement(Tptz + "Stop",
                new XElement(Tptz + "ProfileToken", camera.Profile),
                new XElement(Tptz + "PanTilt", "true"), new XElement(Tptz + "Zoom", "true")), token);

    private static string Num(double value) => Math.Clamp(value, -1, 1).ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static Uri? Address(XElement capabilities, string service) =>
        capabilities.Descendants(Tt + service).Elements(Tt + "XAddr").FirstOrDefault()?.Value is { Length: > 0 } text
        && Uri.TryCreate(text, UriKind.Absolute, out var uri) ? uri : null;

    private async Task<XElement> CallAsync(Uri service, DeviceLogin? login, XElement body, CancellationToken token)
    {
        var envelope = new XElement(Soap + "Envelope",
            new XElement(Soap + "Header", login is null ? null : SecurityHeader(login)),
            new XElement(Soap + "Body", body));
        using var request = new HttpRequestMessage(HttpMethod.Post, service)
        {
            Content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8, "application/soap+xml"),
        };
        try
        {
            using var response = await http.SendAsync(request, token);
            var text = await response.Content.ReadAsStringAsync(token);
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden || text.Contains("NotAuthorized", StringComparison.Ordinal))
                throw new DeviceException($"{service.Authority} refused the login.");
            XElement answer;
            try
            {
                answer = XElement.Parse(text);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new DeviceException($"{service.Authority} did not answer ONVIF.", ex);
            }

            if (answer.Descendants(Soap + "Fault").FirstOrDefault() is { } fault)
                throw new DeviceException($"{service.Authority}: {fault.Descendants(Soap + "Text").FirstOrDefault()?.Value ?? "ONVIF fault"}.");
            return answer;
        }
        catch (HttpRequestException ex)
        {
            throw new DeviceException(DeviceHttp.Unreachable(service, ex), ex);
        }
    }

    /// <summary>WS-Security UsernameToken with PasswordDigest = Base64(SHA1(nonce + created + password)).</summary>
    public static XElement SecurityHeader(DeviceLogin login, byte[]? nonce = null, DateTime? created = null)
    {
        XNamespace wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
        XNamespace wsu = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
        nonce ??= RandomNumberGenerator.GetBytes(16);
        var createdText = (created ?? DateTime.UtcNow).ToString("yyyy-MM-ddTHH:mm:ss.fffZ", System.Globalization.CultureInfo.InvariantCulture);
        var digest = Convert.ToBase64String(SHA1.HashData(nonce.Concat(Encoding.UTF8.GetBytes(createdText + login.Password)).ToArray()));
        return new XElement(wsse + "Security", new XAttribute(Soap + "mustUnderstand", "1"),
            new XElement(wsse + "UsernameToken",
                new XElement(wsse + "Username", login.User),
                new XElement(wsse + "Password",
                    new XAttribute("Type", "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest"), digest),
                new XElement(wsse + "Nonce",
                    new XAttribute("EncodingType", "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary"),
                    Convert.ToBase64String(nonce)),
                new XElement(wsu + "Created", createdText)));
    }
}

/// <summary>GET with basic or digest login, and the wording of what went wrong.</summary>
public static class DeviceHttp
{
    public static AuthenticationHeaderValue Basic(DeviceLogin login) =>
        new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(login.User + ":" + login.Password)));

    public static async Task<string> GetStringAsync(HttpClient http, Uri uri, DeviceLogin? login, CancellationToken token)
    {
        try
        {
            using var first = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await http.SendAsync(first, token);
            if (response.StatusCode != HttpStatusCode.Unauthorized || login is null)
            {
                Check(response, uri);
                return await response.Content.ReadAsStringAsync(token);
            }

            using var second = new HttpRequestMessage(HttpMethod.Get, uri);
            second.Headers.Authorization = response.Headers.WwwAuthenticate.FirstOrDefault(h => h.Scheme == "Digest") is { Parameter: { } challenge }
                ? new AuthenticationHeaderValue("Digest", Digest(challenge, login, "GET", uri.PathAndQuery))
                : Basic(login);
            using var answer = await http.SendAsync(second, token);
            Check(answer, uri);
            return await answer.Content.ReadAsStringAsync(token);
        }
        catch (HttpRequestException ex)
        {
            throw new DeviceException(Unreachable(uri, ex), ex);
        }
    }

    public static void Check(HttpResponseMessage response, Uri uri)
    {
        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new DeviceException($"{uri.Authority} refused the login.");
        if (!response.IsSuccessStatusCode)
            throw new DeviceException($"{uri.Authority} answered {(int)response.StatusCode} for {uri.AbsolutePath}.");
    }

    public static string Unreachable(Uri uri, HttpRequestException ex) =>
        ex.InnerException is System.Security.Authentication.AuthenticationException
            ? $"{uri.Authority} has a certificate Asterly does not trust (mark the device as trusted on the home network in Settings, Sites)."
            : $"{uri.Authority} did not answer.";

    /// <summary>RFC 7616 digest answer to a challenge (SHA-256 or MD5, qop auth).</summary>
    public static string Digest(string challenge, DeviceLogin login, string method, string path, string? cnonce = null)
    {
        var fields = challenge.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(pair => pair.Length == 2)
            .ToDictionary(pair => pair[0].Trim(), pair => pair[1].Trim().Trim('"'), StringComparer.OrdinalIgnoreCase);
        var realm = fields.GetValueOrDefault("realm", "");
        var nonce = fields.GetValueOrDefault("nonce", "");
        var algorithm = fields.GetValueOrDefault("algorithm", "MD5");
        Func<string, string> hash = algorithm.StartsWith("SHA-256", StringComparison.OrdinalIgnoreCase)
            ? text => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant()
            : text => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
        cnonce ??= Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        const string nc = "00000001";
        var ha1 = hash($"{login.User}:{realm}:{login.Password}");
        var ha2 = hash($"{method}:{path}");
        var response = fields.ContainsKey("qop") ? hash($"{ha1}:{nonce}:{nc}:{cnonce}:auth:{ha2}") : hash($"{ha1}:{nonce}:{ha2}");
        var answer = $"username=\"{login.User}\", realm=\"{realm}\", nonce=\"{nonce}\", uri=\"{path}\", algorithm={algorithm}, response=\"{response}\"";
        if (fields.ContainsKey("qop"))
            answer += $", qop=auth, nc={nc}, cnonce=\"{cnonce}\"";
        if (fields.TryGetValue("opaque", out var opaque))
            answer += $", opaque=\"{opaque}\"";
        return answer;
    }
}
