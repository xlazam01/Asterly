using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Tests.Shared;

namespace Planner.App.Tests;

/// <summary>The Project tab's Existing frames (#310): add a folder, see what the scan found, Apply, and the hours come from files.</summary>
public sealed class ExistingFramesAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _frames = Path.Combine(Path.GetTempPath(), "asterly-app-frames-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _data.Dispose();
        if (Directory.Exists(_frames))
            Directory.Delete(_frames, recursive: true);
    }

    private static string At(int minute) => new DateTime(2025, 10, 5, 21, 0, 0).AddMinutes(minute).ToString("yyyy-MM-dd'T'HH:mm:ss");

    private async Task<(MainViewModel, Views.MainWindow)> OpenAsync()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "ngc0224.json"),
            """{ "schemaVersion": 1, "name": "ngc0224", "target": "NGC0224", "state": "active", "goals": [ { "filter": "L-Pro", "hours": 4 } ] }""");
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        model.PickTab = "Project";
        Dispatcher.UIThread.RunJobs();
        return (model, window);
    }

    private static T Named<T>(Views.MainWindow window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    private static IReadOnlyList<string?> Texts(Views.MainWindow window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text).ToList();

    private static void Save(Views.MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick(2);
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        frame.Save(Path.Combine(folder, name + ".png"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "PROJ-005")]
    [Trait("Requirement", "PROJ-002")]
    public async Task Adding_a_folder_shows_the_preview_first_and_Apply_fills_the_hours_from_files()
    {
        var (model, window) = await OpenAsync();
        Assert.Equal("NGC0224", model.SelectedPick!.Id);
        Assert.True(Named<Button>(window, "AddFramesFolderButton").IsEffectivelyVisible);
        for (var i = 0; i < 24; i++)
            SyntheticFrames.Fits(_frames, $"L_{i:00}.fits", dateObs: At(i * 5));
        SyntheticFrames.Fits(_frames, "flat.fits", imageType: "FLAT", dateObs: At(500));

        await model.ExistingFrames.AddFolderAsync(_frames);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Named<Border>(window, "ScanPreviewPanel").IsEffectivelyVisible);
        Assert.Contains("24 unique light frames in 1 folder; 1 file skipped", Texts(window));
        Assert.Contains("24 frames, 2 h of 4 h; now 0 h (files)", Texts(window));
        Assert.Contains("Skipped 1 file: not a light frame (IMAGETYP FLAT)", Texts(window));
        Assert.False(Directory.Exists(Path.Combine(_data.Folder, "projects", "frames")));   // nothing written before Apply
        Save(window, "pick-project-existing-frames-preview");

        model.ExistingFrames.ApplyCommand.Execute(null);
        await model.ExistingFrames.ApplyCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.False(model.ExistingFrames.HasPreview);
        Assert.Equal(new[] { _frames }, model.ExistingFrames.Folders.Select(f => f.Path));
        Assert.Equal("24 light frames, scanned " + DateTime.UtcNow.ToString("yyyy-MM-dd"), model.ExistingFrames.Folders[0].State);
        Assert.Equal("2 h of 4 h (files)", model.ProjectFilters.Single(r => r.Filter == "L-Pro").ProgressText);
        Assert.StartsWith("Applied: 24 unique light frames", model.ExistingFrames.Status);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "projects", "frames", "ngc0224.json")));
        Save(window, "pick-project-existing-frames-applied");
    }

    [AvaloniaFact]
    [Trait("Requirement", "PROJ-001")]
    public async Task A_hand_set_value_shows_the_files_value_beside_it_and_Reset_goes_back_to_it()
    {
        var (model, _) = await OpenAsync();
        for (var i = 0; i < 12; i++)
            SyntheticFrames.Fits(_frames, $"L_{i:00}.fits", dateObs: At(i * 5));
        await model.ExistingFrames.AddFolderAsync(_frames);
        model.ExistingFrames.ApplyCommand.Execute(null);
        await model.ExistingFrames.ApplyCommand.WaitAsync();

        ProjectFilterRowViewModel Row() => model.ProjectFilters.Single(r => r.Filter == "L-Pro");
        Row().Progress = 3;
        model.SaveProjectCommand.Execute(null);
        await model.SaveProjectCommand.WaitAsync();
        Assert.Equal("3 h of 4 h (manual); the files say 1 h", Row().ProgressText);
        Assert.True(Row().IsOverridden);

        var manual = Row();
        manual.ResetCommand.Execute(null);
        await manual.ResetCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("1 h of 4 h (files)", Row().ProgressText);
    }
}
