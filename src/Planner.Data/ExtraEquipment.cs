using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>
/// One field of an equipment part: its key in the file, its label, and what it holds. A number has the range the loader accepts; a choice
/// holds one of <see cref="Choices"/> (a yes or no field is a choice of "no" and "yes", stored as true or false).
/// </summary>
public sealed record PartField(
    string Key, string Label, string Unit, bool IsNumber, bool Required, double Min = 0, double Max = 0,
    IReadOnlyList<string>? Choices = null, bool IsBool = false, string Default = "");

/// <summary>
/// The values of an equipment part as typed in an editor (#322): its name and the fields of <see cref="ExtraFields.Of"/>, an empty value
/// meaning not set. A Rig also keeps optional parts the planning engine does not read (a reducer or flattener, a guide scope and camera,
/// a focuser, a flat panel, a power box) as sections of this shape; a reducer's factor replaces the telescope's own reducer.
/// </summary>
public sealed record ExtraEquipment(string Name, IReadOnlyDictionary<string, string> Values)
{
    public string ValueOf(string key) => Values.TryGetValue(key, out var v) ? v : "";
}

public static class ExtraFields
{
    /// <summary>The optional parts of a Rig, kept as sections beside the telescope, camera and filters.</summary>
    public static readonly PartKind[] Kinds =
    {
        PartKind.Reducer, PartKind.GuideScope, PartKind.GuideCamera, PartKind.Focuser, PartKind.FlatPanel, PartKind.PowerBox,
    };

    private static readonly string[] YesNo = { "no", "yes" };

    public static bool IsExtra(PartKind kind) => Array.IndexOf(Kinds, kind) >= 0;

    public static string Title(PartKind kind) => kind switch
    {
        PartKind.Scope => "Telescope", PartKind.Camera => "Camera", PartKind.FilterSet => "Filter set", PartKind.Mount => "Mount",
        PartKind.Rotator => "Rotator",
        PartKind.Reducer => "Reducer / flattener", PartKind.GuideScope => "Guide scope or OAG", PartKind.GuideCamera => "Guide camera",
        PartKind.Focuser => "Focuser", PartKind.FlatPanel => "Flat panel", PartKind.PowerBox => "Power box and dew heaters",
        PartKind.SmartTelescope => "Smart telescope", _ => kind.ToString(),
    };

    /// <summary>The fields a part of this kind holds besides its name (a filter set holds a list of filters instead).</summary>
    public static IReadOnlyList<PartField> Of(PartKind kind) => kind switch
    {
        PartKind.Scope => new[]
        {
            new PartField("focalLengthMm", "Focal length", "mm", true, true, RigFile.FocalLengthMm.Min, RigFile.FocalLengthMm.Max),
            new PartField("apertureMm", "Aperture", "mm", true, false, 1, 2000),
        },
        PartKind.Camera => new[]
        {
            new PartField("sensorWidthMm", "Sensor width", "mm", true, true, RigFile.SensorMm.Min, RigFile.SensorMm.Max),
            new PartField("sensorHeightMm", "Sensor height", "mm", true, true, RigFile.SensorMm.Min, RigFile.SensorMm.Max),
            new PartField("pixelSizeUm", "Pixel size", "µm", true, true, RigFile.PixelSizeUm.Min, RigFile.PixelSizeUm.Max),
            new PartField("cooled", "Cooled", "", false, false, Choices: YesNo, IsBool: true, Default: "no"),
            new PartField("darks", "Darks", "", false, false, Choices: new[] { "none", "shared", "perSession" }, Default: "none"),
            new PartField("flatDarkMinExposureSec", "Dark-flat threshold", "s", true, false, RigFile.FlatDarkMinExposureSec.Min, RigFile.FlatDarkMinExposureSec.Max, Default: "10"),
            new PartField("flatOffsetCorrection", "Flat offset correction", "", false, false, Choices: new[] { "synthetic", "biasFrames", "none" }, Default: "synthetic"),
            new PartField("ampGlow", "Amp glow", "", false, false, Choices: new[] { "none", "mild", "strong" }, Default: "none"),
        },
        PartKind.Reducer => new[]
        {
            new PartField("factor", "Factor", "x", true, true, RigFile.Reducer.Min, RigFile.Reducer.Max),
            new PartField("backfocusMm", "Backfocus", "mm", true, false, 0, 500),
        },
        PartKind.GuideScope => new[]
        {
            new PartField("focalLengthMm", "Focal length", "mm", true, true, RigFile.FocalLengthMm.Min, RigFile.FocalLengthMm.Max),
            new PartField("apertureMm", "Aperture", "mm", true, false, 1, 2000),
        },
        PartKind.GuideCamera => new[]
        {
            new PartField("pixelSizeUm", "Pixel size", "µm", true, true, RigFile.PixelSizeUm.Min, RigFile.PixelSizeUm.Max),
            new PartField("sensorWidthMm", "Sensor width", "mm", true, false, RigFile.SensorMm.Min, RigFile.SensorMm.Max),
            new PartField("sensorHeightMm", "Sensor height", "mm", true, false, RigFile.SensorMm.Min, RigFile.SensorMm.Max),
        },
        PartKind.FlatPanel => new[]
        {
            new PartField("maxBrightness", "Maximum brightness", "", true, false, 1, 100000),
            new PartField("cover", "Motorised cover", "", false, false, Choices: YesNo, IsBool: true, Default: "no"),
        },
        PartKind.PowerBox => new[] { new PartField("dewChannels", "Dew heater channels", "", true, false, 0, 32) },
        PartKind.SmartTelescope => new[]
        {
            new PartField("focalLengthMm", "Focal length", "mm", true, true, RigFile.FocalLengthMm.Min, RigFile.FocalLengthMm.Max),
            new PartField("apertureMm", "Aperture", "mm", true, false, 1, 2000),
            new PartField("sensorWidthMm", "Sensor width", "mm", true, true, RigFile.SensorMm.Min, RigFile.SensorMm.Max),
            new PartField("sensorHeightMm", "Sensor height", "mm", true, true, RigFile.SensorMm.Min, RigFile.SensorMm.Max),
            new PartField("pixelSizeUm", "Pixel size", "µm", true, true, RigFile.PixelSizeUm.Min, RigFile.PixelSizeUm.Max),
            new PartField("minAltitudeDeg", "Minimum altitude", "°", true, false, 0, 90),
            new PartField("mount", "Mount", "", false, false, Choices: new[] { "altAz", "altAzEqMode", "equatorial" }, Default: "altAz"),
        },
        _ => Array.Empty<PartField>(),
    };

