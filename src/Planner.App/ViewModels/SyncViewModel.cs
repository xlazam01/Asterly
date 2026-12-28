using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;
using LibGit2Sharp;
using Planner.Core;
using Planner.Data;
using Planner.Engine;
using Planner.Sync;

namespace Planner.App.ViewModels;

/// <summary>What the sync mark says (SYNC-022). "Attention" is a conflict, a public repo, or a repo Asterly does not understand.</summary>
public enum SyncMark { Off, SignedOut, Synced, Waiting, Offline, Attention }

/// <summary>Which part of the Sync card shows.</summary>
public enum SyncStep { SignedOut, Code, PickRepo, Connected }

public sealed class SyncRepoRow(GitHubRepo repo, Func<GitHubRepo, Task> use)
{
    public string Name => repo.FullName;

    public AsyncRelayCommand UseCommand { get; } = new(() => use(repo));
}

/// <summary>
/// One file that was changed here and elsewhere (SYNC-010), or that differs at a first connect (SYNC-020): both versions with their
/// date and the commit that names the machine, and the user's choice of one whole file.
/// </summary>
public sealed class SyncPickRow : ViewModelBase
{
    private SyncPick? _pick;

    public SyncPickRow(SyncConflict conflict, Action changed)
    {
        Path = conflict.Path;
        What = SyncViewModel.Subject(conflict.Path);
        MineText = Text(conflict.Mine);
        TheirsText = Text(conflict.Theirs);
        _changed = changed;
    }

    private readonly Action _changed;

    public string Path { get; }

    /// <summary>"Rig Esprit100".</summary>
    public string What { get; }

    public string MineText { get; }

    public string TheirsText { get; }

    public SyncPick? Pick
    {
        get => _pick;
        set
        {
            if (!Set(ref _pick, value))
                return;
            Raise(nameof(TakeMine));
            Raise(nameof(TakeTheirs));
            _changed();
        }
    }

    public bool TakeMine { get => _pick == SyncPick.Mine; set { if (value) Pick = SyncPick.Mine; } }

    public bool TakeTheirs { get => _pick == SyncPick.Theirs; set { if (value) Pick = SyncPick.Theirs; } }

    /// <summary>"16 Nov 2026 14:05 · Rig main: edited on ASTROPC": a version as the pick lists show it.</summary>
    public static string Text(SyncVersion version) =>
        $"{version.When.ToLocalTime().ToString("d MMM yyyy HH:mm", CultureInfo.InvariantCulture)} · {(version.Deleted ? "removed · " : "")}{version.Message}";
}

/// <summary>
/// Data sync as the app sees it (docs/data-sync.md): the Sync card of Settings, the mark in the rail and the rhythm. It joins the
/// GitHub sign-in (<see cref="GitHubSignIn"/>) with the git part (<see cref="DataSync"/>). Until the user signs in it calls nothing
/// and shows no mark (SYNC-001). A failure here never stops a Save: the files are written before this class hears of them.
/// </summary>
public sealed partial class SyncViewModel : ViewModelBase, IDisposable
{
    /// <summary>How often the remote is asked while the app is open (SYNC-007).</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMinutes(5);

    private static readonly IReadOnlyDictionary<string, string> Kinds = new Dictionary<string, string>
    {
        ["sites"] = "Site", ["rigs"] = "Rig", ["horizons"] = "Horizon", ["projects"] = "Project",
        ["checklists"] = "Checklist", ["overrides"] = "Override", ["nina"] = "NINA template",
    };

    private readonly string _folder;
    private readonly GitHubSignIn _signIn;
    private readonly Func<SyncAccount?> _get;
    private readonly Action<SyncAccount?> _set;
    private readonly Func<DateTimeOffset> _clock;
    private readonly TimeSpan _saveDelay;
    private readonly DataSync _sync;
    private readonly HashSet<string> _pending = new(StringComparer.Ordinal);
    private IReadOnlyList<SyncPickRow> _picks = Array.Empty<SyncPickRow>();
    private IReadOnlyDictionary<string, SyncPick>? _chosen;
    private string? _firstText, _backupText;
    private string? _token;
    private SyncStep _step;
    private SyncMark _mark;
    private string? _message, _userCode, _leftOut;
    private IReadOnlyList<SyncRepoRow> _repos = Array.Empty<SyncRepoRow>();
    private CancellationTokenSource? _signingIn;
    private DateTimeOffset? _lastSync;
    private bool _syncing, _again, _busy;
    private int _saves;

