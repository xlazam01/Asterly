using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.Tests;

/// <summary>The Framing tab (#260): the survey picture first, one Framing card with one Save / Undo / Reset bar.</summary>
public sealed class FramingCardAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class PictureCutouts(string path) : ICutoutSource
    {
        public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CutoutResult(path, null));
    }

    private void Project(string framing = "single")
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "andromeda.json"), $$"""
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "{{framing}}" }
            """);
    }

    private string GreyPicture()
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

    private async Task<(Views.MainWindow Window, MainViewModel Model)> OpenAsync(bool picture = true, string? path = null)
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, null,
            picture ? new PictureCutouts(path ?? GreyPicture()) : null)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
            SurveyImages = picture,
        };
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        window.Width = 1440;
        window.Height = 900;
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        model.SelectedPick = model.Picks!.Rows.Single(p => p.Id == "NGC0224");
        model.PickTab = "Framing";
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();
        window.CaptureRenderedFrame();
        return (window, model);
    }

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static double Top(Window window, Control control) => control.TranslatePoint(default, window)!.Value.Y;

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-007")]
    public async Task The_survey_picture_comes_first_at_full_width_and_the_diagram_only_without_it()
    {
        Project();
        var (window, model) = await OpenAsync();

        // #260: the picture with the real outline leads; the schematic diagram is not shown beside it.
        var picture = Named<SurveyImageView>(window, "PictureThumbnail");
        var card = Named<Border>(window, "FramingCard");
        Assert.True(picture.IsEffectivelyVisible);
        Assert.False(Named<FramingDiagram>(window, "FrameDiagram").IsEffectivelyVisible);
        Assert.True(Top(window, picture) < Top(window, card));
        Assert.True(Top(window, picture) < Top(window, Named<ItemsControl>(window, "FrameDetailLines")));
        Assert.Equal(card.Bounds.Width, picture.Bounds.Width, 30.0);
        Assert.True(picture.Bounds.Width > 400);

        // The numbers sit in the Framing card under the picture.
        Assert.True(Top(window, picture) < Top(window, Named<NumericUpDown>(window, "FrameEastInput")));
        Assert.Contains(Named<NumericUpDown>(window, "FrameEastInput"), card.GetVisualDescendants());
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Without_a_picture_the_frame_is_drawn_on_a_plain_sky_of_the_same_shape()
    {
        Project();
        var (window, model) = await OpenAsync(picture: false);

        // #295: no survey image, but the picture's place still shows the frame, the target and the compass, so a turn shows.
        var picture = Named<SurveyImageView>(window, "PictureThumbnail");
        Assert.True(picture.IsEffectivelyVisible);
        Assert.True(picture.Bounds.Height > 100);
        Assert.False(Named<FramingDiagram>(window, "FrameDiagram").IsEffectivelyVisible);
        Assert.NotNull(model.SurveyPlan!.Target);

        var before = model.FramePlacement.Outline!;
        model.FramePlacement.CameraAngle = model.FramePlacement.CameraAngle + 30m;
        Assert.NotEqual(before, model.FramePlacement.Outline);

        // At night the plain sky, the target and the frame are red steps only.
        model.IsNightMode = true;
        Dispatcher.UIThread.RunJobs();
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "night-framing-plain-sky.png");
        window.CaptureRenderedFrame()!.Save(path);
        NightModeTests.AssertOnlyRedAndBlack(path);
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Choosing_another_rig_redraws_the_frame_for_it_without_F5()
    {
        Project();
        var main = File.ReadAllText(Path.Combine(_data.Folder, "rigs", "main.json"));
        var focal = System.Text.RegularExpressions.Regex.Match(main, "\"focalLengthMm\":\\s*(\\d+)");
        Assert.True(focal.Success);
        var longer = int.Parse(focal.Groups[1].Value) * 2;
        File.WriteAllText(Path.Combine(_data.Folder, "rigs", "long.json"),
            main.Replace(focal.Value, $"\"focalLengthMm\": {longer}").Replace("\"name\": \"main\"", "\"name\": \"long\""));
        var (window, model) = await OpenAsync(picture: false);
        var before = model.FramePlacement.Outline!;

        Named<ComboBox>(window, "RigChoice").SelectedItem = "long";   // as the owner picks it in the top bar (#335)
        await model.RigChangePlanning;
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("NGC0224", model.SelectedPick!.Id);
        Assert.NotEqual(before, model.FramePlacement.Outline);
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-004")]
    public async Task The_mosaic_angle_line_follows_its_field_and_is_named_apart_from_the_exported_angle()
    {
        Project("mosaic");
        var (window, model) = await OpenAsync(picture: false);

        // #410: the mosaic's own field and line share one name; the station's angle is the one the export writes, for one frame.
        Assert.Equal("Mosaic camera angle (degrees)", Named<TextBlock>(window, "MosaicAngleTitle").Text);
        model.MosaicSettings.CameraAngle = 194m;

        Assert.Contains(model.FrameDetailLines, l => l.StartsWith("Mosaic camera angle: 194 degrees (unsaved", StringComparison.Ordinal));
        var exported = Assert.Single(model.FrameDetailLines, l => l.StartsWith(model.CameraAngleTitle.Replace(" (degrees)", "") + ": ", StringComparison.Ordinal));
        Assert.Contains("one frame on the target", exported);
        Assert.DoesNotContain("194", exported);
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-004")]
    public async Task A_kept_mosaic_is_set_by_hand_and_the_outlines_follow_the_fields_before_save()
    {
        Project("mosaic");
        var (window, model) = await OpenAsync(picture: false);
        var form = Named<StackPanel>(window, "MosaicSettingsForm");
        var reset = Named<Button>(window, "ResetMosaicButton");

        // #303: the computed 3 x 2 in the fields; nothing changed, nothing manual yet.
        Assert.True(form.IsEffectivelyVisible);
        Assert.False(Named<StackPanel>(window, "FramePlacementForm").IsEffectivelyVisible);
        Assert.Equal((3m, 2m), (model.MosaicSettings.Across, model.MosaicSettings.Down));
        Assert.Equal(6, model.SurveyPlan!.Frames.Count);
        Assert.False(model.FramingChanged);
        Assert.False(reset.IsEffectivelyEnabled);

        // A draft redraws the panels on the same picture at once; Undo puts it back.
        var request = model.SurveyPlan.Request;
        model.MosaicSettings.Across = 2m;
        model.MosaicSettings.CameraAngle = 0m;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(4, model.SurveyPlan!.Frames.Count);
        Assert.Same(request, model.SurveyPlan.Request);
        Assert.True(model.FramingChanged);
        model.UndoFramingCommand.Execute(null);
        Assert.Equal(6, model.SurveyPlan!.Frames.Count);
        Assert.False(model.FramingChanged);

        // Saved, it is the project's lock and shows as manual; Reset brings back the computed mosaic.
        model.MosaicSettings.Across = 2m;
        model.MosaicSettings.CameraAngle = 0m;
        model.SaveFramingCommand.Execute(null);
        await model.SaveFramingCommand.WaitAsync();
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();
        var locked = ProjectFile.Load(_data.Folder, "andromeda").FramingLock!;
        Assert.Equal((2, 2, 90.0), (locked.Columns, locked.Rows, locked.PositionAngleDeg));
        Assert.Equal((2m, 180m), (model.MosaicSettings.Across, model.MosaicSettings.CameraAngle));
        Assert.True(model.MosaicSettings.IsManual);
        Assert.True(Named<Button>(window, "ResetMosaicButton").IsEffectivelyEnabled);

        model.ResetMosaicCommand.Execute(null);
        await model.ResetMosaicCommand.WaitAsync();
        await model.SurveyTask;
        Assert.Equal(3, ProjectFile.Load(_data.Folder, "andromeda").FramingLock!.Columns);
        Assert.False(model.MosaicSettings.IsManual);
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-004")]
    public async Task A_mosaic_is_dragged_unless_locked_and_a_draft_off_the_picture_gets_a_picture_that_holds_it()
    {
        Project("mosaic");
        var (window, model) = await OpenAsync();
        model.DraftPictureDelay = TimeSpan.Zero;
        var first = model.SurveyPlan!;
        var (ra, dec) = model.MosaicSettings.Centre;

        // #306: the caption gives NINA's camera angle, the number in the field; the Lock box shows with something to drag.
        var angle = model.MosaicSettings.CameraAngle!.Value;
        Assert.Contains($"camera angle {angle:0} degrees", model.SurveyStatus);
        Assert.True(Named<CheckBox>(window, "PictureLockChoice").IsEffectivelyVisible);
        Assert.Equal(new[] { "Online", "Cached", "Offline" }, Named<ListBox>(window, "SkyModeChoice").ItemsSource!.Cast<string>());   // #334

        // Locked, the picture moves nothing; unlocked, the grid is centred where it is dragged to (to the right is west).
        model.PictureLocked = true;
        Assert.False(model.MovePictureCommand.CanExecute(new FramePoint(0.55, 0.5)));
        model.PictureLocked = false;
        model.MovePictureCommand.Execute(new FramePoint(0.55, 0.5));
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.MosaicSettings.IsMoved);
        Assert.True(model.FramingChanged);
        var (movedRa, movedDec) = model.MosaicSettings.Centre;
        Assert.True(movedRa < ra);
        Assert.Equal(dec, movedDec, 6);
        Assert.Same(first.Request, model.SurveyPlan!.Request);

        // Turned upright, the 3 x 2 runs off the picture: the caption follows at once and a picture that holds it comes after.
        var upright = (angle + 90m) % 360m;
        model.MosaicSettings.CameraAngle = upright;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains($"camera angle {upright:0} degrees", model.SurveyStatus);
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();
        Assert.NotEqual(first.Request, model.SurveyPlan!.Request);
        Assert.True(CutoutPlan.Holds(model.SurveyPlan.Frames));
        Assert.NotNull(model.SurveyPlan.Target);

        // Saved, the lock is where the grid was dropped.
        model.SaveFramingCommand.Execute(null);
        await model.SaveFramingCommand.WaitAsync();
        await model.SurveyTask;
        var locked = ProjectFile.Load(_data.Folder, "andromeda").FramingLock!;
        Assert.Equal(movedRa, locked.CenterRaHours, 6);
        Assert.Equal(FramingRules.LongSideDeg((double)upright), locked.PositionAngleDeg, 6);
        Assert.False(model.MosaicSettings.IsMoved);
    }

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-007")]
    [Trait("Requirement", "FRAME-004")]
    public async Task One_save_bar_keeps_the_mode_and_the_frame_and_undo_puts_both_back()
    {
        Project();
        var (window, model) = await OpenAsync();
        var save = Named<Button>(window, "SaveFramingButton");
        var undo = Named<Button>(window, "UndoFramingButton");
        Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => b.IsEffectivelyVisible && (b.Content as string)?.StartsWith("Save") == true);
        Assert.False(model.FramingChanged);
        Assert.False(save.IsEffectivelyEnabled);

        // A moved frame and another mode are one set of changes; Undo puts both back.
        model.FramePlacement.CameraAngle = 300m;
        model.SelectedFramingChoice = "Mosaic";
        Dispatcher.UIThread.RunJobs();
        Assert.True(model.FramingChanged);
        Assert.True(save.IsEffectivelyEnabled);
        Assert.False(Named<StackPanel>(window, "FramePlacementForm").IsEffectivelyVisible);   // a mosaic has no single frame to place
        undo.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(("Single frame", 125m), (model.SelectedFramingChoice, model.FramePlacement.CameraAngle));
        Assert.False(model.FramingChanged);

        // Save keeps a placed frame with the project as manual.
        model.FramePlacement.CameraAngle = 300m;
        model.SaveFramingCommand.Execute(null);
        await model.SaveFramingCommand.WaitAsync();
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();
        Assert.True(File.Exists(Path.Combine(_data.Folder, "overrides", "projects", "andromeda.json")));
        Assert.Equal(300m, model.FramePlacement.CameraAngle);
        Assert.True(model.FramePlacement.IsManual);
        Assert.False(model.FramingChanged);
        Assert.True(Named<Button>(window, "ResetFramingButton").IsEffectivelyEnabled);

        // And the mode the same way.
        model.SelectedFramingChoice = "Mosaic";
        model.SaveFramingCommand.Execute(null);
        await model.SaveFramingCommand.WaitAsync();
        Assert.Equal(FramingMode.Mosaic, ProjectFile.Load(_data.Folder, "andromeda").FramingMode);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task The_text_list_keeps_only_what_the_cards_lack()
    {
        Project();
        var (window, model) = await OpenAsync();

        var lines = Named<ItemsControl>(window, "FrameDetailLines").Items.OfType<string>().ToList();
        Assert.DoesNotContain(lines, l => l.StartsWith("Field of view: "));  // #286: the picture's sensor label
        Assert.DoesNotContain(lines, l => l.StartsWith("Target size: "));    // the picture's target label
        Assert.DoesNotContain(lines, l => l.StartsWith("After the flip"));   // Situation's flip line
        Assert.Contains(lines, l => l.StartsWith("Pixel scale: "));
        Assert.Contains(lines, l => l.StartsWith("NINA camera angle: "));
        Assert.DoesNotContain(lines, l => l.StartsWith("Framing: "));        // the Fit and Fill cards
        Assert.DoesNotContain(lines, l => l.StartsWith("Mode: "));           // the Mode card
        Assert.Contains(model.SelectedFrameDetail, l => l.StartsWith("Framing: "));   // the full list stays for the command line
    }
}
