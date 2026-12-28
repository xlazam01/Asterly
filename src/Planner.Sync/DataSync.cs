using LibGit2Sharp;
using LibGit2Sharp.Handlers;

namespace Planner.Sync;

/// <summary>Who a commit is written as: the signed-in account's name and its no-reply address (SYNC-004).</summary>
public sealed record SyncAuthor(string Name, string Email);

public enum SyncState
{
    /// <summary>This folder and the remote hold the same.</summary>
    Synced,

    /// <summary>The remote could not be reached or would not take the push. Local commits wait for the next try.</summary>
    Waiting,

    /// <summary>The same file was changed here and elsewhere. Nothing was merged; the user picks.</summary>
    Conflict,

    /// <summary>The repo is in a state Asterly does not understand. Nothing was changed.</summary>
    Stopped,
}

public enum SyncPick { Mine, Theirs }

/// <summary>One side of a conflict: when it was saved, the commit message (which names the machine), and whether it deleted the file.</summary>
public sealed record SyncVersion(DateTimeOffset When, string Message, bool Deleted);

public sealed record SyncConflict(string Path, SyncVersion Mine, SyncVersion Theirs);

/// <summary>
/// A first connect where the folder and the repo both have files and share no history (SYNC-020): how many synced files are here and
/// how many in the repo. The files that differ are the result's conflicts; files on one side only are kept from both.
/// </summary>
public sealed record SyncFirst(int Here, int There);

/// <param name="Received">Files that changed in this folder because of the sync, with forward slashes.</param>
/// <param name="LeftOut">Files in the synced folders that are never committed: too large, or an image file (SYNC-003).</param>
public sealed record SyncResult(
    SyncState State,
    string? Message,
    IReadOnlyList<string> Received,
    IReadOnlyList<SyncConflict> Conflicts,
    IReadOnlyList<string> LeftOut,
    SyncFirst? First = null);

/// <summary>
/// The git part of data sync (docs/data-sync.md): the data folder is a git repo with one remote. It knows nothing about GitHub
/// (SYNC-024); the remote is any address git can reach, and the token, when there is one, is asked for at each call and never stored.
/// Calls block, so the app runs them off the UI thread. One call runs at a time.
/// </summary>
public sealed class DataSync
{
    /// <summary>A file larger than this is never committed (SYNC-003).</summary>
    public const int LargestFile = 1024 * 1024;

    private const string RemoteName = "origin";
    private const string IgnoreFile = ".gitignore";
    private const string AttributesFile = ".gitattributes";

    private static readonly string[] ImageExtensions = { ".fits", ".fit", ".fts", ".xisf" };

    // Everything is ignored, then the synced set is admitted, so a new folder stays out until it is added here (SYNC-002).
    private const string IgnoreText =
        "# Written by Asterly (docs/data-sync.md). Only what is admitted below is synced.\n" +
        "/*\n" +
        "!/.gitignore\n" +
        "!/.gitattributes\n" +
        "!/favourites.json\n" +
        "!/thresholds.json\n" +
        "!/sites/\n" +
        "!/rigs/\n" +
        "!/equipment/\n" +
        "!/horizons/\n" +
        "!/projects/\n" +
        "!/checklists/\n" +
        "!/overrides/\n" +
        "!/nina/\n" +
        "/nina/*\n" +
        "!/nina/template.json\n" +
        "!/nina/template.asterly.json\n" +
        "!/nina/template.jasno.json\n" +   // its name before the rename (docs/adr/0014)
        "!/nina/templates.json\n" +
        "!/nina/templates/\n" +
        "*.tmp\n";

    // Text is stored with LF, so the same file written on Windows and on macOS is the same file (SYNC-005).
    private const string AttributesText =
        "# Written by Asterly (docs/data-sync.md).\n" +
        "* text=auto eol=lf\n";

    private readonly object _gate = new();
    private readonly string _folder;
    private readonly string _machine;
    private readonly Func<string?>? _token;

    /// <summary>For tests: runs just before each push, to let another machine push first.</summary>
    internal Action? BeforePush { get; set; }

    /// <param name="machine">This computer's name, written into commit messages.</param>
    /// <param name="token">Gives the access token for the remote, or null when the remote needs none.</param>
    public DataSync(string folder, string machine, Func<string?>? token = null)
    {
        _folder = Path.GetFullPath(folder);
        _machine = machine;
        _token = token;
    }

