using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

/// <summary>#69: the window opens where it was left, on the stage and tab that were showing.</summary>
public sealed class WindowPlaceTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private MainViewModel Create()
    {
        _data.WriteCatalogue();
        return new MainViewModel(new PlanService(), _data.Folder, _data.Catalogue, () => TestData.Now);
    }

    private string SettingsPath => Path.Combine(_data.Folder, AppSettings.FileName);

    private static readonly (int, int, int, int, double)[] OneScreen = { (0, 0, 2560, 1400, 1.0) };

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void The_window_stage_and_tab_round_trip_through_the_settings_file()
    {
        var first = Create();
        first.SelectedStage = first.Stages.Single(s => s.Name == "Export");
        first.PickTab = "Framing";
        first.RememberPlace(new WindowPlacement(1300, 820, 140, 90, Maximised: true));

        var saved = AppSettings.Load(_data.Folder);
        Assert.Equal(new WindowPlacement(1300, 820, 140, 90, true), saved.Window);

        var next = Create();
        Assert.Equal(new WindowPlacement(1300, 820, 140, 90, true), next.SavedWindow);
        Assert.Equal("Export", next.SelectedStage.Name);
        Assert.Equal("Framing", next.PickTab);
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void A_first_run_opens_Today_on_Situation_with_the_default_window()
    {
        var model = Create();

        Assert.Null(model.SavedWindow);
        Assert.Equal("Conditions", model.SelectedStage.Name);
        Assert.Equal("Situation", model.PickTab);
    }

    [Theory]
    [Trait("Requirement", "UI-003")]
    [InlineData("{ \"window\": { \"width\": 50, \"height\": 800, \"x\": 0, \"y\": 0 }, \"lastStage\": \"Week\", \"lastPickTab\": \"Notes\" }")]
    [InlineData("{ \"window\": { \"width\": \"wide\" }, \"lastStage\": \"Frame\", \"lastPickTab\": 3 }")]
    [InlineData("{ \"window\": [1, 2], \"lastStage\": \"\" }")]
    public void A_bad_saved_value_is_replaced_by_the_default(string json)
    {
        File.WriteAllText(SettingsPath, json);

        var model = Create();

        Assert.Null(model.SavedWindow);
        // Week is no longer a page (#130) and Frame has no line of its own in the rail: both mean Today.
        Assert.Equal("Conditions", model.SelectedStage.Name);
        Assert.Equal("Situation", model.PickTab);
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void A_place_on_a_monitor_that_is_gone_is_not_used()
    {
        // Saved on a second monitor to the right; only the first one is there now.
        var onSecond = new WindowPlacement(1300, 820, 2700, 100, false);
        var onFirst = new WindowPlacement(1300, 820, 200, 100, false);

        Assert.False(onSecond.IsOnScreen(OneScreen));
        Assert.True(onFirst.IsOnScreen(OneScreen));
        Assert.True(onSecond.IsOnScreen(OneScreen.Append((2560, 0, 1920, 1040, 1.0))));
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void A_place_whose_title_strip_is_off_the_top_or_bottom_is_not_used()
    {
        Assert.False(new WindowPlacement(1300, 820, 200, -400, false).IsOnScreen(OneScreen));
        Assert.False(new WindowPlacement(1300, 820, 200, 1390, false).IsOnScreen(OneScreen));
        // Mostly off to the left, but 200 pixels of the strip are still on the screen: it can be grabbed and moved.
        Assert.True(new WindowPlacement(1300, 820, -1100, 100, false).IsOnScreen(OneScreen));
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void Remembering_the_place_keeps_the_other_fields_of_the_file()
    {
        File.WriteAllText(SettingsPath, "{ \"nightMode\": true, \"note\": \"mine\" }");

        Create().RememberPlace(null);

        var text = File.ReadAllText(SettingsPath);
        Assert.Contains("\"mine\"", text);
        Assert.True(AppSettings.Load(_data.Folder).NightMode);
        Assert.Equal("Conditions", AppSettings.Load(_data.Folder).LastStage);
    }
}
