using Planner.Core;
using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Threading;
using Planner.Engine;
using Planner.Export.Nina;
using Planner.Export.Polaris;

namespace Planner.App.ViewModels;

/// <summary>
/// The imaging stations: the list the owner keeps (NINA and Polaris), the one in use, whether the connection is switched on, and what
/// the last check found (issues #54, #309). Nothing is asked of any station until one exists and the connection is on. A NINA is
/// checked every minute; a Polaris station only every ten, and never again after it refused the password, because failed logins count
/// toward its lockout of 5 per minute.
/// </summary>
public sealed class StationsViewModel : ViewModelBase
{
    public static readonly IReadOnlyList<string> Kinds = new[] { "NINA", "Polaris" };

    /// <summary>How often a Polaris station is checked on its own: every login is a try against its lockout.</summary>
    public static readonly TimeSpan PolarisEvery = TimeSpan.FromMinutes(10);

    private readonly string _folder;
    private readonly ICredentialStore _credentials;
    private readonly Func<Station, string?, CancellationToken, Task<StationStatus>> _check;
    private readonly Func<DateTime> _utcNow;
    private readonly DispatcherTimer? _timer;
    private readonly DispatcherTimer? _chipTimer;   // ages the chips on their own (#379): ● turns ▲ and then ✕ without a new check
    private readonly TimeSpan _checkEvery;
    private StationSettings _settings;
    private StationStatus? _status;
    private readonly Dictionary<string, StationStatus> _known = new();   // the last check of each station, for the selector's list
    private string _formKind = "NINA", _formName = "", _formHost = "localhost", _formPort = NinaInstance.DefaultPort.ToString(CultureInfo.InvariantCulture), _formVersion = "v2", _formUser = "", _formPassword = "", _formCertificate = "";
    private string? _formMessage;
    private string? _confirmingCertificate;   // the fingerprint whose replacement of a pinned one waits for a second, explicit press

