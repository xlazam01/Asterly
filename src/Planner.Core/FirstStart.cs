using System.Globalization;
using System.Text.Json.Nodes;
using Planner.Data;
using Planner.Engine;

namespace Planner.Core;

/// <summary>The Site as typed in the first start wizard (#339): text as entered, read with the Site loader's own rules.</summary>
public sealed record SiteEntry(string Name, string Latitude, string Longitude, string Elevation, string TimeZone);

/// <summary>The Rig as typed in the first start wizard: the telescope, the camera and the filters ticked.</summary>
public sealed record RigEntry(
    string Name, string ScopeName, string FocalLength, string Reducer, string CameraName, string SensorWidth, string SensorHeight, string PixelSize,
    bool Cooled, IReadOnlyList<string> Filters);

/// <summary>
/// What the first start wizard writes (#339, docs/startup.md), without the wizard. The Site and the Rig are built as the files the
/// Settings editors write and read back with the loaders the app uses, so a value the app would refuse is refused here with the
/// loader's message before anything is written.
/// </summary>
public static class FirstStart
{
    /// <summary>The filters the wizard offers to tick; their kind decides how the Moon counts (narrowband or broadband).</summary>
    public static readonly IReadOnlyList<(string Name, FilterKind Kind)> CommonFilters = new[]
    {
        ("L", FilterKind.Broadband), ("R", FilterKind.Broadband), ("G", FilterKind.Broadband), ("B", FilterKind.Broadband),
        ("Ha", FilterKind.Narrowband), ("OIII", FilterKind.Narrowband), ("SII", FilterKind.Narrowband),
    };

    /// <summary>The one filter written when none is ticked.</summary>
    public const string NoFilter = "No filter";

    /// <summary>The data folder a fresh install suggests: Documents\Asterly.</summary>
    public static string DefaultDataFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Asterly");

