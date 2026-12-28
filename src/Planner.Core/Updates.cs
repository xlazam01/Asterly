using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Planner.Core;

/// <summary>
/// A release version as Asterly's tags carry it (#447): <c>v</c> and semver, <c>major.minor.patch</c> with an optional pre-release part
/// (<c>0.2.0-beta.1</c>). Build metadata after <c>+</c> is ignored. Ordered by semver precedence: a pre-release comes before its release.
/// </summary>
public sealed record ReleaseVersion(int Major, int Minor, int Patch, string? PreRelease = null) : IComparable<ReleaseVersion>
{
    public bool IsPreRelease => PreRelease is not null;

    /// <summary>The version in a tag or a version text; null when it is not semver.</summary>
    public static ReleaseVersion? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V'))
            value = value[1..];
        var plus = value.IndexOf('+');
        if (plus >= 0)
            value = value[..plus];
        string? pre = null;
        var dash = value.IndexOf('-');
        if (dash >= 0)
        {
            pre = value[(dash + 1)..];
            value = value[..dash];
            if (pre.Length == 0 || pre.Split('.').Any(p => p.Length == 0 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')))
                return null;
        }

        var parts = value.Split('.');
        if (parts.Length != 3)
            return null;
        var numbers = new int[3];
        for (var i = 0; i < 3; i++)
            if (parts[i].Length == 0 || !parts[i].All(char.IsAsciiDigit) || !int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out numbers[i]))
                return null;
        return new ReleaseVersion(numbers[0], numbers[1], numbers[2], pre);
    }

    public int CompareTo(ReleaseVersion? other)
    {
        if (other is null)
            return 1;
        var core = (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));
        if (core != 0)
            return core;
        if (PreRelease is null || other.PreRelease is null)
            return PreRelease is null ? (other.PreRelease is null ? 0 : 1) : -1;
        var mine = PreRelease.Split('.');
        var theirs = other.PreRelease.Split('.');
        for (var i = 0; i < Math.Min(mine.Length, theirs.Length); i++)
        {
            var aNumber = mine[i].All(char.IsAsciiDigit);
            var bNumber = theirs[i].All(char.IsAsciiDigit);
            var order = aNumber && bNumber
                ? decimal.Parse(mine[i], CultureInfo.InvariantCulture).CompareTo(decimal.Parse(theirs[i], CultureInfo.InvariantCulture))
                : aNumber ? -1 : bNumber ? 1 : string.CompareOrdinal(mine[i], theirs[i]);
            if (order != 0)
                return Math.Sign(order);
        }

        return mine.Length.CompareTo(theirs.Length);
    }

    public static bool operator >(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) > 0;

    public static bool operator <(ReleaseVersion a, ReleaseVersion b) => a.CompareTo(b) < 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (PreRelease is null ? "" : "-" + PreRelease);
}

/// <summary>One release of Asterly on GitHub: its version, date, notes, page and the two assets the updater needs.</summary>
public sealed record ReleaseInfo(
    ReleaseVersion Version, string Tag, DateTimeOffset? PublishedAt, string Notes, Uri? Page, Uri? Zip, string? ZipName, Uri? Checksum,
    bool PreRelease = false)
{
    /// <summary>Both assets are attached, so the release can be installed from Asterly; otherwise only its page can be opened.</summary>
    public bool CanInstall => Zip is not null && Checksum is not null;

    /// <summary>The release notes cut for the question over the page: the first lines, at most about 600 characters.</summary>
    public string ShortNotes
    {
        get
        {
            var lines = Notes.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).ToList();
            var text = string.Join("\n", lines.Take(8));
            if (text.Length > 600)
                return text[..600].TrimEnd() + "…";
            return lines.Count > 8 ? text + "\n…" : text;
        }
    }
}

/// <summary>
/// Reads GitHub's release JSON (#447, docs/adr/0013). The latest release is <c>GET /repos/xlazam01/Asterly/releases/latest</c>, which
/// leaves out drafts and pre-releases; with pre-releases asked for, the list <c>/releases</c> is read and its newest version taken.
/// </summary>
public static class ReleaseFeed
{
    public const string Owner = "xlazam01", Repo = "Asterly";

    public static readonly Uri GitHubApi = new("https://api.github.com/");

    /// <summary>The page with every release, for a build that cannot install one itself.</summary>
    public static readonly Uri ReleasesPage = new($"https://github.com/{Owner}/{Repo}/releases");

