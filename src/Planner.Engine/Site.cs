namespace Planner.Engine;

public enum PierType { Permanent, Portable }

/// <summary>Quality order of sky darkness data: measured SQM over modelled SQM over a manual Bortle class.</summary>
public enum SkyDarknessKind { MeasuredSqm, ModelledSqm, ManualBortle }

public sealed record SkyDarkness(SkyDarknessKind Kind, double Value);

/// <summary>
/// A direction where light pollution glows over a Site's horizon (#215): a name, its centre azimuth (north through east) and its
/// width in degrees. Entered by hand in Settings, Sites; shown on the Site page only, the plan does not use it.
/// </summary>
public sealed record LightDome(string Name, double AzimuthDeg, double WidthDeg);

/// <summary>The device places a Site has (#227): the pier's power control, a camera watching the site, an all-sky camera, and a light at
/// the pier (#233, for example an LED switched over Zigbee).</summary>
public enum SiteDeviceRole { Power, Camera, AllSky, Light }

/// <summary>How Asterly talks to a Site device: a Shelly switch (RPC, Gen1 as a fallback), an RTSP stream, an ONVIF camera (stream and,
/// when it has one, pan, tilt and zoom), a picture at a web address fetched again and again (an all-sky camera's latest image), or a
/// Zigbee device through zigbee2mqtt on an MQTT broker (#233).</summary>
public enum DeviceProtocol { Shelly, Rtsp, Onvif, Image, Zigbee2Mqtt }

/// <summary>
/// A device at a Site (#227): its name, kind (for example Shelly, or Reolink), network address and, when it has one, the address of its
/// web page. Live since 2026-10-31: <see cref="Protocol"/> says how Asterly talks to it, <see cref="Feed"/> is the stream or picture
/// address when it is not derived from the address (an RTSP URL, an all-sky camera's latest.jpg), <see cref="RefreshSeconds"/> how often
/// a picture is fetched, and <see cref="TrustSelfSigned"/> accepts the self-signed certificate of a device on the home network. Entered by
/// hand in Settings, Sites. <see cref="User"/> is the login's user name, when the device asks for a login; the password is never kept in the
/// Site file: it lives in the system's credential store of each machine. <see cref="PoweredBy"/> (#429) says the device hangs on the Site's
/// pier power: only the light takes it (<c>"poweredBy": "power"</c>), and while that power is off the light not answering is expected.
/// </summary>
/// <summary>
/// Where the sky is in an all-sky camera's picture (#449): the circle's centre as fractions of the picture's width (x) and height (y),
/// and its radius as a fraction of the picture's height. The Site page shows only this circle, so the black sides and the text in the
/// corners are cut. A device without one uses <see cref="Auto"/>: centred, as tall as the picture.
/// </summary>
public sealed record SkyCircle(double CentreX, double CentreY, double Radius)
{
    public static readonly SkyCircle Auto = new(0.5, 0.5, 0.5);

    /// <summary>The square around the circle in picture pixels, kept inside the picture: it shrinks to the picture's shorter side and moves
    /// inwards when the circle reaches over an edge.</summary>
    public (double Left, double Top, double Size) SquareIn(double width, double height)
    {
        if (width <= 0 || height <= 0)
            return (0, 0, 0);
        var size = Math.Min(2 * Radius * height, Math.Min(width, height));
        var left = Math.Clamp(CentreX * width - size / 2, 0, width - size);
        var top = Math.Clamp(CentreY * height - size / 2, 0, height - size);
        return (left, top, size);
    }
}

/// <summary>
/// The kinds of address a Site file may name (#488). A Site file can come from someone else, and its addresses reach the system's browser and
/// the video player: only network addresses pass, so none of them can start a program or open a file.
/// </summary>
public static class DeviceSchemes
{
    public static readonly IReadOnlyList<string> Web = new[] { "http", "https" };
    public static readonly IReadOnlyList<string> Stream = new[] { "rtsp", "rtsps", "http", "https" };
    public static readonly IReadOnlyList<string> Address = new[] { "http", "https", "rtsp", "rtsps", "mqtt", "mqtts" };

    /// <summary>The address when it is a full one of an allowed scheme; otherwise null.</summary>
    public static Uri? Read(string text, IReadOnlyList<string> allowed) =>
        Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && allowed.Contains(uri.Scheme) ? uri : null;

    /// <summary>Whether the text names another scheme or a file. An address without a scheme ("192.0.2.31", "pier:8080") names neither.</summary>
    public static bool Refuses(string text, IReadOnlyList<string> allowed) =>
        Read(text, allowed) is null
        && (text.Contains("://", StringComparison.Ordinal) || Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && uri.IsFile);
}

public sealed record SiteDevice(
    SiteDeviceRole Role, string Name, string Kind, string Address, string? WebAddress, Source Source,
    DeviceProtocol? Protocol = null, string? Feed = null, int? RefreshSeconds = null, bool TrustSelfSigned = false, string? User = null,
    SiteDeviceRole? PoweredBy = null, SkyCircle? SkyCircle = null)
{
    /// <summary>The all-sky picture's circle as set, or the centred one (#449).</summary>
    public SkyCircle SkyCircleOrAuto => SkyCircle ?? Engine.SkyCircle.Auto;

    public const int DefaultRefreshSeconds = 30;

    /// <summary>The protocol given, or the role's usual one: Shelly for power, RTSP for the site camera, a picture for the all-sky camera,
    /// zigbee2mqtt for the light.</summary>
    public DeviceProtocol ProtocolOrDefault => Protocol ?? Role switch
    {
        SiteDeviceRole.Power => DeviceProtocol.Shelly,
        SiteDeviceRole.Camera => DeviceProtocol.Rtsp,
        SiteDeviceRole.Light => DeviceProtocol.Zigbee2Mqtt,
        _ => DeviceProtocol.Image,
    };
}

public sealed record Site(
    string Name,
    double LatitudeDeg,
    double LongitudeDeg,
    double ElevationM,
    string TimeZone,
    double MinAltitudeDeg = Site.DefaultMinAltitudeDeg,
    Sourced<SkyDarkness>? SkyDarkness = null,
    PierType Pier = PierType.Permanent,
    IReadOnlyList<Horizon>? Horizons = null,
    IReadOnlyList<LightDome>? LightDomes = null,
    IReadOnlyList<SiteDevice>? Devices = null,
    double? EquipmentMinAltitudeDeg = null)
{
    public const double DefaultMinAltitudeDeg = 30.0;

    /// <summary>
    /// The Site as a Rig sees it: a smart telescope's minimum altitude (CAT-006) raises the usable limit at every azimuth while that Rig is
    /// in use. Other Rigs leave the Site as it is.
    /// </summary>
    public Site For(Rig? rig) => rig?.Device?.MinAltitudeDeg is { } deviceMin ? this with { EquipmentMinAltitudeDeg = deviceMin } : this;

    /// <summary>With a Horizon, a target must also be this high: the limit is the higher of the two (#244, <see cref="UsableLimit"/>).</summary>
    public const double DefaultHorizonFloorDeg = 20.0;

    /// <summary>The latest dated Horizon effective on or before the Night's local date, or null for the flat altitude.</summary>
    public Horizon? HorizonFor(DateOnly localDate) =>
        (Horizons ?? Array.Empty<Horizon>())
            .Where(h => h.EffectiveFrom <= localDate)
            .OrderByDescending(h => h.EffectiveFrom)
            .FirstOrDefault();
}