    private static string Num(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>The problems with the typed values, in the form's words; empty when they can be written.</summary>
    public static IReadOnlyList<string> Problems(PartKind kind, ExtraEquipment value)
    {
        var problems = new List<string>();
        var title = Title(kind);
        if (string.IsNullOrWhiteSpace(value.Name))
            problems.Add($"{title}: the name is empty.");
        foreach (var field in Of(kind))
        {
            var text = value.ValueOf(field.Key).Trim();
            if (text.Length == 0)
            {
                if (field.Required)
                    problems.Add($"{title}: {field.Label.ToLowerInvariant()} is empty.");
                continue;
            }

            if (field.Choices is { } choices)
            {
                if (!choices.Contains(text, StringComparer.OrdinalIgnoreCase))
                    problems.Add($"{title}: {field.Label.ToLowerInvariant()} must be one of {string.Join(", ", choices)}.");
                continue;
            }

            if (!field.IsNumber)
                continue;
            if (!double.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                problems.Add($"{title}: {field.Label.ToLowerInvariant()} must be a number.");
            else if (number < field.Min || number > field.Max)
                problems.Add($"{title}: {field.Label.ToLowerInvariant()} must be from {Num(field.Min)} to {Num(field.Max)}.");
        }

        return problems;
    }

    /// <summary>Puts the name and the typed values into a JSON object (an existing one keeps the fields Asterly does not know).</summary>
    internal static void Fill(PartKind kind, JsonObject target, ExtraEquipment value)
    {
        target["name"] = value.Name.Trim();
        foreach (var field in Of(kind))
        {
            var text = value.ValueOf(field.Key).Trim();
            if (text.Length == 0)
                target.Remove(field.Key);
            else if (field.IsBool)
                target[field.Key] = string.Equals(text, "yes", StringComparison.OrdinalIgnoreCase);
            else if (field.Choices is { } choices)
                target[field.Key] = choices.First(c => string.Equals(c, text, StringComparison.OrdinalIgnoreCase));
            else if (field.IsNumber)
                target[field.Key] = double.Parse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture);
            else
                target[field.Key] = text;
        }
    }

    /// <summary>Reads the name and the fields from a resolved section; a value the file holds that is not usable is a file error.</summary>
    internal static ExtraEquipment Read(PartKind kind, JsonElement section)
    {
        var values = new Dictionary<string, string>();
        foreach (var field in Of(kind))
        {
            if (!JsonFields.Has(section, field.Key))
            {
                if (field.Required)
                    throw new DataFileException($"{field.Key} is missing");
                if (field.Default.Length > 0)
                    values[field.Key] = field.Default;
                continue;
            }

            values[field.Key] = field.IsBool
                ? (JsonFields.Bool(section, field.Key, false) ? "yes" : "no")
                : field.IsNumber
                    ? Num(JsonFields.Number(section, field.Key, field.Min, field.Max))
                    : JsonFields.String(section, field.Key);
        }

        var name = JsonFields.Has(section, "name") ? JsonFields.String(section, "name") : "";
        return new ExtraEquipment(name, values);
    }
}
