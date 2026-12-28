using System.Diagnostics;
using System.Globalization;
using Planner.Core;

namespace Planner.App.ViewModels;

public enum UpdatePhase { None, Offer, Downloading, Ready, Failed, Notice }

/// <summary>
/// The updater (#447, docs/adr/0013): the check after the main window opens, the question over the page (Update now / Later / Skip this
/// version), the download with its checksum, and the hand-over to the swap script. Also the Settings choices (check at start,
/// pre-releases, Check now) and About's latest version. The data folder, the settings and the credential store are never touched.
/// </summary>
public sealed class UpdaterViewModel : ViewModelBase
{
    private readonly UpdateClient _client;
    private readonly ReleaseVersion _running;
    private readonly Func<AppSettings> _get;
    private readonly Action<Func<AppSettings, AppSettings>> _update;
    private readonly Func<DateTimeOffset> _clock;
    private UpdatePhase _phase;
    private ReleaseInfo? _release;
    private string? _message, _checkText, _noticeTitle;
    private double _progress;
    private bool _checking;

    public UpdaterViewModel(
        UpdateClient client, string runningVersion, Func<AppSettings> get, Action<Func<AppSettings, AppSettings>> update, Func<DateTimeOffset> clock)
    {
        _client = client;
        RunningVersion = runningVersion;
        _running = ReleaseVersion.Parse(runningVersion) ?? new ReleaseVersion(0, 0, 0);
        _get = get;
        _update = update;
        _clock = clock;
        UpdateNowCommand = new AsyncRelayCommand(UpdateNowAsync);
        LaterCommand = new ParameterCommand(_ => Phase = UpdatePhase.None);
        SkipCommand = new ParameterCommand(_ =>
        {
            if (_release is { } release)
                _update(s => s.WithUpdates(skippedVersion: release.Version.ToString()));
            Phase = UpdatePhase.None;
        });
        CloseCommand = new ParameterCommand(_ => Phase = UpdatePhase.None);
        RestartCommand = new ParameterCommand(_ => Restart());
        OpenPageCommand = new ParameterCommand(_ => OpenPage(_release?.Page ?? ReleaseFeed.ReleasesPage));
        CheckNowCommand = new AsyncRelayCommand(() => CheckAsync(explicitly: true));
    }

    public string RunningVersion { get; }

    /// <summary>The folder Asterly runs from, swapped as a whole; the exe it was started as is started again.</summary>
    public string AppFolder { get; init; } = AppContext.BaseDirectory;

    public string ExeName { get; init; } = Path.GetFileName(Environment.ProcessPath) is { Length: > 0 } exe ? exe : "Asterly.exe";

    /// <summary>Where the zip is downloaded to (deleted after unpacking), and where the swap script is written.</summary>
    public string WorkFolder { get; init; } = Path.Combine(Path.GetTempPath(), "Asterly-update");

    /// <summary>%LOCALAPPDATA%\Asterly: the swap script's log and its result, read at the next start.</summary>
    public string LocalFolder { get; init; } = StationsFile.DefaultFolder();

    /// <summary>The folders and files Asterly keeps that must not lie inside the app folder (data, catalogue, template).</summary>
    public Func<IEnumerable<(string What, string? Path)>> Kept { get; init; } = Array.Empty<(string, string?)>;

    /// <summary>Why the swap must wait (unsaved framing, a sequence being sent, sync running), or null.</summary>
    public Func<string?> HoldReason { get; init; } = () => null;

    public Func<bool> NetworkAvailable { get; init; } = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable;

    /// <summary>The arguments Asterly was started with, given to the new one.</summary>
    public IReadOnlyList<string> Arguments { get; init; } = Array.Empty<string>();

    /// <summary>Starts the swap script (a .ps1 path); false when it could not be started.</summary>
    public Func<string, bool> RunScript { get; init; } = StartPowerShell;

    /// <summary>Closes the main window, so Asterly exits and the script can swap the folder.</summary>
    public Action Exit { get; set; } = () => { };

    public Action<Uri> OpenPage { get; set; } = page => Process.Start(new ProcessStartInfo(page.AbsoluteUri) { UseShellExecute = true });

    public UpdatePhase Phase
    {
        get => _phase;
        private set
        {
            if (!Set(ref _phase, value))
                return;
            foreach (var name in new[] { nameof(IsOpen), nameof(IsOffer), nameof(IsDownloading), nameof(IsReady), nameof(CanClose), nameof(Title), nameof(Subtitle), nameof(Notes), nameof(HasNotes), nameof(CanUpdateHere), nameof(ShowOpenPage) })
                Raise(name);
        }
    }