    /// <summary>
    /// The IANA time zones this system knows, sorted; a Site file names its zone that way. Windows names one zone per offset, so each is
    /// turned into the IANA name of every country that uses it (Central Europe gives Europe/Prague, Europe/Budapest, ...). The Etc/ zones are
    /// left out, except the one this computer is set to (Etc/UTC on an imaging PC that runs on UTC).
    /// </summary>
    public static IReadOnlyList<string> TimeZones(TimeZoneInfo? local = null)
    {
        var regions = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
            .Select(c => { try { return new RegionInfo(c.Name).TwoLetterISORegionName; } catch (ArgumentException) { return null; } })
            .OfType<string>().Distinct().ToList();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
        {
            if (zone.HasIanaId)
            {
                names.Add(zone.Id);
                continue;
            }

            if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, out var primary))
                names.Add(primary);
            foreach (var region in regions)
                if (TimeZoneInfo.TryConvertWindowsIdToIanaId(zone.Id, region, out var iana))
                    names.Add(iana);
        }

        var own = LocalTimeZone(local);
        return names.Where(id => id.Contains('/') && !id.StartsWith("Etc/", StringComparison.Ordinal)).Append(own).Distinct().Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>This computer's time zone as an IANA name for its region (Europe/Prague in Czechia), or Europe/Prague when it has none.</summary>
    public static string LocalTimeZone(TimeZoneInfo? local = null)
    {
        local ??= TimeZoneInfo.Local;
        if (local.HasIanaId && local.Id.Contains('/'))
            return local.Id;
        string? region = null;
        try
        {
            region = RegionInfo.CurrentRegion.TwoLetterISORegionName;
        }
        catch (ArgumentException)
        {
        }

        if (region is not null && TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, region, out var regional))
            return regional;
        return TimeZoneInfo.TryConvertWindowsIdToIanaId(local.Id, out var iana) ? iana : "Europe/Prague";
    }

    /// <summary>A number typed with a dot or a comma; null when it is not one.</summary>
    public static double? Number(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;
    }

    private static string? NeedNumber(string text, string label, out double value)
    {
        value = Number(text) ?? double.NaN;
        return double.IsNaN(value) ? $"{label}: enter a number." : null;
    }

    /// <summary>The Site file the entry stands for, or the reason it cannot be one.</summary>
    public static (Site? Site, JsonObject? File, string? Problem) ReadSite(SiteEntry entry)
    {
        var name = entry.Name.Trim();
        if (!SiteFile.IsValidName(name))
            return (null, null, "Name: use letters, digits, '-' and '_'.");
        var problem = new[]
        {
            NeedNumber(entry.Latitude, "Latitude", out var latitude), NeedNumber(entry.Longitude, "Longitude", out var longitude),
            NeedNumber(entry.Elevation, "Elevation", out var elevation),
        }.FirstOrDefault(p => p is not null);
        if (problem is not null)
            return (null, null, problem);

        var file = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["name"] = name,
            ["latitude"] = latitude,
            ["longitude"] = longitude,
            ["elevationM"] = elevation,
            ["timeZone"] = entry.TimeZone.Trim(),
        };
        try
        {
            return (SiteFile.Parse(file.ToJsonString()), file, null);
        }
        catch (DataFileException ex)
        {
            return (null, null, ex.Message);
        }
    }

    /// <summary>The Rig file the entry stands for, or the reason it cannot be one.</summary>
    public static (Rig? Rig, string? Problem) ReadRig(RigEntry entry)
    {
        var name = entry.Name.Trim();
        if (!RigFile.IsValidRigName(name))
            return (null, $"Name: use {RigFile.RigNameRule}.");
        if (string.IsNullOrWhiteSpace(entry.ScopeName))
            return (null, "Telescope: enter its name.");
        if (string.IsNullOrWhiteSpace(entry.CameraName))
            return (null, "Camera: enter its name.");
        var problem = new[]
        {
            NeedNumber(entry.FocalLength, "Focal length", out var focal), NeedNumber(entry.SensorWidth, "Sensor width", out var width),
            NeedNumber(entry.SensorHeight, "Sensor height", out var height), NeedNumber(entry.PixelSize, "Pixel size", out var pixel),
        }.FirstOrDefault(p => p is not null);
        if (problem is not null)
            return (null, problem);
        var reducer = Number(entry.Reducer);
        if (!string.IsNullOrWhiteSpace(entry.Reducer) && reducer is null)
            return (null, "Reducer: enter a factor such as 0.8, or leave it empty.");

        var scope = new JsonObject { ["name"] = entry.ScopeName.Trim(), ["focalLengthMm"] = focal };
        if (reducer is { } r)
            scope["reducer"] = r;
        var filters = new JsonArray();
        foreach (var filter in CommonFilters.Where(f => entry.Filters.Contains(f.Name)))
            filters.Add(new JsonObject { ["name"] = filter.Name, ["kind"] = filter.Kind == FilterKind.Narrowband ? "narrowband" : "broadband" });
        // A Rig lists at least one filter: a colour camera without a wheel gets one broadband "No filter".
        if (filters.Count == 0)
            filters.Add(new JsonObject { ["name"] = NoFilter, ["kind"] = "broadband" });
        var file = new JsonObject
        {
            ["schemaVersion"] = 1,
            ["name"] = name,
            ["scope"] = scope,
            ["camera"] = new JsonObject
            {
                ["name"] = entry.CameraName.Trim(), ["sensorWidthMm"] = width, ["sensorHeightMm"] = height, ["pixelSizeUm"] = pixel, ["cooled"] = entry.Cooled,
            },
            ["filters"] = filters,
            ["flatsMethod"] = "panel",
        };
        try
        {
            return (RigFile.Parse(file.ToJsonString()), null);
        }
        catch (DataFileException ex)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>Writes a new Site with the Settings editor's writer; a Site of that name must not exist.</summary>
    public static string WriteSite(string dataFolder, Site site) => SiteFile.Write(dataFolder, site, create: true);

    /// <summary>Writes a new Rig with the Settings editor's writer; a Rig of that name must not exist.</summary>
    public static string WriteRig(string dataFolder, Rig rig) => RigFile.Write(dataFolder, rig, create: true);

    /// <summary>
    /// Writes a new Rig whose telescope, camera or smart telescope was picked from the parts catalogue (CAT-007): each picked one is
    /// written as a part that remembers its catalogue entry (CAT-003), with the values as typed, so a value changed in the wizard shows
    /// as manual. The rest is written as <see cref="WriteRig(string, Rig)"/> does.
    /// </summary>
    public static string WriteRig(string dataFolder, Rig rig, CatalogueEntry? scope, CatalogueEntry? camera, CatalogueEntry? smartTelescope, PartsCatalogue? catalogue = null)
    {
        catalogue ??= PartsCatalogue.Shipped;
        string Num(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

        string WritePart(PartKind kind, CatalogueEntry entry, string name, IReadOnlyDictionary<string, string> typed, IReadOnlyList<FilterLine>? filters = null)
        {
            var copied = catalogue.ToPart(entry, kind);
            var values = new Dictionary<string, string>(copied.Values);
            foreach (var (key, value) in typed)
                values[key] = value;
            var file = EquipmentLibrary.FileName(name);
            var unique = file;
            for (var n = 2; File.Exists(EquipmentLibrary.PathOf(dataFolder, kind, unique)); n++)
                unique = $"{file}-{n}";
            PartFile.Write(dataFolder, kind, unique, copied with { Name = name, Values = values, Filters = filters ?? copied.Filters }, create: true);
            return unique;
        }

        if (smartTelescope is not null)
        {
            var device = WritePart(PartKind.SmartTelescope, smartTelescope, rig.Scope.Name, new Dictionary<string, string>
            {
                ["focalLengthMm"] = Num(rig.Scope.FocalLengthMm), ["sensorWidthMm"] = Num(rig.Camera.SensorWidthMm),
                ["sensorHeightMm"] = Num(rig.Camera.SensorHeightMm), ["pixelSizeUm"] = Num(rig.Camera.PixelSizeUm),
            });
            return RigFile.Write(dataFolder, rig, create: true, new RigParts(SmartTelescope: device), keepExistingParts: true);
        }

        var scopePart = scope is null ? null : WritePart(PartKind.Scope, scope, rig.Scope.Name, new Dictionary<string, string> { ["focalLengthMm"] = Num(rig.Scope.FocalLengthMm) });
        var cameraPart = camera is null ? null : WritePart(PartKind.Camera, camera, rig.Camera.Name, new Dictionary<string, string>
        {
            ["sensorWidthMm"] = Num(rig.Camera.SensorWidthMm), ["sensorHeightMm"] = Num(rig.Camera.SensorHeightMm),
            ["pixelSizeUm"] = Num(rig.Camera.PixelSizeUm), ["cooled"] = rig.Camera.Cooled ? "yes" : "no",
        });
        // The reducer goes into the Rig's own reducer section: the telescope part is shared and does not hold it.
        var extras = rig.Scope.ReducerFactor is { } factor
            ? new Dictionary<PartKind, ExtraEquipment> { [PartKind.Reducer] = new("Reducer", new Dictionary<string, string> { ["factor"] = Num(factor) }) }
            : null;
        return RigFile.Write(dataFolder, rig, create: true, new RigParts(Scope: scopePart, Camera: cameraPart), extras, keepExistingParts: true);
    }
}
