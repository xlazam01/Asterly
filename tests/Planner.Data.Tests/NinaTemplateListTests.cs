using Planner.Data;

namespace Planner.Data.Tests;

public sealed class NinaTemplateListTests : IDisposable
{
    private readonly string _data = Path.Combine(Path.GetTempPath(), "asterly-templates-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_data))
            Directory.Delete(_data, recursive: true);
    }

    private void Put(string relative, string text)
    {
        var path = Path.Combine(_data, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public void Without_the_file_there_is_no_list()
    {
        Assert.Empty(NinaTemplateList.Load(_data));
    }

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public void A_saved_list_reads_back_in_order_with_its_rigs()
    {
        var entries = new[]
        {
            new NinaTemplateEntry("LRGB", "templates/lrgb.json", new[] { "main" }),
            new NinaTemplateEntry("Dual-band", "template.asterly.json", Array.Empty<string>()),
        };

        NinaTemplateList.Save(_data, entries);
        var read = NinaTemplateList.Load(_data);

        Assert.Equal(new[] { "LRGB", "Dual-band" }, read.Select(e => e.Label));
        Assert.Equal(new[] { "main" }, read[0].DefaultForRigs);
        Assert.Empty(read[1].DefaultForRigs);
        Assert.Equal(Path.GetFullPath(Path.Combine(_data, "nina", "templates", "lrgb.json")), read[0].PathIn(_data));
    }

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public void A_rig_defaults_to_the_template_that_names_it_and_to_none_otherwise()
    {
        var entries = new[]
        {
            new NinaTemplateEntry("LRGB", "a.json", new[] { "main" }),
            new NinaTemplateEntry("Flats", "b.json", new[] { "Travel" }),
        };

        Assert.Equal("LRGB", NinaTemplateList.DefaultFor(entries, "MAIN")?.Label);   // Rig names match as file names do, any case
        Assert.Equal("Flats", NinaTemplateList.DefaultFor(entries, "Travel")?.Label);
        Assert.Null(NinaTemplateList.DefaultFor(entries, "other"));
        Assert.Null(NinaTemplateList.DefaultFor(entries, null));
    }

    [Theory]
    [Trait("Requirement", "EXP-007")]
    [InlineData("", "a.json", "no label")]
    [InlineData("LRGB", "", "has no file")]
    public void An_entry_needs_a_label_and_a_file(string label, string file, string problem)
    {
        var entries = new[] { new NinaTemplateEntry(label, file, Array.Empty<string>()) };

        Assert.Contains(problem, NinaTemplateList.Problem(entries));
        Assert.Throws<DataFileException>(() => NinaTemplateList.Save(_data, entries));
        Assert.False(File.Exists(NinaTemplateList.PathOf(_data)));
    }

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public void Labels_are_unique_and_a_rig_has_one_default_at_most()
    {
        Assert.Contains("used twice", NinaTemplateList.Problem(new[]
        {
            new NinaTemplateEntry("LRGB", "a.json", Array.Empty<string>()), new NinaTemplateEntry("lrgb", "b.json", Array.Empty<string>()),
        }));
        Assert.Contains("Rig 'main' is the default of LRGB and Flats", NinaTemplateList.Problem(new[]
        {
            new NinaTemplateEntry("LRGB", "a.json", new[] { "main" }), new NinaTemplateEntry("Flats", "b.json", new[] { "main" }),
        }));
    }

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public void A_broken_file_says_so()
    {
        Put("nina/templates.json", "{ \"templates\": 3 }");
        Assert.Throws<DataFileException>(() => NinaTemplateList.Load(_data));

        Put("nina/templates.json", "not json");
        Assert.Throws<DataFileException>(() => NinaTemplateList.Load(_data));
    }

    [Fact]
    [Trait("Requirement", "EXP-007")]
    public void Saving_an_empty_list_removes_the_file()
    {
        NinaTemplateList.Save(_data, new[] { new NinaTemplateEntry("LRGB", "a.json", Array.Empty<string>()) });
        Assert.True(File.Exists(NinaTemplateList.PathOf(_data)));

        NinaTemplateList.Save(_data, Array.Empty<NinaTemplateEntry>());

        Assert.False(File.Exists(NinaTemplateList.PathOf(_data)));
    }
}