    /// <summary>The question lies over the page (as the framing question does, #440) while there is something to say.</summary>
    public bool IsOpen => _phase != UpdatePhase.None;

    public bool IsOffer => _phase == UpdatePhase.Offer;

    public bool IsDownloading => _phase == UpdatePhase.Downloading;

    public bool IsReady => _phase == UpdatePhase.Ready;

    public bool CanClose => _phase is UpdatePhase.Failed or UpdatePhase.Notice or UpdatePhase.Ready;

    public ReleaseInfo? Release => _release;

    public string Title => _phase switch
    {
        UpdatePhase.Offer => $"Asterly {_release?.Version} is available",
        UpdatePhase.Downloading => $"Downloading Asterly {_release?.Version}… {_progress:0} %",
        UpdatePhase.Ready => $"Asterly {_release?.Version} is downloaded and checked",
        UpdatePhase.Failed => $"Asterly {_release?.Version} was not installed",
        UpdatePhase.Notice => _noticeTitle ?? "",
        _ => "",
    };

    public string Subtitle => _release is { } r && _phase is UpdatePhase.Offer
        ? (r.PublishedAt is { } at ? $"Released {at.ToLocalTime():yyyy-MM-dd}. " : "") + $"You run {RunningVersion}." + (r.PreRelease ? " Pre-release." : "")
        : "";

    public string Notes => _phase == UpdatePhase.Offer ? _release?.ShortNotes ?? "" : "";

    public bool HasNotes => Notes.Length > 0;

    /// <summary>A line under the title: why the swap waits, why it failed, or what the last swap left.</summary>
    public string? Message { get => _message; private set { if (Set(ref _message, value)) Raise(nameof(HasMessage)); } }

    public bool HasMessage => !string.IsNullOrEmpty(_message);

    /// <summary>0 to 100 while downloading.</summary>
    public double Progress { get => _progress; private set { if (Set(ref _progress, value)) Raise(nameof(Title)); } }

    /// <summary>
    /// Update now is offered only where Asterly can swap its own folder: a published build (with Asterly.exe beside it) and a release with
    /// its zip and checksum. Otherwise the question opens the release page instead.
    /// </summary>
    public bool CanUpdateHere => IsOffer && _release is { CanInstall: true } && File.Exists(Path.Combine(AppFolder, "Asterly.exe"));

    public bool ShowOpenPage => IsOffer && !CanUpdateHere;

    public AsyncRelayCommand UpdateNowCommand { get; }

    public ParameterCommand LaterCommand { get; }

    public ParameterCommand SkipCommand { get; }

    public ParameterCommand CloseCommand { get; }

    public ParameterCommand RestartCommand { get; }

    public ParameterCommand OpenPageCommand { get; }

    // --- Settings ---

    public bool CheckAtStart
    {
        get => _get().CheckUpdatesAtStart;
        set
        {
            if (value == CheckAtStart)
                return;
            _update(s => s.WithUpdates(checkAtStart: value));
            Raise();
        }
    }

    public bool IncludePreReleases
    {
        get => _get().UpdatePreReleases;
        set
        {
            if (value == IncludePreReleases)
                return;
            _update(s => s.WithUpdates(preReleases: value));
            Raise();
        }
    }

    public AsyncRelayCommand CheckNowCommand { get; }

    /// <summary>The result of Check now, under the button.</summary>
    public string? CheckText { get => _checkText; private set => Set(ref _checkText, value); }

    public string LastCheckText => _get().LastUpdateCheck is { } at
        ? $"Last checked {at.ToLocalTime():yyyy-MM-dd HH:mm}." : "Not checked yet.";

    /// <summary>About: the latest version GitHub named at the last check.</summary>
    public string AboutLatest => _get() is { LatestKnownVersion: { } latest, LastUpdateCheck: { } at }
        ? $"Latest release: {latest} (checked {at.ToLocalTime():yyyy-MM-dd})" : "Latest release: not checked yet";

    /// <summary>
    /// After the main window opens (never on the startup screen): says how the last swap went, then checks once unless the setting is
    /// off, Sky pictures are Offline or there is no network. A failed check says nothing.
    /// </summary>
    public async Task StartAsync()
    {
        if (UpdateSwap.TakeResult(LocalFolder) is { } result)
        {
            if (result.StartsWith("ok ", StringComparison.Ordinal))
            {
                _noticeTitle = $"Asterly is updated to {result[3..]}";
                Message = $"The previous version is kept in {Path.GetFileName(UpdateSwap.PreviousFolder(AppFolder))} next to Asterly's folder, for one rollback.";
            }
            else
            {
                _noticeTitle = "The update did not finish";
                Message = result.StartsWith("failed: ", StringComparison.Ordinal) ? Capital(result[8..]) : result;
            }

            Phase = UpdatePhase.Notice;
            Raise(nameof(Title));
        }

        if (_get().CheckUpdatesAtStart)
            await CheckAsync(explicitly: false);
    }

