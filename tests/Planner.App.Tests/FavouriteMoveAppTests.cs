using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>A favourite changes the Score, so its row can move: the list keeps the highlight and the page says where it went (#396).</summary>
public sealed class FavouriteMoveAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    [AvaloniaFact]
    [Trait("Requirement", "PICK-007")]
    public async Task Adding_a_favourite_keeps_the_highlight_and_says_where_the_row_moved()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
        };
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC3031");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(2, model.SelectedPick!.Place);
        Assert.True(window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PickList").SelectedItem is not null, "selected before the toggle");

        model.ToggleFavouriteCommand.Execute(null);
        await model.ToggleFavouriteCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        var list = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PickList");
        Assert.True(model.ListSelection is not null, "ViewModel selection");
        Assert.True(list.SelectedItem is not null, $"ListBox selection; items {list.ItemCount}, same source {ReferenceEquals(list.ItemsSource, model.Picks!.Rows)}");
        Assert.Equal("NGC3031", ((PickRow)list.SelectedItem!).Id);                // the highlight stays on the current target
        Assert.Equal("NGC3031", model.SelectedPick!.Id);
        Assert.Equal(1, model.SelectedPick.Place);                                // the favourite lifted it from 2 to 1
        Assert.Equal("↑ moved from 2 to 1", model.FavouriteMoveText);
        Assert.True(window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "FavouriteMoveLine").IsEffectivelyVisible);

        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC0224");
        Assert.Null(model.FavouriteMoveText);
    }
}

/// <summary>Changing the Pick filter re-lists the rows; the current target keeps its highlight under every filter (#387).</summary>
public sealed class FilterHighlightAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    [AvaloniaFact]
    [Trait("Requirement", "PICK-010")]
    public async Task The_current_target_keeps_its_highlight_under_every_filter()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
            SelectedRig = "main",
        };
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        window.FindControl<ListBox>("StageRail")!.Select("Pick");
        model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == "NGC3031");
        Dispatcher.UIThread.RunJobs();
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(l => l.Name == "PickList");

        foreach (var id in new[] { "NGC3031", "NGC0224" })
        {
            model.SelectedPick = model.Picks!.Rows.Single(r => r.Id == id);
            foreach (var filter in new[] { "Narrowband", "Broadband", "Both modes", "All" })
            {
                model.SelectedModeFilter = filter;
                Dispatcher.UIThread.RunJobs();

                Assert.Equal(id, model.SelectedPick!.Id);
                Assert.True(list.SelectedItem is PickRow, $"highlight lost for {id} under {filter}");
                Assert.Equal(id, ((PickRow)list.SelectedItem!).Id);
            }
        }
    }
}
