using Planner.Data;
using Planner.Engine;

namespace Planner.Data.Tests;

public sealed class NinaTemplateFileTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-test-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
            Directory.Delete(_data, recursive: true);
    }

    private string Put(string relative, string text)
    {
        var path = Path.Combine(_data, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void The_default_place_is_nina_template_json_in_the_data_folder()
    {
        Assert.Equal(Path.Combine(_data, "nina", "template.json"), NinaTemplateFile.DefaultPath(_data));
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void A_template_in_the_default_place_that_is_valid_json_is_valid()
    {
        Put(Path.Combine("nina", "template.json"), """{ "$type": "NINA.Sequencer.Container.SequenceRootContainer, NINA.Sequencer", "Items": [] }""");

        var (state, path) = NinaTemplateFile.Inspect(_data, explicitPath: null);

        Assert.Equal(TemplateState.Valid, state);
        Assert.Equal(NinaTemplateFile.DefaultPath(_data), path);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void A_template_jasno_json_from_before_the_rename_is_used_when_there_is_no_template_asterly_json()
    {
        const string root = """{ "$type": "NINA.Sequencer.Container.SequenceRootContainer, NINA.Sequencer", "Items": [] }""";
        Put(Path.Combine("nina", "template.json"), root);
        Put(Path.Combine("nina", "template.jasno.json"), root);

        Assert.Equal(NinaTemplateFile.LegacyPath(_data), NinaTemplateFile.Inspect(_data, explicitPath: null).Path);

        Put(Path.Combine("nina", "template.asterly.json"), root);
        Assert.Equal(NinaTemplateFile.AsterlyPath(_data), NinaTemplateFile.Inspect(_data, explicitPath: null).Path);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void No_file_in_the_default_place_and_no_simple_one_beside_the_app_means_not_provided()
    {
        var (state, path) = NinaTemplateFile.Inspect(_data, explicitPath: null, appFolder: _data);

        Assert.Equal(TemplateState.NotProvided, state);
        Assert.Equal(NinaTemplateFile.DefaultPath(_data), path);
    }

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public void The_simple_one_chosen_by_hand_is_found_again_when_the_app_moved()
    {
        // #486: the choice is kept with its full path, and the next version may be unpacked into another folder.
        var old = Path.Combine(_data, "old-app", "nina", "simple.template.json");
        Assert.Equal((TemplateState.Valid, NinaTemplateFile.SimplePath()), NinaTemplateFile.Inspect(_data, old));
        Assert.Equal(TemplateState.NotFound, NinaTemplateFile.Inspect(_data, Path.Combine(_data, "gone.json")).State);
    }

    [Fact]
    public void Without_a_template_of_the_owners_the_simple_one_beside_the_app_is_used()
    {
        Assert.Equal((TemplateState.Valid, NinaTemplateFile.SimplePath()), NinaTemplateFile.Inspect(_data, explicitPath: null));

        Put(Path.Combine("nina", "template.json"), "{}");
        Assert.Equal(NinaTemplateFile.DefaultPath(_data), NinaTemplateFile.Inspect(_data, explicitPath: null).Path);
    }

    [Fact]
    [Trait("Requirement", "PREF-001")]
    public void An_explicit_path_wins_and_a_missing_one_is_not_found()
    {
        var elsewhere = Put("elsewhere.json", "{ \"Items\": [] }");

        Assert.Equal(TemplateState.Valid, NinaTemplateFile.Inspect(_data, elsewhere).State);
        var missing = NinaTemplateFile.Inspect(_data, Path.Combine(_data, "nope.json"));
        Assert.Equal(TemplateState.NotFound, missing.State);
        Assert.EndsWith("nope.json", missing.Path);
    }

    [Theory]
    [InlineData("")]
    [InlineData("this is not json")]
    [InlineData("[1, 2, 3")]
    [InlineData("42")]
    [Trait("Requirement", "PREF-001")]
    public void A_file_that_is_not_a_json_object_is_invalid(string text)
    {
        var path = Put("bad.json", text);

        Assert.Equal(TemplateState.Invalid, NinaTemplateFile.Inspect(_data, path).State);
    }

    [Fact]
    [Trait("Requirement", "EXP-001")]
    public void The_asterly_version_is_preferred_over_the_default_when_it_is_there_and_an_explicit_path_wins()
    {
        Directory.CreateDirectory(Path.Combine(_data, "nina"));
        File.WriteAllText(NinaTemplateFile.DefaultPath(_data), "{}");
        Assert.Equal(NinaTemplateFile.DefaultPath(_data), NinaTemplateFile.Inspect(_data, null).Path);

        File.WriteAllText(NinaTemplateFile.AsterlyPath(_data), "{}");
        Assert.Equal(NinaTemplateFile.AsterlyPath(_data), NinaTemplateFile.Inspect(_data, null).Path);

        var other = Path.Combine(_data, "mine.json");
        File.WriteAllText(other, "{}");
        Assert.Equal(other, NinaTemplateFile.Inspect(_data, other).Path);
    }}