    public SyncViewModel(
        string dataFolder, GitHubSignIn signIn, Func<SyncAccount?> get, Action<SyncAccount?> set, string machine,
        Func<DateTimeOffset> clock, TimeSpan? saveDelay = null)
    {
        _folder = Path.GetFullPath(dataFolder);
        _signIn = signIn;
        _get = get;
        _set = set;
        _clock = clock;
        _saveDelay = saveDelay ?? TimeSpan.FromSeconds(2);
        _sync = new DataSync(_folder, machine, () => _token);
        SignInCommand = new AsyncRelayCommand(SignInAsync);
        CancelSignInCommand = new ParameterCommand(_ => _signingIn?.Cancel());
        CopyCodeCommand = new AsyncRelayCommand(() => CopyText?.Invoke(UserCode ?? "") ?? Task.CompletedTask);
        OpenSignInPageCommand = new ParameterCommand(_ => OpenPage?.Invoke(DeviceSignIn.Page));
        OpenInstallPageCommand = new ParameterCommand(_ => OpenPage?.Invoke(GitHubApp.AsterlySync.InstallPage));
        LookAgainCommand = new AsyncRelayCommand(ListReposAsync);
        SyncNowCommand = new AsyncRelayCommand(() => SyncAsync());
        AllMineCommand = new ParameterCommand(_ => PickAll(SyncPick.Mine));
        AllTheirsCommand = new ParameterCommand(_ => PickAll(SyncPick.Theirs));
        ApplyPicksCommand = new AsyncRelayCommand(ApplyPicksAsync);
        SignOutCommand = new AsyncRelayCommand(SignOutAsync);

        var account = get();
        _step = account is null ? SyncStep.SignedOut : account.Repo is null ? SyncStep.PickRepo : SyncStep.Connected;
        _mark = account is not null ? SyncMark.Waiting : DataSync.IsSetUp(_folder) ? SyncMark.SignedOut : SyncMark.Off;
        DataWrites.Written += OnWritten;
    }

    /// <summary>Stops listening for Saves.</summary>
    public void Dispose() => DataWrites.Written -= OnWritten;

    /// <summary>Opens an address in the system browser. Only the sign-in page and the app's install page are ever passed.</summary>
    public Action<Uri>? OpenPage { get; set; }

    public Func<string, Task>? CopyText { get; set; }

    /// <summary>Runs an action on the UI thread; a Save can be reported from any thread.</summary>
    public Action<Action> Post { get; set; } = action => action();

    /// <summary>Waits; replaced in tests so nothing sleeps.</summary>
    public Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;

    /// <summary>Files changed in the data folder by a sync, so the pages can read them again (SYNC-007).</summary>
    public event Action<IReadOnlyList<string>>? Received;

    public AsyncRelayCommand SignInCommand { get; }

    public ParameterCommand CancelSignInCommand { get; }

    public AsyncRelayCommand CopyCodeCommand { get; }

    public ParameterCommand OpenSignInPageCommand { get; }

    public ParameterCommand OpenInstallPageCommand { get; }

    public AsyncRelayCommand LookAgainCommand { get; }

    public AsyncRelayCommand SyncNowCommand { get; }

    public AsyncRelayCommand SignOutCommand { get; }

    public ParameterCommand AllMineCommand { get; }

    public ParameterCommand AllTheirsCommand { get; }

    public AsyncRelayCommand ApplyPicksCommand { get; }

    /// <summary>Where the copy of this computer's files goes before a first connect joins them with a repo (SYNC-021); null for none.</summary>
    public string? BackupFolder { get; set; }

    /// <summary>The files that wait for a choice. Nothing in the folder changes until every one has it and Apply is pressed.</summary>
    public IReadOnlyList<SyncPickRow> Picks
    {
        get => _picks;
        private set
        {
            _picks = value;
            Raise(nameof(Picks));
            Raise(nameof(HasPicks));
            Raise(nameof(CanApplyPicks));
        }
    }

