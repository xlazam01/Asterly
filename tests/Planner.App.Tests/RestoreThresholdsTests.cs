using System.Globalization;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#74: a Save that changed thresholds can be undone once, with Restore previous.</summary>
public sealed class RestoreThresholdsTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private string ThresholdsPath => Path.Combine(_data.Folder, "thresholds.json");

    private MainViewModel Create()
    {
        _data.WriteCatalogue();
        var model = new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now)
        {
            SelectedDate = new DateTimeOffset(2026, 10, 21, 0, 0, 0, TimeSpan.Zero),
        };
        model.IsSettingsOpen = true;
        model.Settings.SelectedTab = "Expert";
        return model;
    }

    private static SettingRow Expert(MainViewModel model, string key) => model.Settings.Groups.SelectMany(g => g.Rows).Single(r => r.Key == key);

    private static double TopScore(MainViewModel model) => double.Parse(model.Picks!.Rows[0].Score, CultureInfo.InvariantCulture);

    private static async Task SaveAsync(MainViewModel model)
    {
        model.Settings.SaveCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public async Task Restore_previous_puts_the_file_and_the_plan_back_as_they_were_before_the_Save()
    {
        File.WriteAllText(ThresholdsPath, """{ "baseScale": 70 }""");
        var model = Create();
        await model.RefreshAsync();
        var fileBefore = File.ReadAllText(ThresholdsPath);
        var scoreBefore = TopScore(model);
        Assert.False(model.Settings.CanRestorePrevious);

        Expert(model, "baseScale").Text = "50";
        Expert(model, "clearCloudMaxPercent").Text = "40";
        await SaveAsync(model);
        Assert.Contains("\"baseScale\": 50", File.ReadAllText(ThresholdsPath));
        Assert.NotEqual(scoreBefore, TopScore(model));
        Assert.True(model.Settings.CanRestorePrevious);

        model.Settings.RestorePreviousCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();

        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(System.Text.Json.Nodes.JsonNode.Parse(fileBefore), System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(ThresholdsPath))));
        Assert.Equal(scoreBefore, TopScore(model));
        Assert.Equal("70", Expert(model, "baseScale").Text);
        Assert.Equal("30", Expert(model, "clearCloudMaxPercent").Text);
        Assert.False(model.Settings.HasChanges);
        Assert.Equal("Custom thresholds in use (Settings, Expert).", model.CustomThresholdsNote);
        // Once only.
        Assert.False(model.Settings.CanRestorePrevious);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public async Task Restoring_the_defaults_removes_the_file_and_Today_drops_its_note()
    {
        var model = Create();
        await model.RefreshAsync();

        Expert(model, "baseScale").Text = "60";
        await SaveAsync(model);
        Assert.NotNull(model.CustomThresholdsNote);

        model.Settings.RestorePreviousCommand.Execute(null);
        await model.RefreshCommand.WaitAsync();

        Assert.False(File.Exists(ThresholdsPath));
        Assert.Null(model.CustomThresholdsNote);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public async Task A_Save_that_changed_no_threshold_offers_nothing_to_restore()
    {
        var model = Create();
        await model.RefreshAsync();

        model.Settings.Rows.Single(r => r.Key == "pickListLength").Text = "30";
        await SaveAsync(model);

        Assert.False(model.Settings.CanRestorePrevious);
    }

    [Theory]
    [Trait("Requirement", "SET-001")]
    [InlineData("tab")]
    [InlineData("close")]
    [InlineData("stage")]
    public async Task Leaving_the_page_or_the_tab_drops_Restore_previous(string how)
    {
        var model = Create();
        await model.RefreshAsync();
        Expert(model, "baseScale").Text = "60";
        await SaveAsync(model);
        Assert.True(model.Settings.CanRestorePrevious);

        switch (how)
        {
            case "tab": model.Settings.SelectedTab = "Basic"; break;
            case "close": model.Settings.CloseCommand.Execute(null); break;
            default: model.SelectedStage = model.Stages.Single(s => s.Name == "Pick"); break;
        }

        Assert.False(model.Settings.CanRestorePrevious);
        Assert.Contains("\"baseScale\": 60", File.ReadAllText(ThresholdsPath));
    }
}
