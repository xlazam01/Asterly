using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.Tests;

/// <summary>Archive can be undone and archived projects can be listed and restored (#392); the Project tab says when it saved (#383).</summary>
public sealed class ProjectArchiveAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private async Task<MainViewModel> OpenAsync(string state = "active")
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "projects"));
        File.WriteAllText(Path.Combine(_data.Folder, "projects", "andromeda.json"), $$"""
            { "schemaVersion": 1, "name": "andromeda", "target": "NGC0224", "state": "{{state}}",
              "goals": [ { "filter": "L-Pro", "hours": 10 } ] }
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
        vm.PickTab = "Project";
        await vm.SurveyTask;
        return vm;
    }

    private ProjectState StateOnDisk() => ProjectFile.Load(_data.Folder, "andromeda").State;

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Archive_offers_Undo_in_its_message_and_Undo_brings_back_the_state_it_had()
    {
        var vm = await OpenAsync("paused");

        vm.ArchiveCommand.Execute(null);
        await vm.ArchiveCommand.WaitAsync();

        Assert.Equal(ProjectState.Archived, StateOnDisk());
        Assert.True(vm.CanUndoArchive);
        Assert.Contains("Archived the project for NGC0224", vm.ProjectStatus);
        Assert.DoesNotContain("andromeda", vm.ProjectStatus);       // the target's name, not the file id

        vm.UndoArchiveCommand.Execute(null);
        await vm.UndoArchiveCommand.WaitAsync();

        Assert.Equal(ProjectState.Paused, StateOnDisk());
        Assert.False(vm.CanUndoArchive);
        Assert.True(vm.HasProjectForSelected);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task Projects_lists_the_archived_projects_and_Restore_makes_one_Planned()
    {
        var vm = await OpenAsync("archived");

        vm.SelectedStage = vm.Stages.First(s => s.Name == "Projects");

        Assert.Empty(vm.ProjectRows);
        Assert.True(vm.HasArchived);
        Assert.Equal("Archived (1)", vm.ArchivedLabel);
        var archived = Assert.Single(vm.ArchivedProjects);
        Assert.Contains("NGC0224", archived.Target);

        vm.ShowArchived = true;
        Assert.False(vm.ShowProjectCards);

        archived.RestoreCommand.Execute(null);
        await archived.RestoreCommand.WaitAsync();

        Assert.Equal(ProjectState.Planned, StateOnDisk());
        Assert.Empty(vm.ArchivedProjects);
        Assert.False(vm.ShowArchived);                 // nothing archived is left to show
        Assert.Single(vm.ProjectRows);
    }

    [Fact]
    [Trait("Requirement", "UI-002")]
    public async Task The_project_save_bar_says_Saved_after_a_save_and_Unsaved_when_something_changes()
    {
        var vm = await OpenAsync();
        Assert.False(vm.ProjectHasChanges);
        Assert.False(vm.ProjectSavedMark);

        vm.ProjectFilters.Single(f => f.Filter == "L-Pro").Goal = 12m;
        Assert.True(vm.ProjectHasChanges);
        Assert.False(vm.ProjectSavedMark);

        vm.SaveProjectCommand.Execute(null);
        await vm.SaveProjectCommand.WaitAsync();

        Assert.False(vm.ProjectHasChanges);
        Assert.True(vm.ProjectSavedMark);

        vm.ProjectFilters.Single(f => f.Filter == "L-Pro").Goal = 14m;
        Assert.False(vm.ProjectSavedMark);
    }
}
