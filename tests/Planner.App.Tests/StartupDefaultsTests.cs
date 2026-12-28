using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Planner.App.ViewModels;
using Planner.Core;
using Planner.Core.Tests;

namespace Planner.App.Tests;

public sealed class StartupDefaultsTests : IDisposable
{
    private readonly TestData _data = new();

    public void Dispose() => _data.Dispose();

    private MainViewModel Create(DateTimeOffset now)
    {
        Directory.CreateDirectory(Path.Combine(_data.Folder, "sites"));
        File.WriteAllText(Path.Combine(_data.Folder, "sites", "west.json"), """
            { "schemaVersion": 1, "name": "west", "latitude": 34.0, "longitude": -118.2, "elevationM": 100, "timeZone": "America/Los_Angeles" }
            """);
        return new MainViewModel(new PlanService(), _data.Folder, null, () => now);
    }

    private static DateOnly Date(MainViewModel vm) => DateOnly.FromDateTime(vm.SelectedDate!.Value.DateTime);

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void The_night_field_starts_on_tonights_date_for_the_site()
    {
        // 14:00 UTC is 16:00 in Prague: tonight is the Night that begins this evening.
        Assert.Equal(new DateOnly(2026, 10, 21), Date(Create(DateTimeOffset.Parse("2026-10-21T14:00:00Z"))));
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void Before_local_noon_tonight_is_still_the_night_that_began_the_evening_before()
    {
        // 02:00 UTC on the 22nd is 04:00 in Prague.
        Assert.Equal(new DateOnly(2026, 10, 21), Date(Create(DateTimeOffset.Parse("2026-10-22T02:00:00Z"))));
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void Choosing_another_site_moves_an_untouched_date_to_that_sites_tonight_but_never_a_chosen_one()
    {
        var vm = Create(DateTimeOffset.Parse("2026-10-21T12:00:00Z"));   // 05:00 in Los Angeles, before its dawn: still the Night of the 20th

        vm.SelectedSite = "west";
        Assert.Equal(new DateOnly(2026, 10, 20), Date(vm));

        vm.SelectedSite = "home";
        Assert.Equal(new DateOnly(2026, 10, 21), Date(vm));

        vm.SelectedDate = new DateTimeOffset(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);
        vm.SelectedSite = "west";
        Assert.Equal(new DateOnly(2026, 3, 1), Date(vm));
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public async Task The_plan_for_the_default_date_is_the_plan_for_tonight_and_the_conditions_heading_agrees()
    {
        var vm = Create(DateTimeOffset.Parse("2026-10-21T14:00:00Z"));

        await vm.RefreshAsync();

        Assert.StartsWith("Night of Wed 21 Oct 2026 at home", vm.Conditions!.Heading);
    }

    [Fact]
    [Trait("Requirement", "UI-003")]
    public void A_cleared_date_still_means_tonight()
    {
        var vm = Create(DateTimeOffset.Parse("2026-10-21T14:00:00Z"));
        vm.SelectedDate = null;

        vm.RefreshCommand.Execute(null);
        vm.RefreshCommand.WaitAsync().GetAwaiter().GetResult();

        Assert.StartsWith("Night of Wed 21 Oct 2026 at home", vm.Conditions!.Heading);
    }

    [AvaloniaFact]
    [Trait("Requirement", "UI-003")]
    public void The_date_picker_in_the_top_bar_shows_the_date_when_the_window_opens()
    {
        var model = Create(DateTimeOffset.Parse("2026-10-21T14:00:00Z"));
        var window = new Views.MainWindow { DataContext = model };
        window.Show();
        Dispatcher.UIThread.RunJobs();

        var picker = window.GetVisualDescendants().OfType<DatePicker>().Single();
        Assert.Equal(new DateTime(2026, 10, 21), picker.SelectedDate!.Value.DateTime.Date);
    }
}