    public bool HasPicks => _picks.Count > 0;

    public bool CanApplyPicks => _picks.Count > 0 && _picks.All(p => p.Pick is not null);

    /// <summary>At a first connect: how many files are here, how many in the repo, how many differ (SYNC-020).</summary>
    public string? FirstText
    {
        get => _firstText;
        private set
        {
            if (Set(ref _firstText, value))
                Raise(nameof(IsFirstConnect));
        }
    }

    public bool IsFirstConnect => _firstText is not null;

    /// <summary>Where the copy of this computer's files was saved, shown with the first connect (SYNC-021).</summary>
    public string? BackupText
    {
        get => _backupText;
        private set
        {
            if (Set(ref _backupText, value))
                Raise(nameof(HasBackup));
        }
    }

    public bool HasBackup => _backupText is not null;

    private void PickAll(SyncPick pick)
    {
        foreach (var row in _picks)
            row.Pick = pick;
    }

    private async Task ApplyPicksAsync()
    {
        if (!CanApplyPicks)
            return;
        _chosen = _picks.ToDictionary(p => p.Path, p => p.Pick!.Value, StringComparer.Ordinal);
        await SyncAsync();
    }

    /// <summary>Shows the files that wait for a choice, keeping a choice already made for a file that is still on the list.</summary>
    private void Ask(SyncResult result)
    {
        var before = _picks.ToDictionary(p => p.Path, p => p.Pick, StringComparer.Ordinal);
        var rows = result.Conflicts.Select(c => new SyncPickRow(c, () => Raise(nameof(CanApplyPicks)))).ToList();
        foreach (var row in rows)
        {
            if (before.TryGetValue(row.Path, out var pick))
                row.Pick = pick;
        }

        Picks = rows;
        FirstText = result.First is { } first
            ? $"This computer has {Files(first.Here)} and the repo has {Files(first.There)}. {Files(rows.Count)} {(rows.Count == 1 ? "differs" : "differ")}. " +
              "Files that are on one side only are kept from both."
            : null;
        if (result.First is not null && _backupText is null)
            BackupText = Backup();
    }

    private static string Files(int count) => count == 1 ? "1 file" : $"{count} files";

    /// <summary>Zips this computer's synced files before a first connect changes any of them, and keeps the last 3 (SYNC-021).</summary>
    private string? Backup()
    {
        if (BackupFolder is not { } folder)
            return null;
        try
        {
            Directory.CreateDirectory(folder);
            var zip = Path.Combine(folder, $"asterly-data-{_clock().ToLocalTime():yyyy-MM-dd-HHmmss}.zip");
            using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
            {
                foreach (var file in _sync.CommittedFiles())
                    archive.CreateEntryFromFile(Path.Combine(_folder, file), file);
            }

            foreach (var old in Directory.GetFiles(folder, "asterly-data-*.zip").OrderByDescending(f => f, StringComparer.Ordinal).Skip(3))
                File.Delete(old);
            return $"A copy of this computer's files was saved first: {zip}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"A copy of this computer's files could not be saved ({ex.Message}).";
        }
    }

    public SyncStep Step
    {
        get => _step;
        private set
        {
            if (!Set(ref _step, value))
                return;
            Raise(nameof(IsSignedOut));
            Raise(nameof(IsCode));
            Raise(nameof(IsPickRepo));
            Raise(nameof(IsConnected));
            Raise(nameof(AccountText));
            Raise(nameof(RepoText));
        }
    }

    public bool IsSignedOut => _step == SyncStep.SignedOut;

    public bool IsCode => _step == SyncStep.Code;

    public bool IsPickRepo => _step == SyncStep.PickRepo;

    public bool IsConnected => _step == SyncStep.Connected;

    public SyncMark Mark
    {
        get => _mark;
        private set
        {
            if (!Set(ref _mark, value))
                return;
            Raise(nameof(ShowMark));
            Raise(nameof(MarkLevel));
            Raise(nameof(MarkWord));
        }
    }

