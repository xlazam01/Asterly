using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.Controls;
using Planner.App.ViewModels;
using Planner.App.Views;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#440: the unsaved-framing question lies over the page, so nothing on the page moves when it appears or goes.</summary>
public sealed class FramingPromptLayoutTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<(MainWindow Window, MainViewModel Model)> EditedThenOnTodayAsync()
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "andromeda.json"), """
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "active", "framing": "single" }
            """);
        _data.WriteCatalogue();
        var vm = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
        };
        var window = new MainWindow { DataContext = vm, Width = 1400, Height = 1200 };
        window.Show();
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages.First(s => s.Name == "Pick");
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC0224");
        vm.PickTab = "Framing";
        await vm.SurveyTask;
        vm.FramePlacement.EastArcmin = 7.5m;
        vm.SelectedStage = vm.Stages.First(s => s.Name == "Conditions");
        await vm.SurveyTask;
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
    }

    private static Point Where(Window window, Visual visual) => visual.TranslatePoint(default, window)!.Value;

    private static CollapsibleCard Card(Window window, string id) =>
        window.GetVisualDescendants().OfType<CollapsibleCard>().Single(c => c.CardId == id && c.IsEffectivelyVisible);

    [AvaloniaFact]
    [Trait("Requirement", "FRAME-007")]
    public async Task The_question_appears_over_the_page_and_nothing_on_it_moves()
    {
        var (window, vm) = await EditedThenOnTodayAsync();
        var stage = window.FindControl<Control>("StageArea")!;
        var signals = Card(window, "today.night");
        var prompt = window.FindControl<Border>("FramingPrompt")!;
        var (stageBefore, cardBefore) = (Where(window, stage), Where(window, signals));
        Assert.False(prompt.IsVisible);

        var other = vm.BestPicks.First(b => b.Pick.Id != "NGC0224");
        other.SelectCommand.Execute(null);
        await other.SelectCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.True(vm.HasFramingPrompt);
        Assert.True(prompt.IsEffectivelyVisible);
        Assert.True(prompt.Bounds.Height > 0);
        Assert.Equal(stageBefore, Where(window, stage));
        Assert.Equal(cardBefore, Where(window, signals));
        // Over the page: it starts inside the page's top edge, drawn above it, with a background so the page does not show through.
        var promptTop = Where(window, prompt).Y;
        Assert.InRange(promptTop, stageBefore.Y - 20, stageBefore.Y + 20);
        Assert.True(prompt.ZIndex > window.FindControl<Control>("StageSplit")!.ZIndex);
        Assert.NotNull(prompt.Background);

        vm.StayOnFramingCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(prompt.IsVisible);
        Assert.Equal(stageBefore, Where(window, stage));
        Assert.Equal(cardBefore, Where(window, signals));
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
    }
}
