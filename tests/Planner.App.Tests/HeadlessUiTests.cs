using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.App.Views;
using Planner.Core;
using Planner.Core.Tests;

[assembly: AvaloniaTestApplication(typeof(Planner.App.Tests.TestAppBuilder))]

namespace Planner.App.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<Planner.App.App>()
            .WithAsterlyFonts()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
}

public sealed class HeadlessUiTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<(MainWindow Window, MainViewModel Model)> OpenAsync()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        var window = new MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static IReadOnlyList<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && !string.IsNullOrEmpty(t.Text))
            .Select(t => t.Text!).ToList();

    private static T Named<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    public static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Asterly.sln")))
            directory = directory.Parent;

        return directory?.FullName ?? AppContext.BaseDirectory;
    }

    private static string ScreenshotFolder()
    {
        var folder = Path.Combine(RepositoryRoot(), "artifacts", "screenshots");
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string Capture(Window window, string name)
    {
        Dispatcher.UIThread.RunJobs();
        var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("no frame was rendered");
        var path = Path.Combine(ScreenshotFolder(), name + ".png");
        frame.Save(path);
        return path;
    }

    // ---- the window ----------------------------------------------------------------------------------------------

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task The_window_shows_the_stage_rail_with_Today_and_Pick_and_their_pages_and_Frame_is_a_tab_of_the_detail()
    {
        var (window, _) = await OpenAsync();

        var rail = window.FindControl<ListBox>("StageRail")!;
        var labels = window.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => rail.IsVisualAncestorOf(t) && t.IsEffectivelyVisible && t.Text != Planner.App.Theme.SelectionMarker.Text)
            .Select(t => t.Text).ToList();

        Assert.Equal(9, rail.ItemCount);                            // Frame is still a stage for the code that opens it, but it has no line in the rail
        Assert.Equal(new[] { "Today", "Weather", "Sky and Moon", "Site", "Pick", "Targets", "Projects", "Preflight", "Export" }, labels);   // ADR 0006: "Pick" is the group's label
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-002")]
    public async Task Conditions_is_the_first_screen_and_names_the_night_in_the_title_not_in_a_line_of_its_own()
    {
        var (window, _) = await OpenAsync();

        var texts = Texts(window);

        // The night is the title's and the sidebar's; the dark hours are drawn on the keogram, so the line above the headline went.
        Assert.Contains("Today · Wed 21 Oct 2026", texts);
        Assert.DoesNotContain(texts, t => t.StartsWith("Night of ", StringComparison.Ordinal));
        Assert.Contains("No forecast: the astronomy only.", texts);
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task Choosing_pick_shows_the_ranked_list_and_the_detail_of_the_selected_target()
    {
        var (window, model) = await OpenAsync();

        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        Assert.True(model.IsPickStage);
        var list = Named<ListBox>(window, "PickList");
        Assert.Equal(2, list.ItemCount);
        var texts = Texts(window);
        Assert.Contains(texts, t => t.Contains("NGC0224"));
        Assert.Contains(texts, t => t.Contains("M31 Andromeda Galaxy"));
        Assert.Contains(texts, t => t.Contains("10.0 h usable"));          // the Target signal of the selected target
        Assert.DoesNotContain("Night of Wed 21 Oct 2026 at home (Europe/Prague)", texts);   // the Conditions screen is hidden
    }

    [AvaloniaFact]
    [Trait("Requirement", "PICK-009")]
    public async Task Selecting_another_pick_changes_the_detail()
    {
        var (window, model) = await OpenAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        Dispatcher.UIThread.RunJobs();

        Named<ListBox>(window, "PickList").SelectedIndex = 1;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("NGC3031", model.SelectedPick!.Id);
        Assert.Contains(Texts(window), t => t.Contains("7.4 h usable"));
    }

    [AvaloniaFact]
    [Trait("Requirement", "COND-003")]
    public async Task A_data_problem_shows_as_a_message_in_the_window()
    {
        var (window, model) = await OpenAsync();
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), "{ \"schemaVersion\": 9 }");

        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(Texts(window), t => t.Contains("home.json") && t.Contains("newer"));
    }

    // ---- screenshots ----------------------------------------------------------------------------------------------

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task Screenshots_of_the_light_look_are_rendered_headless_and_saved()
    {
        // The Navy rail day look (docs/adr/0008), kept as pictures to compare with the design.
        File.WriteAllText(Path.Combine(_data.Folder, "app-settings.json"),
            """{ "settingsVersion": 2, "weatherOnStart": false, "seeingOnStart": false, "look": "light" }""");
        var (window, model) = await OpenAsync();
        Assert.Equal(Avalonia.Styling.ThemeVariant.Light, model.ThemeVariant);
        var rail = window.FindControl<ListBox>("StageRail")!;

        var paths = new List<string> { Capture(window, "light-conditions") };
        foreach (var stage in new[] { "Weather", "Sky", "Site", "Projects", "Preflight", "Export", "Pick" })
        {
            rail.Select(stage);
            paths.Add(Capture(window, "light-" + stage.ToLowerInvariant()));
        }
        foreach (var tab in new[] { "Project", "Framing" })
        {
            model.PickTab = tab;
            paths.Add(Capture(window, "light-pick-" + tab.ToLowerInvariant()));
        }
        model.IsSettingsOpen = true;
        foreach (var tab in model.Settings.Tabs)
        {
            model.Settings.SelectedTab = tab;
            paths.Add(Capture(window, "light-settings-" + tab.ToLowerInvariant()));
        }

        foreach (var path in paths)
            Assert.True(new FileInfo(path).Length > 3000, $"{path} looks empty");
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task Screenshots_of_the_screens_are_rendered_headless_and_saved()
    {
        var (window, _) = await OpenAsync();
        var rail = window.FindControl<ListBox>("StageRail")!;

        var paths = new List<string> { Capture(window, "conditions") };
        rail.Select("Pick");
        paths.Add(Capture(window, "pick"));
        rail.Select("Export");
        paths.Add(Capture(window, "placeholder"));

        foreach (var path in paths)
        {
            Assert.True(File.Exists(path));
            Assert.True(new FileInfo(path).Length > 3000, $"{path} looks empty");
            using var image = new Bitmap(path);
            Assert.True(image.PixelSize.Width >= 600 && image.PixelSize.Height >= 400);
        }

        Assert.Equal(3, paths.Distinct().Count());
        Assert.NotEqual(new FileInfo(paths[0]).Length, new FileInfo(paths[1]).Length);   // different screens look different
    }

    // ---- structure and wording -----------------------------------------------------------------------------------

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void The_views_hold_no_logic_only_the_generated_loading_of_their_markup()
    {
        var views = typeof(MainWindow).Assembly.GetTypes().Where(t => t.Namespace == "Planner.App.Views").ToList();
        Assert.NotEmpty(views);

        foreach (var view in views)
        {
            var methods = view.GetMethods(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(m => !m.IsSpecialName && !m.Name.StartsWith('<') && !m.Name.StartsWith("!XamlIl"))
                .Select(m => m.Name);

            // The rest is generated by the XAML compiler. The one exception is the frameless main window: moving, minimising,
            // maximising and closing a window with no system frame can only be done from code-behind, and so is keeping the first
            // window inside the screen's working area (#122). Those handlers touch the window and nothing else; they decide nothing
            // about the plan. Putting the window back where it was closed (#69) is the same kind: its size and place, nothing else.
            var windowChrome = view == typeof(MainWindow)
                ? "|OnDragRegionPressed|OnDragRegionDoubleTapped|OnMinimize|OnMaximize|OnClose|ToggleMaximised|OnOpened|FitToWorkingArea"
                  + "|OnClosing|OnPropertyChanged|KeepNormal|Restore"
                : "";
            Assert.All(methods, name => Assert.Matches(@"^(InitializeComponent|CreateContext|Build_\d+" + windowChrome + ")$", name));
        }
    }

    [Fact]
    [Trait("Requirement", "UI-006")]
    public void The_app_carries_no_telemetry_or_analytics_libraries()
    {
        var banned = new[] { "telemetry", "analytics", "appcenter", "sentry", "applicationinsights", "crashlytics", "mixpanel", "segment", "opentelemetry" };
        var assemblies = Directory.GetFiles(AppContext.BaseDirectory, "*.dll").Select(Path.GetFileNameWithoutExtension)
            .Concat(typeof(MainWindow).Assembly.GetReferencedAssemblies().Select(a => a.Name))
            .Where(name => name is not null).Select(name => name!.ToLowerInvariant()).ToList();

        Assert.DoesNotContain(assemblies, name => banned.Any(name.Contains));
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-006")]
    public async Task Every_text_in_the_window_is_plain_and_technical_with_no_persona()
    {
        var (window, _) = await OpenAsync();
        var rail = window.FindControl<ListBox>("StageRail")!;

        var texts = new List<string>(Texts(window));
        rail.Select("Pick");
        Dispatcher.UIThread.RunJobs();
        texts.AddRange(Texts(window));
        foreach (var stage in new[] { "Frame", "Preflight", "Export" })
        {
            rail.Select(stage);
            Dispatcher.UIThread.RunJobs();
            texts.AddRange(Texts(window));
        }

        var all = string.Join("\n", texts).ToLowerInvariant();
        foreach (var banned in new[] { "coach", "assistant", "hello", "hey ", "great ", "awesome", "sorry", "please", "let's", "!", "you " })
            Assert.DoesNotContain(banned, all);
    }
}