    public StationsViewModel(
        string folder,
        ICredentialStore credentials,
        Func<Station, string?, CancellationToken, Task<StationStatus>> check,
        Func<DateTime> utcNow,
        TimeSpan? autoCheckEvery = null)
    {
        _folder = folder;
        _credentials = credentials;
        _check = check;
        _utcNow = utcNow;
        _checkEvery = autoCheckEvery ?? TimeSpan.FromMinutes(1);
        _settings = StationsFile.Load(folder);
        SyncNames();
        SyncChoices();
        AddCommand = new AsyncRelayCommand(AddAsync);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync);
        CheckCommand = new AsyncRelayCommand(CheckAsync);
        PinCertificateCommand = new ParameterCommand(_ => PinCertificate());
        if (autoCheckEvery is { } every)
        {
            _timer = new DispatcherTimer { Interval = every };
            _timer.Tick += (_, _) => { if (AutoCheckDue) CheckCommand.Execute(null); };
            _timer.Start();
            _chipTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _chipTimer.Tick += (_, _) => RaiseChips();
            _chipTimer.Start();
        }
    }

    /// <summary>A check is late only after its interval and this grace, so a check under way does not flash ▲.</summary>
    private static readonly TimeSpan ChipGrace = TimeSpan.FromSeconds(15);

    private TimeSpan IntervalOf(Station station) => (station.Kind == StationKind.Polaris ? PolarisEvery : _checkEvery) + ChipGrace;

    /// <summary>
    /// The device chip of a station (#379): ● answering, ▲ stale, ✕ no answer, with the age of its last check; the hollow ○ while the
    /// connection is off or it was not asked yet.
    /// </summary>
    public DeviceChip ChipOf(Station station) => StatusOf(station) is { } status
        ? DeviceChip.Of(status.CheckedUtc, !status.Connected, IntervalOf(station), _utcNow())
        : DeviceChip.Unchecked;

    /// <summary>The active station's chip, for the status bar, Settings and Send.</summary>
    public DeviceChip ActiveChip => ActiveStation is { } station ? ChipOf(station) : DeviceChip.Unchecked;

    public string ActiveChipText => ActiveChip.Text;

    /// <summary>
    /// Whether the active station answered its last check (#378). Preflight reads this, so it never says "not connected" while the rail
    /// shows the station answering; it differs from having listed a filter wheel.
    /// </summary>
    public StationReach Reach => !Enabled || _status is not { } status ? StationReach.Unknown
        : status.Connected ? StationReach.Answering : StationReach.NoAnswer;

    private void RaiseChips()
    {
        SyncChoices();
        Raise(nameof(ActiveChip));
        Raise(nameof(ActiveChipText));
    }

    /// <summary>Raised when the status or the filter list changed, so Preflight can look again.</summary>
    public event Action? Changed;

    /// <summary>
    /// The names for the dropdown. One collection that is changed in place: a new list at every change would reset the ComboBox in the
    /// middle of the user's own selection, and the chosen station would not stick.
    /// </summary>
    public ObservableCollection<string> StationNames { get; } = new();

    public IReadOnlyList<Station> Stations => _settings.Stations;

    public Station? ActiveStation => _settings.ActiveStation;

    /// <summary>
    /// The station selector's list (STN-006): every station with what its last check found, the active one marked. Changed in place,
    /// like <see cref="StationNames"/>, so an open list keeps its selection.
    /// </summary>
    public ObservableCollection<StationChoice> Choices { get; } = new();

    /// <summary>The active station's entry in <see cref="Choices"/>; choosing another makes that one active on every screen.</summary>
    public StationChoice? ActiveChoice
    {
        get => Choices.FirstOrDefault(c => c.Name == ActiveStation?.Name);
        set
        {
            if (value is not null)
                SelectedName = value.Name;
        }
    }

    /// <summary>The active station's mark: green disc online, red square when the check failed, a hollow ring when off or not checked.</summary>
    public SignalLevel? ActiveLevel => ActiveStation is { } station ? LevelOf(station) : null;

    public string? SelectedName
    {
        get => ActiveStation?.Name;
        set
        {
            if (value is null || value == ActiveStation?.Name)
                return;

            Save(_settings with { Active = value });
            _status = null;
            RaiseAll();
            if (Enabled)
                CheckCommand.Execute(null);
        }
    }

    public bool HasStations => _settings.Stations.Count > 0;

    /// <summary>The connection is on: this station is asked on start and on demand, and then on its own interval.</summary>
    public bool Enabled
    {
        get => _settings.Enabled && HasStations;
        set
        {
            if (value == Enabled || (value && !HasStations))
                return;

            Save(_settings with { Enabled = value });
            if (!value)
                _status = null;
            RaiseAll();
            if (value)
                CheckCommand.Execute(null);
        }
    }

    public AsyncRelayCommand CheckCommand { get; }

    public AsyncRelayCommand AddCommand { get; }

    public AsyncRelayCommand RemoveCommand { get; }

    public ParameterCommand PinCertificateCommand { get; }

    public StationStatus? Status => _status;

    /// <summary>The last check in the shared vocabulary (state plus reason), for a status chip; null before the first check or when off.</summary>
    public StatusReport? Report => Enabled ? _status?.Report : null;

    /// <summary>The filter names the active station's wheel reports, once connected and listed; null otherwise (Preflight then does not check them). A NINA and a Polaris station list them.</summary>
    public IReadOnlyList<string>? Filters => _status switch
    {
        { Nina: { Connected: true, Filters.Count: > 0 } nina } => nina.Filters,
        { Connected: true, Polaris: { FilterWheelConnected: true, Filters.Count: > 0 } polaris } => polaris.Filters,
        _ => null,
    };

    /// <summary>The password of a station from the credential store, or null; read only when a check or a send needs it.</summary>
    public async Task<string?> PasswordOfAsync(Station station) => (await _credentials.GetAsync(StationsFile.CredentialKey(station))).Value;

    /// <summary>
    /// The check of one station with its stored password, on demand (also for the credentials overview's Test). No call when the login
    /// cannot be completed: it would only be refused, and the answer says why instead.
    /// </summary>
    public async Task<StationStatus> CheckStationAsync(Station station)
    {
        if (station.Kind == StationKind.Nina && station.User is null)
            return await _check(station, null, CancellationToken.None);

        var read = await _credentials.GetAsync(StationsFile.CredentialKey(station));
        return read.State switch
        {
            SecretState.Missing => StationStatus.Failed(station.Kind == StationKind.Polaris ? PolarisMessages.NoPassword : "password missing", _utcNow()),
            SecretState.Unavailable => StationStatus.Failed("credential store unavailable", _utcNow()),
            _ => await _check(station, read.Value, CancellationToken.None),
        };
    }

    /// <summary>Whether the timer may check the active station now: a NINA always, a Polaris station only on its long interval and not after a refusal.</summary>
    public bool AutoCheckDue
    {
        get
        {
            if (!Enabled || ActiveStation is not { } station)
                return false;
            if (station.Kind == StationKind.Nina)
                return true;

            // Polaris: not after a refused password or an unpinned certificate (the owner has to act), and only on a long interval.
            if (_status?.Polaris is { AuthFailed: true } or { CertificateUntrusted: true })
                return false;
            return _status is null || _utcNow() - _status.CheckedUtc >= PolarisEvery;
        }
    }

    private static string Label(Station station) => $"{station.KindLabel}: {station.Name}";

    /// <summary>The status line without its leading mark: the status bar draws the chip in front of it (#379).</summary>
    public string StatusWords => StatusLine[2..];

    public string StatusLine => ActiveStation is not { } station
        ? "○ Station: not set up"
        : (StatusOf(station)?.Connected == true ? "● " : "○ ") + Label(station) + StateText(station);

    /// <summary>The last check of a station: the active one's current status, another's last known one (none while the connection is off).</summary>
    private StationStatus? StatusOf(Station station) =>
        !Enabled ? null : station.Name == ActiveStation?.Name ? _status : _known.GetValueOrDefault(station.Name);

    private SignalLevel? LevelOf(Station station) => StatusOf(station) switch
    {
        null => null,
        { Connected: true } => SignalLevel.Green,
        _ => SignalLevel.Red,
    };

    /// <summary>What follows the station's label in the status bar and the selector: " off", " not checked yet", ", NINA 3.2", " not reachable".</summary>
    private string StateText(Station station)
    {
        if (!Enabled)
            return " off";
        if (StatusOf(station) is not { } status)
            return " not checked yet";
        if (status.Connected)
            return station.Kind == StationKind.Polaris
                ? $", sequencer {status.Polaris?.State ?? "state unknown"}"
                : $", NINA {status.Nina?.NinaVersion ?? "version unknown"}";
        return status.Polaris?.Failure switch
        {
            PolarisFailure.TimedOut => " timed out",
            PolarisFailure.PasswordRefused => " login refused or locked",
            PolarisFailure.LockedOut => " locked out, wait a minute",
            PolarisFailure.CertificateChanged => " certificate changed",
            PolarisFailure.CertificateNotPinned => " certificate not pinned",
            PolarisFailure.Rejected => " did not accept the request",
            _ when status.Polaris is { AuthFailed: true } => " login refused",
            _ when status.Polaris is { CertificateUntrusted: true } => " certificate not pinned",
            _ when status.Reason == PolarisMessages.NoPassword => " no password stored",
            _ => " not reachable",
        };
    }

    /// <summary>The status bar's tooltip: the facts of the last check, with the full reason a failed one gave (#182).</summary>
    public string StatusTip => string.Join("\n", Details.Append("Click to open Stations in Settings."));

    /// <summary>The facts of the last check, one per line, for the panel.</summary>
    public IReadOnlyList<string> Details
    {
        get
        {
            if (_status is not { } status)
                return Array.Empty<string>();

            var local = TimeZoneInfo.ConvertTimeFromUtc(status.CheckedUtc, TimeZoneInfo.Local).ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            var lines = new List<string>();
            if (!status.Connected)
            {
                lines.Add($"Not connected: {status.Reason}");
                if (status.Polaris is { AuthFailed: true })
                    lines.Add("Not tried again on its own: the station counts failed logins. Check the password, then press Check now.");
                if (status.Polaris is { CertificateUntrusted: true, CertificateSha256: { } seen })
                {
                    lines.Add($"Certificate SHA-256 {seen}");
                    if (_confirmingCertificate == seen)
                        lines.Add("Press the button once more to trust this certificate in place of the pinned one.");
                }
                lines.Add($"Checked at {local}");
                return lines;
            }

            if (status.Nina is { } nina)
            {
                lines.Add($"Advanced API {nina.PluginVersion ?? "version unknown"}, NINA {nina.NinaVersion ?? "version unknown"}");
                lines.Add(nina.FilterWheelConnected switch
                {
                    true => $"Filter wheel connected, {nina.Filters.Count} filter{(nina.Filters.Count == 1 ? "" : "s")}: {string.Join(", ", nina.Filters)}",
                    false => "Filter wheel not connected",
                    _ => "Filter wheel state not reported",
                });
            }
            else if (status.Polaris is { } polaris)
            {
                lines.Add($"Sequencer {polaris.State ?? "state unknown"}");
                lines.Add(polaris.DocumentName is { Length: > 0 } name
                    ? $"Loaded: {name}{(polaris.Nodes is { } nodes ? $", {nodes} node{(nodes == 1 ? "" : "s")}" : "")}"
                    : "Nothing is loaded");
                lines.Add(polaris.FilterWheelConnected switch
                {
                    true => $"Filter wheel connected, {polaris.Filters!.Count} filter{(polaris.Filters.Count == 1 ? "" : "s")}: {string.Join(", ", polaris.Filters)}",
                    false => "Filter wheel not connected",
                    _ => "Filter wheel state not reported",
                });
                if (polaris.CertificateSha256 is { } sha)
                    lines.Add($"Certificate SHA-256 {sha}");
            }

            lines.Add($"Checked at {local}");
            return lines;
        }
    }

    /// <summary>A warning for a NINA on the network: the Advanced API has no login unless it was turned on in NINA.</summary>
    public string? RemoteWarning => ActiveStation is { Kind: StationKind.Nina } station && !station.ToNina().IsLocal && string.IsNullOrEmpty(station.User)
        ? $"{station.Host} is on the network. The Advanced API has no login unless it was turned on in NINA, so anyone on the network can reach it."
        : null;

    /// <summary>The certificate a Polaris station presented that is not the pinned one, shown so the owner can pin it; otherwise null.</summary>
    /// <summary>The label of the pin button: it says what the second press does when a pinned certificate is being replaced.</summary>
    public string PinButtonLabel => _confirmingCertificate is not null ? "Yes, trust the new certificate" : ActiveStation?.PinnedFingerprint is null ? "Pin this certificate" : "Trust the new certificate…";

    public string? PendingCertificate => _status?.Polaris is { CertificateUntrusted: true, CertificateSha256: { Length: > 0 } sha } ? sha : null;

    public IReadOnlyList<string> ApiVersions => NinaInstance.ApiVersions;

    public bool FormIsNina => _formKind == "NINA";

    public bool FormIsPolaris => _formKind == "Polaris";

    public string FormKind
    {
        get => _formKind;
        set
        {
            var previous = _formKind;
            if (!Set(ref _formKind, value))
                return;

            // The port follows the type while it still holds the other type's default.
            var was = previous == "Polaris" ? Station.PolarisPort : NinaInstance.DefaultPort;
            if (_formPort == was.ToString(CultureInfo.InvariantCulture))
                FormPort = (value == "Polaris" ? Station.PolarisPort : NinaInstance.DefaultPort).ToString(CultureInfo.InvariantCulture);
            Raise(nameof(FormIsNina));
            Raise(nameof(FormIsPolaris));
        }
    }

    public string FormName { get => _formName; set => Set(ref _formName, value); }

    public string FormHost { get => _formHost; set => Set(ref _formHost, value); }

    public string FormPort { get => _formPort; set => Set(ref _formPort, value); }

    public string FormApiVersion { get => _formVersion; set => Set(ref _formVersion, value); }

    public string FormUser { get => _formUser; set => Set(ref _formUser, value); }

    /// <summary>Held only until Add; it goes to the credential store and is cleared.</summary>
    public string FormPassword { get => _formPassword; set => Set(ref _formPassword, value); }

    /// <summary>The Polaris certificate's SHA-256, optional: when empty the first check reports the fingerprint to pin.</summary>
    public string FormCertificate { get => _formCertificate; set => Set(ref _formCertificate, value); }

    public string? FormMessage { get => _formMessage; private set => Set(ref _formMessage, value); }

    private async Task AddAsync()
    {
        var kind = _formKind == "Polaris" ? StationKind.Polaris : StationKind.Nina;
        if (!int.TryParse(_formPort, NumberStyles.None, CultureInfo.InvariantCulture, out var port))
        {
            FormMessage = "The port must be a number between 1 and 65535.";
            return;
        }

        var station = kind == StationKind.Polaris
            ? new Station(kind, _formName.Trim(), _formHost.Trim(), port, CertificateSha256: string.IsNullOrWhiteSpace(_formCertificate) ? null : _formCertificate.Trim())
            : new Station(kind, _formName.Trim(), _formHost.Trim(), port, _formVersion, string.IsNullOrWhiteSpace(_formUser) ? null : _formUser.Trim());
        if (station.Problem() is { } problem)
        {
            FormMessage = problem;
            return;
        }

        station = station with { CertificateSha256 = station.PinnedFingerprint };   // kept in one form: no colons, upper case

        if (_settings.Stations.Any(i => i.Name == station.Name))
        {
            FormMessage = $"There is already a station named {station.Name}.";
            return;
        }

        if (kind == StationKind.Polaris && string.IsNullOrEmpty(_formPassword))
        {
            FormMessage = "A Polaris station needs its password; it is kept in the credential store.";
            return;
        }

        // The password first: a station is not added with a login that could not be kept.
        var key = StationsFile.CredentialKey(station);
        if (kind == StationKind.Nina && (station.User is null || _formPassword.Length == 0))
        {
            await _credentials.RemoveAsync(key);
        }
        else
        {
            var written = await _credentials.SetAsync(key, _formPassword);
            if (written != SecretWrite.Done)
            {
                FormMessage = written == SecretWrite.TooLong
                    ? $"The password is longer than {CredentialKeys.MaxSecretLength} characters."
                    : $"The credential store ({_credentials.Name}) is unavailable, so the password cannot be kept.";
                return;
            }
        }

        Save(new StationSettings(_settings.Stations.Append(station).ToList(), station.Name, _settings.Enabled));
        _status = null;
        FormName = FormUser = FormPassword = FormCertificate = "";
        FormMessage = $"Added {station.Name}. Switch the connection on to check it.";
        RaiseAll();
    }

    private async Task RemoveAsync()
    {
        if (ActiveStation is not { } station)
            return;

        await _credentials.RemoveAsync(StationsFile.CredentialKey(station));
        _known.Remove(station.Name);
        var rest = _settings.Stations.Where(i => i.Name != station.Name).ToList();
        Save(new StationSettings(rest, rest.FirstOrDefault()?.Name, _settings.Enabled && rest.Count > 0));
        _status = null;
        FormMessage = $"Removed {station.Name}.";
        RaiseAll();
    }

    /// <summary>Pins the certificate the last check saw. The owner has seen its fingerprint in the panel before pressing the button.</summary>
    private void PinCertificate()
    {
        if (ActiveStation is not { Kind: StationKind.Polaris } station || PendingCertificate is not { } sha)
            return;

        // Replacing a pin that was set before is never one click: the first press asks, the second trusts.
        if (station.PinnedFingerprint is not null && _confirmingCertificate != sha)
        {
            _confirmingCertificate = sha;
            FormMessage = $"The certificate of {station.Name} changed. Press the button again to trust the new one; do it only if you changed or updated the station.";
            RaiseAll();
            return;
        }

        _confirmingCertificate = null;
        Save(_settings with { Stations = _settings.Stations.Select(s => s.Name == station.Name ? s with { CertificateSha256 = sha } : s).ToList() });
        _status = null;
        FormMessage = $"Pinned the certificate of {station.Name}.";
        RaiseAll();
        if (Enabled)
            CheckCommand.Execute(null);
    }

    private async Task CheckAsync()
    {
        if (!Enabled || ActiveStation is not { } station)
            return;

        var status = await CheckStationAsync(station);
        if (!Enabled || ActiveStation?.Name != station.Name)
            return;   // switched off or changed while the call was out: its answer is stale

        _status = status;
        _known[station.Name] = status;
        if (PendingCertificate != _confirmingCertificate)
            _confirmingCertificate = null;
        RaiseAll();
    }

    private void Save(StationSettings settings)
    {
        _settings = settings;
        StationsFile.Save(_folder, settings);
    }

    private void SyncNames()
    {
        var names = _settings.Stations.Select(i => i.Name).ToList();
        if (StationNames.SequenceEqual(names))
            return;
        for (var i = StationNames.Count - 1; i >= 0; i--)
            if (!names.Contains(StationNames[i]))
                StationNames.RemoveAt(i);
        for (var i = 0; i < names.Count; i++)
        {
            if (i < StationNames.Count && StationNames[i] == names[i])
                continue;
            StationNames.Insert(i, names[i]);
        }
    }

    private void SyncChoices()
    {
        var names = _settings.Stations.Select(s => s.Name).ToList();
        for (var i = Choices.Count - 1; i >= 0; i--)
            if (!names.Contains(Choices[i].Name))
                Choices.RemoveAt(i);
        for (var i = 0; i < _settings.Stations.Count; i++)
        {
            var station = _settings.Stations[i];
            if (i >= Choices.Count || Choices[i].Name != station.Name)
                Choices.Insert(i, new StationChoice(station.Name));
            Choices[i].Update(Label(station), StateText(station).TrimStart(' ', ','), LevelOf(station), station.Name == ActiveStation?.Name, ChipOf(station));
        }
    }

    private void RaiseAll()
    {
        SyncNames();
        SyncChoices();
        foreach (var name in new[]
        {
            nameof(Stations), nameof(SelectedName), nameof(HasStations), nameof(Enabled), nameof(Status), nameof(Filters),
            nameof(StatusLine), nameof(StatusTip), nameof(Details), nameof(RemoteWarning), nameof(PendingCertificate), nameof(PinButtonLabel), nameof(Report), nameof(ActiveStation),
            nameof(ActiveChoice), nameof(ActiveLevel), nameof(ActiveChip), nameof(ActiveChipText), nameof(Reach), nameof(StatusWords),
        })
            Raise(name);
        Changed?.Invoke();
    }
}