    /// <summary>Hidden until sync is set up, so a user without sync sees nothing new (SYNC-022).</summary>
    public bool ShowMark => _mark != SyncMark.Off;

    /// <summary>The shape of the mark: disc, triangle, square, or an empty ring when signed out. Never hue alone.</summary>
    public SignalLevel? MarkLevel => _mark switch
    {
        SyncMark.Synced => SignalLevel.Green,
        SyncMark.Waiting or SyncMark.Offline => SignalLevel.Yellow,
        SyncMark.Attention => SignalLevel.Red,
        _ => null,
    };

    public string MarkWord => _mark switch
    {
        SyncMark.Synced => "Synced",
        SyncMark.Waiting => "Waiting to sync",
        SyncMark.Offline => "Offline",
        SyncMark.Attention => "Needs attention",
        SyncMark.SignedOut => "Signed out",
        _ => "Off",
    };

    /// <summary>What happened last, in words: why sync waits, what needs attention, or a note from the sign-in.</summary>
    public string? Message
    {
        get => _message;
        private set
        {
            if (Set(ref _message, value))
                Raise(nameof(HasMessage));
        }
    }

    public bool HasMessage => !string.IsNullOrEmpty(_message);

    /// <summary>What Message says when the data folder is not a git folder (#397); the raw git error stays in the bug report line.</summary>
    public const string NotSyncedFolder = "This data folder is not your synced copy; Sync is off for it.";

    private bool _notSynced;

    /// <summary>
    /// Sync now is off when it cannot work (#397): the data folder is not a git repository, so there is nothing to sync. The message says
    /// why, in plain words, where the raw git error stood.
    /// </summary>
    public bool CanSyncNow => !_notSynced;

    /// <summary>The git error for a folder that is not a repository, in plain words; any other message as it is.</summary>
    public static string? PlainWords(string? raw) => IsNotGitFolder(raw) ? NotSyncedFolder : raw;

    private static bool IsNotGitFolder(string? raw) => raw is not null && raw.Contains("valid Git repository", StringComparison.OrdinalIgnoreCase);

    private string? Plain(string? raw)
    {
        var notGit = IsNotGitFolder(raw);
        if (_notSynced != notGit)
        {
            _notSynced = notGit;
            Raise(nameof(CanSyncNow));
        }

        return PlainWords(raw);
    }

    /// <summary>Files that are never synced because they are too large or image files (SYNC-003).</summary>
    public string? LeftOut
    {
        get => _leftOut;
        private set
        {
            if (Set(ref _leftOut, value))
                Raise(nameof(HasLeftOut));
        }
    }

    public bool HasLeftOut => !string.IsNullOrEmpty(_leftOut);

    public string? UserCode { get => _userCode; private set => Set(ref _userCode, value); }

    public IReadOnlyList<SyncRepoRow> Repos
    {
        get => _repos;
        private set
        {
            _repos = value;
            Raise(nameof(Repos));
            Raise(nameof(HasRepos));
        }
    }

    public bool HasRepos => _repos.Count > 0;

    public bool IsBusy { get => _busy; private set => Set(ref _busy, value); }

    public string AccountText => _get() is { } account ? account.Login : "";

    public string RepoText => _get()?.Repo ?? "";

    /// <summary>For a bug report: the state and the last error, with no repo, account or address in it (SYNC-023).</summary>
    public string DiagnosticsLine
    {
        get
        {
            if (_mark == SyncMark.Off)
                return "Data sync: off";
            var line = $"Data sync: {MarkWord.ToLowerInvariant()}";
            return _mark is SyncMark.Synced or SyncMark.SignedOut || (_lastError ?? _message) is not { Length: > 0 } error
                ? line
                : $"{line}; last error: {Anonymous(error)}";
        }
    }

    /// <summary>At the start of the app: syncs, after the check that the repo is still private. Nothing when signed out (SYNC-001).</summary>
    public Task StartAsync() => SyncAsync();

    /// <summary>Called every minute while the app is open; asks the remote when 5 minutes have passed since the last sync.</summary>
    public async Task TickAsync()
    {
        if (_step != SyncStep.Connected || _paused || _syncing)
            return;
        if (_lastSync is { } last && _clock() - last < CheckEvery)
            return;
        await SyncAsync();
    }

