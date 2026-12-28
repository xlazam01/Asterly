using Planner.Core;
using Planner.Data;
using Planner.Engine;
using Planner.Export.Nina;

namespace Planner.App.ViewModels;

/// <summary>
/// The Credentials tab of Settings (#234, docs/credentials.md): the store of this machine, every login the configuration expects (NINA
/// instances and Site devices that name a user) as stored, missing or unavailable, and the entries nothing expects. A row can take a
/// new password, be tested with the check its owner already has, and be removed. No secret is ever shown, and none is read to build
/// the list.
/// </summary>
public sealed class CredentialsViewModel : ViewModelBase
{
    private readonly ICredentialStore _store;
    private readonly string _dataFolder;
    private readonly StationsViewModel? _stations;
    private readonly SiteDeviceClients? _devices;
    private CredentialOverview? _overview;
    private IReadOnlyList<LoginRowViewModel> _logins = Array.Empty<LoginRowViewModel>();
    private IReadOnlyList<OrphanRowViewModel> _orphans = Array.Empty<OrphanRowViewModel>();

    public CredentialsViewModel(ICredentialStore store, string dataFolder, StationsViewModel? stations, SiteDeviceClients? devices)
    {
        _store = store;
        _dataFolder = dataFolder;
        _stations = stations;
        _devices = devices;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync);
        _ = RefreshAsync();
    }

    public AsyncRelayCommand RefreshCommand { get; }

    /// <summary>Keys that belong to something without a row here (the data sync login), so they are not listed as "not expected".</summary>
    public Func<IReadOnlyCollection<string>>? AlsoExpected { get; set; }

    public string StoreName => _store.Name;

    /// <summary>The store as last asked; null before the first answer.</summary>
    public CredentialOverview? Overview => _overview;

    public string StoreState => _overview switch { null => "not asked", { Available: true } => "available", _ => "unavailable" };

    public SignalLevel? StoreLevel => _overview switch { null => null, { Available: true } => SignalLevel.Green, _ => SignalLevel.Red };

    public IReadOnlyList<LoginRowViewModel> Logins => _logins;

    public bool HasLogins => _logins.Count > 0;

    public IReadOnlyList<OrphanRowViewModel> Orphans => _orphans;

    public bool HasOrphans => _orphans.Count > 0;

    /// <summary>Reads the configuration and the store's key list again.</summary>
    public async Task RefreshAsync()
    {
        var expected = new List<(ExpectedLogin Login, Func<Task<(bool Ok, string Text)>>? Test)>();
        // A NINA station with a user, and every Polaris station (its password is the only login it has).
        foreach (var station in _stations?.Stations.Where(s => s.Kind == StationKind.Polaris || s.User is not null) ?? Enumerable.Empty<Station>())
            expected.Add((new ExpectedLogin(StationsFile.CredentialKey(station), $"{station.KindLabel}: {station.Name}", station.User ?? "password"), () => TestStationAsync(station)));

        foreach (var name in DataLists.Names(_dataFolder, "sites"))
        {
            Site site;
            try
            {
                site = SiteFile.Load(_dataFolder, name);
            }
            catch (DataFileException)
            {
                continue;                                              // a Site file that cannot be read expects nothing here
            }

            foreach (var login in ExpectedLogin.OfSite(site))
            {
                var device = site.Devices!.First(d => DeviceLogin.Key(site.Name, d.Role) == login.Key);
                // An RTSP camera is only ever played, so there is no check to run for it.
                expected.Add((login, _devices is null || device.ProtocolOrDefault == DeviceProtocol.Rtsp ? null : () => TestDeviceAsync(site.Name, device)));
            }
        }

        _overview = await CredentialOverview.ReadAsync(_store, expected.Select(e => e.Login).ToList());
        if (AlsoExpected?.Invoke() is { Count: > 0 } also)
            _overview = _overview with { Orphans = _overview.Orphans.Where(key => !also.Contains(key)).ToList() };
        _logins = _overview.Logins.Select((state, i) => new LoginRowViewModel(state, _store, expected[i].Test, RefreshAsync)).ToList();
        _orphans = _overview.Orphans.Select(key => new OrphanRowViewModel(key, _store, RefreshAsync)).ToList();
        Raise(nameof(Overview));
        Raise(nameof(StoreState));
        Raise(nameof(StoreLevel));
        Raise(nameof(Logins));
        Raise(nameof(HasLogins));
        Raise(nameof(Orphans));
        Raise(nameof(HasOrphans));
    }

    private async Task<(bool Ok, string Text)> TestStationAsync(Station station)
    {
        var status = await _stations!.CheckStationAsync(station);
        var version = status.Nina?.NinaVersion;
        return (status.Connected, status.Connected ? (version is null ? station.KindLabel : $"NINA {version}") : status.Reason ?? "not connected");
    }

    private async Task<(bool Ok, string Text)> TestDeviceAsync(string site, SiteDevice device)
    {
        var read = await DeviceLogin.ReadAsync(_store, site, device);
        if (!read.CanCall)
            return (false, read.Problem!);

        try
        {
            switch (device.ProtocolOrDefault)
            {
                case DeviceProtocol.Shelly:
                    return (true, await _devices!.Shelly.GetAsync(device, read.Login, CancellationToken.None) ? "on" : "off");
                case DeviceProtocol.Onvif:
                    await _devices!.Onvif.ConnectAsync(device, read.Login, CancellationToken.None);
                    return (true, "connected");
                case DeviceProtocol.Zigbee2Mqtt when _devices!.Zigbee is { } zigbee:
                    return (true, await zigbee.GetAsync(device, read.Login, CancellationToken.None) ? "on" : "off");
                default:
                    await _devices!.Pictures.GetAsync(device, read.Login, CancellationToken.None);
                    return (true, "picture read");
            }
        }
        catch (Exception ex) when (ex is DeviceException or HttpRequestException or TaskCanceledException or UriFormatException)
        {
            return (false, ex is DeviceException ? ex.Message : "did not answer");
        }
    }
}