    /// <summary>True when the folder is a repo with a remote. Until then nothing here is called (SYNC-001).</summary>
    public static bool IsSetUp(string folder)
    {
        if (!Directory.Exists(Path.Combine(folder, ".git")))
            return false;
        using var repo = new Repository(folder);
        return repo.Network.Remotes[RemoteName] is not null;
    }

    /// <summary>The address of the folder's remote, or null when the folder is not set up.</summary>
    public static string? RemoteOf(string folder)
    {
        if (!Directory.Exists(Path.Combine(folder, ".git")))
            return null;
        using var repo = new Repository(folder);
        return repo.Network.Remotes[RemoteName]?.Url;
    }

    /// <summary>
    /// Makes the folder a repo with this remote and reads the remote's default branch, so it reaches the remote and throws when it
    /// cannot. No file of the user is touched and nothing is committed or pushed. The address must not carry a token.
    /// </summary>
    public void Connect(string remoteUrl)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(_folder);
            if (!Directory.Exists(Path.Combine(_folder, ".git")))
                Repository.Init(_folder);

            remoteUrl = Address(remoteUrl);
            using var repo = new Repository(_folder);
            if (repo.Network.Remotes[RemoteName] is null)
                repo.Network.Remotes.Add(RemoteName, remoteUrl);
            else
                repo.Network.Remotes.Update(RemoteName, r => r.Url = remoteUrl);

            var remote = repo.Network.Remotes[RemoteName];
            var credentials = Credentials();
            var listed = credentials is null ? repo.Network.ListReferences(remote) : repo.Network.ListReferences(remote, credentials);
            if (repo.Info.IsHeadUnborn)
                repo.Refs.Add("HEAD", "refs/heads/" + DefaultBranch(listed.ToList()), allowOverwrite: true);