    public static Uri LatestUrl(Uri apiBase) => new(apiBase, $"repos/{Owner}/{Repo}/releases/latest");

    public static Uri ListUrl(Uri apiBase) => new(apiBase, $"repos/{Owner}/{Repo}/releases?per_page=20");

    /// <summary>One release object; null for a draft or a tag that is not a version.</summary>
    public static ReleaseInfo? Read(JsonNode? release)
    {
        if (release is not JsonObject obj || Bool(obj, "draft"))
            return null;
        var tag = Text(obj, "tag_name");
        if (ReleaseVersion.Parse(tag) is not { } version)
            return null;
        Uri? zip = null, checksum = null;
        string? zipName = null;
        if (obj["assets"] is JsonArray assets)
        {
            foreach (var asset in assets.OfType<JsonObject>())
            {
                var name = Text(asset, "name") ?? "";
                var url = Link(asset, "browser_download_url");
                if (name.EndsWith("-win-x64.zip", StringComparison.OrdinalIgnoreCase) && zip is null)
                    (zip, zipName) = (url, name);
            }

            if (zipName is not null)
                checksum = assets.OfType<JsonObject>()
                    .Where(a => string.Equals(Text(a, "name"), zipName + ".sha256", StringComparison.OrdinalIgnoreCase))
                    .Select(a => Link(a, "browser_download_url")).FirstOrDefault(u => u is not null);
        }

        DateTimeOffset? published = DateTimeOffset.TryParse(Text(obj, "published_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when)
            ? when : null;
        // A release marked pre-release on GitHub counts as one even when its tag has no pre-release part.
        return new ReleaseInfo(version, tag!, published, Text(obj, "body") ?? "", Link(obj, "html_url"), zip, zipName, checksum,
            Bool(obj, "prerelease") || version.IsPreRelease);
    }

    /// <summary>The newest release in an answer: a single object (the latest endpoint) or a list; pre-releases only when asked for.</summary>
    public static ReleaseInfo? Newest(JsonNode? answer, bool includePreReleases)
    {
        var releases = answer is JsonArray list ? list.Select(Read) : new[] { Read(answer) };
        return releases.OfType<ReleaseInfo>().Where(r => includePreReleases || !r.PreRelease)
            .OrderByDescending(r => r.Version).FirstOrDefault();
    }

    /// <summary>
    /// The SHA-256 in a <c>.sha256</c> file: the first word, 64 hex digits, as <c>sha256sum</c> and <c>tools/publish.ps1</c> write it
    /// (<c>&lt;hex&gt;  &lt;file name&gt;</c>); lower case; null when the file holds none.
    /// </summary>
    public static string? ChecksumIn(string text)
    {
        var word = text.Trim().Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.TrimStart('*');
        return word is { Length: 64 } && word.All(char.IsAsciiHexDigit) ? word.ToLowerInvariant() : null;
    }

    private static string? Text(JsonObject obj, string name) =>
        obj[name] is JsonValue v && v.TryGetValue<string>(out var text) && text.Length > 0 ? text : null;

    private static bool Bool(JsonObject obj, string name) => obj[name] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static Uri? Link(JsonObject obj, string name) =>
        Uri.TryCreate(Text(obj, name), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.IsLoopback) ? uri : null;
}

/// <summary>#447: when the question over the page is asked. Later asks again at the next start; Skip stays quiet until a newer version.</summary>
public static class UpdateChoice
{
    public static bool Offer(ReleaseInfo latest, ReleaseVersion running, string? skippedVersion) =>
        latest.Version > running && (ReleaseVersion.Parse(skippedVersion) is not { } skipped || latest.Version > skipped);
}

/// <summary>What a check found: a newer release to offer, none, or why it could not tell.</summary>
public enum UpdateCheckOutcome { Newer, UpToDate, Offline, NotAnswered, Limited, Unreadable }

public sealed record UpdateCheckResult(UpdateCheckOutcome Outcome, ReleaseInfo? Latest, string Message);

/// <summary>A download that was verified and unpacked (Folder set), or why it stopped (Problem set; nothing is left behind).</summary>
public sealed record UpdateDownloadResult(string? Folder, string? Problem);

/// <summary>
/// The update check and the download (#447). One GET per check with the User-Agent <c>Asterly/&lt;version&gt;</c> and nothing else that
/// identifies the user (no id, no cookie, no token): not telemetry (docs/adr/0013). The rules of when to ask are the caller's.
/// </summary>
public sealed class UpdateClient
{
    private readonly HttpClient _http;
    private readonly Uri _apiBase;
    private readonly string _userAgent;

    public UpdateClient(HttpClient http, string runningVersion, Uri? apiBase = null)
    {
        _http = http;
        _apiBase = apiBase ?? ReleaseFeed.GitHubApi;
        _userAgent = UserAgentFor(runningVersion);
    }

    public static string UserAgentFor(string version) => $"Asterly/{version}";

    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// A test address for the release API (an end-to-end check against a local fake server), from <c>ASTERLY_UPDATE_API</c>. Only a
    /// loopback address is taken, so the variable can never point the updater at another host.
    /// </summary>
    public static Uri? TestApi(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Scheme == Uri.UriSchemeHttp
            ? new Uri(uri.AbsoluteUri.EndsWith('/') ? uri.AbsoluteUri : uri.AbsoluteUri + "/") : null;

    /// <summary>Asks for the newest release and compares it with the running version.</summary>
    public async Task<UpdateCheckResult> CheckAsync(ReleaseVersion running, bool includePreReleases, CancellationToken cancellationToken = default)
    {
        HttpResponseMessage response;
        // The check is short: 20 s at most, whatever the client's own timeout (the download that may follow takes longer).
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(CheckTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, includePreReleases ? ReleaseFeed.ListUrl(_apiBase) : ReleaseFeed.LatestUrl(_apiBase));
            Identify(request);
            request.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
            request.Headers.TryAddWithoutValidation("X-GitHub-Api-Version", "2022-11-28");
            response = await _http.SendAsync(request, limit.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return new UpdateCheckResult(UpdateCheckOutcome.NotAnswered, null, "GitHub did not answer.");
        }

        using (response)
        {
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
                return new UpdateCheckResult(UpdateCheckOutcome.Limited, null, "GitHub's request limit for this network is reached; Asterly asks again at the next start.");
            if (response.StatusCode == HttpStatusCode.NotFound)
                return new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, "No release is published yet.");
            if (!response.IsSuccessStatusCode)
                return new UpdateCheckResult(UpdateCheckOutcome.NotAnswered, null, $"GitHub answered {(int)response.StatusCode}.");
            ReleaseInfo? latest;
            try
            {
                latest = ReleaseFeed.Newest(JsonNode.Parse(await response.Content.ReadAsStringAsync(limit.Token).ConfigureAwait(false)), includePreReleases);
            }
            catch (JsonException)
            {
                return new UpdateCheckResult(UpdateCheckOutcome.Unreadable, null, "GitHub's answer could not be read.");
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
            {
                return new UpdateCheckResult(UpdateCheckOutcome.NotAnswered, null, "GitHub did not answer.");
            }

            if (latest is null)
                return new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, "No release is published yet.");
            return latest.Version > running
                ? new UpdateCheckResult(UpdateCheckOutcome.Newer, latest, $"Asterly {latest.Version} is available.")
                : new UpdateCheckResult(UpdateCheckOutcome.UpToDate, latest, $"Asterly {running} is the latest version.");
        }
    }

    /// <summary>
    /// Downloads the release zip into <paramref name="workFolder"/> with progress (0 to 1), checks it against its <c>.sha256</c> asset,
    /// and unpacks it into <paramref name="stagingFolder"/>, which must hold <paramref name="exeName"/> and the list of its files
    /// (<see cref="AppFiles"/>) afterwards. A checksum that does not match, or anything else that fails, deletes what was downloaded and
    /// unpacked and says why. A staging folder with files that are not Asterly's is left alone and stops the update (#481).
    /// </summary>
    public async Task<UpdateDownloadResult> DownloadAsync(
        ReleaseInfo release, string workFolder, string stagingFolder, string exeName, IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (!release.CanInstall)
            return new UpdateDownloadResult(null, "This release has no Windows zip with a checksum; download it from its page.");
        var zipPath = Path.Combine(workFolder, release.ZipName ?? "Asterly-update.zip");
        // Until this is known to be Asterly's own leftover, or made here, nothing may delete it.
        var stagingIsOurs = false;
        try
        {
            if (UpdateSwap.LeftoverProblem(stagingFolder) is { } notOurs)
                return new UpdateDownloadResult(null, notOurs);
            stagingIsOurs = true;

            string? expected;
            using (var request = new HttpRequestMessage(HttpMethod.Get, release.Checksum))
            {
                Identify(request);
                using var answer = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
                if (!answer.IsSuccessStatusCode)
                    return new UpdateDownloadResult(null, $"The checksum file could not be downloaded ({(int)answer.StatusCode}); nothing was changed.");
                expected = ReleaseFeed.ChecksumIn(await answer.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            }

            if (expected is null)
                return new UpdateDownloadResult(null, "The checksum file holds no SHA-256; nothing was changed.");

            Directory.CreateDirectory(workFolder);
            string actual;
            using (var request = new HttpRequestMessage(HttpMethod.Get, release.Zip))
            {
                Identify(request);
                using var answer = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
                if (!answer.IsSuccessStatusCode)
                    return new UpdateDownloadResult(null, $"The release could not be downloaded ({(int)answer.StatusCode}); nothing was changed.");
                var total = answer.Content.Headers.ContentLength;
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var source = await answer.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false))
                await using (var target = File.Create(zipPath))
                {
                    var buffer = new byte[81920];
                    long done = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                    {
                        await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                        hash.AppendData(buffer, 0, read);
                        done += read;
                        if (total is > 0)
                            progress?.Report(Math.Min(1.0, (double)done / total.Value));
                    }
                }

                actual = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
            }

            if (actual != expected)
            {
                TryDelete(zipPath);
                return new UpdateDownloadResult(null,
                    $"The download does not match its checksum (expected {expected[..12]}…, got {actual[..12]}…). It was deleted; Asterly is unchanged.");
            }

            progress?.Report(1.0);
            if (Directory.Exists(stagingFolder))
                Directory.Delete(stagingFolder, recursive: true);
            AppFiles.Unpack(zipPath, stagingFolder, exeName);
            TryDelete(zipPath);
            var bad = File.Exists(Path.Combine(stagingFolder, exeName))
                ? AppFiles.BuildProblem(stagingFolder)
                : $"The release zip holds no {exeName}; nothing was changed.";
            if (bad is not null)
            {
                TryDeleteFolder(stagingFolder);
                return new UpdateDownloadResult(null, bad);
            }

            return new UpdateDownloadResult(stagingFolder, null);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException or InvalidDataException
                                       or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            TryDelete(zipPath);
            if (stagingIsOurs)
                TryDeleteFolder(stagingFolder);
            return new UpdateDownloadResult(null, $"The update stopped: {ex.Message} Asterly is unchanged.");
        }
        catch (OperationCanceledException)
        {
            TryDelete(zipPath);
            if (stagingIsOurs)
                TryDeleteFolder(stagingFolder);
            throw;
        }
    }

    private void Identify(HttpRequestMessage request) => request.Headers.TryAddWithoutValidation("User-Agent", _userAgent);

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static void TryDeleteFolder(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}

/// <summary>
/// The folder swap after Asterly exits (#447, docs/adr/0013): the new build is unpacked next to the app folder as <c>&lt;folder&gt;.update</c>
/// (same drive, so the swap is two renames), and a generated PowerShell script waits for Asterly to exit, renames the app folder to
/// <c>&lt;folder&gt;.previous</c> (one rollback), renames the new one into place and starts it. On any failure it puts the old folder back
/// and starts it. The data folder, the settings and the credential store are outside the app folder and are not touched. A folder that
/// holds anything that is not Asterly's (<see cref="AppFiles"/>) is neither swapped nor deleted (#481): it is checked before the
/// download, and once more by the script right before it acts.
/// </summary>
public static class UpdateSwap
{
    public const string ResultFileName = "update-result.txt", LogFileName = "update.log";

    public static string StagingFolder(string appFolder) => Trim(appFolder) + ".update";

    public static string PreviousFolder(string appFolder) => Trim(appFolder) + ".previous";

    /// <summary>
    /// Why this app folder cannot be swapped, or null. A kept folder or file (data, catalogue, template) inside the app folder would move
    /// with it into <c>.previous</c>, so the update stops and says so; so does any other file that is not Asterly's, here or in what an
    /// earlier update left beside it. A drive root has no parent to swap in. Reads the folders, so not on the window's thread.
    /// </summary>
    public static string? Problem(string appFolder, IEnumerable<(string What, string? Path)> kept)
    {
        var app = Trim(Path.GetFullPath(appFolder));
        if (Path.GetDirectoryName(app) is null)
            return "Asterly runs from a drive root, so its folder cannot be swapped. Unzip it into a folder of its own.";
        foreach (var (what, path) in kept)
        {
            if (string.IsNullOrWhiteSpace(path))
                continue;
            var full = Trim(Path.GetFullPath(path));
            if (!Directory.Exists(full) && !File.Exists(full))
                continue;   // nothing there to lose (a default catalogue folder that was never made)
            if (string.Equals(full, app, StringComparison.OrdinalIgnoreCase)
                || full.StartsWith(app + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                return $"The {what} is inside Asterly's folder ({app}), and the update replaces that folder. Move the {what} out of it in Settings first.";
        }

        try
        {
            const string again = "Download the new version from its page and unzip it into an empty folder.";
            if (!AppFiles.HasList(app))
                return $"Asterly's folder ({app}) has no list of Asterly's files ({AppFiles.ListName}), so an update cannot tell them from yours. {again}";
            if (AppFiles.Foreign(app) is { Count: > 0 } foreign)
                return $"Asterly's folder ({app}) also holds files that are not Asterly's ({AppFiles.Say(foreign)}), and the update replaces that folder. "
                    + $"Move them out of it, or leave this copy as it is: {char.ToLowerInvariant(again[0])}{again[1..]}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Asterly's folder could not be checked before the update: {ex.Message}";
        }

        return LeftoverProblem(PreviousFolder(app)) ?? LeftoverProblem(StagingFolder(app));
    }

    /// <summary>Why a folder an earlier update left (<c>.previous</c>, <c>.update</c>) must not be deleted, or null.</summary>
    public static string? LeftoverProblem(string folder)
    {
        try
        {
            if (File.Exists(folder))
                return $"The update needs the name {folder}, and a file has it. Move it away first.";
            return Directory.Exists(folder) && AppFiles.Foreign(folder) is { Count: > 0 } foreign
                ? $"The update would delete {folder}, which holds files that are not Asterly's ({AppFiles.Say(foreign)}). Move them, or the whole folder, somewhere else first."
                : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{folder} could not be checked before the update: {ex.Message}";
        }
    }

    /// <summary>The arguments as one Windows command line, quoted so the new Asterly gets the same ones.</summary>
    public static string CommandLine(IEnumerable<string> arguments) => string.Join(" ", arguments.Select(Quote));

    /// <summary>
    /// The swap script. It waits up to two minutes for process <paramref name="processId"/> (running <paramref name="exeName"/> from
    /// <paramref name="appFolder"/>) to exit, then swaps, writes <c>ok &lt;version&gt;</c> or <c>failed: …</c> to the result file, logs
    /// each step and starts Asterly from the app folder.
    /// </summary>
    public static string Script(int processId, string appFolder, string exeName, string arguments, string version, string localFolder)
    {
        var app = Trim(Path.GetFullPath(appFolder));
        string Literal(string text) => "'" + text.Replace("'", "''") + "'";
        var lines = new[]
        {
            "# Asterly update (#447): written by Asterly and run once as it exits. Swaps the app folder and starts the new version.",
            "$ErrorActionPreference = 'Stop'",
            $"$app = {Literal(app)}",
            $"$staging = {Literal(StagingFolder(app))}",
            $"$previous = {Literal(PreviousFolder(app))}",
            $"$exe = Join-Path $app {Literal(exeName)}",
            $"$arguments = {Literal(arguments)}",
            $"$version = {Literal(version)}",
            $"$result = {Literal(Path.Combine(localFolder, ResultFileName))}",
            $"$log = {Literal(Path.Combine(localFolder, LogFileName))}",
            $"$asterly = {processId.ToString(CultureInfo.InvariantCulture)}",
            "function Note($text) { try { Add-Content -LiteralPath $log -Value ((Get-Date).ToString('yyyy-MM-dd HH:mm:ss') + ' ' + $text) -Encoding UTF8 } catch { } }",
            "function Report($text) { Note $text; try { Set-Content -LiteralPath $result -Value $text -Encoding UTF8 } catch { } }",
            "function StartAsterly() { if ($arguments) { Start-Process -FilePath $exe -WorkingDirectory $app -ArgumentList $arguments } else { Start-Process -FilePath $exe -WorkingDirectory $app } }",
            "function Retry([scriptblock]$step) { for ($i = 0; $i -lt 60; $i++) { try { & $step; return $true } catch { $script:lastError = $_.Exception.Message; Start-Sleep -Milliseconds 500 } }; return $false }",
            // The first thing in a folder that is not Asterly's, or nothing: the same rule as AppFiles.Foreign.
            "function Foreign($folder) {",
            "  try {",
            "    $own = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)",
            $"    [void]$own.Add({Literal(AppFiles.ListName)})",
            $"    $list = Join-Path $folder {Literal(AppFiles.ListName)}",
            "    if (Test-Path -LiteralPath $list) { foreach ($line in [IO.File]::ReadAllLines($list)) { [void]$own.Add($line.Trim().Replace('\\', '/')) } }",
            "    $left = New-Object System.Collections.Stack; $left.Push('')",
            "    while ($left.Count -gt 0) {",
            "      $inside = $left.Pop()",
            "      foreach ($item in @(Get-ChildItem -LiteralPath (Join-Path $folder $inside) -Force)) {",
            "        $path = $inside + $item.Name",
            "        if ($item.PSIsContainer -and -not $item.LinkType) { $left.Push($path + '/') }",
            $"        elseif ($item.PSIsContainer -or (-not $own.Contains($path) -and {string.Join(", ", AppFiles.MadeByWindows.Select(Literal))} -notcontains $item.Name)) {{ return $path }}",
            "      }",
            "    }",
            "  } catch { return \"something that could not be read ($($_.Exception.Message))\" }",
            "}",
            "Note \"update to ${version}: waiting for Asterly (process $asterly) to exit\"",
            "for ($i = 0; $i -lt 240; $i++) { $p = Get-Process -Id $asterly -ErrorAction SilentlyContinue; if (-not $p -or $p.HasExited) { break }; Start-Sleep -Milliseconds 500 }",
            "$p = Get-Process -Id $asterly -ErrorAction SilentlyContinue",
            "if ($p -and -not $p.HasExited) { Report 'failed: Asterly did not exit within two minutes; nothing was changed.'; exit 1 }",
            "if (-not (Test-Path -LiteralPath (Join-Path $staging (Split-Path $exe -Leaf)))) { Report 'failed: the unpacked update is missing; nothing was changed.'; StartAsterly; exit 1 }",
            // Both are checked before either is touched.
            "foreach ($folder in $app, $previous) {",
            "  if (Test-Path -LiteralPath $folder) {",
            "    $foreign = Foreign $folder",
            "    if ($foreign) { Report \"failed: $folder holds files that are not Asterly's ($foreign); nothing was changed.\"; StartAsterly; exit 1 }",
            "  }",
            "}",
            "if (Test-Path -LiteralPath $previous) {",
            "  Note \"removing the older copy $previous\"",
            "  if (-not (Retry { Remove-Item -LiteralPath $previous -Recurse -Force })) { Report \"failed: the older copy $previous could not be removed ($lastError); nothing was changed.\"; StartAsterly; exit 1 }",
            "}",
            "Note \"renaming $app to $previous\"",
            "if (-not (Retry { Rename-Item -LiteralPath $app -NewName (Split-Path $previous -Leaf) })) { Report \"failed: $app could not be renamed ($lastError); nothing was changed.\"; StartAsterly; exit 1 }",
            "Note \"renaming $staging to $app\"",
            "if (-not (Retry { Rename-Item -LiteralPath $staging -NewName (Split-Path $app -Leaf) })) {",
            "  $moveError = $lastError",
            "  [void](Retry { Rename-Item -LiteralPath $previous -NewName (Split-Path $app -Leaf) })",
            "  Report \"failed: the new version could not be put in place ($moveError); the old one was put back.\"; StartAsterly; exit 1",
            "}",
            "Report \"ok $version\"",
            "StartAsterly",
        };
        return string.Join("\r\n", lines) + "\r\n";
    }

    /// <summary>What the last swap left in the local folder (<c>ok &lt;version&gt;</c> or <c>failed: …</c>), read once and deleted; null when none.</summary>
    public static string? TakeResult(string localFolder)
    {
        var path = Path.Combine(localFolder, ResultFileName);
        try
        {
            if (!File.Exists(path))
                return null;
            var text = File.ReadAllText(path, Encoding.UTF8).Trim().TrimStart('﻿');
            File.Delete(path);
            return text.Length > 0 ? text : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string Trim(string folder) => folder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    /// <summary>Quotes one argument by the rules CommandLineToArgvW reads back.</summary>
    private static string Quote(string argument)
    {
        if (argument.Length > 0 && argument.IndexOfAny(new[] { ' ', '\t', '"' }) < 0)
            return argument;
        var text = new StringBuilder("\"");
        var slashes = 0;
        foreach (var c in argument)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }

            text.Append('\\', c == '"' ? slashes * 2 + 1 : slashes);
            slashes = 0;
            text.Append(c);
        }

        text.Append('\\', slashes * 2).Append('"');
        return text.ToString();
    }
}