    private bool _paused;

    // What git said last, for diagnostics; the card says it in plain words.
    private string? _lastError;

    // False until this run of Asterly has seen that the repo is private (SYNC-016). Nothing is fetched or pushed before that.
    private bool _verified;

    private void Pause(string why)
    {
        _paused = true;
        Mark = SyncMark.Attention;
        Message = why;
    }

    private async Task SignInAsync()
    {
        Message = null;
        _signingIn = new CancellationTokenSource();
        try
        {
            var signIn = await _signIn.StartAsync(_signingIn.Token);
            UserCode = signIn.UserCode;
            Step = SyncStep.Code;
            OpenPage?.Invoke(DeviceSignIn.Page);

            var result = await _signIn.FinishAsync(signIn, _signingIn.Token);
            if (result.State != SignInState.SignedIn || result.Account is not { } account)
            {
                Step = SyncStep.SignedOut;
                Message = result.State == SignInState.Expired ? "The code ran out before it was used. Try again." : result.Message;
                return;
            }

            _set(new SyncAccount(account.Id, account.Login, account.Name, null));
            Message = result.Message;
            Step = SyncStep.PickRepo;
            Mark = SyncMark.Waiting;
            await ListReposAsync();
        }
        catch (OperationCanceledException)
        {
            Step = SyncStep.SignedOut;
        }
        catch (HttpRequestException ex)
        {
            Step = SyncStep.SignedOut;
            Message = $"GitHub could not be reached: {ex.Message}";
        }
        catch (Exception ex)
        {
            AppLog.Error("sync sign-in", ex);
            Step = _get() is null ? SyncStep.SignedOut : SyncStep.PickRepo;
            Message = $"The sign-in did not finish: {ex.Message}";
        }
        finally
        {
            UserCode = null;
            _signingIn = null;
        }
    }

    /// <summary>Reads the repos the user granted. A folder that already syncs to one of them carries on with it (SYNC-019).</summary>
    private async Task ListReposAsync()
    {
        if (await TokenAsync() is not { } token)
            return;
        try
        {
            var repos = await _signIn.ReposAsync(token);
            Repos = repos.Select(r => new SyncRepoRow(r, UseRepoAsync)).ToList();
            if (DataSync.RemoteOf(_folder) is { } remote && repos.FirstOrDefault(r => r.CloneUrl == remote) is { } same)
                await UseRepoAsync(same);
        }
        catch (HttpRequestException ex)
        {
            Message = $"GitHub could not be reached: {ex.Message}";
        }
        catch (LibGit2SharpException ex)
        {
            Message = $"The data folder could not be read: {ex.Message}";
        }
    }

    private async Task UseRepoAsync(GitHubRepo repo)
    {
        if (_get() is not { } account || await TokenAsync() is not { } token)
            return;
        IsBusy = true;
        try
        {
            switch (await _signIn.CheckRepoAsync(repo.FullName, token))
            {
                case RepoVerdict.Public:
                    Message = $"{repo.FullName} is public. A Site holds your coordinates, so Asterly syncs only to a private repo.";
                    return;
                case RepoVerdict.NotAsterlyData:
                    Message = $"{repo.FullName} has files that are not Asterly data. Choose an empty repo or one that already holds Asterly data.";
                    return;
            }

            var author = new GitHubAccount(account.Id, account.Login, account.Name);
            await Task.Run(() =>
            {
                _sync.Connect(repo.CloneUrl);
                // What is in the folder now goes up as one commit with a name of its own.
                _sync.Save("First sync", new SyncAuthor(author.AuthorName, author.AuthorEmail));
            });
            _set(account with { Repo = repo.FullName });
            _paused = false;
            _verified = true;
            Message = null;
            Step = SyncStep.Connected;
        }
        catch (Exception ex) when (ex is HttpRequestException or LibGit2SharpException or IOException or UnauthorizedAccessException)
        {
            Message = $"The repo could not be connected: {ex.Message}";
            return;
        }
        finally
        {
            IsBusy = false;
        }

        await SyncAsync();
    }

