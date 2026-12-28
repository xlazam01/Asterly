using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>Unsaved Framing edits (#389): kept across pages, asked about before another target replaces them, and named as unsaved.</summary>
public sealed class FramingDraftAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<MainViewModel> OnAndromedaAsync()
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
        await vm.RefreshAsync();
        vm.SelectedStage = vm.Stages.First(s => s.Name == "Pick");
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC0224");
        vm.PickTab = "Framing";
        await vm.SurveyTask;
        return vm;
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Edits_survive_leaving_Framing_and_coming_back()
    {
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 7.5m;
        vm.FramePlacement.CameraAngle = 181m;

        vm.SelectedStage = vm.Stages.First(s => s.Name == "Projects");
        await vm.SurveyTask;
        vm.SelectedStage = vm.Stages.First(s => s.Name == "Pick");
        vm.PickTab = "Situation";
        await vm.SurveyTask;
        vm.PickTab = "Framing";
        await vm.SurveyTask;

        Assert.Equal((7.5m, 181m), (vm.FramePlacement.EastArcmin, vm.FramePlacement.CameraAngle));
        Assert.True(vm.FramingChanged);
        Assert.True(vm.FramingHasDot);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Choosing_another_target_with_unsaved_framing_asks_and_changes_nothing_yet()
    {
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 7.5m;
        var other = vm.Picks!.Rows.Single(p => p.Id == "NGC3031");

        vm.SelectedPick = other;

        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
        Assert.True(vm.HasFramingPrompt);
        Assert.Contains("Save framing changes", vm.FramingPromptText);
        Assert.Equal(7.5m, vm.FramePlacement.EastArcmin);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Discard_drops_the_edits_and_opens_the_other_target()
    {
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 7.5m;
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC3031");

        vm.DiscardFramingCommand.Execute(null);
        await vm.SurveyTask;

        Assert.False(vm.HasFramingPrompt);
        Assert.Equal("NGC3031", vm.SelectedPick!.Id);
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC0224");
        await vm.SurveyTask;
        Assert.Equal(0m, vm.FramePlacement.EastArcmin);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Save_keeps_the_edits_with_the_project_and_then_opens_the_other_target()
    {
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 7.5m;
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC3031");

        vm.SaveFramingAndOpenCommand.Execute(null);
        await vm.SaveFramingAndOpenCommand.WaitAsync();
        await vm.SurveyTask;

        Assert.False(vm.HasFramingPrompt);
        Assert.Equal("NGC3031", vm.SelectedPick!.Id);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "overrides", "projects", "andromeda.json")));
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Stay_closes_the_question_and_keeps_the_edits()
    {
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 7.5m;
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC3031");

        vm.StayOnFramingCommand.Execute(null);

        Assert.False(vm.HasFramingPrompt);
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
        Assert.Equal(7.5m, vm.FramePlacement.EastArcmin);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Without_edits_choosing_another_target_asks_nothing()
    {
        var vm = await OnAndromedaAsync();

        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC3031");

        Assert.False(vm.HasFramingPrompt);
        Assert.Equal("NGC3031", vm.SelectedPick!.Id);
    }

    /// <summary>Unsaved edits on Andromeda, then Today in view with another target's Best card to click (#426).</summary>
    private async Task<(MainViewModel Vm, BestPickViewModel Other)> EditedThenOnTodayAsync()
    {
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 7.5m;
        vm.SelectedStage = vm.Stages.First(s => s.Name == "Conditions");
        await vm.SurveyTask;
        var other = vm.BestPicks.First(b => b.Pick.Id != "NGC0224");
        return (vm, other);
    }

    private static string? TodaySelected(MainViewModel vm) => vm.BestPicks.SingleOrDefault(b => b.IsSelected)?.Pick.Id;

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_Today_card_asks_first_and_Cancel_keeps_the_old_target_and_its_radio()
    {
        var (vm, other) = await EditedThenOnTodayAsync();
        var radioBefore = TodaySelected(vm);

        other.SelectCommand.Execute(null);
        await other.SelectCommand.WaitAsync();

        Assert.True(vm.HasFramingPrompt);
        Assert.StartsWith("Save framing changes for ", vm.FramingPromptText);
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
        Assert.Equal(radioBefore, TodaySelected(vm));

        vm.StayOnFramingCommand.Execute(null);

        Assert.False(vm.HasFramingPrompt);
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
        Assert.Equal(radioBefore, TodaySelected(vm));
        Assert.Equal("Conditions", vm.SelectedStage!.Name);
        Assert.Equal(7.5m, vm.FramePlacement.EastArcmin);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_Today_card_then_Discard_selects_it_and_stays_on_Today()
    {
        var (vm, other) = await EditedThenOnTodayAsync();

        other.SelectCommand.Execute(null);
        await other.SelectCommand.WaitAsync();
        vm.DiscardFramingCommand.Execute(null);
        await vm.SurveyTask;

        Assert.False(vm.HasFramingPrompt);
        Assert.Equal(other.Pick.Id, vm.SelectedPick!.Id);
        Assert.Equal(other.Pick.Id, TodaySelected(vm));
        Assert.Equal("Conditions", vm.SelectedStage!.Name);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Pick_on_a_Today_card_waits_for_the_answer_before_opening_the_page()
    {
        var (vm, other) = await EditedThenOnTodayAsync();

        other.OpenCommand.Execute(null);
        await other.OpenCommand.WaitAsync();
        Assert.True(vm.HasFramingPrompt);
        Assert.Equal("Conditions", vm.SelectedStage!.Name);

        vm.StayOnFramingCommand.Execute(null);
        Assert.Equal("Conditions", vm.SelectedStage!.Name);
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);

        other.OpenCommand.Execute(null);
        await other.OpenCommand.WaitAsync();
        vm.SaveFramingAndOpenCommand.Execute(null);
        await vm.SaveFramingAndOpenCommand.WaitAsync();
        await vm.SurveyTask;

        Assert.False(vm.HasFramingPrompt);
        Assert.Equal(other.Pick.Id, vm.SelectedPick!.Id);
        Assert.Equal("Pick", vm.SelectedStage!.Name);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "overrides", "projects", "andromeda.json")));
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task A_Worked_on_recently_line_asks_first_on_Today_too()
    {
        // A favourite puts M81 in the sidebar (#82).
        var vm = await OnAndromedaAsync();
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC3031");
        vm.ToggleFavouriteCommand.Execute(null);
        await vm.ToggleFavouriteCommand.WaitAsync();
        vm.SelectedPick = vm.Picks!.Rows.Single(p => p.Id == "NGC0224");
        vm.PickTab = "Framing";
        await vm.SurveyTask;
        vm.FramePlacement.EastArcmin = 7.5m;
        vm.SelectedStage = vm.Stages.First(s => s.Name == "Conditions");
        await vm.SurveyTask;

        vm.SidebarItems.Single(i => i.Id == "NGC3031").Open.Execute(null);

        Assert.True(vm.HasFramingPrompt);
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);

        vm.StayOnFramingCommand.Execute(null);
        Assert.Equal("NGC0224", vm.SelectedPick!.Id);
        Assert.False(vm.SidebarItems.Single(i => i.Id == "NGC3031").IsSelected);
        Assert.Equal(7.5m, vm.FramePlacement.EastArcmin);

        vm.SidebarItems.Single(i => i.Id == "NGC3031").Open.Execute(null);
        vm.DiscardFramingCommand.Execute(null);
        await vm.SurveyTask;
        Assert.Equal("NGC3031", vm.SelectedPick!.Id);
        Assert.Equal("Conditions", vm.SelectedStage!.Name);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task The_heading_says_unsaved_while_Save_is_enabled_and_saved_right_after()
    {
        var vm = await OnAndromedaAsync();
        Assert.StartsWith("Framing saved with the project for", vm.FramingHeading);

        vm.FramePlacement.EastArcmin = 7.5m;
        Assert.True(vm.FramingChanged);
        Assert.Equal("Unsaved framing changes", vm.FramingHeading);

        vm.SaveFramingCommand.Execute(null);
        await vm.SaveFramingCommand.WaitAsync();
        await vm.SurveyTask;
        Assert.False(vm.FramingChanged);
        Assert.Equal("Saved ✓", vm.FramingHeading);

        vm.FramePlacement.EastArcmin = 9m;
        Assert.Equal("Unsaved framing changes", vm.FramingHeading);
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task The_angle_line_has_the_fields_name_and_follows_it_while_editing()
    {
        var vm = await OnAndromedaAsync();
        var title = vm.CameraAngleTitle.Replace(" (degrees)", "");

        vm.FramePlacement.CameraAngle = 181m;

        var line = Assert.Single(vm.FrameDetailLines, l => l.StartsWith(title + ": "));
        Assert.StartsWith(title + ": 181 degrees", line);
        Assert.DoesNotContain(vm.FrameDetailLines, l => l.StartsWith("Camera angle: "));
    }

    [Fact]
    [Trait("Requirement", "FRAME-007")]
    public async Task Reset_and_Undo_do_not_bring_the_old_draft_back()
    {
        var vm = await OnAndromedaAsync();
        vm.FramePlacement.EastArcmin = 7.5m;
        await vm.FramePlacement.ResetAsync();
        await vm.SurveyTask;
        Assert.Equal(0m, vm.FramePlacement.EastArcmin);

        vm.FramePlacement.EastArcmin = 7.5m;
        vm.UndoFramingCommand.Execute(null);
        vm.PickTab = "Situation";
        await vm.SurveyTask;
        Assert.Equal(0m, vm.FramePlacement.EastArcmin);
    }
}
