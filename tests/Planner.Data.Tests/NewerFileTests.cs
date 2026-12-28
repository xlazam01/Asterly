using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

/// <summary>With sync another machine may run a newer Asterly. Its files are read as "update this computer" and never rewritten (SYNC-013).</summary>
public sealed class NewerFileTests : IDisposable
{
    private const string NewerRig = """
        {
          "schemaVersion": 99,
          "name": "main",
          "somethingThisAsterlyDoesNotKnow": true
        }
        """;

    private readonly string _folder = Directory.CreateTempSubdirectory("asterly-newer-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private string Put(string relative, string text)
    {
        var path = Path.Combine(_folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    private static Rig Sample() => new(
        "main", new Scope("ED100", 900, null),
        new Camera("Poseidon-C", 23.5, 15.7, 3.76, true, DarksSetting.None, 10, FlatOffsetCorrection.Synthetic),
        new[] { new Filter("L-Pro", FilterKind.Broadband, FilterRole.LightPollution, 1.0) },
        HasRotator: true, Mount: null, FlatsMethod.Panel);

    [Fact]
    [Trait("Requirement", "SYNC-013")]
    public void A_file_from_a_newer_Asterly_is_read_as_update_this_computer()
    {
        Put("rigs/main.json", NewerRig);

        var error = Assert.Throws<DataFileException>(() => RigFile.Load(_folder, "main"));

        Assert.Contains("written by a newer Asterly", error.Message);
        Assert.Contains("update this computer", error.Message);
    }

    [Fact]
    [Trait("Requirement", "SYNC-013")]
    public void A_rig_from_a_newer_Asterly_is_not_written_over()
    {
        var path = Put("rigs/main.json", NewerRig);

        var error = Assert.Throws<DataFileException>(() => RigFile.Write(_folder, Sample(), create: false));

        Assert.Contains("written by a newer Asterly, update this computer", error.Message);
        Assert.Equal(NewerRig, File.ReadAllText(path));
    }

    [Fact]
    [Trait("Requirement", "SYNC-013")]
    public void Favourites_and_thresholds_from_a_newer_Asterly_are_not_written_over_or_removed()
    {
        const string newer = """{ "schemaVersion": 99, "other": 1 }""";
        var favourites = Put("favourites.json", newer);
        var thresholds = Put("thresholds.json", newer);

        Assert.Throws<DataFileException>(() => FavouritesFile.Set(_folder, "NGC0224", true));
        Assert.Throws<DataFileException>(() => ThresholdsFile.Save(_folder, Thresholds.Default));

        Assert.Equal(newer, File.ReadAllText(favourites));
        Assert.Equal(newer, File.ReadAllText(thresholds));
    }

    [Fact]
    [Trait("Requirement", "SYNC-013")]
    public void A_file_of_this_version_or_without_one_is_written_as_before()
    {
        Put("rigs/main.json", """{ "schemaVersion": 1, "name": "main" }""");
        var loose = Put("thresholds.json", "not json at all");

        RigFile.Write(_folder, Sample(), create: false);
        ThresholdsFile.Save(_folder, Thresholds.Default);

        Assert.Equal(900, RigFile.Load(_folder, "main").Scope.FocalLengthMm);
        Assert.False(File.Exists(loose));
    }
}
