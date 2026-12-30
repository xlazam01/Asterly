using System.IO.Compression;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Planner.App.ViewModels;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Sync;
using Xunit;

namespace Planner.App.Tests;

/// <summary>Choosing between two versions of a file: a conflict (SYNC-010), a first connect with files on both sides (SYNC-020, SYNC-021).</summary>
public sealed partial class SyncAppTests
{
    private static readonly SyncAuthor Other = new("The Octocat", "583231+octo@users.noreply.github.com");

    private string HomeFile => Path.Combine(_data.Folder, "sites", "home.json");

    /// <summary>Another machine, as a second folder that syncs to the same remote.</summary>
    private DataSync OtherMachine(out string folder)
    {
        folder = Path.Combine(_root, "macbook");
        var machine = new DataSync(folder, "MACBOOK");
        machine.Connect(_remote);
        return machine;
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-010")]
    public async Task A_file_changed_on_two_machines_waits_for_a_pick_and_the_pick_takes_one_whole_file()
    {
        var model = Create();
        var sync = model.Sync!;
        await SignInAndConnectAsync(model);
        var window = Show(model);
        await model.RefreshAsync();

        var macbook = OtherMachine(out var macbookFolder);
        macbook.Sync(Other);
        var theirs = File.ReadAllText(Path.Combine(macbookFolder, "sites", "home.json")).Replace("250", "999");
        File.WriteAllText(Path.Combine(macbookFolder, "sites", "home.json"), theirs);
        macbook.Save("Site home: edited", Other);
        macbook.Sync(Other);

        // An unsaved edit in an open editor, and a saved change to the same Site as the other machine.
        model.Settings.RigEditor.FocalLength = "777";
        SiteFile.Write(_data.Folder, SiteFile.Load(_data.Folder, "home") with { ElevationM = 300 }, create: false);
        Dispatcher.UIThread.RunJobs();
        await sync.SyncAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SyncMark.Attention, sync.Mark);
        var row = Assert.Single(sync.Picks);
        Assert.Equal("Site home", row.What);
        Assert.Contains($"Site home: edited on {Environment.MachineName}", row.MineText);
        Assert.Contains("Site home: edited on MACBOOK", row.TheirsText);
        Assert.False(sync.CanApplyPicks);
        Assert.Equal(300, SiteFile.Load(_data.Folder, "home").ElevationM);
        Assert.True(Named<StackPanel>(window, "SyncPicks").IsEffectivelyVisible);
        Assert.False(Named<Button>(window, "SyncApplyPicksButton").IsEffectivelyEnabled);
        Assert.False(Named<TextBlock>(window, "SyncFirstText").IsVisible);

        // Pressing Apply without a choice changes nothing.
        sync.ApplyPicksCommand.Execute(null);
        await sync.ApplyPicksCommand.WaitAsync();
        Assert.Equal(300, SiteFile.Load(_data.Folder, "home").ElevationM);

        row.TakeTheirs = true;
        Assert.True(sync.CanApplyPicks);
        sync.ApplyPicksCommand.Execute(null);
        await sync.ApplyPicksCommand.WaitAsync();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SyncMark.Synced, sync.Mark);
        Assert.Empty(sync.Picks);
        Assert.Equal(999, SiteFile.Load(_data.Folder, "home").ElevationM);
        // The edit that was not saved is still in its editor.
        Assert.Equal("777", model.Settings.RigEditor.FocalLength);
        Assert.True(model.Settings.RigEditor.IsDirty);
        // The version that lost is still in the history.
        using var repo = new LibGit2Sharp.Repository(_data.Folder);
        Assert.Contains(repo.Commits, c => c.MessageShort == $"Site home: edited on {Environment.MachineName}");
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-020")]
    [Trait("Requirement", "SYNC-021")]
    public async Task A_first_connect_with_files_on_both_sides_saves_a_copy_shows_both_sides_and_waits_for_the_choice()
    {
        // The repo already holds another machine's files: a different home Site and a Project this computer does not have.
        var macbook = OtherMachine(out var macbookFolder);
        Directory.CreateDirectory(Path.Combine(macbookFolder, "sites"));
        Directory.CreateDirectory(Path.Combine(macbookFolder, "projects"));
        File.WriteAllText(Path.Combine(macbookFolder, "sites", "home.json"), TestData.HomeSite.Replace("250", "999"));
        File.WriteAllText(Path.Combine(macbookFolder, "projects", "veil.json"), "{}");
        macbook.Save("First sync", Other);
        macbook.Sync(Other);

        var backups = Path.Combine(_root, "backups");
        Directory.CreateDirectory(backups);
        foreach (var old in new[] { "2026-01-01-000000", "2026-01-02-000000", "2026-01-03-000000" })
            File.WriteAllText(Path.Combine(backups, $"asterly-data-{old}.zip"), "old");
        var model = Create();
        var sync = model.Sync!;
        sync.BackupFolder = backups;
        var window = Show(model);
        var mine = File.ReadAllText(HomeFile);

        await SignInAndConnectAsync(model);
        Dispatcher.UIThread.RunJobs();

        Assert.True(sync.IsConnected);
        Assert.Equal(SyncMark.Attention, sync.Mark);
        var row = Assert.Single(sync.Picks);
        Assert.Equal("Site home", row.What);
        Assert.Matches(@"^This computer has \d+ files and the repo has 2 files\. 1 file differs\. Files that are on one side only are kept from both\.$", sync.FirstText);
        Assert.True(Named<TextBlock>(window, "SyncFirstText").IsEffectivelyVisible);
        // Nothing was overwritten or added yet.
        Assert.Equal(mine, File.ReadAllText(HomeFile));
        Assert.False(File.Exists(Path.Combine(_data.Folder, "projects", "veil.json")));

        // The copy holds this computer's version, and only the three newest copies are kept.
        var zips = Directory.GetFiles(backups, "asterly-data-*.zip").OrderBy(f => f, StringComparer.Ordinal).ToList();
        Assert.Equal(3, zips.Count);
        Assert.DoesNotContain(zips, z => z.EndsWith("2026-01-01-000000.zip", StringComparison.Ordinal));
        Assert.Contains(zips[^1], sync.BackupText);
        Assert.Equal(sync.BackupText, Named<TextBlock>(window, "SyncBackupText").Text);
        using (var zip = ZipFile.OpenRead(zips[^1]))
        {
            Assert.Contains(zip.Entries, e => e.FullName == "rigs/main.json");
            Assert.DoesNotContain(zip.Entries, e => e.FullName.StartsWith(".git", StringComparison.Ordinal) || e.FullName == AppSettings.FileName);
            using var reader = new StreamReader(zip.GetEntry("sites/home.json")!.Open());
            Assert.Equal(mine.ReplaceLineEndings("\n"), reader.ReadToEnd().ReplaceLineEndings("\n"));
        }

        sync.AllTheirsCommand.Execute(null);
        Assert.True(sync.CanApplyPicks);
        sync.ApplyPicksCommand.Execute(null);
        await sync.ApplyPicksCommand.WaitAsync();

        Assert.Equal(SyncMark.Synced, sync.Mark);
        Assert.False(sync.HasPicks);
        Assert.Equal(999, SiteFile.Load(_data.Folder, "home").ElevationM);
        Assert.True(File.Exists(Path.Combine(_data.Folder, "projects", "veil.json")));
        Assert.True(File.Exists(Path.Combine(_data.Folder, "rigs", "main.json")));
        macbook.Sync(Other);
        Assert.True(File.Exists(Path.Combine(macbookFolder, "rigs", "main.json")));
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-013")]
    public async Task A_rig_written_by_a_newer_Asterly_is_not_saved_over_and_the_editor_says_why()
    {
        var model = Create();
        await model.RefreshAsync();
        var editor = model.Settings.RigEditor;
        var path = Path.Combine(_data.Folder, "rigs", "main.json");
        var newer = File.ReadAllText(path).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99");
        File.WriteAllText(path, newer);

        editor.FocalLength = "777";
        var saved = editor.SaveNow();

        Assert.False(saved);
        Assert.Contains("written by a newer Asterly, update this computer", editor.Message);
        Assert.False(editor.HasSyncChoice);
        Assert.Equal(newer, File.ReadAllText(path));
    }

    [AvaloniaFact]
    [Trait("Requirement", "SYNC-013")]
    public async Task A_site_written_by_a_newer_Asterly_is_not_saved_over_and_the_editor_says_why()
    {
        var model = Create();
        await model.RefreshAsync();
        var editor = model.Settings.SiteEditor;
        var path = Path.Combine(_data.Folder, "sites", "home.json");
        var newer = File.ReadAllText(path).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 99");
        File.WriteAllText(path, newer);

        editor.MinAltitude = "31";
        var saved = editor.SaveNow();

        Assert.False(saved);
        Assert.Contains("written by a newer Asterly, update this computer", editor.Message);
        Assert.False(editor.HasSyncChoice);
        Assert.Equal(newer, File.ReadAllText(path));
    }
}
