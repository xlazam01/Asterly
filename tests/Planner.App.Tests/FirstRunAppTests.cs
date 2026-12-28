using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#70: with no Site or no Rig, Today says what is missing and where to add it, instead of an empty page.</summary>
public sealed class FirstRunAppTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private void Empty()
    {
        File.Delete(Path.Combine(_data.Folder, "sites", "home.json"));
        File.Delete(Path.Combine(_data.Folder, "rigs", "main.json"));
    }

    private async Task<(Views.MainWindow Window, MainViewModel Model)> OpenAsync()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now);
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, model);
    }

    private static bool Shows(Window window, string name) =>
        window.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible);

    private static string Text(Window window, string name) =>
        window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == name).Text!;

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task An_empty_data_folder_shows_what_is_missing_with_a_way_to_add_each()
    {
        Empty();
        var (window, model) = await OpenAsync();

        Assert.True(Shows(window, "FirstRunPanel"));
        Assert.Equal("Add a Site and a Rig to start planning", Text(window, "FirstRunTitle"));
        Assert.True(Shows(window, "OpenSitesFolderButton"));
        Assert.True(Shows(window, "OpenRigSettingsButton"));
        Assert.Contains(Path.Combine(_data.Folder, "sites"), model.NeedsSiteText);

        // The Rig link opens Settings at the Rigs tab, where a Rig is made.
        window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "OpenRigSettingsButton").Command!.Execute(null);
        Assert.True(model.IsSettingsOpen);
        Assert.Equal("Rigs", model.Settings.SelectedTab);
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task A_Site_file_added_while_running_is_found_on_Refresh_and_its_line_goes()
    {
        Empty();
        var (window, model) = await OpenAsync();

        File.WriteAllText(Path.Combine(_data.Folder, "sites", "home.json"), TestData.HomeSite);
        await model.RefreshAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("home", model.SelectedSite);
        Assert.NotNull(model.Conditions);
        Assert.False(Shows(window, "OpenSitesFolderButton"));
        Assert.True(Shows(window, "OpenRigSettingsButton"));
        Assert.Equal("Add a Rig for framing, Preflight and Export", Text(window, "FirstRunTitle"));
        window.Close();
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public async Task With_a_Site_and_a_Rig_the_panel_is_gone()
    {
        var (window, model) = await OpenAsync();

        Assert.False(model.ShowFirstRun);
        Assert.False(Shows(window, "FirstRunPanel"));
        window.Close();
    }
}
