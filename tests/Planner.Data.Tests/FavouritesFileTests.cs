using System.Text.Json.Nodes;
using Planner.Data;

namespace Planner.Data.Tests;

public sealed class FavouritesFileTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-fav-" + Guid.NewGuid().ToString("N"));

    public FavouritesFileTests() => Directory.CreateDirectory(_data);

    public void Dispose()
    {
        if (Directory.Exists(_data))
            Directory.Delete(_data, recursive: true);
    }

    private string Path_ => Path.Combine(_data, "favourites.json");

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void No_file_means_no_favourites_and_reading_creates_nothing()
    {
        Assert.Empty(FavouritesFile.Load(_data));
        Assert.False(File.Exists(Path_));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_target_is_starred_and_unstarred_and_the_file_is_created_only_when_something_is_starred()
    {
        FavouritesFile.Set(_data, "NGC0224", true);
        FavouritesFile.Set(_data, "C009", true);
        FavouritesFile.Set(_data, "NGC0224", true);                       // again: still once

        Assert.Equal(new[] { "C009", "NGC0224" }, FavouritesFile.Load(_data).OrderBy(x => x));

        FavouritesFile.Set(_data, "NGC0224", false);
        Assert.Equal(new[] { "C009" }, FavouritesFile.Load(_data));
        FavouritesFile.Set(_data, "C009", false);
        Assert.Empty(FavouritesFile.Load(_data));
        Assert.True(File.Exists(Path_));                                   // an empty list stays as a file the owner can see
        Assert.Empty(FavouritesFile.Load(_data));
    }

    [Fact]
    [Trait("Requirement", "DATA-007")]
    public void A_change_keeps_fields_the_owner_added_and_leaves_no_temporary_file()
    {
        File.WriteAllText(Path_, """{ "schemaVersion": 1, "note": "my wishlist", "targets": [ "M31" ] }""");

        FavouritesFile.Set(_data, "M42", true);

        var root = (JsonObject)JsonNode.Parse(File.ReadAllText(Path_))!;
        Assert.Equal("my wishlist", (string?)root["note"]);
        Assert.Equal(new[] { "M31", "M42" }, root["targets"]!.AsArray().Select(n => (string?)n));
        Assert.False(File.Exists(Path_ + ".tmp"));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "schemaVersion": 1, "targets": "M31" }""")]
    [InlineData("""{ "schemaVersion": 1, "targets": [ 5 ] }""")]
    [InlineData("""{ "schemaVersion": 99, "targets": [] }""")]
    [Trait("Requirement", "DATA-007")]
    public void A_file_that_cannot_be_read_is_an_error_naming_it_and_is_never_overwritten(string text)
    {
        File.WriteAllText(Path_, text);

        var ex = Assert.Throws<DataFileException>(() => FavouritesFile.Load(_data));
        Assert.Contains("favourites.json", ex.Message);
        Assert.Throws<DataFileException>(() => FavouritesFile.Set(_data, "M42", true));
        Assert.Equal(text, File.ReadAllText(Path_));
    }
}
