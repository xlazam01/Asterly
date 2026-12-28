using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#326: region packs on Framing: the area, the size before anything is fetched, the download, Offline and Delete.</summary>
public sealed class RegionPackAppTests : IDisposable
{
    private readonly TestData _data = new();
    private readonly string _packs = Path.Combine(Path.GetTempPath(), "asterly-packs-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        _data.Dispose();
        if (Directory.Exists(_packs))
            Directory.Delete(_packs, recursive: true);
    }

    private sealed class Tiles : HttpMessageHandler
    {
        public int Count;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Count);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(new byte[] { 0xFF, 0xD8 }) { Headers = { ContentType = new("image/jpeg") } },
            });
        }
    }

    private sealed class NoPictures : ICutoutSource
    {
        public Task<CutoutResult> GetAsync(CutoutRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CutoutResult(null, "No answer."));
    }

    private MainViewModel Create(Tiles tiles)
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now, null, new NoPictures(),
            regionPacks: new RegionPackStore(_packs), regionPackHttp: new HttpClient(tiles), regionPackDelay: TimeSpan.Zero)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
        };
    }

    [AvaloniaFact]
    [Trait("Requirement", "SKY-003")]
    public async Task A_region_pack_shows_its_size_first_downloads_only_when_asked_and_not_offline_and_can_be_deleted()
    {
        var tiles = new Tiles();
        var model = Create(tiles);
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Frame");
        await model.SurveyTask;
        Dispatcher.UIThread.RunJobs();

        T Named<T>(string name) where T : Control => window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);
        model.Cards.SetOpen("pick.regionpack", true);
        Dispatcher.UIThread.RunJobs();
        var packs = model.RegionPacks;

        // Around the selected target, with the detail of the picture shown and the size before anything is fetched.
        Assert.StartsWith("Around ", Named<TextBlock>("RegionPackCentre").Text);
        Assert.NotNull(packs.Plan);
        Assert.Matches(@"^\d+ tiles, about [\d.]+ MB, ", Named<TextBlock>("RegionPackEstimate").Text);
        Assert.Equal(0, tiles.Count);

        // Offline (the start): no download, and the note says why.
        Assert.Equal("Offline", model.SkyMode);
        Assert.False(packs.CanDownload);
        Assert.False(Named<Button>("RegionPackDownload").IsEffectivelyEnabled);
        Assert.Contains("Offline asks no server", Named<TextBlock>("RegionPackNote").Text);

        model.SkyMode = "Cached";
        packs.RadiusDeg = 1;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Named<Button>("RegionPackDownload").IsEffectivelyEnabled);
        var count = packs.Plan!.Tiles.Count;

        packs.DownloadCommand.Execute(null);
        await packs.DownloadTask;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(count, tiles.Count);
        var row = Assert.Single(packs.Packs);
        Assert.True(row.Pack.Complete);
        Assert.Equal($"{count} of {count} tiles · 1 kB", row.Detail);
        Assert.Contains(row.Pack.Folder, model.LocalHipsFolders);
        Assert.True(Named<ItemsControl>("RegionPackList").IsEffectivelyVisible);

        row.DeleteCommand.Execute(null);
        await packs.DownloadTask;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(packs.Packs);
        Assert.False(Directory.Exists(row.Pack.Folder));
        Assert.DoesNotContain(row.Pack.Folder, model.LocalHipsFolders);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "SKY-003")]
    public async Task A_pack_too_large_is_refused_with_a_reason_and_the_detail_follows_the_survey()
    {
        var model = Create(new Tiles());
        model.SkyMode = "Cached";
        await model.RefreshAsync();
        model.SelectedStage = model.Stages[2];
        await model.SurveyTask;
        var packs = model.RegionPacks;

        packs.RadiusDeg = 30;
        packs.Detail = packs.DetailChoices[^1];
        Assert.True(packs.Plan!.TooLarge);
        Assert.False(packs.CanDownload);
        Assert.Contains("Choose a smaller area or less detail", packs.EstimateText);

        model.SurveyName = "H-alpha (Finkbeiner)";
        Assert.Equal(new[] { 3 }, packs.DetailChoices.Select(d => d.Order));   // its HiPS stops at order 3
        Assert.Equal(3, packs.Detail!.Order);
        Assert.False(packs.Plan!.TooLarge);
    }

    [Fact]
    [Trait("Requirement", "SKY-002")]
    public void The_local_hips_folder_must_hold_a_hips_of_a_framing_survey_and_is_tried_first_once_saved()
    {
        var model = Create(new Tiles());
        var folder = Directory.CreateDirectory(Path.Combine(_packs, "my-2mass")).FullName;
        var row = model.Settings.Rows.Single(r => r.Key == "hipsFolder");

        row.Text = folder;
        model.Settings.SaveCommand.Execute(null);
        Assert.Contains("No HiPS of a Framing survey here", row.Error);
        Assert.Empty(model.LocalHipsFolders);

        File.WriteAllText(Path.Combine(folder, HipsFolder.PropertiesFile), "creator_did = ivo://CDS/P/2MASS/color\nhips_order = 3\nhips_tile_format = jpeg\n");
        Directory.CreateDirectory(Path.Combine(folder, "Norder3"));
        model.Settings.SaveCommand.Execute(null);
        Assert.Null(row.Error);
        Assert.Equal(new[] { folder }, model.LocalHipsFolders);
        Assert.Equal(folder, AppSettings.Load(_data.Folder).HipsFolder);
    }
}
