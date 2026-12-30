using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Engine;

namespace Planner.Data;

public static class SiteFile
{
    /// <summary>
    /// Reads &lt;dataFolder&gt;/sites/&lt;name&gt;.json and, when it exists, the dated Horizons in
    /// &lt;dataFolder&gt;/horizons/&lt;name&gt;.json.
    /// </summary>
    public static Site Load(string dataFolder, string name)
    {
        var path = Path.Combine(dataFolder, "sites", name + ".json");
        if (!File.Exists(path))
            throw new DataFileException($"Site file not found: {path}");

        var site = Read(path, Parse);
        var horizonPath = Path.Combine(dataFolder, "horizons", name + ".json");
        return File.Exists(horizonPath) ? site with { Horizons = Read(horizonPath, HorizonFile.Parse) } : site;
    }

    /// <summary>Throws when the Site's file was written by a newer Asterly, which this one never writes over (SYNC-013).</summary>
    public static void RefuseNewer(string dataFolder, string name) =>
        SchemaVersion.KeepNewer(Path.Combine(dataFolder, "sites", name + ".json"));

    /// <summary>A Site's file name is also its name: letters, digits, "-" and "_", so it cannot point out of the sites folder.</summary>
    public static bool IsValidName(string name) => RigFile.IsValidName(name);

