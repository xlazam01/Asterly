using System.Text.Json.Nodes;
using Planner.Data;
using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.Export.Nina.Tests;

/// <summary>The simple template that ships with Asterly exports for any Rig: any filter names, with or without a rotator, cooling or a wheel.</summary>
[Trait("Requirement", "EXP-001")]
public class SimpleTemplateTests
{
    private static readonly DateTime Dusk = new(2026, 10, 21, 17, 47, 0, DateTimeKind.Utc);
    private static readonly string Template = File.ReadAllText(NinaTemplateFile.SimplePath());
    private static readonly Site Home = new("home", 50.0755, 14.4378, 250, "Europe/Prague");

    private static Rig RigWith(bool rotator, bool cooled, params Filter[] filters) =>
        new("any", new Scope("Newton", 800, null), new Camera("Camera", 23.5, 15.7, 3.76, cooled, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
            filters, rotator, "german-equatorial", FlatsMethod.Panel);

    private static readonly Filter Red = new("Baader R", FilterKind.Broadband, FilterRole.UvIrCut, 1.0);
    private static readonly Filter Ha = new("Ha 7nm", FilterKind.Narrowband, FilterRole.DualBand, 3.0, "H-Alpha");

    private static Pick PickOf(ImagingMode mode, string name, double startMinutes) =>
        new(new Target(name, 0.7123, 41.269, name, mode), mode, new[] { new UsableWindow(Dusk.AddMinutes(startMinutes), Dusk.AddMinutes(startMinutes + 200)) }, 3.3, 85, "why", 0,
            new FramingInfo(2.4, 1.6, 1.0, 1.0, FramingHint.None, 35), false, null, Array.Empty<FilterSegment>(), null, null, Array.Empty<UsableWindow>());

    private static (JsonObject Root, ExportResult Result) Export(Rig rig, FlatsPlacement flats = FlatsPlacement.StartOfNight, Pick? backup = null)
    {
        var result = NinaExporter.Export(new ExportRequest(Template, Home, rig, new DateOnly(2026, 10, 21), Dusk, PickOf(ImagingMode.Broadband, "M31", 60), backup, flats));
        Assert.Empty(NinaExporter.CheckSequence(result.Json).Problems);
        return (JsonNode.Parse(result.Json)!.AsObject(), result);
    }

    private static List<JsonObject> OfType(JsonNode root, string type) => Walk(root).Where(n => n["$type"] is JsonValue v && v.GetValue<string>().Split(',')[0].EndsWith("." + type, StringComparison.Ordinal)).ToList();

    private static IEnumerable<JsonObject> Walk(JsonNode? node) => node switch
    {
        JsonObject o => o.Select(p => p.Value).SelectMany(Walk).Prepend(o),
        JsonArray a => a.SelectMany(Walk),
        _ => Array.Empty<JsonObject>(),
    };

    private static List<string?> Filters(JsonNode root) => OfType(root, "SwitchFilter").Select(s => s["Filter"]?["_name"]?.GetValue<string>()).Distinct().ToList();

    [Theory]
    [InlineData(FlatsPlacement.StartOfNight)]
    [InlineData(FlatsPlacement.AfterCapture)]
    public void Every_filter_group_is_made_for_the_Rigs_own_filters_by_name_only(FlatsPlacement flats)
    {
        var (root, _) = Export(RigWith(true, true, Red, Ha), flats, PickOf(ImagingMode.Narrowband, "IC 1805", 300));

        Assert.Equal(new[] { "Baader R", "H-Alpha" }, Filters(root).Order());   // the station's name for a filter that has one
        Assert.All(OfType(root, "SwitchFilter"), s => Assert.Equal(-1, s["Filter"]!["_position"]!.GetValue<int>()));
        Assert.Single(OfType(root, "AutoExposureFlat"));
        Assert.DoesNotContain(Walk(root), n => (n["Name"] as JsonValue)?.GetValue<string>()?.Contains('*') == true);
        Assert.Contains(Walk(root), n => (n["Name"] as JsonValue)?.GetValue<string>() == "Asterly: segment run H-Alpha");
    }

    [Theory]
    [InlineData(true, "CenterAndRotate", "Center")]
    [InlineData(false, "Center", "CenterAndRotate")]
    public void The_target_is_centred_with_the_rotator_or_without_and_then_the_camera_angle_is_said(bool rotator, string kept, string dropped)
    {
        var (root, result) = Export(RigWith(rotator, true, Red, Ha));

        var centre = Assert.Single(OfType(root, kept));
        Assert.Empty(OfType(root, dropped));
        Assert.Equal((0, 42, 41), (centre["Coordinates"]!["RAHours"]!.GetValue<int>(), centre["Coordinates"]!["RAMinutes"]!.GetValue<int>(), centre["Coordinates"]!["DecDegrees"]!.GetValue<int>()));
        Assert.Equal(!rotator, result.Warnings.Any(n => n.Contains("camera angle 125°")));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void Only_a_cooled_camera_is_cooled_and_warmed(bool cooled, int count)
    {
        var (root, _) = Export(RigWith(false, cooled, Red, Ha));
        Assert.Equal((count, count), (OfType(root, "CoolCamera").Count, OfType(root, "WarmCamera").Count));
        Assert.Single(OfType(root, "ParkScope"));
    }

    [Fact]
    public void A_Rig_with_one_filter_needs_no_filter_wheel()
    {
        var (root, _) = Export(RigWith(false, false, new Filter("No filter", FilterKind.Broadband)));
        Assert.NotEmpty(OfType(root, "SwitchFilter"));
        Assert.Equal(new string?[] { null }, Filters(root));
    }

    [Fact]
    public void Nothing_of_one_rig_is_in_the_template()
    {
        foreach (var type in new[] { "SwitchProfile", "MoveFocuserAbsolute", "MoveFocuserRelative", "ConnectAllEquipment", "SetSwitchValue" })
            Assert.DoesNotContain("." + type + ",", Template);
        Assert.DoesNotContain("Onstep", Template, StringComparison.OrdinalIgnoreCase);
    }
}
