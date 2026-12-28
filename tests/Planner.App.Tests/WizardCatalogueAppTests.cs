using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;

namespace Planner.App.Tests;

/// <summary>The parts catalogue in the first start wizard's Rig step (#342, CAT-007).</summary>
public sealed class WizardCatalogueAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _local = Path.Combine(Path.GetTempPath(), "asterly-local-" + Guid.NewGuid().ToString("N"));

    public WizardCatalogueAppTests() => Directory.CreateDirectory(_local);

    public void Dispose()
    {
        _data.Dispose();
        if (Directory.Exists(_local))
            Directory.Delete(_local, true);
    }

    [Fact]
    [Trait("Requirement", "CAT-007")]
    public void Picking_a_telescope_and_a_camera_fills_the_Rig_step_and_Finish_writes_them_as_catalogue_parts()
    {
        var catalogue = PartsCatalogue.Shipped;
        var scope = catalogue.For(PartKind.Scope).First(e => catalogue.Value(e, "focalLengthMm") is not null);
        var camera = catalogue.For(PartKind.Camera).First(e => e.Category == "camera" && catalogue.Value(e, "pixelSizeUm") is not null && catalogue.Value(e, "sensorHeightMm") is not null);
        var wizard = new WizardViewModel(Path.Combine(_data.Folder, "fresh"), _local, null);

        wizard.CatalogueSearch = scope.Model;
        Assert.Contains(wizard.CatalogueResults, r => r.Entry.Id == scope.Id);
        wizard.PickCatalogueCommand.Execute(wizard.CatalogueResults.First(r => r.Entry.Id == scope.Id));
        wizard.PickCatalogue(camera);

        Assert.Equal(scope.Title, wizard.ScopeName);
        Assert.Equal(catalogue.Value(scope, "focalLengthMm")!.Value, double.Parse(wizard.FocalLength, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(camera.Title, wizard.CameraName);
        Assert.Contains(scope.Title, wizard.CataloguePicked);
        Assert.Equal("", wizard.CatalogueSearch);

        var rig = FirstStart.ReadRig(wizard.RigEntry).Rig!;
        var folder = Path.Combine(_data.Folder, "fresh");
        FirstStart.WriteRig(folder, rig, scope, camera, null);

        var parts = RigFile.ReadParts(folder, "main");
        Assert.Equal(scope.Id, PartFile.Read(folder, PartKind.Scope, parts.Scope!).Origin!.Id);
        Assert.Equal(camera.Id, PartFile.Read(folder, PartKind.Camera, parts.Camera!).Origin!.Id);
        Assert.Equal(rig.Scope.FocalLengthMm, RigFile.Load(folder, "main").Scope.FocalLengthMm);
    }

    [Fact]
    [Trait("Requirement", "CAT-007")]
    public void A_smart_telescope_picked_in_the_wizard_is_the_whole_Rig()
    {
        var catalogue = PartsCatalogue.Shipped;
        var smart = catalogue.For(PartKind.SmartTelescope).First(e => catalogue.Value(e, "focalLengthMm") is not null && catalogue.Value(e, "pixelSizeUm") is not null && catalogue.Value(e, "sensorHeightMm") is not null);
        var wizard = new WizardViewModel(Path.Combine(_data.Folder, "fresh"), _local, null);

        wizard.PickCatalogue(smart);
        Assert.True(wizard.IsSmartTelescope);
        var rig = FirstStart.ReadRig(wizard.RigEntry).Rig!;
        var folder = Path.Combine(_data.Folder, "fresh");
        FirstStart.WriteRig(folder, rig, null, null, smart);

        var loaded = RigFile.Load(folder, "main");
        Assert.Equal(smart.Title, loaded.Device!.Name);
        Assert.NotNull(RigFile.ReadParts(folder, "main").SmartTelescope);
    }
}