/// <summary>One station in the selector (STN-006): its type and name, what its last check found, and whether it is the active one.</summary>
public sealed class StationChoice : ViewModelBase
{
    private string _label = "", _state = "";
    private SignalLevel? _level;
    private DeviceChip _chip = DeviceChip.Unchecked;
    private bool _isActive;

    public StationChoice(string name) => Name = name;

    public string Name { get; }

    /// <summary>"NINA: This PC".</summary>
    public string Label { get => _label; private set => Set(ref _label, value); }

    /// <summary>"off", "not checked yet", "NINA 3.2.0", "not reachable": said in words, so the mark is never the only carrier.</summary>
    public string State { get => _state; private set => Set(ref _state, value); }

    public SignalLevel? Level { get => _level; private set => Set(ref _level, value); }

    /// <summary>The station's device chip (#379): shape and age of its last check.</summary>
    public DeviceChip Chip { get => _chip; private set => Set(ref _chip, value); }

    public string ChipText => _chip.Text;

    public bool IsActive { get => _isActive; private set => Set(ref _isActive, value); }

    public string AccessibleName => $"{Label}, {State}, {_chip.Spoken}{(IsActive ? ", active" : "")}";

    internal void Update(string label, string state, SignalLevel? level, bool isActive, DeviceChip chip)
    {
        Label = label;
        State = state;
        Level = level;
        IsActive = isActive;
        Chip = chip;
        Raise(nameof(ChipText));
        Raise(nameof(AccessibleName));
    }

    public override string ToString() => $"{Label} {State}";
}
