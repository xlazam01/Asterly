using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json.Nodes;

namespace Planner.Core.Tests;

/// <summary>#447: the update check, the download and the folder swap. Every request goes to a fake server on loopback.</summary>
public class UpdatesTests
{
    private static readonly ReleaseVersion Running = ReleaseVersion.Parse("0.1.0")!;

    [Theory]
    [InlineData("v0.2.0", 0, 2, 0, null)]
    [InlineData("0.2.0", 0, 2, 0, null)]
    [InlineData("v1.10.3-beta.2", 1, 10, 3, "beta.2")]
    [InlineData("1.0.0+build.5", 1, 0, 0, null)]
    public void Parses_semver_tags(string tag, int major, int minor, int patch, string? pre)
    {
        Assert.Equal(new ReleaseVersion(major, minor, patch, pre), ReleaseVersion.Parse(tag));
    }

    [Theory]
    [InlineData("")]
    [InlineData("v1.0")]
    [InlineData("1.0.0.0")]
    [InlineData("latest")]
    [InlineData("1.0.0-")]
    [InlineData("1.a.0")]
    public void Rejects_what_is_not_semver(string tag) => Assert.Null(ReleaseVersion.Parse(tag));

    [Theory]
    [InlineData("0.1.0", "0.2.0")]
    [InlineData("0.9.0", "0.10.0")]
    [InlineData("1.0.0-alpha", "1.0.0")]
    [InlineData("1.0.0-alpha", "1.0.0-alpha.1")]
    [InlineData("1.0.0-alpha.1", "1.0.0-beta")]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.11")]
    [InlineData("1.0.0-rc.1", "1.0.0")]
    public void Orders_by_semver_precedence(string older, string newer)
    {
        Assert.True(ReleaseVersion.Parse(newer)! > ReleaseVersion.Parse(older)!);
        Assert.True(ReleaseVersion.Parse(older)! < ReleaseVersion.Parse(newer)!);
    }

    [Fact]
    public void Reads_a_release_with_its_zip_and_checksum()
    {
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", "http://127.0.0.1:1/")))!;

        Assert.Equal("0.2.0", release.Version.ToString());
        Assert.Equal(new DateTimeOffset(2026, 11, 20, 18, 0, 0, TimeSpan.Zero), release.PublishedAt);
        Assert.Equal("Asterly-0.2.0-win-x64.zip", release.ZipName);
        Assert.EndsWith("/Asterly-0.2.0-win-x64.zip.sha256", release.Checksum!.AbsoluteUri);
        Assert.True(release.CanInstall);
        Assert.False(release.PreRelease);
    }

    [Fact]
    public void A_release_without_the_checksum_asset_cannot_be_installed()
    {
        var json = JsonNode.Parse(Release("v0.2.0", "http://127.0.0.1:1/"))!;
        ((JsonArray)json["assets"]!).RemoveAt(1);

        Assert.False(ReleaseFeed.Read(json)!.CanInstall);
    }

    [Fact]
    public void Asset_links_must_be_https_unless_they_are_on_loopback()
    {
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", "http://example.com/")))!;

        Assert.Null(release.Zip);
        Assert.False(release.CanInstall);
    }

    [Fact]
    public void Drafts_and_pre_releases_are_left_out_unless_pre_releases_are_asked_for()
    {
        var list = JsonNode.Parse("[" + string.Join(",",
            Release("v0.4.0", "http://127.0.0.1:1/", draft: true),
            Release("v0.3.0-beta.1", "http://127.0.0.1:1/", prerelease: true),
            Release("v0.2.5", "http://127.0.0.1:1/", prerelease: true),
            Release("v0.2.0", "http://127.0.0.1:1/")) + "]");

        Assert.Equal("0.2.0", ReleaseFeed.Newest(list, includePreReleases: false)!.Version.ToString());
        Assert.Equal("0.3.0-beta.1", ReleaseFeed.Newest(list, includePreReleases: true)!.Version.ToString());
    }

