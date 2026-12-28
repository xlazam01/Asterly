using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Data;

/// <summary>
/// One entry of the parts catalogue (#342): its stable id, category, vendor and model, the data sheet it was written from and the date
/// that was checked, and its category fields as the file holds them. A generic entry (a generic 0.8x reducer) has no data sheet.
/// </summary>
public sealed record CatalogueEntry(
    string Id, string Category, string Vendor, string Model, string? DataSheet, string? Checked, bool Generic, JsonObject Fields)
{
    /// <summary>"Askar FRA400"; a generic entry is its model alone.</summary>
    public string Title => Generic || Vendor.Length == 0 ? Model : $"{Vendor} {Model}";

    public double? Number(string key) => Fields[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    public string? Text(string key) => Fields[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public bool? Flag(string key) => Fields[key] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;
}

/// <summary>Where a part came from (CAT-003): the catalogue entry, the catalogue version, and the part's values as they were copied.</summary>
public sealed record CatalogueOrigin(string Id, string Version, IReadOnlyDictionary<string, string> Values);

/// <summary>
/// The parts catalogue (#342, docs/parts-catalogue.md): read-only, one JSON file per category in <c>catalogue/parts/</c>, shipped inside
/// the app. Picking an entry copies it into the user's Parts (<see cref="ToPart"/>); the planning engine never reads the catalogue.
/// </summary>
public sealed class PartsCatalogue
{
    public const string RequestFormUrl = "https://github.com/xlazam01/Asterly/issues/new?template=catalogue-request.yml";

    public static readonly IReadOnlyList<string> CategoryOrder = new[]
    {
        "telescope", "reducer", "camera", "sensor", "filter", "filterWheel", "smartTelescope", "mount", "guiding", "support",
    };

    private static readonly Lazy<PartsCatalogue> ShippedCatalogue = new(() => Parse(ShippedFiles()));

    private readonly Dictionary<string, CatalogueEntry> _byId;

    private PartsCatalogue(string version, IReadOnlyList<CatalogueEntry> entries)
    {
        Version = version;
        Entries = entries;
        _byId = entries.GroupBy(e => e.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
    }

    /// <summary>The catalogue version every file carries ("2026.11.1").</summary>
    public string Version { get; }

    public IReadOnlyList<CatalogueEntry> Entries { get; }

    /// <summary>The catalogue shipped with this build.</summary>
    public static PartsCatalogue Shipped => ShippedCatalogue.Value;

    public CatalogueEntry? Find(string id) => _byId.TryGetValue(id, out var entry) ? entry : null;

    public static string CategoryTitle(string category) => category switch
    {
        "telescope" => "Telescopes and lenses", "reducer" => "Reducers and correctors", "camera" => "Cameras", "sensor" => "Sensors",
        "filter" => "Filters", "filterWheel" => "Filter wheels and drawers", "smartTelescope" => "Smart telescopes", "mount" => "Mounts",
        "guiding" => "Guide scopes and OAGs", "support" => "Focusers, rotators, power", _ => category,
    };

    /// <summary>The files shipped in the assembly, by file name.</summary>
    public static IReadOnlyList<(string File, string Text)> ShippedFiles()
    {
        var assembly = typeof(PartsCatalogue).Assembly;
        var files = new List<(string, string)>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("parts/", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var reader = new StreamReader(stream);
            files.Add((name["parts/".Length..], reader.ReadToEnd()));
        }

        return files;
    }

    /// <summary>Reads the files; an entry the checks would refuse is still read (the checks run in CI, <see cref="Problems"/>).</summary>
    public static PartsCatalogue Parse(IEnumerable<(string File, string Text)> files)
    {
        var entries = new List<CatalogueEntry>();
        var version = "";
        foreach (var (_, text) in files)
        {
            if (JsonNode.Parse(text) is not JsonObject root)
                continue;
            version = root["version"]?.GetValue<string>() ?? version;
            var category = root["category"]?.GetValue<string>() ?? "";
            foreach (var item in (root["entries"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var fields = (JsonObject)item.DeepClone();
                string? Take(string key)
                {
                    var value = fields[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
                    fields.Remove(key);
                    return value;
                }

                var generic = fields["generic"] is JsonValue g && g.TryGetValue<bool>(out var isGeneric) && isGeneric;
                fields.Remove("generic");
                fields.Remove("alsoFrom");
                entries.Add(new CatalogueEntry(Take("id") ?? "", category, Take("vendor") ?? "", Take("model") ?? "", Take("dataSheet"), Take("checked"), generic, fields));
            }
        }

        var order = CategoryOrder.Select((c, i) => (c, i)).ToDictionary(x => x.c, x => x.i);
        return new PartsCatalogue(version, entries
            .OrderBy(e => order.TryGetValue(e.Category, out var i) ? i : 99)
            .ThenBy(e => e.Generic)
            .ThenBy(e => e.Vendor, StringComparer.OrdinalIgnoreCase)
            .ThenBy(e => e.Model, StringComparer.OrdinalIgnoreCase)
            .ToList());
    }

    // ---- What a kind of part can be filled from --------------------------------------------------------------------------------

    /// <summary>The catalogue categories that fill a part of this kind (docs/parts-catalogue.md, "What each category becomes").</summary>
    public static IReadOnlyList<string> CategoriesFor(PartKind kind) => kind switch
    {
        PartKind.Scope => new[] { "telescope" },
        PartKind.Reducer => new[] { "reducer" },
        PartKind.Camera or PartKind.GuideCamera => new[] { "camera", "sensor" },
        PartKind.FilterSet => new[] { "filter", "filterWheel" },
        PartKind.SmartTelescope => new[] { "smartTelescope" },
        PartKind.Mount => new[] { "mount" },
        PartKind.GuideScope => new[] { "guiding" },
        _ => new[] { "support" },
    };

    private static string? SupportType(PartKind kind) => kind switch
    {
        PartKind.Focuser => "focuser", PartKind.Rotator => "rotator", PartKind.PowerBox => "powerBox", PartKind.FlatPanel => "flatPanel", _ => null,
    };

    /// <summary>The entries that can fill a part of this kind.</summary>
    public IEnumerable<CatalogueEntry> For(PartKind kind)
    {
        var categories = CategoriesFor(kind);
        var support = SupportType(kind);
        return Entries.Where(e => categories.Contains(e.Category) && (e.Category != "support" || e.Text("type") == support));
    }

    /// <summary>
    /// The entries of a kind that match the search text (every word in the vendor or model, ignoring case, spaces and dashes), and the
    /// category and vendor when given (CAT-002).
    /// </summary>
    public IReadOnlyList<CatalogueEntry> Search(PartKind kind, string? text, string? category = null, string? vendor = null)
    {
        static string Squash(string s) => new(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        var words = (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Squash).Where(w => w.Length > 0).ToList();
        return For(kind)
            .Where(e => category is null || e.Category == category)
            .Where(e => vendor is null || string.Equals(e.Vendor, vendor, StringComparison.OrdinalIgnoreCase))
            .Where(e =>
            {
                var hay = Squash(e.Vendor + e.Model);
                return words.All(hay.Contains);
            })
            .ToList();
    }

    // ---- Values ------------------------------------------------------------------------------------------------------------------

    private static string Num(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>
    /// A value of an entry, with what the catalogue derives: a camera's missing values from the sensor it names, a pixel size from the
    /// sensor width over the horizontal resolution, a sensor size from the resolution times the pixel size.
    /// </summary>
    public double? Value(CatalogueEntry entry, string key)
    {
        var sensor = entry.Text("sensor") is { } sensorId ? Find(sensorId) : null;
        double? Raw(string k) => entry.Number(k) ?? sensor?.Number(k);

        // A smart telescope's maker often gives the field of view and the focal length instead of the sensor size.
        double? FromField(int axis) =>
            entry.Fields["fieldOfViewDeg"] is JsonArray fov && fov.Count == 2 && fov[axis] is JsonValue a && a.TryGetValue<double>(out var deg)
            && entry.Number("focalLengthMm") is { } f
                ? Math.Round(2 * f * Math.Tan(deg * Math.PI / 360), 2)
                : null;
        switch (key)
        {
            case "pixelSizeUm":
                return Raw("pixelSizeUm") ?? (Raw("sensorWidthMm") is { } w && Raw("resolutionX") is { } rx && rx > 0 ? Math.Round(w * 1000 / rx, 2) : null);
            case "sensorWidthMm":
                return Raw("sensorWidthMm") ?? (Raw("resolutionX") is { } x && Raw("pixelSizeUm") is { } px ? Math.Round(x * px / 1000, 2) : FromField(0));
            case "sensorHeightMm":
                return Raw("sensorHeightMm") ?? (Raw("resolutionY") is { } y && Raw("pixelSizeUm") is { } py ? Math.Round(y * py / 1000, 2) : FromField(1));
            default:
                return Raw(key);
        }
    }

    /// <summary>The key values shown on a row of the picker (CAT-002), e.g. "400 mm · 72 mm · f/5.6".</summary>
    public string KeyValues(CatalogueEntry entry)
    {
        var parts = new List<string>();
        void Add(string? text)
        {
            if (!string.IsNullOrEmpty(text))
                parts.Add(text);
        }

        string? Mm(string key, string unit = "mm") => Value(entry, key) is { } v ? $"{Num(v)} {unit}" : null;
        switch (entry.Category)
        {
            case "telescope":
            case "guiding":
                Add(Mm("focalLengthMm"));
                Add(Mm("apertureMm") is { } aperture ? "Ø " + aperture : null);
                if (Value(entry, "focalLengthMm") is { } f && Value(entry, "apertureMm") is { } a && a > 0)
                    Add($"f/{(f / a).ToString("0.#", CultureInfo.InvariantCulture)}");
                else if (entry.Number("fNumber") is { } fNumber)
                    Add($"f/{Num(fNumber)}");
                if (entry.Category == "guiding" && entry.Text("type") == "oag")
                    Add("off-axis guider");
                break;
            case "reducer":
                Add(Value(entry, "factor") is { } factor ? $"{Num(factor)}x" : null);
                Add(Mm("backfocusMm") is { } bf ? "backfocus " + bf : null);
                break;
            case "camera":
            case "sensor":
            case "smartTelescope":
                if (entry.Category == "smartTelescope")
                    Add(Mm("focalLengthMm"));
                if (Value(entry, "sensorWidthMm") is { } w && Value(entry, "sensorHeightMm") is { } h)
                    Add($"{Num(w)} × {Num(h)} mm");
                Add(Value(entry, "pixelSizeUm") is { } px ? $"{Num(px)} µm" : null);
                Add(entry.Text("colour") ?? (entry.Text("sensor") is { } s ? Find(s)?.Text("colour") : null));
                if (entry.Flag("cooled") == true)
                    Add("cooled");
                break;
            case "filter":
                foreach (var band in (entry.Fields["bands"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                {
                    var line = band["line"]?.GetValue<string>() ?? "";
                    var width = band["widthNm"] is JsonValue wv && wv.TryGetValue<double>(out var wd) ? $" {Num(wd)} nm" : "";
                    Add(line + width);
                }

                break;
            case "filterWheel":
                Add(entry.Number("slots") is { } slots ? $"{Num(slots)} slots" : null);
                Add(entry.Text("size"));
                break;
            case "mount":
                Add(entry.Text("type") is { } type ? Words(type) : null);
                Add(entry.Number("payloadKg") is { } kg ? $"{Num(kg)} kg" : null);
                break;
            case "support":
                Add(entry.Text("type") is { } supportType ? Words(supportType) : null);
                break;
        }

        return string.Join(" · ", parts);
    }

    private static string Words(string token) => token switch
    {
        "germanEq" => "German equatorial", "strainWave" => "strain wave", "altAz" => "alt-az", "altAzEq" => "alt-az / EQ",
        "powerBox" => "power box", "flatPanel" => "flat panel", _ => token,
    };

    /// <summary>
    /// The part a pick writes (CAT-003): the name and the fields of <see cref="ExtraFields.Of"/> from the entry, the kind's defaults for
    /// the rest, and for a filter its one filter line. A sensor fills every value but the name. A value the entry does not give is empty.
    /// </summary>
    public PartData ToPart(CatalogueEntry entry, PartKind kind)
    {
        var empty = PartData.Empty(kind);
        var values = new Dictionary<string, string>(empty.Values);
        foreach (var field in ExtraFields.Of(kind))
        {
            if (field.IsBool)
            {
                if (entry.Flag(field.Key) is { } flag)
                    values[field.Key] = flag ? "yes" : "no";
                continue;
            }

            if (field.Key == "mount" && entry.Text("mount") is { } mount)
                values[field.Key] = mount;
            else if (field.IsNumber && Value(entry, field.Key) is { } number)
                values[field.Key] = Num(number);
        }

        var name = entry.Category == "sensor" ? "" : entry.Title;
        var filters = new List<FilterLine>();
        if (entry.Category == "filter")
            filters.Add(FilterLineOf(entry));
        else if (entry.Category == "smartTelescope")
            foreach (var builtIn in (entry.Fields["filters"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var (filterKind, role) = KindAndRole(builtIn["type"]?.GetValue<string>() ?? "other");
                filters.Add(new FilterLine(builtIn["name"]?.GetValue<string>() ?? "Filter", "", filterKind, role, "", entry.Id));
            }

        return new PartData(name, values, filters, new CatalogueOrigin(entry.Id, Version, OriginValues(kind, values)));
    }

    /// <summary>The values a part keeps as "copied from the catalogue": the fields the entry gave, not the kind's defaults.</summary>
    private IReadOnlyDictionary<string, string> OriginValues(PartKind kind, IReadOnlyDictionary<string, string> values)
    {
        var defaults = PartData.Empty(kind).Values;
        return values.Where(v => !defaults.TryGetValue(v.Key, out var d) || d != v.Value || v.Key == "mount")
            .ToDictionary(v => v.Key, v => v.Value);
    }

    /// <summary>The filter line a catalogue filter becomes: its model as the name, its kind and role from its type.</summary>
    public static FilterLine FilterLineOf(CatalogueEntry entry)
    {
        var (kind, role) = KindAndRole(entry.Text("type") ?? "other");
        return new FilterLine(entry.Model, "", kind, role, "", entry.Id);
    }

    private static (string Kind, string Role) KindAndRole(string type) => type switch
    {
        "uvIrCut" => ("broadband", "uvIrCut"),
        "lightPollution" => ("broadband", "lightPollution"),
        "dualBand" or "triBand" or "quadBand" => ("narrowband", "dualBand"),
        "narrowband" => ("narrowband", "other"),
        _ => ("broadband", "other"),
    };

    /// <summary>
    /// What a newer catalogue changed in the entry a part was copied from (CAT-005): field, the copied value and the catalogue's value
    /// now. Empty when the entry is gone, or when it gives the same values.
    /// </summary>
    public IReadOnlyList<(string Key, string Was, string Now)> Changes(CatalogueOrigin origin, PartKind kind)
    {
        if (origin.Version == Version || Find(origin.Id) is not { } entry)
            return Array.Empty<(string, string, string)>();
        var now = ToPart(entry, kind).Origin!.Values;
        return now.Keys.Union(origin.Values.Keys)
            .Select(k => (Key: k, Was: origin.Values.TryGetValue(k, out var w) ? w : "", Now: now.TryGetValue(k, out var n) ? n : ""))
            .Where(c => c.Was != c.Now)
            .OrderBy(c => c.Key, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>The Catalogue request issue form, prefilled with what the user typed (CAT-008). The app opens it; it sends nothing.</summary>
    public static string RequestUrl(string? searchText, PartKind kind)
    {
        var category = CategoriesFor(kind)[0];
        var url = $"{RequestFormUrl}&category={Uri.EscapeDataString(CategoryTitle(category))}";
        var text = (searchText ?? "").Trim();
        return text.Length == 0 ? url : $"{url}&model={Uri.EscapeDataString(text)}&title={Uri.EscapeDataString("Catalogue request: " + text)}";
    }

    // ---- Checks (CAT-001) --------------------------------------------------------------------------------------------------------

    private static readonly Dictionary<string, string> FileCategories = new()
    {
        ["sensors.json"] = "sensor", ["cameras.json"] = "camera", ["telescopes.json"] = "telescope", ["reducers.json"] = "reducer",
        ["filters.json"] = "filter", ["filterwheels.json"] = "filterWheel", ["smart-telescopes.json"] = "smartTelescope",
        ["mounts.json"] = "mount", ["guiding.json"] = "guiding", ["support.json"] = "support",
    };

    private static readonly string[] Common = { "id", "vendor", "model", "dataSheet", "checked", "generic", "alsoFrom" };

    private static readonly Dictionary<string, string[]> Keys = new()
    {
        ["sensor"] = new[] { "colour", "bayer", "resolutionX", "resolutionY", "pixelSizeUm", "sensorWidthMm", "sensorHeightMm", "adcBits" },
        ["camera"] = new[] { "kind", "sensor", "colour", "resolutionX", "resolutionY", "pixelSizeUm", "sensorWidthMm", "sensorHeightMm", "adcBits", "cooled", "coolingDeltaC", "backfocusMm" },
        ["telescope"] = new[] { "type", "apertureMm", "focalLengthMm", "fNumber", "imageCircleMm", "backfocusMm", "reducers" },
        ["reducer"] = new[] { "type", "factor", "backfocusMm", "imageCircleMm", "fits" },
        ["filter"] = new[] { "type", "bands", "sizes" },
        ["filterWheel"] = new[] { "type", "slots", "size" },
        ["smartTelescope"] = new[] { "apertureMm", "focalLengthMm", "sensor", "resolutionX", "resolutionY", "pixelSizeUm", "sensorWidthMm", "sensorHeightMm", "mount", "filters", "longestSubSec", "mosaic", "fieldOfViewDeg", "minAltitudeDeg" },
        ["mount"] = new[] { "type", "payloadKg", "goTo" },
        ["guiding"] = new[] { "type", "apertureMm", "focalLengthMm" },
        ["support"] = new[] { "type" },
    };

    private static readonly Dictionary<string, string[]> Types = new()
    {
        ["camera.kind"] = new[] { "astro", "guide", "planetary", "dslr", "mirrorless" },
        ["telescope.type"] = new[] { "refractor", "newtonian", "sct", "rasa", "rc", "maksutov", "petzval", "lens" },
        ["reducer.type"] = new[] { "reducer", "flattener", "reducerFlattener", "comaCorrector", "corrector" },
        ["filter.type"] = new[] { "uvIrCut", "lightPollution", "dualBand", "triBand", "quadBand", "narrowband", "L", "R", "G", "B" },
        ["filterWheel.type"] = new[] { "wheel", "drawer" },
        ["smartTelescope.mount"] = new[] { "altAz", "altAzEqMode", "equatorial" },
        ["mount.type"] = new[] { "tracker", "germanEq", "strainWave", "altAz", "altAzEq" },
        ["guiding.type"] = new[] { "guideScope", "oag" },
        ["support.type"] = new[] { "focuser", "rotator", "powerBox", "flatPanel" },
        ["colour"] = new[] { "colour", "mono" },
    };

    private static readonly Dictionary<string, (double Min, double Max)> Ranges = new()
    {
        ["pixelSizeUm"] = (1, 25), ["focalLengthMm"] = (10, 5000), ["apertureMm"] = (10, 1000), ["factor"] = (0.2, 2),
        ["sensorWidthMm"] = (1, 100), ["sensorHeightMm"] = (1, 100), ["resolutionX"] = (100, 20000), ["resolutionY"] = (100, 20000),
        ["adcBits"] = (8, 16), ["backfocusMm"] = (0, 300), ["imageCircleMm"] = (5, 120), ["coolingDeltaC"] = (5, 60),
        ["payloadKg"] = (0.5, 200), ["slots"] = (1, 12), ["minAltitudeDeg"] = (0, 90), ["longestSubSec"] = (1, 3600), ["fNumber"] = (0.9, 40),
    };

    /// <summary>Every problem with the catalogue files (CAT-001), in plain words; empty when they pass.</summary>
    public static IReadOnlyList<string> Problems(IReadOnlyList<(string File, string Text)> files)
    {
        var problems = new List<string>();
        var versions = new HashSet<string>(StringComparer.Ordinal);
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (file, text) in files)
        {
            JsonObject? root;
            try
            {
                root = JsonNode.Parse(text) as JsonObject;
            }
            catch (JsonException ex)
            {
                problems.Add($"{file}: not valid JSON ({ex.Message})");
                continue;
            }

            if (root is null)
            {
                problems.Add($"{file}: not a JSON object");
                continue;
            }

            if (!FileCategories.TryGetValue(file, out var expected))
                problems.Add($"{file}: not a catalogue file name ({string.Join(", ", FileCategories.Keys)})");
            var category = root["category"]?.GetValue<string>() ?? "";
            if (expected is not null && category != expected)
                problems.Add($"{file}: category is '{category}', expected '{expected}'");
            versions.Add(root["version"]?.GetValue<string>() ?? "(none)");
            foreach (var key in root.Select(p => p.Key).Except(new[] { "version", "category", "entries" }))
                problems.Add($"{file}: unknown field '{key}'");

            foreach (var entry in (root["entries"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
            {
                var id = entry["id"] is JsonValue idValue && idValue.TryGetValue<string>(out var s) ? s : "";
                var where = $"{file}: {(id.Length > 0 ? id : "an entry")}";
                if (id.Length == 0 || !id.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-'))
                    problems.Add($"{where}: the id must be lower case letters, digits and '-'");
                else if (!ids.TryAdd(id, file))
                    problems.Add($"{where}: the id is also used in {ids[id]}");
                foreach (var key in new[] { "vendor", "model" })
                    if (entry[key] is not JsonValue v || !v.TryGetValue<string>(out var t) || t.Trim().Length == 0)
                        problems.Add($"{where}: {key} is missing");
                var generic = entry["generic"] is JsonValue gv && gv.TryGetValue<bool>(out var g) && g;
                if (!generic)
                {
                    if (entry["dataSheet"] is not JsonValue ds || !ds.TryGetValue<string>(out var url) || !url.StartsWith("https://", StringComparison.Ordinal) && !url.StartsWith("http://", StringComparison.Ordinal))
                        problems.Add($"{where}: dataSheet must be the URL of the data sheet");
                    if (entry["checked"] is not JsonValue cv || !cv.TryGetValue<string>(out var date) || !DateOnly.TryParseExact(date, "yyyy-MM-dd", out _))
                        problems.Add($"{where}: checked must be the date the data sheet was checked (yyyy-MM-dd)");
                }

                foreach (var other in (entry["alsoFrom"] as JsonArray ?? new JsonArray()))
                    if (other is not JsonValue av || !av.TryGetValue<string>(out var also) || !also.StartsWith("https://", StringComparison.Ordinal) && !also.StartsWith("http://", StringComparison.Ordinal))
                        problems.Add($"{where}: alsoFrom must list URLs");

                if (!Keys.TryGetValue(category, out var allowed))
                    continue;
                foreach (var key in entry.Select(p => p.Key).Except(Common).Except(allowed))
                    problems.Add($"{where}: unknown field '{key}'");
                foreach (var (key, value) in entry)
                {
                    if (Ranges.TryGetValue(key, out var range))
                    {
                        if (value is not JsonValue nv || !nv.TryGetValue<double>(out var number))
                            problems.Add($"{where}: {key} must be a number");
                        else if (number < range.Min || number > range.Max)
                            problems.Add($"{where}: {key} {Num(number)} is outside {Num(range.Min)} to {Num(range.Max)}");
                    }

                    var typeKey = Types.ContainsKey($"{category}.{key}") ? $"{category}.{key}" : key == "colour" ? "colour" : null;
                    if (typeKey is not null && (value is not JsonValue tv || !tv.TryGetValue<string>(out var token) || !Types[typeKey].Contains(token)))
                        problems.Add($"{where}: {key} must be one of {string.Join(", ", Types[typeKey])}");
                }

                if (category == "filter")
                    foreach (var band in (entry["bands"] as JsonArray ?? new JsonArray()).OfType<JsonObject>())
                    {
                        foreach (var (key, min, max) in new[] { ("centreNm", 300.0, 1100.0), ("widthNm", 1.0, 200.0), ("fromNm", 300.0, 1100.0), ("toNm", 300.0, 1100.0) })
                            if (band[key] is JsonValue bv && bv.TryGetValue<double>(out var nm) && (nm < min || nm > max))
                                problems.Add($"{where}: band {key} {Num(nm)} is outside {Num(min)} to {Num(max)}");
                    }

                double? N(string key) => entry[key] is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;
                static bool Near(double a, double b, double share) => Math.Abs(a - b) <= share * Math.Max(Math.Abs(a), Math.Abs(b));
                if (N("resolutionX") is { } rx && N("pixelSizeUm") is { } px && N("sensorWidthMm") is { } w && !Near(rx * px / 1000, w, 0.02))
                    problems.Add($"{where}: sensor width {Num(w)} mm is not resolution {Num(rx)} times pixel {Num(px)} µm ({Num(rx * px / 1000)} mm)");
                if (N("resolutionY") is { } ry && N("pixelSizeUm") is { } py && N("sensorHeightMm") is { } h && !Near(ry * py / 1000, h, 0.02))
                    problems.Add($"{where}: sensor height {Num(h)} mm is not resolution {Num(ry)} times pixel {Num(py)} µm ({Num(ry * py / 1000)} mm)");
                if (N("focalLengthMm") is { } f && N("apertureMm") is { } a && N("fNumber") is { } fn && !Near(f / a, fn, 0.03))
                    problems.Add($"{where}: f/{Num(fn)} is not focal length {Num(f)} over aperture {Num(a)} (f/{Num(f / a)})");
            }
        }

        if (versions.Count > 1)
            problems.Add($"the files carry different versions: {string.Join(", ", versions.OrderBy(v => v, StringComparer.Ordinal))}");

        // References: a camera's sensor, a telescope's reducers, a reducer's telescopes.
        var catalogue = Parse(files);
        foreach (var entry in catalogue.Entries)
        {
            if (entry.Text("sensor") is { } sensorId)
            {
                if (catalogue.Find(sensorId) is not { Category: "sensor" } sensor)
                    problems.Add($"{entry.Id}: sensor '{sensorId}' is not a sensor entry");
                else
                {
                    foreach (var key in new[] { "resolutionX", "resolutionY" })
                        if (entry.Number(key) is { } mine && sensor.Number(key) is { } theirs && Math.Abs(mine - theirs) > 0.02 * theirs)
                            problems.Add($"{entry.Id}: {key} {Num(mine)} does not match sensor {sensorId} ({Num(theirs)})");
                    if (entry.Number("pixelSizeUm") is { } p && sensor.Number("pixelSizeUm") is { } sp && Math.Abs(p - sp) > 0.05)
                        problems.Add($"{entry.Id}: pixel size {Num(p)} µm does not match sensor {sensorId} ({Num(sp)} µm)");
                    if (entry.Text("colour") is { } c && sensor.Text("colour") is { } sc && c != sc)
                        problems.Add($"{entry.Id}: {c} does not match sensor {sensorId} ({sc})");
                }
            }

            foreach (var (key, category) in new[] { ("reducers", "reducer"), ("fits", "telescope") })
                foreach (var other in (entry.Fields[key] as JsonArray ?? new JsonArray()).Select(n => n?.GetValue<string>() ?? ""))
                    if (catalogue.Find(other)?.Category != category)
                        problems.Add($"{entry.Id}: {key} names '{other}', which is not a {category} entry");
        }

        return problems;
    }
}
