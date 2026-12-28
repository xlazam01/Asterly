using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>Settings captions behind a round "i" (#388): none on the page until it is clicked, never a tooltip.</summary>
public sealed class SettingsCaptionAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<(Views.MainWindow Window, MainViewModel Model)> OpenAsync(string tab, bool night = false)
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            IsNightMode = night,
        };
        var window = new Views.MainWindow { DataContext = model, Width = 1440, Height = 1300 };
        window.Show();
        await model.RefreshAsync();
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = tab;
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text)).Select(t => t.Text!).ToList();

    private static List<ToggleButton> Toggles(Window window) =>
        window.GetVisualDescendants().OfType<ToggleButton>().Where(b => b.Classes.Contains("info") && b.IsEffectivelyVisible).ToList();

    [AvaloniaFact]
    [Trait("Requirement", "UI-002")]
    public async Task Basic_shows_no_caption_until_its_i_is_clicked_and_the_group_notes_follow_the_same_rule()
    {
        var (window, model) = await OpenAsync("Basic");

        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Sites, Rigs, Projects, horizons") || t.StartsWith("The OpenNGC files"));
        Assert.DoesNotContain(Texts(window), t => t.StartsWith("Online downloads") || t.StartsWith("Used from the start"));

        var data = model.Settings.Paths.First();
        var toggle = Toggles(window).First(b => b.DataContext == data);
        toggle.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(data.Hint, Texts(window));
        toggle.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(data.Hint, Texts(window));

        window.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "SkyModeInfo").IsChecked = true;
        window.GetVisualDescendants().OfType<ToggleButton>().Single(b => b.Name == "ForecastInfo").IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(Texts(window), t => t.StartsWith("Online downloads"));
        Assert.Contains(Texts(window), t => t.StartsWith("Used from the start"));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-004")]
    public async Task Expert_rows_keep_their_hint_behind_the_i_and_draw_only_red_on_black_at_night()
    {
        var (window, model) = await OpenAsync("Expert", night: true);
        var row = model.Settings.Groups.First().Rows.First();

        Assert.DoesNotContain(row.Hint, Texts(window));
        Toggles(window).First(b => b.DataContext == row).IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(row.Hint, Texts(window));

        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var folder = Path.Combine(HeadlessUiTests.RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "night-settings-captions.png");
        frame.Save(path);
        NightModeTests.AssertOnlyRedAndBlack(path);
        window.Close();
    }
}
