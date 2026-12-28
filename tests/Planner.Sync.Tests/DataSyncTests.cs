using LibGit2Sharp;

namespace Planner.Sync.Tests;

/// <summary>Two data folders stand in for two machines, and a bare repo in a temp folder for the remote. Nothing here touches the
/// network or a real data folder.</summary>
public sealed class DataSyncTests : IDisposable
{
    private static readonly SyncAuthor Author = new("Test Owner", "1+owner@users.noreply.github.com");

    private readonly string _root = Path.Combine(Path.GetTempPath(), "asterly-sync-" + Guid.NewGuid().ToString("N"));
    private readonly string _remote;

    public DataSyncTests()
    {
        _remote = Path.Combine(_root, "remote.git");
        Repository.Init(_remote, isBare: true);
    }

    public void Dispose()
    {
        if (!Directory.Exists(_root))
            return;
        // Git marks its object files read-only, which stops a plain delete on Windows.
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private string Folder(string name)
    {
        var folder = Path.Combine(_root, name);
        Directory.CreateDirectory(folder);
        return folder;
    }

    private DataSync Machine(string name, out string folder)
    {
        folder = Folder(name);
        var sync = new DataSync(folder, name);
        sync.Connect(_remote);
        return sync;
    }

    private static void Write(string folder, string path, string text)
    {
        var full = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string Read(string folder, string path) => File.ReadAllText(Path.Combine(folder, path));

    private static List<string> Tracked(string folder)
    {
        using var repo = new Repository(folder);
        return repo.Index.Select(e => e.Path).OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    private static int CommitCount(string folder)
    {
        using var repo = new Repository(folder);
        return repo.Head.Tip is null ? 0 : repo.Commits.Count();
    }

    [Fact]
    [Trait("Requirement", "SYNC-002")]
    public void Only_the_synced_set_is_committed()
    {
        var sync = Machine("STATION", out var folder);
        Write(folder, "sites/Home.json", "{}");
        Write(folder, "rigs/Esprit100.json", "{}");
        Write(folder, "horizons/Home.json", "{}");
        Write(folder, "projects/M31.json", "{}");
        Write(folder, "checklists/default.json", "{}");
        Write(folder, "overrides/modes/x.json", "{}");
        Write(folder, "nina/template.json", "{}");
        Write(folder, "nina/template.asterly.json", "{}");
        Write(folder, "nina/another-sequence.json", "{}");
        Write(folder, "nina/templates.json", "{}");
        Write(folder, "nina/templates/lrgb.json", "{}");
        Write(folder, "exports/tonight.json", "{}");
        Write(folder, "horizon/old.txt", "x");
        Write(folder, "app-settings.json", "{}");
        Write(folder, "favourites.json", "{}");
        Write(folder, "thresholds.json", "{}");
        Write(folder, "notes.txt", "x");

        Assert.True(sync.Save("first files", Author));

        Assert.Equal(
            new[]
            {
                ".gitattributes", ".gitignore", "checklists/default.json", "favourites.json", "horizons/Home.json",
                "nina/template.asterly.json", "nina/template.json", "nina/templates.json", "nina/templates/lrgb.json", "overrides/modes/x.json", "projects/M31.json", "rigs/Esprit100.json",
                "sites/Home.json", "thresholds.json",
            },
            Tracked(folder));
    }

    [Fact]
    [Trait("Requirement", "SYNC-003")]
    public void A_large_file_or_an_image_file_is_never_committed_and_is_named()
    {
        var sync = Machine("STATION", out var folder);
        Write(folder, "rigs/Esprit100.json", "{}");
        Write(folder, "rigs/huge.json", new string('x', DataSync.LargestFile + 1));
        Write(folder, "projects/light.FITS", "x");
        Write(folder, "projects/light.fit", "x");
        Write(folder, "projects/light.fts", "x");
        Write(folder, "projects/stack.xisf", "x");

        sync.Save("first files", Author);
        var result = sync.Sync(Author);

        Assert.Equal(new[] { ".gitattributes", ".gitignore", "rigs/Esprit100.json" }, Tracked(folder));
        Assert.Equal(
            new[] { "projects/light.FITS", "projects/light.fit", "projects/light.fts", "projects/stack.xisf", "rigs/huge.json" },
            result.LeftOut.OrderBy(p => p, StringComparer.Ordinal));
    }

    [Fact]
    [Trait("Requirement", "SYNC-003")]
    public void A_synced_file_that_grew_too_large_is_left_out_and_a_sync_never_overwrites_it()
    {
        var station = Machine("STATION", out var stationFolder);
        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        Write(stationFolder, "sites/Home.json", "{ \"b\": 1 }");
        station.Save("first files", Author);
        station.Sync(Author);
        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);
        var grown = new string('x', DataSync.LargestFile + 1);
        Write(macbookFolder, "rigs/Esprit100.json", grown);

        Write(stationFolder, "sites/Home.json", "{ \"b\": 2 }");
        station.Save("Site Home: edited", Author);
        station.Sync(Author);
        var other = macbook.Sync(Author);

        Assert.Equal(new[] { "rigs/Esprit100.json" }, other.LeftOut);
        Assert.Equal("{ \"b\": 2 }", Read(macbookFolder, "sites/Home.json"));
        Assert.Equal(grown, Read(macbookFolder, "rigs/Esprit100.json"));

        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 2 }");
        station.Save("Rig Esprit100: edited", Author);
        station.Sync(Author);
        var same = macbook.Sync(Author);

        Assert.Equal(SyncState.Waiting, same.State);
        Assert.Equal(grown, Read(macbookFolder, "rigs/Esprit100.json"));
    }

    [Fact]
    [Trait("Requirement", "SYNC-004")]
    public void A_save_is_one_commit_that_says_what_and_where_under_the_given_author()
    {
        var sync = Machine("STATION", out var folder);
        Write(folder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        sync.Save("first files", Author);
        var before = CommitCount(folder);

        Write(folder, "rigs/Esprit100.json", "{ \"a\": 2 }");
        Write(folder, "horizons/Home.json", "{}");
        Assert.True(sync.Save("Rig Esprit100: edited", Author));

        using var repo = new Repository(folder);
        Assert.Equal(before + 1, repo.Commits.Count());
        var commit = repo.Head.Tip;
        Assert.Equal("Rig Esprit100: edited on STATION", commit.MessageShort);
        Assert.Equal("Test Owner", commit.Author.Name);
        Assert.Equal("1+owner@users.noreply.github.com", commit.Author.Email);
    }

    [Fact]
    [Trait("Requirement", "SYNC-005")]
    public void A_save_that_changes_nothing_makes_no_commit_also_when_only_the_line_endings_differ()
    {
        var sync = Machine("STATION", out var folder);
        Write(folder, "rigs/Esprit100.json", "{\r\n  \"a\": 1\r\n}\n");
        Assert.True(sync.Save("first files", Author));

        Assert.False(sync.Save("nothing", Author));

        Write(folder, "rigs/Esprit100.json", "{\n  \"a\": 1\n}\n");
        Assert.False(sync.Save("same text from macOS", Author));

        using var repo = new Repository(folder);
        var stored = ((Blob)repo.Head.Tip["rigs/Esprit100.json"].Target).GetContentText();
        Assert.Equal("{\n  \"a\": 1\n}\n", stored);
    }

    [Fact]
    [Trait("Requirement", "SYNC-006")]
    public void A_change_and_a_deletion_made_outside_Asterly_reach_the_other_machine()
    {
        var station = Machine("STATION", out var stationFolder);
        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        Write(stationFolder, "rigs/Old.json", "{}");
        station.Save("first files", Author);
        station.Sync(Author);
        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);
        Assert.True(File.Exists(Path.Combine(macbookFolder, "rigs/Old.json")));

        // Edited by hand, with no Save in Asterly.
        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 2 }");
        File.Delete(Path.Combine(stationFolder, "rigs/Old.json"));
        station.Sync(Author);
        var result = macbook.Sync(Author);

        Assert.Equal(SyncState.Synced, result.State);
        Assert.Equal("{ \"a\": 2 }", Read(macbookFolder, "rigs/Esprit100.json"));
        Assert.False(File.Exists(Path.Combine(macbookFolder, "rigs/Old.json")));
        using var repo = new Repository(stationFolder);
        Assert.Equal("edited outside Asterly on STATION", repo.Head.Tip.MessageShort);
        Assert.NotNull(repo.Head.Tip.Parents.First()["rigs/Old.json"]);
    }

