using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

/// <summary>The parts catalogue (#342, docs/parts-catalogue.md): its files, the checks, and what a picked entry becomes.</summary>
public sealed class PartsCatalogueTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-catalogue-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    internal static (string, string) File(string name, string category, string entries, string version = "2026.11.1") =>
        (name, $$"""{ "version": "{{version}}", "category": "{{category}}", "entries": [ {{entries}} ] }""");

    private const string Sheet = "\"dataSheet\": \"https://example.com/sheet\", \"checked\": \"2026-11-16\"";

    internal static readonly string Telescope =
        $$"""{ "id": "askar-fra400", "vendor": "Askar", "model": "FRA400", {{Sheet}}, "type": "petzval", "apertureMm": 72, "focalLengthMm": 400 }""";

    internal static readonly string Sensor =
        $$"""{ "id": "sony-imx571", "vendor": "Sony", "model": "IMX571", {{Sheet}}, "colour": "colour", "resolutionX": 6248, "resolutionY": 4176, "pixelSizeUm": 3.76 }""";

    internal static readonly string Camera =
        $$"""{ "id": "zwo-asi2600mc-pro", "vendor": "ZWO", "model": "ASI2600MC Pro", {{Sheet}}, "kind": "astro", "sensor": "sony-imx571", "cooled": true, "backfocusMm": 17.5 }""";

    internal static readonly string Dslr =
        $$"""{ "id": "canon-eos-6d", "vendor": "Canon", "model": "EOS 6D", {{Sheet}}, "kind": "dslr", "colour": "colour", "resolutionX": 5472, "resolutionY": 3648, "sensorWidthMm": 35.8, "sensorHeightMm": 23.9, "cooled": false }""";

    internal static readonly string Smart =
        $$"""{ "id": "vaonis-vespera-ii", "vendor": "Vaonis", "model": "Vespera II", {{Sheet}}, "apertureMm": 50, "focalLengthMm": 250, "resolutionX": 3840, "resolutionY": 2160, "pixelSizeUm": 2.9, "mount": "altAz", "minAltitudeDeg": 20, "filters": [ { "name": "Dual band", "type": "dualBand" } ] }""";

    internal static readonly string Filter =
        $$"""{ "id": "optolong-l-extreme", "vendor": "Optolong", "model": "L-eXtreme", {{Sheet}}, "type": "dualBand", "bands": [ { "line": "Ha", "centreNm": 656.3, "widthNm": 7 }, { "line": "OIII", "centreNm": 500.7, "widthNm": 7 } ], "sizes": ["2in"] }""";

    internal static PartsCatalogue Sample(string version = "2026.11.1", string? telescope = null) => PartsCatalogue.Parse(new[]
    {
        File("telescopes.json", "telescope", telescope ?? Telescope, version),
        File("sensors.json", "sensor", Sensor, version),
        File("cameras.json", "camera", Camera + "," + Dslr, version),
        File("smart-telescopes.json", "smartTelescope", Smart, version),
        File("filters.json", "filter", Filter, version),
    });

    [Fact]
    [Trait("Requirement", "CAT-001")]
    public void The_shipped_catalogue_has_one_file_per_category_and_passes_every_check()
    {
        var files = PartsCatalogue.ShippedFiles();

        Assert.Equal(
            new[] { "cameras.json", "filters.json", "filterwheels.json", "guiding.json", "mounts.json", "reducers.json", "sensors.json", "smart-telescopes.json", "support.json", "telescopes.json" },
            files.Select(f => f.File).OrderBy(f => f, StringComparer.Ordinal));
        var problems = PartsCatalogue.Problems(files);
        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems));
        Assert.NotEmpty(PartsCatalogue.Shipped.Version);
        Assert.All(PartsCatalogue.Shipped.Entries, e => Assert.True(e.Generic || e.DataSheet is not null, e.Id));
    }

    [Fact]
    [Trait("Requirement", "CAT-001")]
    public void The_checks_catch_a_twice_used_id_a_missing_data_sheet_a_wrong_size_and_an_unknown_sensor()
    {
        var problems = PartsCatalogue.Problems(new[]
        {
            File("sensors.json", "sensor", Sensor + "," + Sensor.Replace("6248", "6000").Replace("\"resolutionY\"", "\"sensorWidthMm\": 30, \"resolutionY\"")),
            File("cameras.json", "camera", """{ "id": "x-cam", "vendor": "X", "model": "Cam", "sensor": "sony-imx999", "pixelSizeUm": 40 }"""),
            File("telescopes.json", "telescope", $$"""{ "id": "x-scope", "vendor": "X", "model": "Scope", {{Sheet}}, "apertureMm": 100, "focalLengthMm": 500, "fNumber": 7, "colour2": 1 }""", "2026.12.1"),
        });

        Assert.Contains(problems, p => p.Contains("sony-imx571: the id is also used in sensors.json"));
        Assert.Contains(problems, p => p.Contains("x-cam: dataSheet must be the URL"));
        Assert.Contains(problems, p => p.Contains("x-cam: checked must be the date"));
        Assert.Contains(problems, p => p.Contains("pixelSizeUm 40 is outside 1 to 25"));
        Assert.Contains(problems, p => p.Contains("x-cam: sensor 'sony-imx999' is not a sensor entry"));
        Assert.Contains(problems, p => p.Contains("sensor width 30 mm is not resolution 6000 times pixel 3.76"));
        Assert.Contains(problems, p => p.Contains("f/7 is not focal length 500 over aperture 100"));
        Assert.Contains(problems, p => p.Contains("unknown field 'colour2'"));
        Assert.Contains(problems, p => p.Contains("different versions"));
        Assert.Empty(PartsCatalogue.Problems(new[] { File("sensors.json", "sensor", Sensor), File("cameras.json", "camera", Camera + "," + Dslr) }));
    }

    [Fact]
    [Trait("Requirement", "CAT-002")]
    public void Search_matches_every_word_in_vendor_or_model_and_keeps_to_the_kind_category_and_vendor()
    {
        var catalogue = Sample();

        Assert.Equal(new[] { "askar-fra400" }, catalogue.Search(PartKind.Scope, "askar fra").Select(e => e.Id));
        Assert.Equal(new[] { "zwo-asi2600mc-pro" }, catalogue.Search(PartKind.Camera, "2600MC-pro").Select(e => e.Id));
        Assert.Equal(new[] { "sony-imx571" }, catalogue.Search(PartKind.Camera, "", category: "sensor").Select(e => e.Id));
        Assert.Equal(new[] { "canon-eos-6d" }, catalogue.Search(PartKind.Camera, null, vendor: "canon").Select(e => e.Id));
        Assert.Empty(catalogue.Search(PartKind.Scope, "asi"));
        Assert.Equal("400 mm · Ø 72 mm · f/5.6", catalogue.KeyValues(catalogue.Find("askar-fra400")!));
        Assert.Equal("23.49 × 15.7 mm · 3.76 µm · colour · cooled", catalogue.KeyValues(catalogue.Find("zwo-asi2600mc-pro")!));
    }

    [Fact]
    [Trait("Requirement", "CAT-003")]
    public void A_picked_entry_fills_the_part_and_remembers_its_entry_version_and_copied_values()
    {
        var catalogue = Sample();

        var scope = catalogue.ToPart(catalogue.Find("askar-fra400")!, PartKind.Scope);
        Assert.Equal("Askar FRA400", scope.Name);
        Assert.Equal("400", scope.Values["focalLengthMm"]);
        Assert.Equal("72", scope.Values["apertureMm"]);
        Assert.Equal(new CatalogueOrigin("askar-fra400", "2026.11.1", scope.Origin!.Values), scope.Origin);

        // A camera takes what its sensor gives; the sensor size is the resolution times the pixel size.
        var camera = catalogue.ToPart(catalogue.Find("zwo-asi2600mc-pro")!, PartKind.Camera);
        Assert.Equal(("23.49", "15.7", "3.76", "yes"), (camera.Values["sensorWidthMm"], camera.Values["sensorHeightMm"], camera.Values["pixelSizeUm"], camera.Values["cooled"]));
        Assert.Equal("none", camera.Values["darks"]);
        Assert.False(camera.Origin!.Values.ContainsKey("darks"));

        // A DSLR data sheet gives the sensor size and the pixel count: the pixel size is the width over the pixels across.
        Assert.Equal("6.54", catalogue.ToPart(catalogue.Find("canon-eos-6d")!, PartKind.Camera).Values["pixelSizeUm"]);

        // A sensor gives every value but the name.
        var sensor = catalogue.ToPart(catalogue.Find("sony-imx571")!, PartKind.Camera);
        Assert.Equal("", sensor.Name);
        Assert.Equal("3.76", sensor.Values["pixelSizeUm"]);

        var filter = catalogue.ToPart(catalogue.Find("optolong-l-extreme")!, PartKind.FilterSet);
        Assert.Equal(new FilterLine("L-eXtreme", "", "narrowband", "dualBand", "", "optolong-l-extreme"), filter.Filters.Single());
    }

    [Fact]
    [Trait("Requirement", "CAT-004")]
    public void A_picked_part_is_an_ordinary_part_file_that_keeps_its_catalogue_block()
    {
        var catalogue = Sample();
        var data = catalogue.ToPart(catalogue.Find("askar-fra400")!, PartKind.Scope);

        PartFile.Write(_folder, PartKind.Scope, "fra400", data, create: true);
        var read = PartFile.Read(_folder, PartKind.Scope, "fra400");

        Assert.Equal(data.Origin!.Id, read.Origin!.Id);
        Assert.Equal("2026.11.1", read.Origin.Version);
        Assert.Equal(data.Origin.Values, read.Origin.Values);
        Assert.Contains("\"catalogue\"", System.IO.File.ReadAllText(EquipmentLibrary.PathOf(_folder, PartKind.Scope, "fra400")));
        Assert.Equal(400, RigFile.ReadPart(_folder, PartKind.Scope, "fra400").Scope.FocalLengthMm);

        // An edited value is written as typed; the copied value stays beside it for Reset.
        PartFile.Write(_folder, PartKind.Scope, "fra400", read with { Values = new Dictionary<string, string>(read.Values) { ["focalLengthMm"] = "380" } }, create: false);
        var edited = PartFile.Read(_folder, PartKind.Scope, "fra400");
        Assert.Equal("380", edited.Values["focalLengthMm"]);
        Assert.Equal("400", edited.Origin!.Values["focalLengthMm"]);
    }

    [Fact]
    [Trait("Requirement", "CAT-005")]
    public void A_newer_catalogue_shows_what_changed_and_never_changes_the_part_by_itself()
    {
        var old = Sample();
        var data = old.ToPart(old.Find("askar-fra400")!, PartKind.Scope);
        PartFile.Write(_folder, PartKind.Scope, "fra400", data, create: true);

        var newer = Sample("2026.12.1", Telescope.Replace("\"focalLengthMm\": 400", "\"focalLengthMm\": 405"));
        var origin = PartFile.Read(_folder, PartKind.Scope, "fra400").Origin!;

        Assert.Equal(new[] { ("focalLengthMm", "400", "405") }, newer.Changes(origin, PartKind.Scope));
        Assert.Empty(old.Changes(origin, PartKind.Scope));
        Assert.Equal(400, RigFile.ReadPart(_folder, PartKind.Scope, "fra400").Scope.FocalLengthMm);
    }

    [Fact]
    [Trait("Requirement", "CAT-006")]
    public void A_smart_telescope_part_is_the_telescope_camera_and_filters_of_a_Rig()
    {
        var catalogue = Sample();
        PartFile.Write(_folder, PartKind.SmartTelescope, "vespera", catalogue.ToPart(catalogue.Find("vaonis-vespera-ii")!, PartKind.SmartTelescope), create: true);
        Directory.CreateDirectory(Path.Combine(_folder, "rigs"));
        System.IO.File.WriteAllText(Path.Combine(_folder, "rigs", "travel.json"),
            """{ "schemaVersion": 1, "name": "travel", "smartTelescope": { "part": "vespera" }, "flatsMethod": "sky" }""");

        var rig = RigFile.Load(_folder, "travel");

        Assert.Equal(new SmartTelescope("Vaonis Vespera II", 20, SmartMount.AltAz), rig.Device);
        Assert.Equal(250, rig.Scope.FocalLengthMm);
        Assert.Equal((11.14, 6.26, 2.9), (rig.Camera.SensorWidthMm, rig.Camera.SensorHeightMm, rig.Camera.PixelSizeUm));
        Assert.Equal(new Filter("Dual band", FilterKind.Narrowband, FilterRole.DualBand), rig.Filters.Single());
        Assert.Equal(new RigParts(SmartTelescope: "vespera"), RigFile.ReadParts(_folder, "travel"));
    }

    [Fact]
    [Trait("Requirement", "CAT-008")]
    public void The_request_link_opens_the_issue_form_with_what_was_typed()
    {
        Assert.Equal(
            "https://github.com/xlazam01/Asterly/issues/new?template=catalogue-request.yml&category=Telescopes%20and%20lenses&model=Askar%20FRA%20999&title=Catalogue%20request%3A%20Askar%20FRA%20999",
            PartsCatalogue.RequestUrl(" Askar FRA 999 ", PartKind.Scope));
        Assert.Equal(PartsCatalogue.RequestFormUrl + "&category=Cameras", PartsCatalogue.RequestUrl("", PartKind.Camera));
    }
}
