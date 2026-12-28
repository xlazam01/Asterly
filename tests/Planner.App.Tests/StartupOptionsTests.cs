namespace Planner.App.Tests;

public sealed class StartupOptionsTests
{
    [Fact]
    [Trait("Requirement", "UI-001")]
    public void No_arguments_use_the_astro_data_folder()
    {
        var options = StartupOptions.Parse(Array.Empty<string>());

        Assert.Equal(StartupOptions.DefaultDataFolder, options.DataFolder);
        Assert.Null(options.CatalogueFolder);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void Data_and_catalogue_folders_are_taken_from_their_options()
    {
        var options = StartupOptions.Parse(new[] { "--catalogue", "cat", "--data", "mine" });

        Assert.Equal("mine", options.DataFolder);
        Assert.Equal("cat", options.CatalogueFolder);
    }

    [Fact]
    [Trait("Requirement", "UI-001")]
    public void An_option_without_a_value_is_ignored()
    {
        var options = StartupOptions.Parse(new[] { "--data", "--catalogue", "cat" });

        Assert.Equal(StartupOptions.DefaultDataFolder, options.DataFolder);
        Assert.Equal("cat", options.CatalogueFolder);
    }
}
