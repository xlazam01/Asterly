using Planner.Core;

namespace Planner.Core.Tests;

/// <summary>A machine set up while the app was called Jasno keeps its settings, secrets and packs after the rename (docs/adr/0014).</summary>
public sealed class LegacyNameTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("asterly-legacy-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void The_Jasno_folder_is_moved_to_the_Asterly_folder_once_with_its_files()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Jasno"));
        File.WriteAllText(Path.Combine(_root, "Jasno", "app-settings.json"), "{}");

        var folder = AppFolders.LocalUnder(_root);

        Assert.Equal(Path.Combine(_root, "Asterly"), folder);
        Assert.True(File.Exists(Path.Combine(folder, "app-settings.json")));
        Assert.False(Directory.Exists(Path.Combine(_root, "Jasno")));
    }

    [Fact]
    public void An_existing_Asterly_folder_wins_and_the_Jasno_folder_is_left_alone()
    {
        Directory.CreateDirectory(Path.Combine(_root, "Asterly"));
        Directory.CreateDirectory(Path.Combine(_root, "Jasno"));

        Assert.Equal(Path.Combine(_root, "Asterly"), AppFolders.LocalUnder(_root));
        Assert.True(Directory.Exists(Path.Combine(_root, "Jasno")));
    }

    [Fact]
    public async Task A_secret_under_the_Jasno_key_is_read_and_moved_to_the_Asterly_key()
    {
        var inner = new MemoryCredentialStore();
        inner.Secrets["Jasno NINA home"] = "s3cret";
        var store = new LegacyKeyCredentialStore(inner);

        var read = await store.GetAsync("Asterly NINA home");

        Assert.Equal(SecretRead.Of("s3cret"), read);
        Assert.Equal("s3cret", inner.Secrets["Asterly NINA home"]);
        Assert.False(inner.Secrets.ContainsKey("Jasno NINA home"));
    }

    [Fact]
    public async Task A_new_key_wins_over_an_old_one_and_a_removal_takes_both()
    {
        var inner = new MemoryCredentialStore();
        inner.Secrets["Asterly NINA home"] = "new";
        inner.Secrets["Jasno NINA home"] = "old";
        var store = new LegacyKeyCredentialStore(inner);

        Assert.Equal(SecretRead.Of("new"), await store.GetAsync("Asterly NINA home"));
        Assert.True(await store.RemoveAsync("Asterly NINA home"));
        Assert.Empty(inner.Secrets);
        Assert.Equal(SecretRead.Missing, await store.GetAsync("Asterly NINA home"));
    }

    [Fact]
    public void A_region_pack_written_before_the_rename_is_listed_and_its_file_renamed()
    {
        var store = new RegionPackStore(Path.Combine(_root, "packs"));
        var folder = store.Create(RegionPackPlan.For(SkySurveys.TwoMass, 150, 30, 1.0, 5), "M 81");
        File.Move(Path.Combine(folder, RegionPackStore.PackFile), Path.Combine(folder, RegionPackStore.LegacyPackFile));

        Assert.Equal(new[] { folder }, store.Folders());
        Assert.True(File.Exists(Path.Combine(folder, RegionPackStore.PackFile)));
        Assert.False(File.Exists(Path.Combine(folder, RegionPackStore.LegacyPackFile)));
    }
}