    private async Task CheckAsync(bool explicitly)
    {
        if (_checking)
            return;
        var settings = _get();
        if (settings.SkyOffline || !NetworkAvailable())
        {
            if (explicitly)
                CheckText = settings.SkyOffline
                    ? "Offline: Sky pictures are set to Offline, so Asterly asks no server. Choose Online or Cached to check."
                    : "No network: nothing was asked.";
            return;
        }

        _checking = true;
        if (explicitly)
            CheckText = "Checking…";
        try
        {
            var check = await _client.CheckAsync(_running, settings.UpdatePreReleases);
            if (check.Outcome is UpdateCheckOutcome.Newer or UpdateCheckOutcome.UpToDate)
            {
                _update(s => s.WithUpdates(lastCheck: _clock(), latestKnown: check.Latest?.Version.ToString() ?? RunningVersion));
                Raise(nameof(LastCheckText));
                Raise(nameof(AboutLatest));
            }

            if (explicitly)
                CheckText = check.Message;
            if (check is { Outcome: UpdateCheckOutcome.Newer, Latest: { } latest }
                && (explicitly || UpdateChoice.Offer(latest, _running, _get().SkippedVersion))
                && _phase is UpdatePhase.None or UpdatePhase.Notice or UpdatePhase.Offer)
            {
                _release = latest;
                Message = null;
                Phase = UpdatePhase.None;   // so the offer's texts are raised even when an offer was already open
                Phase = UpdatePhase.Offer;
            }
        }
        finally
        {
            _checking = false;
        }
    }

    private async Task UpdateNowAsync()
    {
        if (_release is not { } release || !CanUpdateHere)
            return;
        var kept = Kept().ToList();
        var problem = await Task.Run(() => UpdateSwap.Problem(AppFolder, kept));
        if (problem is not null)
        {
            Fail(problem);
            return;
        }

        Progress = 0;
        Message = null;
        Phase = UpdatePhase.Downloading;
        UpdateDownloadResult result;
        try
        {
            if (Directory.Exists(WorkFolder))
                Directory.Delete(WorkFolder, recursive: true);
            result = await _client.DownloadAsync(release, WorkFolder, UpdateSwap.StagingFolder(AppFolder), ExeName,
                new Progress<double>(p => Progress = p * 100));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            result = new UpdateDownloadResult(null, $"The update stopped: {ex.Message} Asterly is unchanged.");
        }

        if (result.Problem is not null)
        {
            Fail(result.Problem);
            return;
        }

        Phase = UpdatePhase.Ready;
        Restart();
    }

    /// <summary>Hands over to the swap script and exits, unless something on the page must be finished first (#447: a running night).</summary>
    private void Restart()
    {
        if (_phase != UpdatePhase.Ready || _release is not { } release)
            return;
        if (HoldReason() is { } reason)
        {
            Message = $"The restart waits: {reason}. Press Restart and update when done.";
            return;
        }

        string script;
        try
        {
            Directory.CreateDirectory(WorkFolder);
            Directory.CreateDirectory(LocalFolder);
            script = Path.Combine(WorkFolder, "asterly-update.ps1");
            File.WriteAllText(script, UpdateSwap.Script(Environment.ProcessId, AppFolder, ExeName, UpdateSwap.CommandLine(Arguments),
                release.Version.ToString(), LocalFolder), new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Fail($"The update script could not be written: {ex.Message} Asterly is unchanged.");
            return;
        }

        if (!RunScript(script))
        {
            Fail("Windows PowerShell could not be started, so the folder cannot be swapped. Asterly is unchanged; download the release from its page.");
            return;
        }

        Message = "Asterly closes now and starts again in the new version.";
        Exit();
    }

    private void Fail(string problem)
    {
        Message = problem;
        Phase = UpdatePhase.Failed;
        Raise(nameof(Title));
    }

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.InvariantCulture) + text[1..];

    /// <summary>Windows PowerShell, hidden, with the execution policy relaxed for this one process only (docs/adr/0013).</summary>
    private static bool StartPowerShell(string script)
    {
        try
        {
            var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                // Not the app folder: a process whose current folder is inside it would stop the rename.
                WorkingDirectory = Path.GetDirectoryName(script)!,
            };
            foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-WindowStyle", "Hidden", "-File", script })
                start.ArgumentList.Add(argument);
            return Process.Start(start) is not null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}