    private async Task SignOutAsync()
    {
        if (_get() is { } account)
            await _signIn.SignOutAsync(account.Login);
        _signingIn?.Cancel();
        _token = null;
        _set(null);
        _pending.Clear();
        Repos = Array.Empty<SyncRepoRow>();
        Picks = Array.Empty<SyncPickRow>();
        FirstText = null;
        BackupText = null;
        Message = null;
        LeftOut = null;
        Step = SyncStep.SignedOut;
        Mark = DataSync.IsSetUp(_folder) ? SyncMark.SignedOut : SyncMark.Off;
    }

    /// <summary>The access token, or null after saying why there is none.</summary>
    private async Task<string?> TokenAsync()
    {
        if (_get() is not { } account)
            return null;
        var read = await _signIn.AccessTokenAsync(account.Login);
        switch (read.State)
        {
            case TokenState.Ready:
                return _token = read.Value;
            case TokenState.Unreachable:
                Mark = SyncMark.Offline;
                Message = "GitHub could not be reached.";
                return null;
            default:
                // The login no longer works. The repo stays linked, so a new sign-in carries on (SYNC-018, SYNC-019).
                _token = null;
                _set(null);
                Step = SyncStep.SignedOut;
                Mark = DataSync.IsSetUp(_folder) ? SyncMark.SignedOut : SyncMark.Off;
                Message = "Sign in again: the login is no longer valid.";
                return null;
        }
    }

    /// <summary>Commits what was saved, takes what other machines pushed, and pushes. One run at a time; a call during a run adds one more.</summary>
    public Task SyncAsync()
    {
        if (_syncing)
        {
            _again = true;
            return _running;
        }

        return _running = RunAsync();
    }

    private Task _running = Task.CompletedTask;

    private async Task RunAsync()
    {
        if (_step != SyncStep.Connected || _paused || _get() is not { } account)
            return;

        _syncing = true;
        IsBusy = true;
        try
        {
            do
            {
                _again = false;
                _lastSync = _clock();
                var author = new SyncAuthor(new GitHubAccount(account.Id, account.Login, account.Name).AuthorName,
                    new GitHubAccount(account.Id, account.Login, account.Name).AuthorEmail);

                // A Save is committed first, also when GitHub is out of reach (SYNC-008).
                if (_pending.Count > 0)
                {
                    var reported = _pending.ToList();
                    _pending.Clear();
                    // A writer also reports a write that changed nothing (a file removed that was not there); the commit names
                    // only what changed.
                    try
                    {
                        await Task.Run(() =>
                        {
                            var paths = _sync.ChangedAmong(reported);
                            if (paths.Count > 0)
                                _sync.Save(Describe(paths, _folder), author, paths);
                        });
                    }
                    catch
                    {
                        // Not committed, so the next try still has them.
                        _pending.UnionWith(reported);
                        throw;
                    }
                }

                if (await TokenAsync() is not { } token)
                    return;
                if (!_verified)
                {
                    try
                    {
                        if (account.Repo is { } repo && await _signIn.CheckRepoAsync(repo, token) == RepoVerdict.Public)
                        {
                            Pause($"{repo} is public now. Sync is paused: a Site holds your coordinates, so Asterly syncs only to a private repo.");
                            return;
                        }
                    }
                    catch (HttpRequestException ex)
                    {
                        Mark = SyncMark.Offline;
                        Message = ex.Message;
                        return;
                    }

                    _verified = true;
                }

                var chosen = _chosen;
                _chosen = null;
                var result = await Task.Run(() => _sync.Sync(author, chosen));
                LeftOut = result.LeftOut.Count == 0 ? null : $"Not synced (too large, or an image file): {string.Join(", ", result.LeftOut)}";
                (Mark, Message) = result.State switch
                {
                    SyncState.Synced => (SyncMark.Synced, null),   // CanSyncNow comes back with the next result
                    SyncState.Waiting => (SyncMark.Offline, "The repo could not be reached. Your changes are kept and sent at the next try."),
                    SyncState.Conflict => (SyncMark.Attention, result.First is null
                        ? "Changed on this computer and on another. Choose a version for each file; nothing changes until you do."
                        : "This computer and the repo both have files. Choose a version for each file that differs; nothing changes until you do."),
                    _ => (SyncMark.Attention, Plain(result.Message)),
                };
                _lastError = result.State == SyncState.Synced ? null : result.Message;
                if (result.State == SyncState.Conflict)
                {
                    Ask(result);
                }
                else
                {
                    Picks = Array.Empty<SyncPickRow>();
                    FirstText = null;
                    if (result.State == SyncState.Synced)
                        BackupText = null;
                }

                if (result.Received.Count > 0)
                    Received?.Invoke(result.Received);
            }
            while (_again);
        }
        catch (Exception ex)
        {
            // Sync runs in the background and tries again by itself, so whatever fails is a problem of sync, never of the app (#483).
            AppLog.Error("sync", ex);
            Mark = SyncMark.Attention;
            Message = Plain(ex.Message);
            _lastError = ex.Message;
        }
        finally
        {
            _syncing = false;
            IsBusy = false;
        }
    }

