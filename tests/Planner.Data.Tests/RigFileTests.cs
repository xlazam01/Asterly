using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public class RigFileTests
{
    private const string Valid = """
        {
          "schemaVersion": 1,
          "name": "main",
          "scope": { "name": "ED100", "focalLengthMm": 900, "reducer": 0.85 },
          "camera": {
            "name": "Poseidon-C", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76,
            "cooled": true, "darks": "shared", "flatDarkMinExposureSec": 3, "flatOffsetCorrection": "biasFrames"
          },
          "filters": [
            { "name": "Dual-band", "kind": "narrowband" },
            { "name": "L-Pro", "kind": "broadband" }
          ],
          "rotator": true,
          "mount": "german-equatorial",
          "flatsMethod": "panel",
          "checklist": [ "Lens cap off", "Dew heater on" ]
        }
        """;

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Rig_file_loads_scope_camera_filters_and_flats_method_and_still_loads_with_an_old_checklist_field()
    {
        var rig = RigFile.Parse(Valid);

        Assert.Equal("main", rig.Name);
        Assert.Equal("ED100", rig.Scope.Name);
        Assert.Equal(900, rig.Scope.FocalLengthMm);
        Assert.Equal(0.85, rig.Scope.ReducerFactor);
        Assert.Equal("Poseidon-C", rig.Camera.Name);
        Assert.Equal(23.5, rig.Camera.SensorWidthMm);
        Assert.Equal(15.7, rig.Camera.SensorHeightMm);
        Assert.Equal(3.76, rig.Camera.PixelSizeUm);
        Assert.True(rig.Camera.Cooled);
        Assert.Equal(DarksSetting.Shared, rig.Camera.Darks);
        Assert.Equal(3, rig.Camera.FlatDarkMinExposureSec);
        Assert.Equal(FlatOffsetCorrection.BiasFrames, rig.Camera.FlatOffsetCorrection);
        Assert.Equal(new[] { ("Dual-band", FilterKind.Narrowband), ("L-Pro", FilterKind.Broadband) },
            rig.Filters.Select(f => (f.Name, f.Kind)));
        Assert.True(rig.HasRotator);
        Assert.Equal("german-equatorial", rig.Mount);
        Assert.Equal(FlatsMethod.Panel, rig.FlatsMethod);
    }

    [Fact]
    [Trait("Requirement", "PREF-002")]
    public void A_filter_may_give_its_typical_flat_exposure_and_otherwise_has_none()
    {
        var json = Valid.Replace(
            "{ \"name\": \"Dual-band\", \"kind\": \"narrowband\" }",
            "{ \"name\": \"Dual-band\", \"kind\": \"narrowband\", \"flatExposureSec\": 2.5 }");

        var filters = RigFile.Parse(json).Filters;

        Assert.Equal(2.5, filters[0].FlatExposureSec);
        Assert.Null(filters[1].FlatExposureSec);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("100000")]
    [InlineData("\"long\"")]
    [Trait("Requirement", "PREF-002")]
    public void A_flat_exposure_that_is_not_a_sensible_number_is_rejected(string value)
    {
        var json = Valid.Replace("\"kind\": \"broadband\"", $"\"kind\": \"broadband\", \"flatExposureSec\": {value}");

        var ex = Assert.Throws<DataFileException>(() => RigFile.Parse(json));

        Assert.Contains("flatExposureSec", ex.Message);
    }

    [Theory]
    [InlineData("none", AmpGlow.None)]
    [InlineData("mild", AmpGlow.Mild)]
    [InlineData("strong", AmpGlow.Strong)]
    [InlineData("Strong", AmpGlow.Strong)]
    [Trait("Requirement", "PREF-003")]
    public void The_cameras_amp_glow_is_read_and_defaults_to_none(string name, AmpGlow expected)
    {
        var json = Valid.Replace("\"cooled\": true,", $"\"cooled\": true, \"ampGlow\": \"{name}\",");

        Assert.Equal(expected, RigFile.Parse(json).Camera.AmpGlow);
        Assert.Equal(AmpGlow.None, RigFile.Parse(Valid).Camera.AmpGlow);
    }

    [Fact]
    [Trait("Requirement", "PREF-003")]
    public void An_unknown_amp_glow_is_rejected_naming_it()
    {
        var json = Valid.Replace("\"cooled\": true,", "\"cooled\": true, \"ampGlow\": \"huge\",");

        var ex = Assert.Throws<DataFileException>(() => RigFile.Parse(json));

        Assert.Contains("huge", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void A_filter_may_name_its_role_and_otherwise_has_none()
    {
        var json = Valid.Replace(
            "{ \"name\": \"Dual-band\", \"kind\": \"narrowband\" }",
            "{ \"name\": \"Dual-band\", \"kind\": \"narrowband\", \"role\": \"dualBand\" }");

        var filters = RigFile.Parse(json).Filters;

        Assert.Equal(FilterRole.DualBand, filters[0].Role);
        Assert.Equal(FilterRole.Other, filters[1].Role);
    }

    [Theory]
    [InlineData("dualBand", FilterRole.DualBand)]
    [InlineData("siiOiii", FilterRole.SiiOiii)]
    [InlineData("lightPollution", FilterRole.LightPollution)]
    [InlineData("uvIrCut", FilterRole.UvIrCut)]
    [InlineData("other", FilterRole.Other)]
    [Trait("Requirement", "PICK-005")]
    public void Every_role_name_is_understood(string name, FilterRole expected)
    {
        var json = Valid.Replace("\"kind\": \"broadband\"", $"\"kind\": \"broadband\", \"role\": \"{name}\"");

        Assert.Equal(expected, RigFile.Parse(json).Filters[1].Role);
    }

    [Fact]
    [Trait("Requirement", "PICK-005")]
    public void An_unknown_filter_role_is_rejected_naming_it()
    {
        var json = Valid.Replace("\"kind\": \"broadband\"", "\"kind\": \"broadband\", \"role\": \"polarizer\"");

        var ex = Assert.Throws<DataFileException>(() => RigFile.Parse(json));

        Assert.Contains("polarizer", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void The_sample_rig_file_in_data_samples_loads()
    {
        var rig = RigFile.Load(Path.Combine(AppContext.BaseDirectory, "data-samples"), "example");

        Assert.Equal(new[] { FilterRole.DualBand, FilterRole.SiiOiii, FilterRole.LightPollution, FilterRole.UvIrCut },
            rig.Filters.Select(f => f.Role));
        Assert.Equal(4, rig.Filters.Count);
        Assert.Equal(2, rig.Filters.Count(f => f.Kind == FilterKind.Narrowband));
        Assert.Equal(DarksSetting.None, rig.Camera.Darks);
        Assert.Equal(FlatsMethod.Panel, rig.FlatsMethod);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void Optional_settings_take_the_decided_defaults()
    {
        var json = """
            { "schemaVersion": 1, "name": "bare",
              "scope": { "name": "S", "focalLengthMm": 500 },
              "camera": { "name": "C", "sensorWidthMm": 10, "sensorHeightMm": 8, "pixelSizeUm": 3 },
              "filters": [ { "name": "L", "kind": "broadband" } ],
              "flatsMethod": "sky" }
            """;

        var rig = RigFile.Parse(json);

        Assert.Equal(DarksSetting.None, rig.Camera.Darks);
        Assert.Equal(10, rig.Camera.FlatDarkMinExposureSec);          // docs/research/dark-flat-threshold.md
        Assert.Equal(FlatOffsetCorrection.Synthetic, rig.Camera.FlatOffsetCorrection);
        Assert.False(rig.Camera.Cooled);
        Assert.Null(rig.Scope.ReducerFactor);
        Assert.False(rig.HasRotator);
        Assert.Equal(FlatsMethod.Sky, rig.FlatsMethod);
    }

    [Theory]
    [InlineData("\"darks\": \"shared\"", "\"darks\": \"sometimes\"", "sometimes")]
    [InlineData("\"flatOffsetCorrection\": \"biasFrames\"", "\"flatOffsetCorrection\": \"magic\"", "magic")]
    [InlineData("\"flatsMethod\": \"panel\"", "\"flatsMethod\": \"lamp\"", "lamp")]
    [InlineData("\"kind\": \"narrowband\"", "\"kind\": \"infrared\"", "infrared")]
    [InlineData("\"focalLengthMm\": 900", "\"focalLengthMm\": -5", "focalLengthMm")]
    [InlineData("\"pixelSizeUm\": 3.76", "\"pixelSizeUm\": 0", "pixelSizeUm")]
    [InlineData("\"schemaVersion\": 1", "\"schemaVersion\": 2", "newer")]
    [Trait("Requirement", "DATA-007")]
    public void Invalid_values_are_rejected_naming_the_problem(string from, string to, string mentioned)
    {
        var ex = Assert.Throws<DataFileException>(() => RigFile.Parse(Valid.Replace(from, to)));

        Assert.Contains(mentioned, ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_rig_without_filters_is_rejected()
    {
        var ex = Assert.Throws<DataFileException>(() => RigFile.Parse(Valid.Replace("\"filters\": [", "\"filters\": [] , \"unused\": [")));

        Assert.Contains("filters", ex.Message);
    }

    [Fact]
    [Trait("Requirement", "DATA-001")]
    public void Rig_is_read_from_the_rigs_folder_and_a_bad_file_is_reported_with_its_path()
    {
        var data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(data, "rigs"));
        try
        {
            File.WriteAllText(Path.Combine(data, "rigs", "main.json"), Valid);
            File.WriteAllText(Path.Combine(data, "rigs", "broken.json"), Valid.Replace("\"darks\": \"shared\"", "\"darks\": 7"));

            Assert.Equal("main", RigFile.Load(data, "main").Name);
            var ex = Assert.Throws<DataFileException>(() => RigFile.Load(data, "broken"));
            Assert.Contains("broken.json", ex.Message);
            var missing = Assert.Throws<DataFileException>(() => RigFile.Load(data, "nope"));
            Assert.Contains("nope.json", missing.Message);
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }
}