    [Fact]
    [Trait("Requirement", "SYNC-008")]
    public void A_folder_remote_is_kept_as_a_file_url_so_a_missing_folder_fails_without_ssh()
    {
        var sync = Machine("STATION", out var folder);
        Assert.Equal(new Uri(_remote).AbsoluteUri, DataSync.RemoteOf(folder));
        Assert.Equal("https://github.com/octo/AsterlyData.git", DataSync.Address("https://github.com/octo/AsterlyData.git"));

        var missing = Path.Combine(_root, "missing.git");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.ThrowsAny<LibGit2SharpException>(() => new DataSync(Folder("other"), "STATION").Connect(missing));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"Connect took {watch.Elapsed}");
    }

    [Fact]
    [Trait("Requirement", "SYNC-008")]
    public void With_the_remote_out_of_reach_a_save_still_commits_and_the_sync_waits()
    {
        var sync = Machine("STATION", out var folder);
        Write(folder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        sync.Save("first files", Author);
        sync.Sync(Author);
        var away = _remote + ".away";
        Directory.Move(_remote, away);

        Write(folder, "rigs/Esprit100.json", "{ \"a\": 2 }");
        Assert.True(sync.Save("Rig Esprit100: edited", Author));
        var offline = sync.Sync(Author);

        Assert.Equal(SyncState.Waiting, offline.State);
        Assert.NotNull(offline.Message);

        Directory.Move(away, _remote);
        Assert.Equal(SyncState.Synced, sync.Sync(Author).State);
        using var remote = new Repository(_remote);
        Assert.Equal("Rig Esprit100: edited on STATION", remote.Branches["main"].Tip.MessageShort);
    }

    [Fact]
    [Trait("Requirement", "SYNC-009")]
    [Trait("Requirement", "SYNC-024")]
    public void Changes_to_different_files_on_two_machines_are_both_taken_without_asking()
    {
        var station = Machine("STATION", out var stationFolder);
        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        Write(stationFolder, "sites/Home.json", "{ \"b\": 1 }");
        station.Save("first files", Author);
        station.Sync(Author);
        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);

        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 2 }");
        station.Save("Rig Esprit100: edited", Author);
        Write(macbookFolder, "sites/Home.json", "{ \"b\": 2 }");
        Write(macbookFolder, "projects/M31.json", "{}");
        macbook.Save("Site Home: edited", Author);

        Assert.Equal(SyncState.Synced, station.Sync(Author).State);
        var onMacbook = macbook.Sync(Author);
        var onStation = station.Sync(Author);

        Assert.Equal(SyncState.Synced, onMacbook.State);
        Assert.Equal(new[] { "rigs/Esprit100.json" }, onMacbook.Received);
        Assert.Equal(new[] { "projects/M31.json", "sites/Home.json" }, onStation.Received.OrderBy(p => p, StringComparer.Ordinal));
        foreach (var folder in new[] { stationFolder, macbookFolder })
        {
            Assert.Equal("{ \"a\": 2 }", Read(folder, "rigs/Esprit100.json"));
            Assert.Equal("{ \"b\": 2 }", Read(folder, "sites/Home.json"));
            Assert.Equal("{}", Read(folder, "projects/M31.json"));
        }
    }

    [Fact]
    [Trait("Requirement", "SYNC-010")]
    public void The_same_file_changed_on_two_machines_is_not_merged_and_the_pick_takes_one_whole_file()
    {
        var station = Machine("STATION", out var stationFolder);
        Write(stationFolder, "rigs/Esprit100.json", "{\n  \"a\": 1,\n  \"b\": 1,\n  \"c\": 1,\n  \"d\": 1,\n  \"e\": 1,\n  \"f\": 1,\n  \"g\": 1\n}\n");
        station.Save("first files", Author);
        station.Sync(Author);
        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);

        // Far apart in the file, so a line merge would join them without a word.
        var stationText = Read(stationFolder, "rigs/Esprit100.json").Replace("\"a\": 1", "\"a\": 2");
        Write(stationFolder, "rigs/Esprit100.json", stationText);
        station.Save("Rig Esprit100: edited", Author);
        station.Sync(Author);
        var macbookText = Read(macbookFolder, "rigs/Esprit100.json").Replace("\"g\": 1", "\"g\": 2");
        Write(macbookFolder, "rigs/Esprit100.json", macbookText);
        macbook.Save("Rig Esprit100: edited", Author);

        var asked = macbook.Sync(Author);

        Assert.Equal(SyncState.Conflict, asked.State);
        var conflict = Assert.Single(asked.Conflicts);
        Assert.Equal("rigs/Esprit100.json", conflict.Path);
        Assert.Equal("Rig Esprit100: edited on MACBOOK", conflict.Mine.Message);
        Assert.Equal("Rig Esprit100: edited on STATION", conflict.Theirs.Message);
        Assert.Equal(macbookText, Read(macbookFolder, "rigs/Esprit100.json"));

        var picked = macbook.Sync(Author, new Dictionary<string, SyncPick> { ["rigs/Esprit100.json"] = SyncPick.Theirs });

        Assert.Equal(SyncState.Synced, picked.State);
        Assert.Equal(stationText, Read(macbookFolder, "rigs/Esprit100.json"));
        // The macbook's losing commit is newer than the station's, yet the file's last change is the station's (SYNC-025).
        Assert.Equal("Rig Esprit100: edited on STATION", macbook.LastChange("rigs/Esprit100.json")!.Message);
        station.Sync(Author);
        Assert.Equal(stationText, Read(stationFolder, "rigs/Esprit100.json"));
        // The version that lost is still in the history.
        using var repo = new Repository(macbookFolder);
        Assert.Contains(repo.Commits, c => c["rigs/Esprit100.json"] is { } entry && ((Blob)entry.Target).GetContentText() == macbookText);
    }

    [Fact]
    [Trait("Requirement", "SYNC-010")]
    public void Picking_my_version_keeps_it_on_both_machines()
    {
        var station = Machine("STATION", out var stationFolder);
        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        Write(stationFolder, "sites/Home.json", "{ \"b\": 1 }");
        station.Save("first files", Author);
        station.Sync(Author);
        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);

        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": \"station\" }");
        Write(stationFolder, "sites/Home.json", "{ \"b\": 2 }");
        station.Save("Rig Esprit100: edited", Author);
        station.Sync(Author);
        Write(macbookFolder, "rigs/Esprit100.json", "{ \"a\": \"macbook\" }");
        macbook.Save("Rig Esprit100: edited", Author);

        var picked = macbook.Sync(Author, new Dictionary<string, SyncPick> { ["rigs/Esprit100.json"] = SyncPick.Mine });
        station.Sync(Author);

        Assert.Equal(SyncState.Synced, picked.State);
        foreach (var folder in new[] { stationFolder, macbookFolder })
        {
            Assert.Equal("{ \"a\": \"macbook\" }", Read(folder, "rigs/Esprit100.json"));
            Assert.Equal("{ \"b\": 2 }", Read(folder, "sites/Home.json"));
        }
    }

    private (DataSync Station, string StationFolder, DataSync Macbook, string MacbookFolder) TwoFoldersWithFilesOfTheirOwn(string macbookRig)
    {
        var station = Machine("STATION", out var stationFolder);
        Write(stationFolder, "rigs/Esprit100.json", "{ \"from\": \"station\" }");
        Write(stationFolder, "sites/Home.json", "{ \"same\": true }");
        Write(stationFolder, "projects/M31.json", "{}");
        station.Save("First sync", Author);
        station.Sync(Author);

        // The second folder had its own files before it was ever connected.
        var macbook = Machine("MACBOOK", out var macbookFolder);
        Write(macbookFolder, "rigs/Esprit100.json", macbookRig);
        Write(macbookFolder, "sites/Home.json", "{ \"same\": true }");
        Write(macbookFolder, "horizons/Home.json", "{}");
        macbook.Save("First sync", Author);
        return (station, stationFolder, macbook, macbookFolder);
    }

    [Fact]
    [Trait("Requirement", "SYNC-020")]
    public void A_first_connect_with_files_on_both_sides_asks_about_the_files_that_differ_and_overwrites_nothing()
    {
        var (_, _, macbook, macbookFolder) = TwoFoldersWithFilesOfTheirOwn("{ \"from\": \"macbook\" }");

        var asked = macbook.Sync(Author);

        Assert.Equal(SyncState.Conflict, asked.State);
        Assert.Equal(new SyncFirst(Here: 3, There: 3), asked.First);
        Assert.Equal(new[] { "rigs/Esprit100.json" }, asked.Conflicts.Select(c => c.Path));
        Assert.Equal("First sync on MACBOOK", asked.Conflicts[0].Mine.Message);
        Assert.Equal("First sync on STATION", asked.Conflicts[0].Theirs.Message);
        Assert.Equal("{ \"from\": \"macbook\" }", Read(macbookFolder, "rigs/Esprit100.json"));
        Assert.False(File.Exists(Path.Combine(macbookFolder, "projects/M31.json")));
        Assert.Equal(new[] { "horizons/Home.json", "rigs/Esprit100.json", "sites/Home.json" }, macbook.CommittedFiles().OrderBy(p => p, StringComparer.Ordinal));
    }

    [Theory]
    [Trait("Requirement", "SYNC-020")]
    [InlineData(SyncPick.Mine, "{ \"from\": \"macbook\" }")]
    [InlineData(SyncPick.Theirs, "{ \"from\": \"station\" }")]
    public void After_the_pick_both_sides_have_every_file_and_the_picked_version(SyncPick pick, string expected)
    {
        var (station, stationFolder, macbook, macbookFolder) = TwoFoldersWithFilesOfTheirOwn("{ \"from\": \"macbook\" }");

        var joined = macbook.Sync(Author, new Dictionary<string, SyncPick> { ["rigs/Esprit100.json"] = pick });
        station.Sync(Author);

        Assert.Equal(SyncState.Synced, joined.State);
        foreach (var folder in new[] { stationFolder, macbookFolder })
        {
            Assert.Equal(expected, Read(folder, "rigs/Esprit100.json"));
            Assert.Equal("{}", Read(folder, "projects/M31.json"));
            Assert.Equal("{}", Read(folder, "horizons/Home.json"));
            Assert.Equal("{ \"same\": true }", Read(folder, "sites/Home.json"));
        }

        // Both first versions are still in the history.
        using var repo = new Repository(macbookFolder);
        var versions = repo.Commits.Select(c => c["rigs/Esprit100.json"]).Where(e => e is not null).Select(e => ((Blob)e!.Target).GetContentText()).ToList();
        Assert.Contains("{ \"from\": \"macbook\" }", versions);
        Assert.Contains("{ \"from\": \"station\" }", versions);
    }

    [Fact]
    [Trait("Requirement", "SYNC-020")]
    public void A_first_connect_where_no_file_differs_joins_both_sides_without_asking()
    {
        var (station, stationFolder, macbook, macbookFolder) = TwoFoldersWithFilesOfTheirOwn("{ \"from\": \"station\" }");

        var joined = macbook.Sync(Author);
        station.Sync(Author);

        Assert.Equal(SyncState.Synced, joined.State);
        Assert.Equal(new[] { "projects/M31.json" }, joined.Received);
        Assert.Equal("{}", Read(stationFolder, "horizons/Home.json"));
        Assert.Equal("{}", Read(macbookFolder, "projects/M31.json"));
    }

    [Fact]
    [Trait("Requirement", "SYNC-011")]
    public void A_rejected_push_is_followed_by_a_pull_and_one_more_push_and_no_commit_is_lost()
    {
        var station = Machine("STATION", out var stationFolder);
        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        station.Save("first files", Author);
        station.Sync(Author);
        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);

        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 2 }");
        station.Save("Rig Esprit100: edited", Author);
        Write(macbookFolder, "sites/Home.json", "{}");
        macbook.Save("Site Home: added", Author);
        // The other machine pushes after this one has fetched and before it pushes.
        var pushes = 0;
        macbook.BeforePush = () =>
        {
            if (pushes++ == 0)
                station.Sync(Author);
        };

        var result = macbook.Sync(Author);

        Assert.Equal(SyncState.Synced, result.State);
        Assert.Equal(2, pushes);
        using var remote = new Repository(_remote);
        var messages = remote.Branches["main"].Commits.Select(c => c.MessageShort).ToList();
        Assert.Contains("Rig Esprit100: edited on STATION", messages);
        Assert.Contains("Site Home: added on MACBOOK", messages);
        Assert.Equal("{ \"a\": 2 }", Read(macbookFolder, "rigs/Esprit100.json"));
    }

    [Fact]
    [Trait("Requirement", "SYNC-011")]
    public void Sync_uses_the_default_branch_of_the_remote()
    {
        // The remote already has a commit on a branch that is not "main", made by plain git and not by Asterly.
        var seed = Folder("seed");
        Repository.Init(seed);
        using (var repo = new Repository(seed))
        {
            repo.Refs.Add("HEAD", "refs/heads/trunk", allowOverwrite: true);
            Write(seed, "rigs/Esprit100.json", "{}");
            Commands.Stage(repo, "rigs/Esprit100.json");
            var signature = new Signature("Someone", "2+someone@users.noreply.github.com", DateTimeOffset.Now);
            repo.Commit("by hand", signature, signature);
            repo.Network.Remotes.Add("origin", DataSync.Address(_remote));
            repo.Network.Push(repo.Network.Remotes["origin"], "refs/heads/trunk:refs/heads/trunk", new PushOptions());
        }
        using (var remote = new Repository(_remote))
            remote.Refs.Add("HEAD", "refs/heads/trunk", allowOverwrite: true);

        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);
        Write(macbookFolder, "sites/Home.json", "{}");
        macbook.Save("Site Home: added", Author);
        var result = macbook.Sync(Author);

        Assert.Equal(SyncState.Synced, result.State);
        Assert.Equal("{}", Read(macbookFolder, "rigs/Esprit100.json"));
        using (var repo = new Repository(macbookFolder))
            Assert.Equal("trunk", repo.Head.FriendlyName);
        using var bare = new Repository(_remote);
        Assert.Equal(new[] { "trunk" }, bare.Branches.Select(b => b.FriendlyName));
        Assert.Equal("Site Home: added on MACBOOK", bare.Branches["trunk"].Tip.MessageShort);
    }

    [Fact]
    [Trait("Requirement", "SYNC-012")]
    public void A_repo_in_a_state_Asterly_does_not_understand_stops_the_sync_and_is_left_alone()
    {
        var sync = Machine("STATION", out var folder);
        Write(folder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        sync.Save("first files", Author);
        sync.Sync(Author);
        string tip;
        using (var repo = new Repository(folder))
        {
            tip = repo.Head.Tip.Sha;
            Commands.Checkout(repo, repo.Head.Tip);
        }

        var detached = sync.Sync(Author);

        Assert.Equal(SyncState.Stopped, detached.State);
        Assert.NotNull(detached.Message);
        using (var repo = new Repository(folder))
        {
            Assert.True(repo.Info.IsHeadDetached);
            Assert.Equal(tip, repo.Head.Tip.Sha);
        }
    }

    [Fact]
    [Trait("Requirement", "SYNC-012")]
    public void A_repo_without_its_remote_stops_the_sync()
    {
        var sync = Machine("STATION", out var folder);
        using (var repo = new Repository(folder))
            repo.Network.Remotes.Remove("origin");

        Assert.Equal(SyncState.Stopped, sync.Sync(Author).State);
    }

    [Fact]
    [Trait("Requirement", "SYNC-013")]
    public void A_file_from_a_newer_Asterly_arrives_as_it_was_written_and_is_not_committed_again()
    {
        var station = Machine("STATION", out var stationFolder);
        var newer = "{\n  \"schemaVersion\": 99,\n  \"somethingNew\": true\n}\n";
        Write(stationFolder, "rigs/Future.json", newer);
        station.Save("Rig Future: added", Author);
        station.Sync(Author);

        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);
        var before = CommitCount(macbookFolder);
        macbook.Sync(Author);

        Assert.Equal(newer, Read(macbookFolder, "rigs/Future.json"));
        Assert.Equal(before, CommitCount(macbookFolder));
    }

    // A local remote asks for no login, so this shows only that Connect and Sync store nothing. The real use of the token is
    // checked with the GitHub sign-in (ticket #313).
    [Fact]
    public void A_token_is_never_written_to_the_folder()
    {
        var folder = Folder("STATION");
        var sync = new DataSync(folder, "STATION", () => "not-a-real-login-0001");
        sync.Connect(_remote);
        Write(folder, "rigs/Esprit100.json", "{}");
        sync.Save("first files", Author);
        sync.Sync(Author);

        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            Assert.DoesNotContain("not-a-real-login-0001", File.ReadAllText(file));
    }

    [Fact]
    public void A_folder_is_set_up_only_after_connect()
    {
        var folder = Folder("STATION");
        Assert.False(DataSync.IsSetUp(folder));

        new DataSync(folder, "STATION").Connect(_remote);

        Assert.True(DataSync.IsSetUp(folder));
    }

    [Fact]
    [Trait("Requirement", "SYNC-025")]
    public void The_last_change_of_a_file_names_the_machine_that_made_it()
    {
        var station = Machine("STATION", out var stationFolder);
        Assert.Null(station.LastChange("rigs/Esprit100.json"));                  // no commit yet
        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 1 }");
        Write(stationFolder, "sites/Home.json", "{ \"b\": 1 }");
        station.Save("first files", Author);
        station.Sync(Author);
        var macbook = Machine("MACBOOK", out var macbookFolder);
        macbook.Sync(Author);

        Write(stationFolder, "rigs/Esprit100.json", "{ \"a\": 2 }");
        station.Save("Rig Esprit100: edited", Author);
        station.Sync(Author);
        Write(macbookFolder, "sites/Home.json", "{ \"b\": 2 }");
        macbook.Save("Site Home: edited", Author);
        var received = macbook.Sync(Author);

        Assert.Equal(new[] { "rigs/Esprit100.json" }, received.Received);
        Assert.Equal("Rig Esprit100: edited on STATION", macbook.LastChange("rigs/Esprit100.json")!.Message);
        Assert.Equal("Site Home: edited on MACBOOK", macbook.LastChange("sites/Home.json")!.Message);
    }
}
