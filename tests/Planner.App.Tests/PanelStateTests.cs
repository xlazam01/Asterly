using System.Text.Json.Nodes;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#380: collapsed panels and hidden cards are kept in app-settings.json and come back after a restart.</summary>
public sealed class PanelStateTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private MainViewModel Create()
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now);
    }

    [Fact]
    public void A_collapsed_panel_and_a_hidden_card_survive_a_restart()
    {
        var first = Create();
        first.DetailPanel.IsExpanded = false;
        first.Cards.SetOpen("site.dome", false);
        first.Cards.SetHidden("site.power", true);

        var second = Create();
        Assert.False(second.DetailPanel.IsExpanded);
        Assert.True(second.TimelinePanel.IsExpanded);
        Assert.False(second.Cards.IsOpen("site.dome"));
        Assert.True(second.Cards.IsHidden("site.power"));
        Assert.False(second.Cards.IsHidden("site.dome"));
    }

    [Fact]
    public void Showing_a_hidden_card_again_is_kept_too()
    {
        var first = Create();
        first.Cards.SetHidden("sky.night", true);
        first.Cards.SetHidden("sky.night", false);

        Assert.False(Create().Cards.IsHidden("sky.night"));
    }

    [Fact]
    public void The_state_is_written_per_panel_id_and_other_fields_in_the_file_are_left_alone()
    {
        var path = Path.Combine(_data.Folder, AppSettings.FileName);
        File.WriteAllText(path, "{ \"foreign\": 7 }");

        var vm = Create();
        vm.Cards.SetOpen("pick.season", false);
        vm.Cards.SetHidden("today.outputs", true);

        var root = JsonNode.Parse(File.ReadAllText(path))!;
        Assert.Equal(7, (int)root["foreign"]!);
        Assert.False((bool)root["panels"]!["pick.season"]!);
        Assert.Equal("off", (string)root["cardLevels"]!["today.outputs"]!);
        Assert.Null(root["hiddenCards"]);
    }

    [Fact]
    public void A_damaged_panels_entry_reads_as_nothing_chosen()
    {
        File.WriteAllText(Path.Combine(_data.Folder, AppSettings.FileName), "{ \"panels\": [1, 2], \"hiddenCards\": { \"a\": 1 } }");

        var vm = Create();
        Assert.True(vm.DetailPanel.IsExpanded);
        Assert.False(vm.Cards.IsHidden("a"));
    }

    [Fact]
    public void Pro_mode_sets_Season_only_on_the_first_start_and_never_overwrites_the_owners_choice()
    {
        var first = Create();
        Assert.True(first.Season.IsExpanded);              // no choice yet, Pro is on

        first.IsProMode = false;
        Assert.True(first.Season.IsExpanded);              // switching Pro does not force it
        first.Season.IsExpanded = false;
        first.IsProMode = true;
        Assert.False(first.Season.IsExpanded);

        Assert.False(Create().Season.IsExpanded);          // and the restart keeps it closed with Pro on
    }

    [Fact]
    public void Season_starts_closed_in_Basic_when_nothing_was_chosen()
    {
        File.WriteAllText(Path.Combine(_data.Folder, AppSettings.FileName), "{ \"proMode\": false }");

        Assert.False(Create().Season.IsExpanded);
    }
}
