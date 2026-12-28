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

namespace Planner.App.Tests;

public sealed class SurveyAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private sealed class FakeCutouts : ICutoutSource
    {
        public List<CutoutRequest> Requests { get; } = new();

        public Func<CutoutRequest, Task<CutoutResult>> Respond { get; set; } =
            request => Task.FromResult(new CutoutResult($"cache/{request.CacheKey}.jpg", null));

        /// <summary>#334: whether a picture is on disk; Offline asks only for those.</summary>
        public bool Cached { get; set; }

        /// <summary>#334: the shares of a download reported before the answer.</summary>
        public double[] Shares { get; set; } = Array.Empty<double>();

        public IProgress<double>? LastProgress { get; private set; }

        public bool IsCached(CutoutRequest request) => Cached;

        public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default) => GetAsync(request, null, cancellationToken);

        public Task<CutoutResult> GetAsync(CutoutRequest request, IProgress<double>? progress, CancellationToken cancellationToken = default)
        {
            Requests.Add(request);
            LastProgress = progress;
            foreach (var share in Shares)
                progress?.Report(share);
            return Respond(request);
        }
    }

    private MainViewModel Create(FakeCutouts cutouts, string rig = "main")
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, null, cutouts)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = rig,
        };
    }

    private static async Task ToFrame(MainViewModel vm)
    {
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[2];
        await vm.SurveyTask;
    }

    // ---- when it loads ----------------------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task It_starts_Offline_asks_nothing_and_says_the_picture_is_missing()
    {
        var cutouts = new FakeCutouts();
        var vm = Create(cutouts);

        await ToFrame(vm);

        // #334: Offline until the owner chooses Online; nothing on disk, so the source is not even asked.
        Assert.Equal("Offline", vm.SkyMode);
        Assert.Empty(cutouts.Requests);
        Assert.Null(vm.SurveyImagePath);
        Assert.Equal("Missing", vm.SurveyPicture!.Label);
        Assert.Contains("Choose Online to download it.", vm.SurveyStatus);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Offline_a_picture_on_disk_is_shown_and_called_available_with_its_source_kept()
    {
        var cutouts = new FakeCutouts
        {
            Cached = true,
            Respond = r => Task.FromResult(new CutoutResult($"cache/{r.CacheKey}-nina.jpg", null, null, PictureStatus.NinaCache())),
        };
        var vm = Create(cutouts);

        await ToFrame(vm);

        Assert.Single(cutouts.Requests);
        Assert.Null(cutouts.LastProgress);                                 // a picture on disk is not a download
        Assert.EndsWith("-nina.jpg", vm.SurveyImagePath);
        Assert.Equal("Available", vm.SurveyPicture!.Label);
        Assert.Equal(PictureSource.NinaCache, vm.SurveyPicture.Source);
        Assert.Contains("NINA sky map cache", vm.SurveyChipDetail);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Choosing_Online_fetches_the_selected_targets_cutout_and_remembers_the_choice()
    {
        var cutouts = new FakeCutouts();
        var vm = Create(cutouts);
        await ToFrame(vm);

        vm.SkyMode = "Online";
        await vm.SurveyTask;

        var request = Assert.Single(cutouts.Requests);
        Assert.Equal(0.0, request.RotationDeg, 6);                         // #295: north up, the frame turns on it
        Assert.Equal(10.68458, request.RaDeg, 4);
        Assert.Equal($"cache/{request.CacheKey}.jpg", vm.SurveyImagePath);
        Assert.StartsWith("Survey image: DSS2 colour, 2.99 x 2.00 degrees around the 1.50 x 1.00 degree frame, north up", vm.SurveyStatus);
        Assert.StartsWith("Digitized Sky Survey, STScI/NASA.", vm.SurveyCredit);

        Assert.Equal("Online", Create(new FakeCutouts()).SkyMode);         // a new session remembers it

        vm.SkyMode = "Offline";
        await vm.SurveyTask;
        Assert.Equal("Missing", vm.SurveyPicture!.Label);                  // the fake keeps nothing on disk
        Assert.Single(cutouts.Requests);
        Assert.Equal("Offline", Create(new FakeCutouts()).SkyMode);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Settings_offers_the_same_Online_Offline_choice_and_each_place_shows_the_others()
    {
        var cutouts = new FakeCutouts();
        var vm = Create(cutouts);
        await ToFrame(vm);
        Assert.Equal("Offline", vm.Settings.SkyMode);

        vm.Settings.SkyMode = "Online";
        Assert.Equal("Offline", vm.SkyMode);                               // until saved
        vm.Settings.SaveCommand.Execute(null);
        await vm.SurveyTask;
        Assert.Equal("Online", vm.SkyMode);
        Assert.Single(cutouts.Requests);                                   // in use at once

        vm.SkyMode = "Offline";                                            // the toolbar choice shows in Settings
        Assert.Equal("Offline", vm.Settings.SkyMode);
        Assert.False(vm.Settings.HasChanges);

        vm.Settings.SkyMode = "Cached";
        vm.Settings.SaveCommand.Execute(null);
        Assert.Equal("Cached", vm.SkyMode);
        Assert.True(vm.IsSkyOnline);                                       // Cached may still download what is missing
        Assert.False(vm.PrefersSkyDownload);
        Assert.Equal("Cached", Create(new FakeCutouts()).SkyMode);         // remembered
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Online_prefers_a_download_and_Cached_does_not()
    {
        var vm = Create(new FakeCutouts());
        await ToFrame(vm);

        vm.SkyMode = "Online";
        Assert.True(vm.PrefersSkyDownload);
        vm.SkyMode = "Cached";
        Assert.False(vm.PrefersSkyDownload);
        Assert.True(vm.IsSkyOnline);
        vm.SkyMode = "Offline";
        Assert.False(vm.IsSkyOnline);
        Assert.Equal(new[] { "Online", "Cached", "Offline" }, vm.SkyModes);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public void The_picture_opacity_is_kept_between_20_and_100_percent_and_remembered()
    {
        var vm = Create(new FakeCutouts());
        Assert.Equal(100, vm.PictureOpacityPercent);

        vm.PictureOpacityPercent = 55;
        Assert.Equal(0.55, vm.PictureOpacity, 3);
        vm.PictureOpacityPercent = 5;
        Assert.Equal(20, vm.PictureOpacityPercent);                        // never dimmed out of sight

        Assert.Equal(20, Create(new FakeCutouts()).PictureOpacityPercent); // a new session remembers it
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Choosing_another_target_fetches_its_cutout_and_leaving_the_frame_stage_clears_the_picture()
    {
        var cutouts = new FakeCutouts();
        var vm = Create(cutouts);
        vm.SurveyImages = true;
        await ToFrame(vm);
        Assert.Single(cutouts.Requests);

        vm.SelectedPick = vm.Picks!.Rows.Single(r => r.Id == "NGC3031");
        await vm.SurveyTask;
        Assert.Equal(2, cutouts.Requests.Count);
        Assert.NotEqual(cutouts.Requests[0].CacheKey, cutouts.Requests[1].CacheKey);

        vm.SelectedStage = vm.Stages[1];
        await vm.SurveyTask;
        Assert.Null(vm.SurveyImagePath);
        Assert.Equal("", vm.SurveyStatus);
        Assert.Equal(2, cutouts.Requests.Count);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_failure_is_written_out_and_the_plan_is_untouched()
    {
        var cutouts = new FakeCutouts { Respond = _ => Task.FromResult(new CutoutResult(null, "The survey service answered 503 (Service Unavailable).")) };
        var vm = Create(cutouts);
        vm.SurveyImages = true;

        await ToFrame(vm);

        Assert.Null(vm.SurveyImagePath);
        Assert.Equal("The survey service answered 503 (Service Unavailable).", vm.SurveyStatus);
        Assert.NotEmpty(vm.Picks!.Rows);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Without_a_rig_there_is_no_cutout_and_nothing_is_fetched()
    {
        var cutouts = new FakeCutouts();
        var vm = Create(cutouts, rig: MainViewModel.NoRig);
        vm.SurveyImages = true;

        await ToFrame(vm);

        Assert.Empty(cutouts.Requests);
        Assert.Equal("No survey image: it needs a Rig for the field of view.", vm.SurveyStatus);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task A_slow_answer_for_an_earlier_choice_never_replaces_the_current_picture()
    {
        var first = new TaskCompletionSource<CutoutResult>();
        var cutouts = new FakeCutouts();
        cutouts.Respond = request => cutouts.Requests.Count == 1 ? first.Task : Task.FromResult(new CutoutResult("second.jpg", null));
        var vm = Create(cutouts);
        vm.SurveyImages = true;
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[2];
        var firstLoad = vm.SurveyTask;

        vm.SelectedPick = vm.Picks!.Rows.Single(r => r.Id == "NGC3031");
        await vm.SurveyTask;
        first.SetResult(new CutoutResult("first.jpg", null));
        await firstLoad;

        Assert.Equal("second.jpg", vm.SurveyImagePath);
    }

    // ---- the picture panel on the Project tab of Pick ---------------------------------------------------------------

    private static async Task ToProjectTab(MainViewModel vm)
    {
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[1];
        vm.PickTab = "Project";
        await vm.SurveyTask;
    }

    [Fact]
    [Trait("Requirement", "UI-008")]
    public async Task The_Project_tab_asks_for_no_picture_offline_and_says_it_is_missing()
    {
        var cutouts = new FakeCutouts();
        var vm = Create(cutouts);

        await ToProjectTab(vm);

        Assert.Empty(cutouts.Requests);
        Assert.False(vm.SurveyLoading);
        Assert.Equal("Missing", vm.SurveyPicture!.Label);
    }

    [Fact]
    [Trait("Requirement", "UI-008")]
    public async Task The_panel_says_it_is_loading_while_the_picture_is_fetched_then_shows_it_and_a_failure_is_written_out()
    {
        var pending = new TaskCompletionSource<CutoutResult>();
        var cutouts = new FakeCutouts { Respond = _ => pending.Task };
        var vm = Create(cutouts);
        vm.SurveyImages = true;
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[1];

        vm.PickTab = "Project";
        Assert.True(vm.SurveyLoading);
        Assert.Equal("Loading the survey image...", vm.SurveyStatus);
        Assert.Null(vm.SurveyImagePath);

        pending.SetResult(new CutoutResult("thumb.jpg", null));
        await vm.SurveyTask;
        Assert.False(vm.SurveyLoading);
        Assert.Equal("thumb.jpg", vm.SurveyImagePath);

        var failing = new FakeCutouts { Respond = _ => Task.FromResult(new CutoutResult(null, "The survey service answered 503 (Service Unavailable).")) };
        var other = Create(failing);
        other.SurveyImages = true;
        await ToProjectTab(other);
        Assert.False(other.SurveyLoading);
        Assert.Equal("The survey service answered 503 (Service Unavailable).", other.SurveyStatus);
    }

    [Fact]
    [Trait("Requirement", "UI-008")]
    public async Task The_picture_follows_the_tab_Situation_asks_for_none_and_Framing_on_Pick_loads_it()
    {
        var cutouts = new FakeCutouts();
        var vm = Create(cutouts);
        vm.SurveyImages = true;
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[1];
        await vm.SurveyTask;
        Assert.Empty(cutouts.Requests);                                    // Situation: no picture

        vm.PickTab = "Framing";
        await vm.SurveyTask;
        Assert.Single(cutouts.Requests);                                   // Framing on Pick shows the picture, as the Frame stage did
        Assert.NotNull(vm.SurveyImagePath);

        vm.PickTab = "Situation";
        await vm.SurveyTask;
        Assert.Null(vm.SurveyImagePath);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-008")]
    public async Task The_panel_shows_a_progress_bar_while_loading_and_its_status_text()
    {
        var pending = new TaskCompletionSource<CutoutResult>();
        var vm = Create(new FakeCutouts { Respond = _ => pending.Task });
        vm.SkyMode = "Online";
        var window = new Views.MainWindow { DataContext = vm };
        window.Show();
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[1];
        vm.PickTab = "Framing";                                          // the picture is on Framing since #127
        Dispatcher.UIThread.RunJobs();

        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        Assert.True(Named<StackPanel>("PicturePanel").IsEffectivelyVisible);
        Assert.True(Named<ProgressBar>("PictureLoading").IsEffectivelyVisible);
        Assert.Equal("Loading the survey image...", vm.SurveyStatus);
        // #334: Online, the chip says it is downloading; with no size known the thin running bar shows too.
        Assert.True(Named<Button>("PictureStatusChip").IsEffectivelyVisible);
        Assert.Equal("Downloading", Named<TextBlock>("PictureStatusLabel").Text);
        Assert.Equal("Online", Named<ListBox>("SkyModeChoice").SelectedItem);

        pending.SetResult(new CutoutResult(null, "The survey service did not answer."));
        await vm.SurveyTask;
        Dispatcher.UIThread.RunJobs();
        Assert.False(Named<ProgressBar>("PictureLoading").IsEffectivelyVisible);
        Assert.True(Named<Button>("PictureStatusChip").IsEffectivelyVisible);
        Assert.Equal("Failed: not available", Named<TextBlock>("PictureStatusLabel").Text);
        Assert.Contains("The survey service did not answer.", vm.SurveyChipDetail);
        Assert.True(vm.SurveyPicture!.CanRetry);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-008")]
    public async Task Online_a_download_of_known_size_fills_the_chips_bar_in_place_of_the_running_bar()
    {
        var pending = new TaskCompletionSource<CutoutResult>();
        var vm = Create(new FakeCutouts { Respond = _ => pending.Task, Shares = new[] { 0.2, 0.43 } });
        vm.SkyMode = "Online";
        var window = new Views.MainWindow { DataContext = vm };
        window.Show();
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages[1];
        vm.PickTab = "Framing";
        Dispatcher.UIThread.RunJobs();

        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        Assert.Equal("Downloading 43 %", Named<TextBlock>("PictureStatusLabel").Text);
        Assert.Equal(4, vm.SurveyPicture!.Score);                          // four of the ten steps filled
        Assert.False(vm.SurveyPicture.ShowsScore);                         // progress, so no "4/10"
        Assert.False(Named<ProgressBar>("PictureLoading").IsEffectivelyVisible);

        pending.SetResult(new CutoutResult("done.jpg", null));
        await vm.SurveyTask;
        Dispatcher.UIThread.RunJobs();
        Assert.StartsWith("Online: DSS", Named<TextBlock>("PictureStatusLabel").Text);
        Assert.True(vm.SurveyPicture!.ShowsScore);
    }

    // ---- what is drawn ---------------------------------------------------------------------------------------------

    private string WriteTestPicture()
    {
        var picture = new WriteableBitmap(new PixelSize(300, 200), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        using (var frame = picture.Lock())
        {
            var row = new byte[300 * 4];
            for (var y = 0; y < 200; y++)
            {
                for (var x = 0; x < 300; x++)
                {
                    row[x * 4] = (byte)(x * 255 / 299);        // blue
                    row[x * 4 + 1] = (byte)(y * 255 / 199);    // green
                    row[x * 4 + 2] = (byte)((x + y) % 256);    // red
                    row[x * 4 + 3] = 255;
                }

                System.Runtime.InteropServices.Marshal.Copy(row, 0, frame.Address + y * frame.RowBytes, row.Length);
            }
        }

        var path = Path.Combine(_data.Folder, "picture.png");
        picture.Save(path);
        return path;
    }

    private static string Frame(Views.MainWindow window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name + ".png");
        frame.Save(path);
        return path;
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task The_frame_stage_shows_the_picture_with_its_credit_and_at_night_only_in_red()
    {
        var picturePath = WriteTestPicture();
        var cutouts = new FakeCutouts { Respond = _ => Task.FromResult(new CutoutResult(picturePath, null)) };
        var model = Create(cutouts);
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Frame");
        Dispatcher.UIThread.RunJobs();

        var texts = () => window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        Assert.Contains(texts(), t => t == "Missing");                            // #334: Offline, nothing on disk
        var view = window.GetVisualDescendants().OfType<SurveyImageView>().Single();
        Assert.True(view.Bounds.Height > 0);                                   // #295: the frame on a plain sky until a picture comes
        Assert.DoesNotContain(model.SurveyChipDetail, "Digitized Sky Survey");

        window.GetVisualDescendants().OfType<ListBox>().Single(c => c.Name == "SkyModeChoice").SelectedItem = "Online";
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();

        Assert.True(view.Bounds.Height > 100);
        Assert.Contains(texts(), t => t.StartsWith("Online: DSS"));              // #333: the chip names the source...
        Assert.Contains("Digitized Sky Survey, STScI/NASA.", model.SurveyChipDetail);   // ...and its detail keeps the credit and the caption
        Assert.Contains("Survey image: DSS2 colour,", model.SurveyChipDetail);
        var day = Frame(window, "frame-survey");

        model.IsNightMode = true;
        Dispatcher.UIThread.RunJobs();
        var night = Frame(window, "night-frame-survey");

        NightModeTests.AssertOnlyRedAndBlack(night);                           // the picture is turned into red too
        Assert.NotEqual(new FileInfo(day).Length, new FileInfo(night).Length);
    }

    [AvaloniaFact]
    [Trait("Requirement", "SKY-001")]
    public async Task The_survey_picker_draws_the_picture_from_the_chosen_survey_with_its_credit_under_it_and_is_remembered()
    {
        var picturePath = WriteTestPicture();
        var cutouts = new FakeCutouts
        {
            Respond = request => Task.FromResult(new CutoutResult(picturePath, null, request.SkySurvey.Credit)),
        };
        var model = Create(cutouts);
        model.SkyMode = "Online";
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Frame");
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();

        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        var picker = Named<ComboBox>("SurveyChoice");
        Assert.Equal(new[] { "DSS2 colour", "Pan-STARRS", "2MASS", "H-alpha (Finkbeiner)" }, picker.ItemsSource!.Cast<string>());
        Assert.Equal("DSS2 colour", picker.SelectedItem);
        Assert.True(Named<TextBlock>("PictureCredit").IsEffectivelyVisible);
        Assert.Equal(SkySurveys.Dss2Colour.Credit, Named<TextBlock>("PictureCredit").Text);

        picker.SelectedItem = "2MASS";
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SkySurveys.TwoMass.Id, cutouts.Requests[^1].Survey);
        Assert.Equal(SkySurveys.TwoMass.Credit, Named<TextBlock>("PictureCredit").Text);
        Assert.StartsWith("Survey image: 2MASS,", model.SurveyStatus);
        Assert.Equal(SkySurveys.TwoMass.Id, AppSettings.Load(_data.Folder).SkySurvey);   // kept for the next start

        // A new start reads the same survey.
        Assert.Equal(SkySurveys.TwoMass.Id, Create(new FakeCutouts()).Survey.Id);
    }
}
