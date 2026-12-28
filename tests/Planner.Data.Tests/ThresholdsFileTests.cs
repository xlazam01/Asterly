using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class ThresholdsFileTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-thresholds-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private void Write(string json) => File.WriteAllText(ThresholdsFile.PathIn(_folder), json);

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void Without_a_file_the_defaults_are_in_force()
    {
        Assert.Same(Thresholds.Default, ThresholdsFile.Load(_folder));
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void The_file_puts_its_values_over_the_defaults_and_leaves_the_rest_and_ignores_unknown_keys()
    {
        Write("""{ "windWarningMs": 6.5, "favouritePoints": 9, "somethingElse": true }""");

        var thresholds = ThresholdsFile.Load(_folder);

        Assert.Equal(6.5, thresholds.WindWarningMs);
        Assert.Equal(9, thresholds.FavouritePoints);
        Assert.Equal(Thresholds.Default.GoClearHours, thresholds.GoClearHours);
        Assert.False(thresholds.IsDefault);
    }

    [Theory]
    [Trait("Requirement", "SET-001")]
    [InlineData("""{ "windWarningMs": 0 }""", "thresholds.json: windWarningMs must be a number from 1 to 40")]
    [InlineData("""{ "windWarningMs": "fast" }""", "windWarningMs must be a number")]
    [InlineData("""{ "hoursWeight": 1.5 }""", "hoursWeight must be a number from 0 to 1")]
    [InlineData("""{ "goClearHours": 1, "marginalClearHours": 2 }""", "Go must be more than for Marginal")]
    [InlineData("[1, 2]", "must be a JSON object")]
    [InlineData("{ not json", "not valid JSON")]
    public void A_wrong_value_is_an_error_that_names_the_file_and_the_key(string json, string expected)
    {
        Write(json);

        var ex = Assert.Throws<DataFileException>(() => ThresholdsFile.Load(_folder));

        Assert.StartsWith("thresholds.json: ", ex.Message);
        Assert.Contains(expected.Replace("thresholds.json: ", ""), ex.Message);
    }

    [Fact]
    [Trait("Requirement", "SET-001")]
    public void Saving_writes_only_what_differs_keeps_other_keys_and_removes_the_file_when_nothing_differs()
    {
        Write("""{ "note": "mine", "windWarningMs": 6.5 }""");
        var thresholds = ThresholdsFile.Load(_folder) with { GoClearHours = 5, WindWarningMs = Thresholds.Default.WindWarningMs };

        ThresholdsFile.Save(_folder, thresholds);

        var text = File.ReadAllText(ThresholdsFile.PathIn(_folder));
        Assert.Contains("\"goClearHours\": 5", text);
        Assert.DoesNotContain("windWarningMs", text);                // back at the default: the key goes
        Assert.Contains("\"note\": \"mine\"", text);                   // the owner's own key stays
        Assert.False(File.Exists(ThresholdsFile.PathIn(_folder) + ".tmp"));
        Assert.Equal(5, ThresholdsFile.Load(_folder).GoClearHours);

        File.WriteAllText(ThresholdsFile.PathIn(_folder), """{ "goClearHours": 5 }""");
        ThresholdsFile.Save(_folder, Thresholds.Default);
        Assert.False(File.Exists(ThresholdsFile.PathIn(_folder)));
    }
}