            WriteRepoFiles();
        }
    }

    /// <summary>
    /// A folder path as a file:// URL; any other address as it is. Git reads "C:\..." as the ssh host "C" once the folder is not
    /// there (an unplugged drive), and the sync then waits on ssh instead of failing.
    /// </summary>
    internal static string Address(string remoteUrl) =>
        Path.IsPathFullyQualified(remoteUrl) ? new Uri(Path.GetFullPath(remoteUrl)).AbsoluteUri : remoteUrl;

    /// <summary>
    /// Commits what a Save changed, as "<paramref name="what"/> on &lt;machine&gt;". False when nothing changed (SYNC-005). With
    /// <paramref name="paths"/> (relative, forward slashes) only those files are committed, so a change made outside Asterly keeps its
    /// own commit at the next sync.
    /// </summary>
    public bool Save(string what, SyncAuthor author, IReadOnlyCollection<string>? paths = null)
    {
        lock (_gate)
        {
            using var repo = new Repository(_folder);
            return Commit(repo, $"{what} on {_machine}", author, out _, paths);
        }
    }

    /// <summary>Those of the given files (relative, forward slashes) that really differ from the last commit.</summary>
    public IReadOnlyList<string> ChangedAmong(IReadOnlyCollection<string> paths)
    {
        lock (_gate)
        {
            using var repo = new Repository(_folder);
            return Changes(repo).Where(paths.Contains).ToList();
        }
    }

    /// <summary>
    /// The newest commit in this folder's history that changed a file (relative, forward slashes): its date and the message that names
    /// the machine, as a conflict shows it (SYNC-025). Null when the folder has no commit yet.
    /// </summary>
    public SyncVersion? LastChange(string path)
    {
        lock (_gate)
        {
            using var repo = new Repository(_folder);
            if (repo.Head.Tip is not { } tip)
                return null;

            var last = LastChanged(tip, path);
            return last is null ? null : new SyncVersion(last.Author.When, last.MessageShort, Deleted: tip[path] is null);
        }
    }

    /// <summary>The synced files of the last commit in this folder (relative, forward slashes), without the two files Asterly writes itself.</summary>
    public IReadOnlyList<string> CommittedFiles()
    {
        lock (_gate)
        {
            using var repo = new Repository(_folder);
            if (repo.Head.Tip is not { } tip)
                return Array.Empty<string>();
            return Files(tip.Tree).ToList();
        }
    }

    /// <summary>The folder's path of a file as git names it (relative, forward slashes), or null for a file outside the folder.</summary>
    public string? RelativePath(string file)
    {
        var relative = Path.GetRelativePath(_folder, Path.GetFullPath(file));
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? null : relative.Replace('\\', '/');
    }

    /// <summary>
    /// Commits changes made outside Asterly, takes what other machines pushed, and pushes. With a conflict nothing is merged until
    /// <paramref name="picks"/> names a side for every conflicting file.
    /// </summary>
    public SyncResult Sync(SyncAuthor author, IReadOnlyDictionary<string, SyncPick>? picks = null)
    {
        lock (_gate)
        {
            using var repo = new Repository(_folder);
            var leftOut = new List<string>();
            var received = new List<string>();
            SyncResult Result(SyncState state, string? message = null, IReadOnlyList<SyncConflict>? conflicts = null, SyncFirst? first = null) =>
                new(state, message, received, conflicts ?? Array.Empty<SyncConflict>(), leftOut, first);

            // SYNC-012: stop, and repair nothing.
            if (repo.Network.Remotes[RemoteName] is null)
                return Result(SyncState.Stopped, "The data folder has no remote.");
            if (repo.Info.IsHeadDetached)
                return Result(SyncState.Stopped, "The data folder is not on a branch.");
            if (repo.Info.CurrentOperation != CurrentOperation.None)
                return Result(SyncState.Stopped, $"The data folder has an unfinished git operation ({repo.Info.CurrentOperation}).");

            Commit(repo, $"edited outside Asterly on {_machine}", author, out leftOut);
            var branch = repo.Head.FriendlyName;

            // A second round only after a rejected push: another machine pushed in between (SYNC-011).
            for (var round = 0; round < 2; round++)
            {
                try
                {
                    Commands.Fetch(repo, RemoteName, Array.Empty<string>(), new FetchOptions { CredentialsProvider = Credentials(), Prune = true }, null);
                }
                catch (LibGit2SharpException e)
                {
                    return Result(SyncState.Waiting, e.Message);
                }

                var theirs = repo.Branches[$"{RemoteName}/{branch}"]?.Tip;
                if (theirs is not null)
                {
                    try
                    {
                        var taken = Take(repo, theirs, author, picks, received);
                        if (taken is not null)
                            return Result(taken.State, taken.Message, taken.Conflicts, taken.First);
                    }
                    catch (CheckoutConflictException)
                    {
                        received.Clear();
                        return Result(SyncState.Waiting, "A file changed in the data folder during the sync.");
                    }
                }

                var mine = repo.Head.Tip;
                if (mine is null || mine.Sha == theirs?.Sha)
                    return Result(SyncState.Synced);

                BeforePush?.Invoke();
                if (Push(repo, branch, out var refused))
                    return Result(SyncState.Synced);
                if (round == 1)
                    return Result(SyncState.Waiting, refused);
            }

            return Result(SyncState.Waiting);
        }
    }

    /// <summary>Brings the remote's commits into this folder. Null when that is done (or was not needed); otherwise why it was not.</summary>
    private Held? Take(
        Repository repo, Commit theirs, SyncAuthor author, IReadOnlyDictionary<string, SyncPick>? picks, List<string> received)
    {
        var none = Array.Empty<SyncConflict>();
        var mine = repo.Head.Tip;

        if (mine is null)
        {
            if (Changes(repo).Any(path => path is not IgnoreFile and not AttributesFile))
                return new Held(SyncState.Stopped, "This folder has files that are not committed yet, and the repo has files too.", none, null);

            repo.Refs.Add(repo.Refs.Head.TargetIdentifier, theirs.Id);
            repo.Reset(ResetMode.Hard, theirs);
            received.AddRange(repo.Index.Select(e => e.Path));
            return null;
        }

        if (mine.Sha == theirs.Sha)
            return null;
        // No shared commit: a first connect of a folder with files to a repo with files (SYNC-020). It is joined like two machines
        // that started from nothing: files on one side only are kept from both, and a file that differs waits for a pick.
        var common = repo.ObjectDatabase.FindMergeBase(mine, theirs);
        var first = common is null ? new SyncFirst(Files(mine.Tree).Count(), Files(theirs.Tree).Count()) : null;
        if (common?.Sha == theirs.Sha)
            return null;

        var theirChanges = Diff(repo, common, theirs);
        if (common?.Sha == mine.Sha)
        {
            MoveTo(repo, theirs);
            received.AddRange(theirChanges.Keys);
            return null;
        }

        // Both sides have commits. A file changed on both sides is never merged inside (SYNC-010): the user picks one whole file.
        var myChanges = Diff(repo, common, mine);
        // The two files Asterly writes itself are never asked about: this machine's are kept.
        var conflicts = theirChanges.Keys
            .Where(path => path is not IgnoreFile and not AttributesFile && myChanges.TryGetValue(path, out var my) && my.Oid != theirChanges[path].Oid)
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
        if (conflicts.Any(path => picks is null || !picks.ContainsKey(path)))
        {
            return new Held(
                SyncState.Conflict,
                first is null ? "The same file was changed on two machines." : "This folder and the repo both have files, and some differ.",
                conflicts.Select(path => new SyncConflict(path, Version(repo, common, mine, path), Version(repo, common, theirs, path))).ToList(),
                first);
        }

        var tree = TreeDefinition.From(mine.Tree);
        foreach (var (path, change) in theirChanges)
        {
            if (myChanges.ContainsKey(path) && !(conflicts.Contains(path) && picks![path] == SyncPick.Theirs))
                continue;

            if (change.Exists)
                tree.Add(path, repo.Lookup<Blob>(change.Oid), change.Mode);
            else
                tree.Remove(path);
            received.Add(path);
        }

        var signature = new Signature(author.Name, author.Email, DateTimeOffset.Now);
        var merged = repo.ObjectDatabase.CreateCommit(
            signature, signature, $"synced on {_machine}", repo.ObjectDatabase.CreateTree(tree), new[] { mine, theirs }, prettifyMessage: true);
        MoveTo(repo, merged);
        return null;
    }

    private sealed record Held(SyncState State, string Message, IReadOnlyList<SyncConflict> Conflicts, SyncFirst? First);

    private static bool IsUserFile(TreeEntry entry) => entry.Path is not IgnoreFile and not AttributesFile;

    /// <summary>Every file under a tree, with forward slashes, without the two files Asterly writes itself.</summary>
    private static IEnumerable<string> Files(Tree tree) => tree.SelectMany(entry =>
        entry.TargetType == TreeEntryTargetType.Tree ? Files((Tree)entry.Target)
        : IsUserFile(entry) ? new[] { entry.Path.Replace('\\', '/') }
        : Array.Empty<string>());

    /// <summary>
    /// Brings the folder and the branch to this commit. A file that changed in the folder since the last commit is never
    /// overwritten: the checkout refuses, the sync waits, and the next one commits that change first.
    /// </summary>
    private static void MoveTo(Repository repo, Commit commit)
    {
        repo.Checkout(commit.Tree, null, new CheckoutOptions());
        repo.Refs.UpdateTarget(repo.Refs[repo.Head.CanonicalName], commit.Id);
    }

    private bool Push(Repository repo, string branch, out string? refused)
    {
        string? error = null;
        try
        {
            // No "+" in the refspec: never a forced push (SYNC-011).
            repo.Network.Push(
                repo.Network.Remotes[RemoteName],
                $"refs/heads/{branch}:refs/heads/{branch}",
                new PushOptions { CredentialsProvider = Credentials(), OnPushStatusError = e => error = e.Message });
        }
        catch (LibGit2SharpException e)
        {
            error = e.Message;
        }

        refused = error;
        return error is null;
    }

    /// <summary>Stages every change in the synced set and commits it. False when there was nothing to commit.</summary>
    private bool Commit(Repository repo, string message, SyncAuthor author, out List<string> leftOut, IReadOnlyCollection<string>? only = null)
    {
        WriteRepoFiles();
        leftOut = new List<string>();
        var staged = new List<string>();

        foreach (var path in Changes(repo))
        {
            // The two files Asterly writes itself go with any commit.
            if (only is not null && path is not IgnoreFile and not AttributesFile && !only.Contains(path))
                continue;

            var file = new FileInfo(Path.Combine(_folder, path));
            if (file.Exists && (file.Length > LargestFile || ImageExtensions.Contains(file.Extension, StringComparer.OrdinalIgnoreCase)))
            {
                leftOut.Add(path);
                continue;
            }

            Commands.Stage(repo, path);
            staged.Add(path);
        }

        if (repo.Info.IsHeadUnborn)
        {
            // A folder with nothing of the user's yet gets no commit of its own, so it can still take the remote's history.
            if (staged.All(path => path is IgnoreFile or AttributesFile))
                return false;
        }
        else if (!repo.Diff.Compare<TreeChanges>(repo.Head.Tip.Tree, DiffTargets.Index).Any())
        {
            // Staging settles files that only looked changed, such as the same text with other line endings.
            return false;
        }

        var signature = new Signature(author.Name, author.Email, DateTimeOffset.Now);
        repo.Commit(message, signature, signature);
        return true;
    }

    /// <summary>Paths that differ from the last commit and are not ignored, with forward slashes.</summary>
    private static List<string> Changes(Repository repo) =>
        repo.RetrieveStatus(new StatusOptions { IncludeUntracked = true, RecurseUntrackedDirs = true, IncludeIgnored = false })
            .Where(entry => entry.State != FileStatus.Ignored && entry.State != FileStatus.Unaltered)
            .Select(entry => entry.FilePath)
            .ToList();

    /// <summary>What changed between two commits, file by file. Without a first commit, every file of the second counts as added.</summary>
    private static Dictionary<string, TreeEntryChanges> Diff(Repository repo, Commit? from, Commit to) =>
        repo.Diff.Compare<TreeChanges>(from?.Tree, to.Tree, new CompareOptions { Similarity = SimilarityOptions.None })
            .ToDictionary(change => change.Path, StringComparer.Ordinal);

    /// <summary>The newest commit between the shared one and <paramref name="tip"/> that changed the file.</summary>
    private static SyncVersion Version(Repository repo, Commit? common, Commit tip, string path)
    {
        var filter = new CommitFilter { IncludeReachableFrom = tip };
        if (common is not null)
            filter.ExcludeReachableFrom = common;
        var since = repo.Commits.QueryBy(filter).Select(c => c.Id).ToHashSet();
        var last = LastChanged(tip, path, since) ?? tip;
        return new SyncVersion(last.Author.When, last.MessageShort, Deleted: tip[path] is null);
    }

    /// <summary>
    /// The commit that gave <paramref name="tip"/> its version of the file (or its deletion), found by following that version back
    /// through the parents that have it: a merge that took the file from one side did not change it, the commit that did is down
    /// that side. Not by commit time: commits of one sync often share a second, and machines' clocks differ. Null when the file never
    /// existed, or when the change lies outside <paramref name="within"/>.
    /// </summary>
    private static Commit? LastChanged(Commit tip, string path, IReadOnlySet<ObjectId>? within = null)
    {
        for (var commit = tip; ;)
        {
            if (within is not null && !within.Contains(commit.Id))
                return null;
            var version = commit[path]?.Target.Id;
            var same = commit.Parents.FirstOrDefault(p => p[path]?.Target.Id == version);
            if (same is null)
                return commit.Parents.Any() || version is not null ? commit : null;
            commit = same;
        }
    }

    private static string DefaultBranch(IReadOnlyList<Reference> remote)
    {
        const string heads = "refs/heads/";
        var head = remote.FirstOrDefault(r => r.CanonicalName == "HEAD");
        var target = head switch
        {
            SymbolicReference symbolic => symbolic.TargetIdentifier,
            DirectReference direct => remote.FirstOrDefault(r =>
                r.CanonicalName.StartsWith(heads, StringComparison.Ordinal) && r.TargetIdentifier == direct.TargetIdentifier)?.CanonicalName,
            _ => null,
        };
        // An empty remote names no branch.
        return target is not null && target.StartsWith(heads, StringComparison.Ordinal) ? target[heads.Length..] : "main";
    }

    private CredentialsHandler? Credentials()
    {
        if (_token is null)
            return null;
        return (_, _, _) => new UsernamePasswordCredentials { Username = "x-access-token", Password = $"{_token()}" };
    }

    private void WriteRepoFiles()
    {
        WriteIfDifferent(Path.Combine(_folder, IgnoreFile), IgnoreText);
        WriteIfDifferent(Path.Combine(_folder, AttributesFile), AttributesText);
    }

    private static void WriteIfDifferent(string path, string text)
    {
        if (!File.Exists(path) || File.ReadAllText(path) != text)
            File.WriteAllText(path, text);
    }
}