/// <summary>One expected login: whose it is, the user, whether its password is stored, and what can be done with it.</summary>
public sealed class LoginRowViewModel : ViewModelBase
{
    private readonly ICredentialStore _store;
    private readonly Func<Task<(bool Ok, string Text)>>? _test;
    private readonly Func<Task> _changed;
    private string _password = "";
    private string? _result;
    private SignalLevel? _resultLevel;

    public LoginRowViewModel(LoginState state, ICredentialStore store, Func<Task<(bool Ok, string Text)>>? test, Func<Task> changed)
    {
        Key = state.Login.Key;
        Owner = state.Login.Owner;
        User = state.Login.User;
        State = state.State;
        _store = store;
        _test = test;
        _changed = changed;
        StoreCommand = new AsyncRelayCommand(StoreAsync);
        RemoveCommand = new AsyncRelayCommand(RemoveAsync);
        TestCommand = new AsyncRelayCommand(TestAsync);
    }

    public string Key { get; }

    public string Owner { get; }

    public string User { get; }

    public SecretState State { get; }

    public string StateText => State switch { SecretState.Stored => "stored", SecretState.Missing => "missing", _ => "store unavailable" };

    /// <summary>Green (full mark) when stored, red when missing or when the store cannot be asked.</summary>
    public SignalLevel Level => State == SecretState.Stored ? SignalLevel.Green : SignalLevel.Red;

    /// <summary>A new password, held only until Store; the stored one is never shown.</summary>
    public string Password { get => _password; set => Set(ref _password, value); }

    public string PasswordHint => State == SecretState.Stored ? "stored, type to replace" : "password";

    public bool CanTest => _test is not null && State == SecretState.Stored;

    public bool CanRemove => State == SecretState.Stored;

    /// <summary>The last Test or a refused Store, in words; null until one ran.</summary>
    public string? Result { get => _result; private set => Set(ref _result, value); }

    public SignalLevel? ResultLevel { get => _resultLevel; private set => Set(ref _resultLevel, value); }

    public AsyncRelayCommand StoreCommand { get; }

    public AsyncRelayCommand RemoveCommand { get; }

    public AsyncRelayCommand TestCommand { get; }

    private async Task StoreAsync()
    {
        if (_password.Length == 0)
            return;

        var written = await _store.SetAsync(Key, _password);
        Password = "";
        if (written == SecretWrite.Done)
        {
            await _changed();
            return;
        }

        Result = written == SecretWrite.TooLong ? $"not kept: longer than {CredentialKeys.MaxSecretLength} characters" : "not kept: store unavailable";
        ResultLevel = SignalLevel.Red;
    }

    private async Task RemoveAsync()
    {
        await _store.RemoveAsync(Key);
        await _changed();
    }

    private async Task TestAsync()
    {
        if (_test is null)
            return;

        Result = "testing";
        ResultLevel = null;
        var (ok, text) = await _test();
        Result = text;
        ResultLevel = ok ? SignalLevel.Green : SignalLevel.Red;
    }
}

/// <summary>An entry under Asterly's prefix that no configuration expects; it can only be removed.</summary>
public sealed class OrphanRowViewModel
{
    public OrphanRowViewModel(string key, ICredentialStore store, Func<Task> changed)
    {
        Key = key;
        RemoveCommand = new AsyncRelayCommand(async () =>
        {
            await store.RemoveAsync(key);
            await changed();
        });
    }

    public string Key { get; }

    public AsyncRelayCommand RemoveCommand { get; }
}
