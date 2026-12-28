using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

public sealed class FramePlacementAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private void ProjectFor(string framing = "single")
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "andromeda.json"), $$"""
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "{{framing}}" }
            """);
    }

    private string OverridePath => Path.Combine(_data.Folder, "overrides", "projects", "andromeda.json");

    private async Task<MainViewModel> OnAndromedaAsync()
    {
        _data.WriteCatalogue();
        var vm = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
        };
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[2];
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC0224");
        await vm.SurveyTask;
        return vm;
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Without_a_project_the_frame_cannot_be_placed()
    {
        var vm = await OnAndromedaAsync();

        Assert.False(vm.FramePlacement.IsAvailable);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_mosaic_project_keeps_its_panels_and_has_no_frame_to_place()
    {
        ProjectFor("mosaic");

        var vm = await OnAndromedaAsync();

        Assert.False(vm.FramePlacement.IsAvailable);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task The_fields_start_at_the_computed_framing_in_the_exports_angle()
    {
        ProjectFor();

        var vm = await OnAndromedaAsync();
        var placement = vm.FramePlacement;

        Assert.True(placement.IsAvailable);
        Assert.Equal((0m, 0m, 125m), (placement.EastArcmin, placement.NorthArcmin, placement.CameraAngle));
        Assert.Equal("computed", placement.SourceText);
        Assert.False(placement.IsChanged);
        Assert.False(placement.IsManual);
        Assert.Equal(4, placement.Outline!.Count);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Dragging_on_the_picture_moves_the_centre_and_turning_changes_the_outline()
    {
        ProjectFor();
        var vm = await OnAndromedaAsync();
        var placement = vm.FramePlacement;
        var before = placement.Outline!;

        placement.MoveTo(new FramePoint(0.6, 0.5));

        var (east, north) = vm.SurveyPlan!.Sky!.ToOffset(new FramePoint(0.6, 0.5));
        Assert.Equal(Math.Round(east, 1), (double)placement.EastArcmin!.Value, 6);
        Assert.Equal(Math.Round(north, 1), (double)placement.NorthArcmin!.Value, 6);
        Assert.True(placement.IsChanged);
        Assert.NotEqual(before, placement.Outline);

        var moved = placement.Outline!;
        placement.CameraAngle = 215;
        Assert.NotEqual(moved, placement.Outline);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    [Trait("Requirement", "DATA-003")]
    public async Task Saving_keeps_the_frame_with_the_project_as_manual_and_reset_brings_back_the_computed_one()
    {
        ProjectFor();
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = -12.5m;
        vm.FramePlacement.NorthArcmin = 20m;
        vm.FramePlacement.CameraAngle = 300m;

        await vm.FramePlacement.SaveAsync();
        await vm.SurveyTask;

        Assert.True(File.Exists(OverridePath));
        Assert.Contains("Camera angle: 300 degrees (manual; computed 125; the export writes this number)", vm.SelectedFrameDetail);
        Assert.Equal((-12.5m, 20m, 300m), (vm.FramePlacement.EastArcmin, vm.FramePlacement.NorthArcmin, vm.FramePlacement.CameraAngle));
        Assert.Equal("manual", vm.FramePlacement.SourceText);
        Assert.True(vm.FramePlacement.IsManual);
        Assert.False(vm.FramePlacement.IsChanged);
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);   // the selection survives the refresh

        await vm.FramePlacement.ResetAsync();
        await vm.SurveyTask;

        Assert.False(File.Exists(OverridePath));
        Assert.Equal((0m, 0m, 125m), (vm.FramePlacement.EastArcmin, vm.FramePlacement.NorthArcmin, vm.FramePlacement.CameraAngle));
        Assert.Equal("computed", vm.FramePlacement.SourceText);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    [Trait("Requirement", "DATA-003")]
    public async Task A_value_out_of_range_is_refused_with_a_message_and_nothing_is_written()
    {
        ProjectFor();
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 700m;

        await vm.FramePlacement.SaveAsync();

        Assert.False(File.Exists(OverridePath));
        Assert.Contains("600 arcmin", vm.ErrorMessage);
    }

    private sealed class PictureCutouts(string path) : ICutoutSource
    {
        public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CutoutResult(path, null));
    }

    private string WriteGreyPicture()
    {
        var picture = new WriteableBitmap(new PixelSize(300, 200), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var frame = picture.Lock())
        {
            var row = Enumerable.Repeat((byte)60, 300 * 4).ToArray();
            for (var y = 0; y < 200; y++)
                System.Runtime.InteropServices.Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, row.Length);
        }

        var path = Path.Combine(_data.Folder, "grey.png");
        picture.Save(path);
        return path;
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_click_on_the_picture_moves_the_frame_there_and_the_form_shows_the_numbers()
    {
        ProjectFor();
        _data.WriteCatalogue();
        var vm = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, null, new PictureCutouts(WriteGreyPicture()))
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
            SurveyImages = true,
        };
        var window = new Views.MainWindow { DataContext = vm, Width = 1500, Height = 1100 };
        window.Show();
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[2];
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC0224");
        await vm.SurveyTask;
        Dispatcher.UIThread.RunJobs();

        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        Assert.True(Named<StackPanel>("FramePlacementForm").IsEffectivelyVisible);
        var view = Named<SurveyImageView>("PictureThumbnail");
        view.BringIntoView();
        Dispatcher.UIThread.RunJobs();
        Assert.True(view.Bounds.Height > 100);

        // #306: a press alone moves nothing; the frame follows a drag from where it was grabbed (here its middle, on the target).
        Point On(double x, double y) => view.TranslatePoint(new Point(view.Bounds.Width * x, view.Bounds.Height * y), window)!.Value;
        window.MouseDown(On(0.55, 0.5), MouseButton.Left);
        window.MouseUp(On(0.55, 0.5), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((0m, 0m), (vm.FramePlacement.EastArcmin, vm.FramePlacement.NorthArcmin));

        // Locked, a drag moves nothing either.
        vm.PictureLocked = true;
        window.MouseDown(On(0.5, 0.5), MouseButton.Left);
        window.MouseMove(On(0.6, 0.5), RawInputModifiers.LeftMouseButton);
        window.MouseUp(On(0.6, 0.5), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((0m, 0m), (vm.FramePlacement.EastArcmin, vm.FramePlacement.NorthArcmin));

        vm.PictureLocked = false;
        window.MouseDown(On(0.5, 0.5), MouseButton.Left);
        window.MouseMove(On(0.6, 0.5), RawInputModifiers.LeftMouseButton);
        window.MouseUp(On(0.6, 0.5), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        var (east, north) = vm.SurveyPlan!.Sky!.ToOffset(new FramePoint(0.6, 0.5));
        Assert.Equal(Math.Round(east, 1), (double)vm.FramePlacement.EastArcmin!.Value, 1);
        Assert.Equal(Math.Round(north, 1), (double)vm.FramePlacement.NorthArcmin!.Value, 1);
        Assert.True(Named<Button>("SaveFramingButton").IsEffectivelyEnabled);   // #260: one Save for the mode and the frame
        Assert.False(Named<Button>("ResetFramingButton").IsEffectivelyEnabled);

        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        frame.Save(Path.Combine(folder, "frame-placement.png"));
    }
}