    [Fact]
    public void Short_notes_keep_the_first_eight_lines()
    {
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", "http://127.0.0.1:1/",
            body: string.Join("\r\n", Enumerable.Range(1, 12).Select(i => $"- change {i}")))))!;

        var notes = release.ShortNotes.Split('\n');
        Assert.Equal(9, notes.Length);
        Assert.Equal("- change 8", notes[7]);
        Assert.Equal("…", notes[8]);
    }

    [Theory]
    [InlineData("ABCDEF0123456789abcdef0123456789ABCDEF0123456789abcdef0123456789  Asterly-0.2.0-win-x64.zip", true)]
    [InlineData("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789 *Asterly.zip\n", true)]
    [InlineData("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", true)]
    [InlineData("not a checksum", false)]
    [InlineData("abcdef", false)]
    public void Reads_the_checksum_file(string text, bool found)
    {
        var hash = ReleaseFeed.ChecksumIn(text);
        Assert.Equal(found, hash is not null);
        if (found)
            Assert.Equal("abcdef0123456789abcdef0123456789abcdef0123456789abcdef0123456789", hash);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Check_asks_the_latest_release_with_only_the_Asterly_user_agent(bool ipv6)
    {
        using var server = new FakeReleaseServer(ipv6);
        server.Answer("/repos/xlazam01/Asterly/releases/latest", 200, Release("v0.2.0", server.BaseUri.AbsoluteUri));
        var client = new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri);

        var result = await client.CheckAsync(Running, includePreReleases: false);

        Assert.Equal(UpdateCheckOutcome.Newer, result.Outcome);
        Assert.Equal("0.2.0", result.Latest!.Version.ToString());
        var request = Assert.Single(server.Requests);
        Assert.Equal("/repos/xlazam01/Asterly/releases/latest", request.Path);
        Assert.Equal("Asterly/0.1.0", request.Headers["User-Agent"]);
        Assert.False(request.Headers.ContainsKey("Authorization"));
        Assert.False(request.Headers.ContainsKey("Cookie"));
    }

    [Fact]
    public async Task Pre_releases_are_read_from_the_list()
    {
        using var server = new FakeReleaseServer();
        server.Answer("/repos/xlazam01/Asterly/releases", 200,
            "[" + Release("v0.3.0-rc.1", server.BaseUri.AbsoluteUri, prerelease: true) + "," + Release("v0.2.0", server.BaseUri.AbsoluteUri) + "]");
        var client = new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri);

        var result = await client.CheckAsync(Running, includePreReleases: true);

        Assert.Equal("0.3.0-rc.1", result.Latest!.Version.ToString());
        Assert.StartsWith("/repos/xlazam01/Asterly/releases?per_page=", Assert.Single(server.Requests).Path);
    }

    [Theory]
    [InlineData("v0.1.0", UpdateCheckOutcome.UpToDate)]
    [InlineData("v0.0.9", UpdateCheckOutcome.UpToDate)]
    [InlineData("v0.1.1", UpdateCheckOutcome.Newer)]
    public async Task Only_a_newer_release_is_offered(string tag, UpdateCheckOutcome outcome)
    {
        using var server = new FakeReleaseServer();
        server.Answer("/repos/xlazam01/Asterly/releases/latest", 200, Release(tag, server.BaseUri.AbsoluteUri));

        var result = await new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri).CheckAsync(Running, false);

        Assert.Equal(outcome, result.Outcome);
    }

    [Theory]
    [InlineData("v0.2.0", null, true)]
    [InlineData("v0.2.0", "0.2.0", false)]
    [InlineData("v0.3.0", "0.2.0", true)]
    [InlineData("v0.2.0", "0.3.0", false)]
    [InlineData("v0.1.0", null, false)]
    [InlineData("v0.2.0", "rubbish", true)]
    public void Skip_stays_quiet_until_a_newer_version(string tag, string? skipped, bool offered)
    {
        var latest = ReleaseFeed.Read(JsonNode.Parse(Release(tag, "http://127.0.0.1:1/")))!;
        Assert.Equal(offered, UpdateChoice.Offer(latest, Running, skipped));
    }

    [Theory]
    [InlineData(403, UpdateCheckOutcome.Limited)]
    [InlineData(429, UpdateCheckOutcome.Limited)]
    [InlineData(404, UpdateCheckOutcome.UpToDate)]
    [InlineData(500, UpdateCheckOutcome.NotAnswered)]
    public async Task Answers_that_are_not_a_release_are_said_plainly(int status, UpdateCheckOutcome outcome)
    {
        using var server = new FakeReleaseServer();
        server.Answer("/repos/xlazam01/Asterly/releases/latest", status, "{\"message\":\"x\"}");

        var result = await new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri).CheckAsync(Running, false);

        Assert.Equal(outcome, result.Outcome);
        Assert.Null(result.Latest);
    }

    [Fact]
    public async Task A_server_that_is_not_there_is_not_answered()
    {
        var server = new FakeReleaseServer();
        var address = server.BaseUri;
        server.Dispose();

        var result = await new UpdateClient(new HttpClient(), "0.1.0", address).CheckAsync(Running, false);

        Assert.Equal(UpdateCheckOutcome.NotAnswered, result.Outcome);
    }

    [Fact]
    public async Task Download_verifies_the_checksum_and_unpacks_the_new_build()
    {
        using var work = new TempFolder();
        using var server = new FakeReleaseServer();
        var zip = BuildZip(("Asterly/Asterly.exe", "new exe"), ("Asterly/licences/OFL.txt", "licence"),
            ("Asterly/asterly-files.txt", "asterly-files.txt\r\nAsterly.exe\r\nlicences/OFL.txt\r\n"));
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip", zip);
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip.sha256", 200, Sha(zip) + "  Asterly-0.2.0-win-x64.zip\n", "text/plain");
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", server.BaseUri.AbsoluteUri)))!;
        var progress = new List<double>();
        var staging = Path.Combine(work.Path, "Asterly.update");

        var result = await new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri)
            .DownloadAsync(release, Path.Combine(work.Path, "download"), staging, "Asterly.exe", new SyncProgress(progress));

        Assert.Null(result.Problem);
        Assert.Equal(staging, result.Folder);
        Assert.Equal("new exe", File.ReadAllText(Path.Combine(staging, "Asterly.exe")));
        Assert.True(File.Exists(Path.Combine(staging, "licences", "OFL.txt")));
        Assert.Equal(1.0, progress.Last());
        Assert.Empty(Directory.GetFiles(Path.Combine(work.Path, "download")));
        Assert.All(server.Requests, r => Assert.Equal("Asterly/0.1.0", r.Headers["User-Agent"]));
    }

    [Fact]
    public async Task A_wrong_checksum_stops_and_deletes_the_download()
    {
        using var work = new TempFolder();
        using var server = new FakeReleaseServer();
        var zip = BuildZip(("Asterly.exe", "new exe"));
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip", zip);
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip.sha256", 200, new string('0', 64) + "  Asterly-0.2.0-win-x64.zip", "text/plain");
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", server.BaseUri.AbsoluteUri)))!;
        var staging = Path.Combine(work.Path, "Asterly.update");

        var result = await new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri)
            .DownloadAsync(release, Path.Combine(work.Path, "download"), staging, "Asterly.exe");

        Assert.Null(result.Folder);
        Assert.Contains("does not match its checksum", result.Problem);
        Assert.Contains("Asterly is unchanged", result.Problem);
        Assert.False(Directory.Exists(staging));
        Assert.Empty(Directory.GetFiles(Path.Combine(work.Path, "download")));
    }

    [Fact]
    public async Task A_zip_without_the_exe_is_not_staged()
    {
        using var work = new TempFolder();
        using var server = new FakeReleaseServer();
        var zip = BuildZip(("README.txt", "x"));
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip", zip);
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip.sha256", 200, Sha(zip), "text/plain");
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", server.BaseUri.AbsoluteUri)))!;
        var staging = Path.Combine(work.Path, "Asterly.update");

        var result = await new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri)
            .DownloadAsync(release, Path.Combine(work.Path, "download"), staging, "Asterly.exe");

        Assert.Contains("holds no Asterly.exe", result.Problem);
        Assert.False(Directory.Exists(staging));
    }

    [Theory]
    [InlineData("http://127.0.0.1:5000", true)]
    [InlineData("http://[::1]:5000/", true)]
    [InlineData("http://localhost:5000/", true)]
    [InlineData("https://api.github.com/", false)]
    [InlineData("http://example.org:5000/", false)]
    [InlineData("", false)]
    public void The_test_api_address_is_taken_only_on_loopback(string value, bool taken)
    {
        Assert.Equal(taken, UpdateClient.TestApi(value) is not null);
    }

    [Fact]
    public void The_shipped_catalogue_does_not_stop_the_swap_and_another_one_inside_the_app_folder_does()
    {
        using var root = new TempFolder();
        var app = Path.Combine(root.Path, "Asterly");
        var shipped = Path.Combine(app, "catalogue", "openngc");
        var own = Path.Combine(app, "my-catalogue");
        Directory.CreateDirectory(shipped);
        Directory.CreateDirectory(own);
        WriteList(app);

        Assert.Null(PlanService.KeptCatalogue(null, app));
        Assert.Null(PlanService.KeptCatalogue(shipped + Path.DirectorySeparatorChar, app));   // the same folder, saved in Settings
        Assert.Equal(own, PlanService.KeptCatalogue(own, app));
        Assert.Null(UpdateSwap.Problem(app, new[] { ("catalogue folder", PlanService.KeptCatalogue(null, app)) }));
        Assert.Contains("catalogue folder is inside", UpdateSwap.Problem(app, new[] { ("catalogue folder", PlanService.KeptCatalogue(own, app)) }));
    }

    [Fact]
    public void A_kept_folder_inside_the_app_folder_stops_the_swap()
    {
        using var root = new TempFolder();
        var app = Path.Combine(root.Path, "Asterly-0.1.0");
        Directory.CreateDirectory(Path.Combine(app, "astro-data"));
        Directory.CreateDirectory(Path.Combine(root.Path, "Asterly-0.1.0-data"));
        WriteList(app);

        Assert.Contains("data folder is inside Asterly's folder", UpdateSwap.Problem(app, new[] { ("data folder", (string?)Path.Combine(app, "astro-data")) }));
        Assert.Null(UpdateSwap.Problem(app, new[] { ("data folder", (string?)Path.Combine(root.Path, "Asterly-0.1.0-data")), ("catalogue folder", null) }));
        // A default folder that was never made inside the app folder holds nothing to lose.
        Assert.Null(UpdateSwap.Problem(app, new[] { ("catalogue folder", (string?)Path.Combine(app, "catalogue", "openngc")) }));
        Assert.Null(UpdateSwap.Problem(app + Path.DirectorySeparatorChar, Array.Empty<(string, string?)>()));
        Assert.NotNull(UpdateSwap.Problem(Path.GetPathRoot(app)!, Array.Empty<(string, string?)>()));
    }

    [Fact]
    public void The_command_line_quotes_what_needs_it()
    {
        Assert.Equal("--data \"My Data\\\\\" plain \"say \\\"hi\\\"\" \"\"",
            UpdateSwap.CommandLine(new[] { "--data", "My Data\\", "plain", "say \"hi\"", "" }));
    }

    [Fact]
    public void Staging_and_previous_sit_next_to_the_app_folder()
    {
        var app = Path.Combine("C:", "Apps", "Asterly") + Path.DirectorySeparatorChar;
        Assert.Equal(Path.Combine("C:", "Apps", "Asterly.update"), UpdateSwap.StagingFolder(app));
        Assert.Equal(Path.Combine("C:", "Apps", "Asterly.previous"), UpdateSwap.PreviousFolder(app));
    }

    [Fact]
    public void The_script_quotes_paths_with_apostrophes()
    {
        var script = UpdateSwap.Script(42, Path.Combine(Path.GetTempPath(), "O'Brien", "Asterly"), "Asterly.exe", "--data 'x'", "0.2.0", Path.GetTempPath());

        Assert.Contains("O''Brien", script);
        Assert.Contains("$arguments = '--data ''x'''", script);
        Assert.Contains("$asterly = 42", script);
    }

    [Fact]
    public void The_result_file_is_read_once()
    {
        using var local = new TempFolder();
        File.WriteAllText(Path.Combine(local.Path, UpdateSwap.ResultFileName), "\uFEFFok 0.2.0\r\n");

        Assert.Equal("ok 0.2.0", UpdateSwap.TakeResult(local.Path));
        Assert.Null(UpdateSwap.TakeResult(local.Path));
    }

    /// <summary>
    /// The generated script run by Windows PowerShell for real, on two folders standing in for builds N and N+1. Its "exe" is a copy
    /// of the system's hostname.exe, which prints the computer name and exits.
    /// </summary>
    [Fact]
    public void The_script_swaps_the_folders_and_keeps_the_previous_one()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var root = new TempFolder();
        var (app, local) = Builds(root.Path);
        Directory.CreateDirectory(UpdateSwap.PreviousFolder(app));   // an older rollback copy is replaced by this one
        File.WriteAllText(Path.Combine(UpdateSwap.PreviousFolder(app), "older.txt"), "");
        WriteList(UpdateSwap.PreviousFolder(app));

        RunScript(UpdateSwap.Script(ExitedProcess(), app, "Asterly.exe", "", "0.2.0", local), local);

        Assert.True(File.Exists(Path.Combine(app, "new.txt")));
        Assert.True(File.Exists(Path.Combine(UpdateSwap.PreviousFolder(app), "old.txt")));
        Assert.False(File.Exists(Path.Combine(UpdateSwap.PreviousFolder(app), "older.txt")));
        Assert.False(Directory.Exists(UpdateSwap.StagingFolder(app)));
        Assert.Equal("ok 0.2.0", UpdateSwap.TakeResult(local));
        Assert.Contains("renaming", File.ReadAllText(Path.Combine(local, UpdateSwap.LogFileName)));
    }

    [Fact]
    public void The_script_leaves_the_app_alone_when_the_update_is_missing()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var root = new TempFolder();
        var (app, local) = Builds(root.Path);
        Directory.Delete(UpdateSwap.StagingFolder(app), recursive: true);

        RunScript(UpdateSwap.Script(ExitedProcess(), app, "Asterly.exe", "", "0.2.0", local), local);

        Assert.True(File.Exists(Path.Combine(app, "old.txt")));
        Assert.False(Directory.Exists(UpdateSwap.PreviousFolder(app)));
        Assert.StartsWith("failed: the unpacked update is missing", UpdateSwap.TakeResult(local));
    }

    /// <summary>#481: the reported case. One foreign file used to be moved away by the first update and deleted by the second.</summary>
    [Fact]
    public void Two_updates_in_a_row_leave_a_foreign_file_where_it_is()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var root = new TempFolder();
        var (app, local) = Builds(root.Path);
        var photo = Path.Combine(app, "my photos", "holiday.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(photo)!);
        File.WriteAllText(photo, "mine");

        for (var update = 0; update < 2; update++)
        {
            Assert.Contains("my photos/holiday.jpg", UpdateSwap.Problem(app, Array.Empty<(string, string?)>()));
            RunScript(UpdateSwap.Script(ExitedProcess(), app, "Asterly.exe", "", "0.2.0", local), local);

            Assert.Contains("my photos/holiday.jpg", UpdateSwap.TakeResult(local));
            Assert.Equal("mine", File.ReadAllText(photo));
            Assert.True(File.Exists(Path.Combine(app, "old.txt")));
            Assert.False(Directory.Exists(UpdateSwap.PreviousFolder(app)));
        }
    }

    [Fact]
    public void The_script_does_not_delete_a_previous_folder_with_a_foreign_file()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var root = new TempFolder();
        var (app, local) = Builds(root.Path);
        var previous = UpdateSwap.PreviousFolder(app);
        Directory.CreateDirectory(previous);
        WriteList(previous);
        File.WriteAllText(Path.Combine(previous, "taxes.xlsx"), "mine");

        Assert.Contains("taxes.xlsx", UpdateSwap.Problem(app, Array.Empty<(string, string?)>()));
        RunScript(UpdateSwap.Script(ExitedProcess(), app, "Asterly.exe", "", "0.2.0", local), local);

        Assert.StartsWith("failed: ", UpdateSwap.TakeResult(local));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(previous, "taxes.xlsx")));
        Assert.True(File.Exists(Path.Combine(app, "old.txt")));
    }

    /// <summary>Two real updates of a clean folder: the second one deletes the first one's .previous.</summary>
    [Fact]
    public void Two_updates_in_a_row_go_through_when_every_file_is_Asterlys()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var root = new TempFolder();
        var (app, local) = Builds(root.Path);
        File.WriteAllText(Path.Combine(app, "desktop.ini"), "");   // Windows' own

        foreach (var (version, file) in new[] { ("0.2.0", "new.txt"), ("0.3.0", "newer.txt") })
        {
            var staging = UpdateSwap.StagingFolder(app);
            if (!Directory.Exists(staging))
            {
                Directory.CreateDirectory(staging);
                File.Copy(Path.Combine(app, "Asterly.exe"), Path.Combine(staging, "Asterly.exe"));
                File.WriteAllText(Path.Combine(staging, file), "");
                WriteList(staging);
            }

            Assert.Null(UpdateSwap.Problem(app, Array.Empty<(string, string?)>()));
            RunScript(UpdateSwap.Script(ExitedProcess(), app, "Asterly.exe", "", version, local), local);
            Assert.Equal("ok " + version, UpdateSwap.TakeResult(local));
            Assert.True(File.Exists(Path.Combine(app, file)));
        }

        Assert.True(File.Exists(Path.Combine(UpdateSwap.PreviousFolder(app), "new.txt")));
    }

    [Fact]
    public void A_folder_without_the_list_is_not_swapped()
    {
        using var root = new TempFolder();
        File.WriteAllText(Path.Combine(root.Path, "Asterly.exe"), "");

        Assert.Contains("has no list of Asterly's files", UpdateSwap.Problem(root.Path, Array.Empty<(string, string?)>()));
    }

    [Fact]
    public void Foreign_files_are_named_and_the_list_is_read_without_case()
    {
        using var root = new TempFolder();
        Directory.CreateDirectory(Path.Combine(root.Path, "Licences"));
        File.WriteAllText(Path.Combine(root.Path, "Licences", "OFL.txt"), "");
        File.WriteAllText(Path.Combine(root.Path, AppFiles.ListName), "licences/ofl.TXT\n");
        Assert.Empty(AppFiles.Foreign(root.Path));

        foreach (var name in new[] { "a", "b", "c", "d", "e" })
            File.WriteAllText(Path.Combine(root.Path, name), "");
        Assert.EndsWith(" and more", AppFiles.Say(AppFiles.Foreign(root.Path)));
    }

    /// <summary>A junction inside the folder leads to files elsewhere: it is foreign, and neither the check nor the script goes into it.</summary>
    [Fact]
    public void A_link_to_another_folder_is_foreign()
    {
        if (!OperatingSystem.IsWindows())
            return;
        using var root = new TempFolder();
        var (app, local) = Builds(root.Path);
        var elsewhere = Path.Combine(root.Path, "elsewhere");
        Directory.CreateDirectory(elsewhere);
        File.WriteAllText(Path.Combine(elsewhere, "mine.txt"), "mine");
        using (var link = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                   $"/c mklink /J \"{Path.Combine(app, "link")}\" \"{elsewhere}\"") { CreateNoWindow = true, UseShellExecute = false })!)
            link.WaitForExit();

        Assert.Equal("link", Assert.Single(AppFiles.Foreign(app)));
        RunScript(UpdateSwap.Script(ExitedProcess(), app, "Asterly.exe", "", "0.2.0", local), local);

        Assert.Contains("(link)", UpdateSwap.TakeResult(local));
        Assert.True(File.Exists(Path.Combine(elsewhere, "mine.txt")));
        Directory.Delete(Path.Combine(app, "link"));   // the link only
    }

    [Fact]
    public async Task A_staging_folder_with_a_foreign_file_stops_the_download_and_is_kept()
    {
        using var work = new TempFolder();
        using var server = new FakeReleaseServer();
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", server.BaseUri.AbsoluteUri)))!;
        var staging = Path.Combine(work.Path, "Asterly.update");
        Directory.CreateDirectory(staging);
        File.WriteAllText(Path.Combine(staging, "notes.txt"), "mine");

        var result = await new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri)
            .DownloadAsync(release, Path.Combine(work.Path, "download"), staging, "Asterly.exe");

        Assert.Contains("notes.txt", result.Problem);
        Assert.Empty(server.Requests);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(staging, "notes.txt")));
    }

    [Theory]
    [InlineData("Asterly.exe", "holds no asterly-files.txt")]
    [InlineData("Asterly.exe|asterly-files.txt=Asterly.exe;gone.dll", "gone.dll is missing")]
    [InlineData("Asterly.exe|extra.dll|asterly-files.txt=Asterly.exe", "not on its list (extra.dll)")]
    [InlineData("Asterly.exe|../outside.txt|asterly-files.txt=Asterly.exe", "outside its folder")]
    public async Task A_zip_that_does_not_match_its_list_is_not_staged(string files, string why)
    {
        using var work = new TempFolder();
        using var server = new FakeReleaseServer();
        var zip = BuildZip(files.Split('|').Select(f => f.Split('=')).Select(f => (f[0], f.Length > 1 ? f[1].Replace(';', '\n') : "x")).ToArray());
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip", zip);
        server.Answer("/dl/Asterly-0.2.0-win-x64.zip.sha256", 200, Sha(zip), "text/plain");
        var release = ReleaseFeed.Read(JsonNode.Parse(Release("v0.2.0", server.BaseUri.AbsoluteUri)))!;
        var staging = Path.Combine(work.Path, "Asterly.update");

        var result = await new UpdateClient(new HttpClient(), "0.1.0", server.BaseUri)
            .DownloadAsync(release, Path.Combine(work.Path, "download"), staging, "Asterly.exe");

        Assert.Contains(why, result.Problem);
        Assert.False(Directory.Exists(staging));
        Assert.False(File.Exists(Path.Combine(work.Path, "outside.txt")));
    }

    /// <summary>The list tools/publish.ps1 writes: what is in the folder now.</summary>
    private static void WriteList(string folder) => File.WriteAllLines(Path.Combine(folder, AppFiles.ListName),
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')));

    private static (string App, string Local) Builds(string root)
    {
        var app = Path.Combine(root, "Asterly 0.1.0");
        var staging = UpdateSwap.StagingFolder(app);
        var local = Path.Combine(root, "local");
        foreach (var folder in new[] { app, staging, local })
            Directory.CreateDirectory(folder);
        var exe = Path.Combine(Environment.SystemDirectory, "hostname.exe");
        File.Copy(exe, Path.Combine(app, "Asterly.exe"));
        File.Copy(exe, Path.Combine(staging, "Asterly.exe"));
        File.WriteAllText(Path.Combine(app, "old.txt"), "");
        File.WriteAllText(Path.Combine(staging, "new.txt"), "");
        WriteList(app);
        WriteList(staging);
        return (app, local);
    }

    private static int ExitedProcess()
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c exit 0")
            { CreateNoWindow = true, UseShellExecute = false })!;
        process.WaitForExit();
        return process.Id;
    }

    private static void RunScript(string script, string folder)
    {
        var path = Path.Combine(folder, "asterly-update.ps1");
        File.WriteAllText(path, script);
        using var process = Process.Start(new ProcessStartInfo("powershell.exe",
            $"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"{path}\"")
            { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = folder, RedirectStandardError = true, RedirectStandardOutput = true })!;
        var errors = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEndAsync();
        Assert.True(process.WaitForExit(120_000), "the update script did not finish");
        Assert.True(errors.Result.Length == 0, errors.Result + output.Result);
    }

    private static string Release(string tag, string baseUrl, bool draft = false, bool prerelease = false, string body = "- Faster Pick list")
    {
        var version = tag.TrimStart('v');
        var zip = $"Asterly-{version}-win-x64.zip";
        return new JsonObject
        {
            ["tag_name"] = tag,
            ["draft"] = draft,
            ["prerelease"] = prerelease,
            ["published_at"] = "2026-11-20T18:00:00Z",
            ["html_url"] = $"https://github.com/xlazam01/Asterly/releases/tag/{tag}",
            ["body"] = body,
            ["assets"] = new JsonArray(
                new JsonObject { ["name"] = zip, ["browser_download_url"] = new Uri(new Uri(baseUrl), "dl/" + zip).AbsoluteUri },
                new JsonObject { ["name"] = zip + ".sha256", ["browser_download_url"] = new Uri(new Uri(baseUrl), "dl/" + zip + ".sha256").AbsoluteUri }),
        }.ToJsonString();
    }

    private static byte[] BuildZip(params (string Name, string Text)[] entries)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }

        return memory.ToArray();
    }

    private static string Sha(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>Progress that is reported at once, on the caller's thread, so the list is complete when the download returns.</summary>
    private sealed class SyncProgress(List<double> values) : IProgress<double>
    {
        public void Report(double value)
        {
            lock (values)
                values.Add(value);
        }
    }

    private sealed class TempFolder : IDisposable
    {
        public TempFolder()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "asterly-update-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try { Directory.Delete(Path, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
