using Planner.App;

namespace Planner.App.Tests;

public sealed class RecentTargetsSettingsTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-recent-" + Guid.NewGuid().ToString("N"));

    public RecentTargetsSettingsTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void The_most_recent_target_comes_first_and_a_target_is_listed_once()
    {
        var settings = AppSettings.Load(_folder).WithRecent("NGC0224").WithRecent("C009").WithRecent("NGC0224");

        Assert.Equal(new[] { "NGC0224", "C009" }, settings.RecentTargets);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void Only_the_last_eight_are_kept_and_they_survive_a_restart_with_the_other_choices_untouched()
    {
        var settings = AppSettings.Load(_folder).With(nightMode: true);
        foreach (var id in Enumerable.Range(1, 10).Select(i => "T" + i))
            settings = settings.WithRecent(id);

        var again = AppSettings.Load(_folder);

        Assert.Equal(new[] { "T10", "T9", "T8", "T7", "T6", "T5", "T4", "T3" }, again.RecentTargets);
        Assert.True(again.NightMode);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void A_file_without_the_list_means_none()
    {
        File.WriteAllText(Path.Combine(_folder, AppSettings.FileName), """{ "proMode": false }""");

        var settings = AppSettings.Load(_folder);

        Assert.Empty(settings.RecentTargets);
        Assert.False(settings.ProMode);
    }

    [Fact]
    [Trait("Requirement", "PICK-010")]
    public void The_mode_filter_is_remembered_and_all_when_the_file_does_not_say()
    {
        Assert.Equal("all", AppSettings.Load(_folder).ModeFilter);

        AppSettings.Load(_folder).With(modeFilter: "narrowband");

        Assert.Equal("narrowband", AppSettings.Load(_folder).ModeFilter);
        File.WriteAllText(Path.Combine(_folder, AppSettings.FileName), """{ "modeFilter": "nonsense" }""");
        Assert.Equal("all", AppSettings.Load(_folder).ModeFilter);
    }

    [Fact]
    [Trait("Requirement", "UI-004")]
    public void The_look_is_remembered_and_dark_when_the_file_does_not_say()
    {
        Assert.Equal("dark", AppSettings.Load(_folder).Look);

        AppSettings.Load(_folder).With(look: "light");

        Assert.Equal("light", AppSettings.Load(_folder).Look);
        File.WriteAllText(Path.Combine(_folder, AppSettings.FileName), """{ "look": "neon" }""");
        Assert.Equal("dark", AppSettings.Load(_folder).Look);
    }
}