    private void OnWritten(string file)
    {
        if (_sync.RelativePath(file) is not { } path)
            return;
        Post(() =>
        {
            if (_step != SyncStep.Connected)
                return;
            _pending.Add(path);
            if (_mark is SyncMark.Synced)
                Mark = SyncMark.Waiting;
            _ = AfterSaveAsync(++_saves);
        });
    }

    /// <summary>Waits a moment, so the files of one Save go into one commit, then syncs (SYNC-004, SYNC-007).</summary>
    private async Task AfterSaveAsync(int save)
    {
        await Delay(_saveDelay);
        if (save == _saves)
            await SyncAsync();
    }

    /// <summary>The newest commit that changed a file of the data folder (relative, forward slashes); null when there is none or git fails.</summary>
    public SyncVersion? LastChange(string path)
    {
        try
        {
            return _sync.LastChange(path);
        }
        catch (LibGit2SharpException)
        {
            return null;
        }
    }

    /// <summary>"Rig Esprit100", "Site Home", "Favourites": a synced file in the words of the app.</summary>
    public static string Subject(string path)
    {
        var parts = path.Split('/');
        var name = Path.GetFileNameWithoutExtension(parts[^1]);
        return parts.Length > 1 && Kinds.TryGetValue(parts[0], out var kind) ? $"{kind} {name}" : char.ToUpperInvariant(name[0]) + name[1..];
    }

    /// <summary>"Rig Esprit100: edited", "Site Home: removed", with "and 2 more" for a Save of several files.</summary>
    public static string Describe(IReadOnlyList<string> paths, string folder)
    {
        var first = paths.OrderBy(p => p, StringComparer.Ordinal).First();
        var subject = Subject(first);
        var verb = File.Exists(Path.Combine(folder, first)) ? "edited" : "removed";
        return paths.Count == 1 ? $"{subject}: {verb}" : $"{subject}: {verb}, and {paths.Count - 1} more";
    }

    private string Anonymous(string text)
    {
        text = Addresses().Replace(text, "(address)");
        // A remote in a folder (file://) is named by its path in git's errors, in either slash.
        if (RemoteFolder() is { } remote)
            text = text.Replace(remote, "(address)", StringComparison.OrdinalIgnoreCase)
                .Replace(remote.Replace('\\', '/'), "(address)", StringComparison.OrdinalIgnoreCase);
        if (_get() is { } account)
        {
            // The repo first: its name starts with the account's.
            if (account.Repo is { } repo)
                text = text.Replace(repo, "(repo)", StringComparison.OrdinalIgnoreCase);
            text = text.Replace(account.Login, "(account)", StringComparison.OrdinalIgnoreCase);
        }

        return text.Replace(_folder, "(data folder)", StringComparison.OrdinalIgnoreCase);
    }

    private string? RemoteFolder()
    {
        try
        {
            return DataSync.RemoteOf(_folder) is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.IsFile
                ? uri.LocalPath
                : null;
        }
        catch (LibGit2Sharp.LibGit2SharpException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"[a-z][a-z0-9+.-]*://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Addresses();
}
