using System.Text.Json;
using System.Text.Json.Nodes;
using Planner.Engine;

namespace Planner.Data;

public static class RigFile
{
    // Flat-dark threshold default from docs/research/dark-flat-threshold.md (Siril: dark flats from about 10 s).
    public const double DefaultFlatDarkMinExposureSec = 10.0;

    // The ranges the loader accepts; the Rig editor checks its fields against the same ones (#146).
    public static readonly (double Min, double Max) FocalLengthMm = (1, 20000);
    public static readonly (double Min, double Max) Reducer = (0.1, 5);
    public static readonly (double Min, double Max) SensorMm = (0.1, 500);
    public static readonly (double Min, double Max) PixelSizeUm = (0.1, 100);
    public static readonly (double Min, double Max) FlatDarkMinExposureSec = (0, 3600);
    public static readonly (double Min, double Max) FlatExposureSec = (0.001, 3600);
    public static readonly (double Min, double Max) LightExposureSec = (0.1, 3600);
    public static readonly (double Min, double Max) GainOffset = (0, 10000);
    public static readonly (double Min, double Max) Binning = (1, 4);

    private static readonly Dictionary<string, DarksSetting> DarksNames = new()
    {
        ["none"] = DarksSetting.None, ["shared"] = DarksSetting.Shared, ["persession"] = DarksSetting.PerSession,
    };

    private static readonly Dictionary<string, FlatOffsetCorrection> OffsetNames = new()
    {
        ["synthetic"] = FlatOffsetCorrection.Synthetic, ["biasframes"] = FlatOffsetCorrection.BiasFrames,
        ["none"] = FlatOffsetCorrection.None,
    };

    private static readonly Dictionary<string, AmpGlow> AmpGlowNames = new()
    {
        ["none"] = AmpGlow.None, ["mild"] = AmpGlow.Mild, ["strong"] = AmpGlow.Strong,
    };

    private static readonly Dictionary<string, FlatsMethod> FlatsNames = new()
    {
        ["panel"] = FlatsMethod.Panel, ["sky"] = FlatsMethod.Sky,
    };

    private static readonly Dictionary<string, FilterKind> FilterNames = new()
    {
        ["narrowband"] = FilterKind.Narrowband, ["broadband"] = FilterKind.Broadband,
    };

    private static readonly Dictionary<string, FilterRole> RoleNames = new()
    {
        ["dualband"] = FilterRole.DualBand, ["siioiii"] = FilterRole.SiiOiii,
        ["lightpollution"] = FilterRole.LightPollution, ["uvircut"] = FilterRole.UvIrCut, ["other"] = FilterRole.Other,
    };

    /// <summary>Throws when the Rig's file was written by a newer Asterly, which this one never writes over (SYNC-013).</summary>
    public static void RefuseNewer(string dataFolder, string name) =>
        SchemaVersion.KeepNewer(Path.Combine(dataFolder, "rigs", name + ".json"));

    /// <summary>Reads &lt;dataFolder&gt;/rigs/&lt;name&gt;.json.</summary>
    public static Rig Load(string dataFolder, string name)
    {
        var path = Path.Combine(dataFolder, "rigs", name + ".json");
        if (!File.Exists(path))
            throw new DataFileException($"Rig file not found: {path}");

        try
        {
            return Parse(File.ReadAllText(path), (kind, part) => EquipmentLibrary.ReadText(dataFolder, kind, part));
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            throw new DataFileException($"{path}: {ex.Message}");
        }
    }