    /// <summary>
    /// Saves a Site into &lt;dataFolder&gt;/sites/&lt;name&gt;.json, editing the file in place: fields Asterly does not know are kept, also inside
    /// skyDarkness, and a default (minimum altitude 30, permanent pier) is not added to a file that did not have it. The result is read
    /// back with the loader the app uses, so a value the loader would refuse is refused with its message and nothing is written. A
    /// damaged file or one with a newer schema is never overwritten. A new Site must not take the name of a file that exists. The
    /// dated horizons are a file of their own (<see cref="HorizonFile.Write"/>).
    /// </summary>
    public static string Write(string dataFolder, Site site, bool create)
    {
        if (!IsValidName(site.Name))
            throw new DataFileException($"Site name '{site.Name}' cannot be used for a file; use letters, digits, '-' and '_'.");

        var path = Path.Combine(dataFolder, "sites", site.Name + ".json");
        if (create && File.Exists(path))
            throw new DataFileException($"There is already a Site named {site.Name}.");

        JsonObject root;
        try
        {
            if (!create && File.Exists(path))
            {
                var existing = File.ReadAllText(path);
                using (var document = JsonFields.Parse(existing))
                    SchemaVersion.Check(document.RootElement);
                root = JsonNode.Parse(existing) as JsonObject ?? throw new DataFileException("the file must hold one JSON object");
            }
            else
                root = new JsonObject();
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException or JsonException)
        {
            throw new DataFileException($"{path}: {ex.Message}; fix or remove the file by hand first.");
        }

        root["schemaVersion"] = SchemaVersion.Supported;
        root["name"] = site.Name;
        root["latitude"] = site.LatitudeDeg;
        root["longitude"] = site.LongitudeDeg;
        root["elevationM"] = site.ElevationM;
        root["timeZone"] = site.TimeZone;
        if (site.MinAltitudeDeg != Site.DefaultMinAltitudeDeg || root.ContainsKey("minAltitude"))
            root["minAltitude"] = site.MinAltitudeDeg;
        if (site.Pier != PierType.Permanent || root.ContainsKey("pier"))
            root["pier"] = site.Pier == PierType.Portable ? "portable" : "permanent";

        if (site.SkyDarkness is { } sky)
        {
            var node = root["skyDarkness"] as JsonObject ?? new JsonObject();
            node["kind"] = sky.Value.Kind switch
            {
                SkyDarknessKind.MeasuredSqm => "measuredSqm", SkyDarknessKind.ModelledSqm => "modelledSqm", _ => "manualBortle",
            };
            node["value"] = sky.Value.Value;
            node["source"] = sky.Source.ToString().ToLowerInvariant();
            root["skyDarkness"] = node;
        }
        else
            root.Remove("skyDarkness");

        if (site.LightDomes is { Count: > 0 } domes)
            root["lightDomes"] = new JsonArray(domes.Select(d => (JsonNode)new JsonObject
            {
                ["name"] = d.Name, ["azimuth"] = d.AzimuthDeg, ["width"] = d.WidthDeg,
            }).ToArray());
        else
            root.Remove("lightDomes");

        if (site.Devices is { Count: > 0 } devices)
            root["devices"] = new JsonArray(devices.Select(d =>
            {
                var node = new JsonObject { ["role"] = RoleName(d.Role), ["name"] = d.Name, ["kind"] = d.Kind, ["address"] = d.Address };
                if (d.WebAddress is { } web)
                    node["webAddress"] = web;
                if (d.Protocol is { } protocol)
                    node["protocol"] = ProtocolName(protocol);
                if (d.Feed is { } feed)
                    node["feed"] = feed;
                if (d.RefreshSeconds is { } refresh)
                    node["refreshSeconds"] = refresh;
                if (d.TrustSelfSigned)
                    node["trustSelfSigned"] = true;
                if (d.User is { } user)
                    node["user"] = user;
                if (d.PoweredBy is { } poweredBy)
                    node["poweredBy"] = RoleName(poweredBy);
                if (d.SkyCircle is { } circle)
                    node["skyCircle"] = new JsonObject { ["x"] = circle.CentreX, ["y"] = circle.CentreY, ["radius"] = circle.Radius };
                node["source"] = d.Source.ToString().ToLowerInvariant();
                return (JsonNode)node;
            }).ToArray());
        else
            root.Remove("devices");

        var text = FileText.Json(root);
        Parse(text);   // the loader's own checks decide whether it is a valid Site; a refusal leaves the file as it was

        try
        {
            FileText.Replace(path, text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }

        return path;
    }

    private static T Read<T>(string path, Func<string, T> parse)
    {
        try
        {
            return parse(File.ReadAllText(path));
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    public static Site Parse(string json)
    {
        using (var document = JsonFields.Parse(json))
        {
            var root = document.RootElement;
            SchemaVersion.Check(root);

            var name = RequiredString(root, "name");
            var latitude = RequiredNumber(root, "latitude", -90, 90);
            var longitude = RequiredNumber(root, "longitude", -180, 180);
            var elevation = RequiredNumber(root, "elevationM", -500, 9000);
            var timeZone = RequiredString(root, "timeZone");
            try
            {
                TimeZoneInfo.FindSystemTimeZoneById(timeZone);
            }
            catch (TimeZoneNotFoundException)
            {
                throw new DataFileException($"timeZone '{timeZone}' is not a known IANA time zone");
            }

            var minAltitude = root.TryGetProperty("minAltitude", out _)
                ? RequiredNumber(root, "minAltitude", 0, 90)
                : Site.DefaultMinAltitudeDeg;

            return new Site(name, latitude, longitude, elevation, timeZone, minAltitude, SkyDarknessFrom(root), PierFrom(root), LightDomes: LightDomesFrom(root), Devices: DevicesFrom(root));
        }
    }

    private static Sourced<SkyDarkness>? SkyDarknessFrom(JsonElement root)
    {
        if (!root.TryGetProperty("skyDarkness", out var element))
            return null;

        var kind = RequiredString(element, "kind") switch
        {
            "measuredSqm" => SkyDarknessKind.MeasuredSqm,
            "modelledSqm" => SkyDarknessKind.ModelledSqm,
            "manualBortle" => SkyDarknessKind.ManualBortle,
            var other => throw new DataFileException($"skyDarkness kind '{other}' is not known"),
        };
        var value = RequiredNumber(element, "value", 0, 30);
        return new Sourced<SkyDarkness>(new SkyDarkness(kind, value), SourceFrom(element));
    }

    /// <summary>The light domes (#215): <c>[{ "name": "Prague", "azimuth": 270, "width": 40 }]</c>; none when the field is absent.</summary>
    private static IReadOnlyList<LightDome>? LightDomesFrom(JsonElement root)
    {
        if (!root.TryGetProperty("lightDomes", out var element))
            return null;
        if (element.ValueKind != JsonValueKind.Array)
            throw new DataFileException("lightDomes must be a list");

        return element.EnumerateArray().Select((dome, i) =>
        {
            try
            {
                return new LightDome(RequiredString(dome, "name"), RequiredNumber(dome, "azimuth", 0, 360), RequiredNumber(dome, "width", 1, 360));
            }
            catch (DataFileException ex)
            {
                throw new DataFileException($"lightDomes, entry {i + 1}: {ex.Message}");
            }
        }).ToList();
    }

    /// <summary>
    /// The Site's devices (#227): <c>[{ "role": "power", "name": "Pier power", "kind": "Shelly", "address": "http://192.0.2.31/",
    /// "source": "manual" }]</c>, with an optional <c>webAddress</c>; none when the field is absent. One device per role.
    /// </summary>
    private static IReadOnlyList<SiteDevice>? DevicesFrom(JsonElement root)
    {
        if (!root.TryGetProperty("devices", out var element))
            return null;
        if (element.ValueKind != JsonValueKind.Array)
            throw new DataFileException("devices must be a list");

        var devices = element.EnumerateArray().Select((device, i) =>
        {
            try
            {
                var role = RequiredString(device, "role") switch
                {
                    "power" => SiteDeviceRole.Power,
                    "camera" => SiteDeviceRole.Camera,
                    "allSky" => SiteDeviceRole.AllSky,
                    "light" => SiteDeviceRole.Light,
                    var other => throw new DataFileException($"role '{other}' is not known (use power, camera, allSky or light)"),
                };
                var web = device.TryGetProperty("webAddress", out _) ? RequiredString(device, "webAddress") : null;
                DeviceProtocol? protocol = device.TryGetProperty("protocol", out _)
                    ? RequiredString(device, "protocol") switch
                    {
                        "shelly" => DeviceProtocol.Shelly,
                        "rtsp" => DeviceProtocol.Rtsp,
                        "onvif" => DeviceProtocol.Onvif,
                        "image" => DeviceProtocol.Image,
                        "zigbee2mqtt" => DeviceProtocol.Zigbee2Mqtt,
                        var other => throw new DataFileException($"protocol '{other}' is not known (use shelly, rtsp, onvif, image or zigbee2mqtt)"),
                    }
                    : null;
                var feed = device.TryGetProperty("feed", out _) ? RequiredString(device, "feed") : null;
                int? refresh = device.TryGetProperty("refreshSeconds", out _) ? (int)RequiredNumber(device, "refreshSeconds", 2, 3600) : null;
                var trust = device.TryGetProperty("trustSelfSigned", out var trustElement) && trustElement.ValueKind == JsonValueKind.True;
                SiteDeviceRole? poweredBy = null;
                if (device.TryGetProperty("poweredBy", out _))
                {
                    // #429: the light can hang on the pier power; nothing else is read behind a device yet.
                    if (role != SiteDeviceRole.Light)
                        throw new DataFileException("poweredBy is read only on the light");
                    poweredBy = RequiredString(device, "poweredBy") == "power"
                        ? SiteDeviceRole.Power
                        : throw new DataFileException("poweredBy must be power, the Site's pier power");
                }
                SkyCircle? circle = null;
                if (device.TryGetProperty("skyCircle", out var circleElement))
                {
                    // #449: where the sky is in the all-sky picture; absent means auto (centred, as tall as the picture).
                    if (role != SiteDeviceRole.AllSky)
                        throw new DataFileException("skyCircle is read only on the all-sky camera");
                    if (circleElement.ValueKind != JsonValueKind.Object)
                        throw new DataFileException("skyCircle must be { \"x\": 0.5, \"y\": 0.5, \"radius\": 0.5 }");
                    circle = new SkyCircle(RequiredNumber(circleElement, "x", 0, 1), RequiredNumber(circleElement, "y", 0, 1),
                        RequiredNumber(circleElement, "radius", 0.05, 1));
                }
                var address = RequiredString(device, "address");
                // #488: checked again before each use (DeviceAddress); here the file is refused with the field named.
                if (DeviceSchemes.Refuses(address, DeviceSchemes.Address))
                    throw new DataFileException("address must be a network address (an IP, a host name, http://, https://, rtsp:// or mqtt://)");
                if (web is not null && DeviceSchemes.Refuses(web, DeviceSchemes.Web))
                    throw new DataFileException("webAddress must start with http:// or https://");
                var isTopic = role == SiteDeviceRole.Light || protocol == DeviceProtocol.Zigbee2Mqtt;   // its feed is an MQTT topic, never opened
                if (feed is not null && !isTopic && DeviceSchemes.Refuses(feed, DeviceSchemes.Stream))
                    throw new DataFileException("feed must start with http://, https:// or rtsp://");
                return new SiteDevice(role, RequiredString(device, "name"), RequiredString(device, "kind"), address, web,
                    SourceFrom(device), protocol, feed, refresh, trust,
                    device.TryGetProperty("user", out _) ? RequiredString(device, "user") : null, poweredBy, circle);
            }
            catch (DataFileException ex)
            {
                throw new DataFileException($"devices, entry {i + 1}: {ex.Message}");
            }
        }).ToList();
        if (devices.GroupBy(d => d.Role).FirstOrDefault(g => g.Count() > 1) is { } twice)
            throw new DataFileException($"devices: {RoleName(twice.Key)} is given twice; each role may have one device");
        return devices;
    }

    private static string ProtocolName(DeviceProtocol protocol) => protocol switch
    {
        DeviceProtocol.Shelly => "shelly", DeviceProtocol.Rtsp => "rtsp", DeviceProtocol.Onvif => "onvif", DeviceProtocol.Zigbee2Mqtt => "zigbee2mqtt",
        _ => "image",
    };

    private static string RoleName(SiteDeviceRole role) => role switch
    {
        SiteDeviceRole.Power => "power", SiteDeviceRole.Camera => "camera", SiteDeviceRole.Light => "light", _ => "allSky",
    };

    private static Source SourceFrom(JsonElement element) =>
        RequiredString(element, "source").ToLowerInvariant() switch
        {
            "computed" => Source.Computed,
            "files" => Source.Files,
            "station" or "nina" => Source.Station,   // #340: "nina" is the older name
            "manual" => Source.Manual,
            var other => throw new DataFileException(
                $"source '{other}' is not known (use computed, files, station or manual)"),
        };

    private static PierType PierFrom(JsonElement root)
    {
        if (!root.TryGetProperty("pier", out _))
            return PierType.Permanent;

        return RequiredString(root, "pier") switch
        {
            "permanent" => PierType.Permanent,
            "portable" => PierType.Portable,
            var other => throw new DataFileException($"pier '{other}' is not known (use permanent or portable)"),
        };
    }

    private static string RequiredString(JsonElement parent, string property) => JsonFields.String(parent, property);

    private static double RequiredNumber(JsonElement parent, string property, double min, double max) =>
        JsonFields.Number(parent, property, min, max);
}