    /// <summary>A rig file name is also its name: letters, digits, "-" and "_", so it cannot point out of the rigs folder.</summary>
    public static bool IsValidName(string name) =>
        name.Length is > 0 and <= 64 && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>
    /// A Rig's name is its file name, and may hold single spaces inside it ("Esprit 100 ED"): never first or last, never twice in a row, and
    /// still no path character, so it cannot point out of the rigs folder.
    /// </summary>
    public static bool IsValidRigName(string name) =>
        name.Length is > 0 and <= 64 && name[0] != ' ' && name[^1] != ' ' && !name.Contains("  ")
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or ' ');

    public const string RigNameRule = "letters, digits, spaces, '-' and '_'";

    /// <summary>
    /// Reads one part file with the loader's rules (#322), as a Rig whose other sections are placeholders: the part's own values are in the
    /// section that belongs to its kind (Scope, Camera, Filters, Mount; for a rotator only HasRotator).
    /// </summary>
    public static Rig ReadPart(string dataFolder, PartKind kind, string part, string? overrideText = null)
    {
        var root = new JsonObject
        {
            ["schemaVersion"] = SchemaVersion.Supported,
            ["name"] = "part",
            ["scope"] = new JsonObject { ["name"] = "-", ["focalLengthMm"] = 100 },
            ["camera"] = new JsonObject { ["name"] = "-", ["sensorWidthMm"] = 1, ["sensorHeightMm"] = 1, ["pixelSizeUm"] = 1 },
            ["filters"] = new JsonArray(new JsonObject { ["name"] = "-", ["kind"] = "broadband" }),
            ["flatsMethod"] = "panel",
        };
        root[EquipmentLibrary.RigKey(kind)] = new JsonObject { ["part"] = part };
        try
        {
            return Parse(root.ToJsonString(), (k, n) => overrideText is not null && k == kind && n == part ? overrideText : EquipmentLibrary.ReadText(dataFolder, k, n));
        }
        catch (DataFileException ex)
        {
            throw new DataFileException($"{EquipmentLibrary.PathOf(dataFolder, kind, part)}: {ex.Message}");
        }
    }

    /// <summary>The part files the Rig file refers to (#322); a section written inline has none. Empty when the file cannot be read.</summary>
    public static RigParts ReadParts(string dataFolder, string name)
    {
        try
        {
            if (JsonNode.Parse(File.ReadAllText(Path.Combine(dataFolder, "rigs", name + ".json"))) is not JsonObject root)
                return new RigParts();

            string? Of(PartKind kind) => root[EquipmentLibrary.RigKey(kind)] is JsonObject section ? section["part"]?.GetValue<string>() : null;
            return new RigParts(
                Of(PartKind.Scope), Of(PartKind.Camera), Of(PartKind.FilterSet), Of(PartKind.Mount), Of(PartKind.Rotator),
                Of(PartKind.Reducer), Of(PartKind.GuideScope), Of(PartKind.GuideCamera), Of(PartKind.Focuser), Of(PartKind.FlatPanel), Of(PartKind.PowerBox),
                Of(PartKind.SmartTelescope));
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new RigParts();
        }
    }

    /// <summary>The optional equipment a Rig file names (reducer, guide scope and camera, focuser, flat panel, power box), parts resolved.</summary>
    public static IReadOnlyDictionary<PartKind, ExtraEquipment> ReadExtras(string dataFolder, string name)
    {
        var result = new Dictionary<PartKind, ExtraEquipment>();
        try
        {
            var text = File.ReadAllText(Path.Combine(dataFolder, "rigs", name + ".json"));
            using var document = JsonFields.Parse(text);
            foreach (var kind in ExtraFields.Kinds)
            {
                if (!document.RootElement.TryGetProperty(EquipmentLibrary.RigKey(kind), out var value) || value.ValueKind != JsonValueKind.Object)
                    continue;
                if (!JsonFields.Has(value, "part"))
                {
                    result[kind] = ExtraFields.Read(kind, value);
                    continue;
                }

                if (EquipmentLibrary.ReadText(dataFolder, kind, JsonFields.String(value, "part")) is { } partText)
                {
                    using var part = JsonFields.Parse(partText);
                    result[kind] = ExtraFields.Read(kind, part.RootElement);
                }
            }
        }
        catch (Exception ex) when (ex is DataFileException or JsonException or IOException or UnauthorizedAccessException)
        {
            // the Rig editor reports a file it cannot read when the Rig itself is loaded
        }

        return result;
    }

    /// <summary>Reads one extra part file with the loader's rules.</summary>
    public static ExtraEquipment ReadExtraPart(string dataFolder, PartKind kind, string part)
    {
        var text = EquipmentLibrary.ReadText(dataFolder, kind, part)
            ?? throw new DataFileException($"{EquipmentLibrary.PathOf(dataFolder, kind, part)}: there is no {EquipmentLibrary.Subfolder(kind)} part named {part}");
        try
        {
            using var document = JsonFields.Parse(text);
            return ExtraFields.Read(kind, document.RootElement);
        }
        catch (DataFileException ex)
        {
            throw new DataFileException($"{EquipmentLibrary.PathOf(dataFolder, kind, part)}: {ex.Message}");
        }
    }

    /// <summary>
    /// Saves a Rig into &lt;dataFolder&gt;/rigs/&lt;name&gt;.json, editing the file in place: fields Asterly does not know are kept, as are the
    /// unknown fields of a filter that keeps its name. The result is read back with the same loader the app uses, so a value the loader
    /// would refuse is refused here with the loader's message and nothing is written. A new Rig must not take the name of a file that exists.
    /// A section named in parts is kept as a part file in the equipment folder (created or updated, so every Rig that uses it changes
    /// with it) and the Rig file only refers to it (#322); the other sections stay inline.
    /// </summary>
    public static string Write(string dataFolder, Rig rig, bool create, RigParts? parts = null, IReadOnlyDictionary<PartKind, ExtraEquipment>? extras = null, bool keepExistingParts = false)
    {
        parts ??= new RigParts();
        extras ??= new Dictionary<PartKind, ExtraEquipment>();
        if (!IsValidRigName(rig.Name))
            throw new DataFileException($"Rig name '{rig.Name}' cannot be used for a file; use {RigNameRule}.");

        var path = Path.Combine(dataFolder, "rigs", rig.Name + ".json");
        if (create && File.Exists(path))
            throw new DataFileException($"There is already a Rig named {rig.Name}.");

        JsonObject root;
        try
        {
            root = !create && File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject();
        }
        catch (JsonException ex)
        {
            throw new DataFileException($"{path}: not valid JSON ({ex.Message}); fix or remove the file by hand first.");
        }

        var pending = new Dictionary<PartKind, (string File, JsonObject Content)>();

        // The object the section's values go into: its part file, or the Rig file's own section.
        JsonObject Target(PartKind kind)
        {
            var key = EquipmentLibrary.RigKey(kind);
            if (parts.Of(kind) is not { } part)
            {
                if (root[key] is JsonObject inline && !inline.ContainsKey("part"))
                    return inline;
                return (JsonObject)(root[key] = new JsonObject());
            }

            if (!IsValidName(part))
                throw new DataFileException($"Part name '{part}' cannot be used for a file; use letters, digits, '-' and '_'.");
            if (pending.TryGetValue(kind, out var known))
                return known.Content;
            if (keepExistingParts && File.Exists(EquipmentLibrary.PathOf(dataFolder, kind, part)))
                return new JsonObject();   // a part that exists is edited on the Parts tab; the Rig only refers to it

            JsonObject content;
            try
            {
                content = EquipmentLibrary.ReadText(dataFolder, kind, part) is { } text ? JsonNode.Parse(text) as JsonObject ?? new JsonObject() : new JsonObject();
            }
            catch (JsonException ex)
            {
                throw new DataFileException($"{EquipmentLibrary.PathOf(dataFolder, kind, part)}: not valid JSON ({ex.Message}); fix or remove the file by hand first.");
            }

            content["schemaVersion"] = SchemaVersion.Supported;
            pending[kind] = (part, content);
            return content;
        }

        void Refer(PartKind kind)
        {
            if (parts.Of(kind) is { } part)
                root[EquipmentLibrary.RigKey(kind)] = new JsonObject { ["part"] = part };
        }

        static void SetOptional(JsonObject target, string key, JsonNode? value, bool present)
        {
            if (present)
                target[key] = value;
            else
                target.Remove(key);
        }

        root["schemaVersion"] = SchemaVersion.Supported;
        root["name"] = rig.Name;

        // A smart telescope part stands for the telescope, camera and filters (CAT-006): the Rig only refers to it.
        if (parts.SmartTelescope is { } device)
        {
            if (!IsValidName(device) || !File.Exists(EquipmentLibrary.PathOf(dataFolder, PartKind.SmartTelescope, device)))
                throw new DataFileException($"There is no smart telescope part named {device}.");
            root["smartTelescope"] = new JsonObject { ["part"] = device };
            root.Remove("scope");
            root.Remove("camera");
            root.Remove("filters");
        }
        else
        {
            root.Remove("smartTelescope");
            WriteOptics();
        }

        void WriteOptics()
        {
            var scope = Target(PartKind.Scope);
            scope["name"] = rig.Scope.Name;
            scope["focalLengthMm"] = rig.Scope.FocalLengthMm;
            if (!extras.ContainsKey(PartKind.Reducer))
                SetOptional(scope, "reducer", rig.Scope.ReducerFactor, rig.Scope.ReducerFactor is not null);
            else if (parts.Scope is null)
                scope.Remove("reducer");   // an inline scope hands the reducer over to the reducer section; a shared scope part is left as it is
            Refer(PartKind.Scope);

            var camera = Target(PartKind.Camera);
            camera["name"] = rig.Camera.Name;
            camera["sensorWidthMm"] = rig.Camera.SensorWidthMm;
            camera["sensorHeightMm"] = rig.Camera.SensorHeightMm;
            camera["pixelSizeUm"] = rig.Camera.PixelSizeUm;
            camera["cooled"] = rig.Camera.Cooled;
            camera["darks"] = rig.Camera.Darks switch { DarksSetting.Shared => "shared", DarksSetting.PerSession => "perSession", _ => "none" };
            SetOptional(camera, "flatDarkMinExposureSec", rig.Camera.FlatDarkMinExposureSec,
                rig.Camera.FlatDarkMinExposureSec != DefaultFlatDarkMinExposureSec || camera.ContainsKey("flatDarkMinExposureSec"));
            camera["flatOffsetCorrection"] = rig.Camera.FlatOffsetCorrection switch
            {
                FlatOffsetCorrection.BiasFrames => "biasFrames", FlatOffsetCorrection.None => "none", _ => "synthetic",
            };
            SetOptional(camera, "ampGlow", rig.Camera.AmpGlow switch { AmpGlow.Mild => "mild", AmpGlow.Strong => "strong", _ => "none" },
                rig.Camera.AmpGlow != AmpGlow.None || camera.ContainsKey("ampGlow"));
            Refer(PartKind.Camera);

            // The filters live in the Rig file as a list, or in a filter set file as the list "filters" next to the set's name.
            JsonNode? oldList = parts.FilterSet is not null ? Target(PartKind.FilterSet)["filters"] : root["filters"];
            var oldFilters = (oldList as JsonArray)?.OfType<JsonObject>().ToList() ?? new List<JsonObject>();
            var filters = new JsonArray();
            foreach (var filter in rig.Filters)
            {
                var node = oldFilters.FirstOrDefault(o => o["name"]?.GetValue<string>() == filter.Name) is { } known
                    ? (JsonObject)known.DeepClone()
                    : new JsonObject();
                node["name"] = filter.Name;
                node["kind"] = filter.Kind == FilterKind.Narrowband ? "narrowband" : "broadband";
                node["role"] = filter.Role switch
                {
                    FilterRole.DualBand => "dualBand", FilterRole.SiiOiii => "siiOiii", FilterRole.LightPollution => "lightPollution",
                    FilterRole.UvIrCut => "uvIrCut", _ => "other",
                };
                SetOptional(node, "flatExposureSec", filter.FlatExposureSec, filter.FlatExposureSec is not null);
                SetOptional(node, "stationName", filter.StationName, !string.IsNullOrWhiteSpace(filter.StationName));
                node.Remove("ninaName");   // #340: the older name of stationName, dropped once the file is saved
                filters.Add(node);
            }

            if (parts.FilterSet is { } filterSet)
            {
                var set = Target(PartKind.FilterSet);
                set["name"] ??= filterSet;
                set["filters"] = filters;
                Refer(PartKind.FilterSet);
            }
            else
            {
                root["filters"] = filters;
            }
        }

        if (parts.Rotator is { } rotatorPart && rig.HasRotator)
        {
            Target(PartKind.Rotator)["name"] ??= rotatorPart;
            Refer(PartKind.Rotator);
        }
        else
        {
            root["rotator"] = rig.HasRotator;
        }

        if (parts.Mount is not null)
        {
            if (string.IsNullOrWhiteSpace(rig.Mount))
                throw new DataFileException("A mount kept as a part needs a name.");
            Target(PartKind.Mount)["name"] = rig.Mount.Trim();
            Refer(PartKind.Mount);
        }
        else
        {
            SetOptional(root, "mount", rig.Mount, !string.IsNullOrWhiteSpace(rig.Mount));
        }

        foreach (var kind in ExtraFields.Kinds)
        {
            if (!extras.TryGetValue(kind, out var extra))
            {
                root.Remove(EquipmentLibrary.RigKey(kind));   // not part of this Rig (a part file, if any, stays for other Rigs)
                continue;
            }

            if (ExtraFields.Problems(kind, extra) is { Count: > 0 } problems)
                throw new DataFileException(string.Join(" ", problems));
            ExtraFields.Fill(kind, Target(kind), extra);
            Refer(kind);
        }

        root["flatsMethod"] = rig.FlatsMethod == FlatsMethod.Sky ? "sky" : "panel";

        if (rig.Light is { IsEmpty: false } light)
        {
            var section = root["lightFrames"] as JsonObject ?? new JsonObject();
            root["lightFrames"] = section;
            SetOptional(section, "exposureSec", light.ExposureSec, light.ExposureSec is not null);
            SetOptional(section, "gain", light.Gain, light.Gain is not null);
            SetOptional(section, "offset", light.Offset, light.Offset is not null);
            SetOptional(section, "binning", light.Binning, light.Binning is not null);
        }
        else if (root["lightFrames"] is JsonObject old)
        {
            foreach (var key in new[] { "exposureSec", "gain", "offset", "binning" })
                old.Remove(key);
            if (old.Count == 0)
                root.Remove("lightFrames");
        }

        var text = FileText.Json(root);
        // The loader's own checks decide whether it is a valid Rig, reading the parts about to be written; a refusal changes no file.
        Parse(text, (kind, part) => pending.TryGetValue(kind, out var p) && p.File == part
            ? FileText.Json(p.Content)
            : EquipmentLibrary.ReadText(dataFolder, kind, part));

        foreach (var (kind, (file, content)) in pending)
            FileText.Replace(EquipmentLibrary.PathOf(dataFolder, kind, file), FileText.Json(content));
        FileText.Replace(path, text);
        return path;
    }

    /// <summary>
    /// Reads a Rig. A section written as <c>{ "part": "name" }</c> is read from the part file of that name through readPart (#322); a Rig
    /// with such a section cannot be read without it. A part file holds what the inline section holds, so the same rules check both.
    /// </summary>
    public static Rig Parse(string json, Func<PartKind, string, string?>? readPart = null)
    {
        using var document = JsonFields.Parse(json);
        var root = document.RootElement;
        SchemaVersion.Check(root);

        var opened = new List<JsonDocument>();
        try
        {
            // What a section stands for: the section itself, or the part file it points to; default when the Rig has no such key.
            JsonElement Resolve(PartKind kind)
            {
                if (!root.TryGetProperty(EquipmentLibrary.RigKey(kind), out var value))
                    return default;
                if (value.ValueKind != JsonValueKind.Object || !JsonFields.Has(value, "part"))
                    return value;

                var part = JsonFields.String(value, "part");
                var text = readPart?.Invoke(kind, part)
                    ?? throw new DataFileException($"{EquipmentLibrary.RigKey(kind)}: there is no {EquipmentLibrary.Subfolder(kind)} part named {part}");
                try
                {
                    var partDocument = JsonFields.Parse(text);
                    opened.Add(partDocument);
                    return partDocument.RootElement;
                }
                catch (DataFileException ex)
                {
                    throw new DataFileException($"{EquipmentLibrary.Subfolder(kind)}/{part}.json: {ex.Message}");
                }
            }

            var device = Resolve(PartKind.SmartTelescope);
            if (device.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Object))
                throw new DataFileException("smartTelescope is not an object");
            var scope = device.ValueKind == JsonValueKind.Object ? default : Resolve(PartKind.Scope);
            var camera = device.ValueKind == JsonValueKind.Object ? default : Resolve(PartKind.Camera);
            if (device.ValueKind != JsonValueKind.Object)
            {
                if (scope.ValueKind != JsonValueKind.Object)
                    throw new DataFileException("scope is missing or not an object");
                if (camera.ValueKind != JsonValueKind.Object)
                    throw new DataFileException("camera is missing or not an object");
            }

            var filterSet = device.ValueKind == JsonValueKind.Object ? default : Resolve(PartKind.FilterSet);
            var filterList = filterSet.ValueKind == JsonValueKind.Object && JsonFields.Has(filterSet, "filters") ? filterSet.GetProperty("filters") : filterSet;

            string? mount = null;
            var mountValue = Resolve(PartKind.Mount);
            if (mountValue.ValueKind == JsonValueKind.Object)
                mount = JsonFields.String(mountValue, "name");
            else if (mountValue.ValueKind != JsonValueKind.Undefined)
                mount = JsonFields.String(root, "mount");

            var rotatorValue = Resolve(PartKind.Rotator);
            var rotator = rotatorValue.ValueKind == JsonValueKind.Object
                ? JsonFields.String(rotatorValue, "name").Length > 0
                : JsonFields.Bool(root, "rotator", false);

            // The optional equipment is checked with the same rules; a reducer section replaces the telescope's own reducer.
            double? reducerFactor = null;
            foreach (var kind in ExtraFields.Kinds)
            {
                var section = Resolve(kind);
                if (section.ValueKind == JsonValueKind.Undefined)
                    continue;
                if (section.ValueKind != JsonValueKind.Object)
                    throw new DataFileException($"{EquipmentLibrary.RigKey(kind)} is not an object");
                try
                {
                    var extra = ExtraFields.Read(kind, section);
                    if (kind == PartKind.Reducer)
                        reducerFactor = double.Parse(extra.ValueOf("factor"), System.Globalization.CultureInfo.InvariantCulture);
                }
                catch (DataFileException ex)
                {
                    throw new DataFileException($"{EquipmentLibrary.RigKey(kind)}: {ex.Message}");
                }
            }

            if (device.ValueKind == JsonValueKind.Object)
            {
                var (deviceScope, deviceCamera, deviceFilters, smart) = SmartTelescopeOf(device);
                return new Rig(
                    JsonFields.String(root, "name"), deviceScope, deviceCamera, deviceFilters, rotator, mount,
                    JsonFields.Choice(root, "flatsMethod", FlatsNames), LightFramesOf(root), smart);
            }

            return new Rig(
                JsonFields.String(root, "name"),
                new Scope(
                    JsonFields.String(scope, "name"),
                    JsonFields.Number(scope, "focalLengthMm", FocalLengthMm.Min, FocalLengthMm.Max),
                    reducerFactor ?? (JsonFields.Has(scope, "reducer") ? JsonFields.Number(scope, "reducer", Reducer.Min, Reducer.Max) : null)),
                new Camera(
                    JsonFields.String(camera, "name"),
                    JsonFields.Number(camera, "sensorWidthMm", SensorMm.Min, SensorMm.Max),
                    JsonFields.Number(camera, "sensorHeightMm", SensorMm.Min, SensorMm.Max),
                    JsonFields.Number(camera, "pixelSizeUm", PixelSizeUm.Min, PixelSizeUm.Max),
                    JsonFields.Bool(camera, "cooled", false),
                    JsonFields.Choice(camera, "darks", DarksNames, DarksSetting.None),
                    JsonFields.Has(camera, "flatDarkMinExposureSec")
                        ? JsonFields.Number(camera, "flatDarkMinExposureSec", FlatDarkMinExposureSec.Min, FlatDarkMinExposureSec.Max)
                        : DefaultFlatDarkMinExposureSec,
                    JsonFields.Choice(camera, "flatOffsetCorrection", OffsetNames, FlatOffsetCorrection.Synthetic),
                    JsonFields.Choice(camera, "ampGlow", AmpGlowNames, AmpGlow.None)),
                Filters(filterList),
                rotator,
                mount,
                JsonFields.Choice(root, "flatsMethod", FlatsNames),
                LightFramesOf(root));
        }
        finally
        {
            foreach (var part in opened)
                part.Dispose();
        }
    }

    private static readonly Dictionary<string, SmartMount> SmartMountNames = new()
    {
        ["altaz"] = SmartMount.AltAz, ["altazeqmode"] = SmartMount.AltAzEqMode, ["equatorial"] = SmartMount.Equatorial,
    };

    /// <summary>
    /// A smart telescope part as the Rig's telescope, camera and filters (CAT-006). Its built-in filters are its filter list; with none,
    /// the Rig has one broadband "No filter", as a Rig lists at least one.
    /// </summary>
    private static (Scope, Camera, List<Filter>, SmartTelescope) SmartTelescopeOf(JsonElement device)
    {
        try
        {
            var name = JsonFields.String(device, "name");
            var scope = new Scope(name, JsonFields.Number(device, "focalLengthMm", FocalLengthMm.Min, FocalLengthMm.Max), null);
            var camera = new Camera(
                name,
                JsonFields.Number(device, "sensorWidthMm", SensorMm.Min, SensorMm.Max),
                JsonFields.Number(device, "sensorHeightMm", SensorMm.Min, SensorMm.Max),
                JsonFields.Number(device, "pixelSizeUm", PixelSizeUm.Min, PixelSizeUm.Max),
                false, DarksSetting.None, DefaultFlatDarkMinExposureSec, FlatOffsetCorrection.Synthetic);
            var filters = JsonFields.Has(device, "filters") && device.GetProperty("filters").GetArrayLength() > 0
                ? Filters(device.GetProperty("filters"))
                : new List<Filter> { new("No filter", FilterKind.Broadband) };
            var minAltitude = JsonFields.Has(device, "minAltitudeDeg") ? JsonFields.Number(device, "minAltitudeDeg", 0, 90) : (double?)null;
            return (scope, camera, filters, new SmartTelescope(name, minAltitude, JsonFields.Choice(device, "mount", SmartMountNames, SmartMount.AltAz)));
        }
        catch (Exception ex) when (ex is DataFileException or InvalidOperationException)
        {
            throw new DataFileException($"smartTelescope: {ex.Message}");
        }
    }

    private static LightFrames? LightFramesOf(JsonElement root)
    {
        if (!JsonFields.Has(root, "lightFrames"))
            return null;

        var section = JsonFields.Object(root, "lightFrames");
        int? Whole(string key, (double Min, double Max) range)
        {
            if (!JsonFields.Has(section, key))
                return null;
            var value = JsonFields.Number(section, key, range.Min, range.Max);
            return value == Math.Floor(value) ? (int)value : throw new DataFileException($"lightFrames.{key} must be a whole number");
        }

        var light = new LightFrames(
            JsonFields.Has(section, "exposureSec") ? JsonFields.Number(section, "exposureSec", LightExposureSec.Min, LightExposureSec.Max) : null,
            Whole("gain", GainOffset), Whole("offset", GainOffset), Whole("binning", Binning));
        return light.IsEmpty ? null : light;
    }

    private static List<Filter> Filters(JsonElement list)
    {
        if (list.ValueKind != JsonValueKind.Array)
            throw new DataFileException("filters is missing or not a list");

        var filters = list
            .EnumerateArray()
            .Select(f => new Filter(
                JsonFields.String(f, "name"),
                JsonFields.Choice(f, "kind", FilterNames),
                JsonFields.Choice(f, "role", RoleNames, FilterRole.Other),
                JsonFields.Has(f, "flatExposureSec") ? JsonFields.Number(f, "flatExposureSec", FlatExposureSec.Min, FlatExposureSec.Max) : null,
                // #340: stationName, or the older ninaName in a file not saved since.
                JsonFields.Has(f, "stationName") ? JsonFields.String(f, "stationName") : JsonFields.Has(f, "ninaName") ? JsonFields.String(f, "ninaName") : null))
            .ToList();

        return filters.Count > 0 ? filters : throw new DataFileException("filters is empty; list at least one filter");
    }
}
