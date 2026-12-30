using System.Globalization;
using Planner.Core;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>One point of a horizon as its azimuth and altitude fields show it, in degrees, as typed.</summary>
public sealed class HorizonPointRow : ViewModelBase
{
    private string _azimuth, _altitude;

    public HorizonPointRow(string azimuth, string altitude)
    {
        _azimuth = azimuth;
        _altitude = altitude;
    }

    public string Azimuth { get => _azimuth; set => Set(ref _azimuth, value); }

    public string Altitude { get => _altitude; set => Set(ref _altitude, value); }
}

/// <summary>One light dome of the Site being edited (#215): its name, centre azimuth and width in degrees, as typed.</summary>
public sealed class LightDomeRow : ViewModelBase
{
    private string _name, _azimuth, _width;

    public LightDomeRow(string name, string azimuth, string width)
    {
        _name = name;
        _azimuth = azimuth;
        _width = width;
    }

    public string Name { get => _name; set => Set(ref _name, value); }

    public string Azimuth { get => _azimuth; set => Set(ref _azimuth, value); }

    public string Width { get => _width; set => Set(ref _width, value); }

    public string Print() => $"{_name}/{_azimuth}/{_width}";
}

/// <summary>
/// One device place of the Site being edited (#227): site power, site camera or all-sky camera, with the device's name, kind, address,
/// web page, how Asterly talks to it (protocol, stream or picture address, refresh, trust of a self-signed certificate) and its login. All
/// empty means the Site names no device there. The user name goes to the Site file, the password to the system's credential store of
/// this machine. A stored password is never shown again: the field stays empty, an empty field keeps what is stored, typing replaces it.
/// </summary>
public sealed class SiteDeviceRow : ViewModelBase
{
    private string _name, _kind, _address, _webAddress, _protocol, _feed, _refresh, _user, _password, _circleX, _circleY, _circleRadius;
    private bool _trustSelfSigned, _behindPower;
    private SecretState? _passwordState;

    public SiteDeviceRow(SiteDeviceRole role, string title, string kindHint, SiteDevice? device)
    {
        Role = role;
        Title = title;
        KindHint = kindHint;
        _name = device?.Name ?? "";
        _kind = device?.Kind ?? "";
        _address = device?.Address ?? "";
        _webAddress = device?.WebAddress ?? "";
        _protocol = ProtocolText(device?.ProtocolOrDefault ?? new SiteDevice(role, "", "", "", null, Engine.Source.Manual).ProtocolOrDefault);
        _feed = device?.Feed ?? "";
        _refresh = device?.RefreshSeconds?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        _trustSelfSigned = device?.TrustSelfSigned ?? false;
        _behindPower = device?.PoweredBy == SiteDeviceRole.Power;
        _user = device?.User ?? "";
        _password = "";
        _circleX = Fraction(device?.SkyCircle?.CentreX);
        _circleY = Fraction(device?.SkyCircle?.CentreY);
        _circleRadius = Fraction(device?.SkyCircle?.Radius);
    }

    private static string Fraction(double? value) => value?.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture) ?? "";

    public SiteDeviceRole Role { get; }

    public string Title { get; }

    public string KindHint { get; }

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(Source)); } }

    public string Kind { get => _kind; set { if (Set(ref _kind, value)) Raise(nameof(Source)); } }

    public string Address { get => _address; set { if (Set(ref _address, value)) Raise(nameof(Source)); } }

    public string WebAddress { get => _webAddress; set { if (Set(ref _webAddress, value)) Raise(nameof(Source)); } }

    /// <summary>The protocols this place can use: Shelly or zigbee2mqtt (#429) for power, RTSP or ONVIF for the camera, a picture for the
    /// all-sky camera.</summary>
    public IReadOnlyList<string> Protocols => Role switch
    {
        SiteDeviceRole.Power => new[] { "Shelly", "zigbee2mqtt" },
        SiteDeviceRole.Camera => new[] { "RTSP", "ONVIF" },
        SiteDeviceRole.Light => new[] { "zigbee2mqtt" },
        _ => new[] { "Picture" },
    };

    public bool HasProtocolChoice => Protocols.Count > 1;

    public string Protocol
    {
        get => _protocol;
        set
        {
            if (!Set(ref _protocol, value))
                return;
            Raise(nameof(HasFeed));
            Raise(nameof(FeedHint));
        }
    }

    public string FeedHint => Role switch
    {
        SiteDeviceRole.Camera => "stream, optional (rtsp://…)",
        SiteDeviceRole.AllSky => "picture, e.g. https://…/latest.jpg",
        SiteDeviceRole.Light => "topic, optional (zigbee2mqtt/<name>)",
        SiteDeviceRole.Power when _protocol == "zigbee2mqtt" => "topic, optional (zigbee2mqtt/<name>)",
        _ => "",
    };

    public bool HasFeed => Role != SiteDeviceRole.Power || _protocol == "zigbee2mqtt";

    public string Feed { get => _feed; set => Set(ref _feed, value); }

    public bool HasRefresh => Role == SiteDeviceRole.AllSky;

    public string Refresh { get => _refresh; set => Set(ref _refresh, value); }

    public bool TrustSelfSigned { get => _trustSelfSigned; set => Set(ref _trustSelfSigned, value); }

    /// <summary>#449: the all-sky camera only: where the sky circle is in its picture. All three empty is auto (centred, as tall as the
    /// picture); "Auto" empties them again.</summary>
    public bool HasSkyCircle => Role == SiteDeviceRole.AllSky;

    public string CircleX { get => _circleX; set { if (Set(ref _circleX, value)) Raise(nameof(SkyCircleSource)); } }

    public string CircleY { get => _circleY; set { if (Set(ref _circleY, value)) Raise(nameof(SkyCircleSource)); } }

    public string CircleRadius { get => _circleRadius; set { if (Set(ref _circleRadius, value)) Raise(nameof(SkyCircleSource)); } }

    private bool CircleIsAuto => string.IsNullOrWhiteSpace(_circleX) && string.IsNullOrWhiteSpace(_circleY) && string.IsNullOrWhiteSpace(_circleRadius);

    /// <summary>"auto" while the three are empty, "manual" once one is typed.</summary>
    public string SkyCircleSource => CircleIsAuto ? "auto" : "manual";

    private ParameterCommand? _autoCircle;

    public ParameterCommand AutoSkyCircleCommand => _autoCircle ??= new ParameterCommand(_ =>
    {
        CircleX = "";
        CircleY = "";
        CircleRadius = "";
    });

    /// <summary>The light only (#429): it hangs on the Site power, so while that is off its silence is expected, not a fault.</summary>
    public bool CanBeBehindPower => Role == SiteDeviceRole.Light;

    public bool BehindPower { get => _behindPower; set => Set(ref _behindPower, value); }

    public string User { get => _user; set => Set(ref _user, value); }

    /// <summary>Only what was typed since the form was loaded; empty keeps the stored password.</summary>
    public string Password { get => _password; set => Set(ref _password, value); }

    /// <summary>Whether this machine's store holds the device's password; null while not asked (no device, no store given).</summary>
    public SecretState? PasswordState
    {
        get => _passwordState;
        internal set
        {
            if (Set(ref _passwordState, value))
                Raise(nameof(PasswordHint));
        }
    }

    /// <summary>The empty password field says what the store holds.</summary>
    public string PasswordHint => _passwordState switch
    {
        SecretState.Stored => "stored, type to replace",
        SecretState.Unavailable => "credential store unavailable",
        _ => "password",
    };

    /// <summary>A device with a user name has a login and its password is kept; without one nothing is kept.</summary>
    public bool HasLogin => !IsEmpty && _user.Trim().Length > 0;

    public bool IsEmpty => string.IsNullOrWhiteSpace(_name) && string.IsNullOrWhiteSpace(_kind) && string.IsNullOrWhiteSpace(_address)
                           && string.IsNullOrWhiteSpace(_webAddress);

    /// <summary>Typed here, so "manual"; nothing while the place is empty.</summary>
    public string Source => IsEmpty ? "" : "manual";

    public string Print() => $"{_name}/{_kind}/{_address}/{_webAddress}/{_protocol}/{_feed}/{_refresh}/{_trustSelfSigned}/{_behindPower}/{_user}/{_password.Length}/{_circleX}/{_circleY}/{_circleRadius}";

    /// <summary>The device, or null when the place is empty; a half-filled place adds a problem.</summary>
    public SiteDevice? Read(List<string> problems)
    {
        if (IsEmpty)
            return null;
        if (string.IsNullOrWhiteSpace(_name) || string.IsNullOrWhiteSpace(_kind) || string.IsNullOrWhiteSpace(_address))
        {
            problems.Add($"{Title} needs a name, a kind and an address, or all its fields empty.");
            return null;
        }

        int? refresh = null;
        if (HasRefresh && !string.IsNullOrWhiteSpace(_refresh))
        {
            if (!int.TryParse(_refresh.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var seconds)
                || seconds < 2 || seconds > 3600)
            {
                problems.Add($"{Title}: refresh must be from 2 to 3600 seconds.");
                return null;
            }

            refresh = seconds;
        }

        var feed = HasFeed && !string.IsNullOrWhiteSpace(_feed) ? _feed.Trim() : null;
        if (feed is not null && Role != SiteDeviceRole.Light && _protocol != "zigbee2mqtt" && !Uri.TryCreate(feed, UriKind.Absolute, out _))
        {
            problems.Add($"{Title}: the {(Role == SiteDeviceRole.Camera ? "stream" : "picture")} address must be a full address (rtsp://… or https://…).");
            return null;
        }

        SkyCircle? circle = null;
        if (HasSkyCircle && !CircleIsAuto)
        {
            static double? Parse(string text, double min, double max) =>
                double.TryParse(text.Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v)
                && v >= min && v <= max ? v : null;
            if (Parse(_circleX, 0, 1) is not { } x || Parse(_circleY, 0, 1) is not { } y || Parse(_circleRadius, 0.05, 1) is not { } radius)
            {
                problems.Add($"{Title}: the sky circle needs centre x and y from 0 to 1 and a radius from 0.05 to 1 (fractions of the picture), or all three empty for auto.");
                return null;
            }

            circle = new SkyCircle(x, y, radius);
        }

        var protocol = _protocol switch
        {
            "ONVIF" => DeviceProtocol.Onvif, "RTSP" => DeviceProtocol.Rtsp, "Shelly" => DeviceProtocol.Shelly, "zigbee2mqtt" => DeviceProtocol.Zigbee2Mqtt,
            _ => DeviceProtocol.Image,
        };
        return new SiteDevice(Role, _name.Trim(), _kind.Trim(), _address.Trim(), string.IsNullOrWhiteSpace(_webAddress) ? null : _webAddress.Trim(),
            Engine.Source.Manual, protocol, feed, refresh, _trustSelfSigned, _user.Trim().Length > 0 ? _user.Trim() : null,
            CanBeBehindPower && _behindPower ? SiteDeviceRole.Power : null, circle);
    }

    private static string ProtocolText(DeviceProtocol protocol) => protocol switch
    {
        DeviceProtocol.Shelly => "Shelly", DeviceProtocol.Rtsp => "RTSP", DeviceProtocol.Onvif => "ONVIF", DeviceProtocol.Zigbee2Mqtt => "zigbee2mqtt",
        _ => "Picture",
    };
}

/// <summary>
/// One dated horizon of the Site being edited: the date it applies from, the source it records and its points. Points are added by a
/// click on the chart, moved by dragging and fine-tuned in their fields; any edit makes the source "manual", since the points are no
/// longer those of the file they came from.
/// </summary>
public sealed class HorizonEditItem : ViewModelBase
{
    public const string ManualSource = "manual";

    private string _date;
    private string? _source;
    private IReadOnlyList<HorizonPointRow> _points = Array.Empty<HorizonPointRow>();

    public HorizonEditItem(string date, string? source, IEnumerable<HorizonPoint> points)
    {
        _date = date;
        _source = source;
        Points = points.OrderBy(p => p.AzimuthDeg).Select(p => new HorizonPointRow(Degrees(p.AzimuthDeg), Degrees(p.AltitudeDeg))).ToList();
        RemovePointCommand = new ParameterCommand(row =>
        {
            if (row is HorizonPointRow point)
                RemovePoint(point);
        });
        AddPointCommand = new ParameterCommand(_ => AddPointAt(NextGap(), Points.Count == 0 ? Site.DefaultMinAltitudeDeg : 0));
    }

    /// <summary>The date the horizon applies from, as typed (yyyy-MM-dd).</summary>
    public string Date { get => _date; set { if (Set(ref _date, value)) Raise(nameof(Label)); } }

    /// <summary>Where the points come from: the imported file, or "manual" once edited here; null when the file records none.</summary>
    public string? Source { get => _source; private set { if (Set(ref _source, value)) Raise(nameof(Label)); } }

    public string Label => $"From {_date} · {_points.Count} points · {Source ?? "source not recorded"}";

    public IReadOnlyList<HorizonPointRow> Points
    {
        get => _points;
        private set
        {
            if (!Set(ref _points, value))
                return;
            foreach (var row in value)
                row.PropertyChanged += (_, _) => Edited();
            Raise(nameof(ChartPoints));
            Raise(nameof(Label));
        }
    }

    /// <summary>The points whose fields hold numbers, for the chart; a field being typed is left out until it is a number.</summary>
    public IReadOnlyList<HorizonPoint> ChartPoints =>
        _points.Select(p => SettingRow.TryNumber(p.Azimuth, out var az) && SettingRow.TryNumber(p.Altitude, out var alt) ? new HorizonPoint(az, alt) : null)
            .OfType<HorizonPoint>().ToList();

    public ParameterCommand RemovePointCommand { get; }

    /// <summary>Adds a point in the middle of the widest stretch without one, to be moved from there.</summary>
    public ParameterCommand AddPointCommand { get; }

    /// <summary>Adds a point where the chart was clicked, rounded to a tenth of a degree and kept on the chart; points stay in azimuth order.</summary>
    public HorizonPointRow AddPointAt(double azimuthDeg, double altitudeDeg)
    {
        var row = new HorizonPointRow(Degrees(ClampAzimuth(azimuthDeg)), Degrees(ClampAltitude(altitudeDeg)));
        Points = _points.Append(row).OrderBy(r => SettingRow.TryNumber(r.Azimuth, out var az) ? az : double.MaxValue).ToList();
        Edited();
        return row;
    }

    /// <summary>Moves a point while it is dragged; the list keeps its order until the next add, so the fields do not jump.</summary>
    public void MovePoint(HorizonPointRow row, double azimuthDeg, double altitudeDeg)
    {
        row.Azimuth = Degrees(ClampAzimuth(azimuthDeg));
        row.Altitude = Degrees(ClampAltitude(altitudeDeg));
    }

    public void RemovePoint(HorizonPointRow row)
    {
        Points = _points.Where(p => !ReferenceEquals(p, row)).ToList();
        Edited();
    }

    /// <summary>A fingerprint of what would be written, to tell a change from the file.</summary>
    public string Print() => $"{_date};{_source};" + string.Join(",", _points.Select(p => $"{p.Azimuth}/{p.Altitude}"));

    private void Edited()
    {
        Source = ManualSource;
        Raise(nameof(ChartPoints));
        Raise(nameof(Points));
    }

    private double NextGap()
    {
        var azimuths = ChartPoints.Select(p => p.AzimuthDeg).OrderBy(a => a).ToList();
        if (azimuths.Count == 0)
            return 180;

        var gaps = azimuths.Zip(azimuths.Skip(1), (a, b) => (From: a, To: b)).Append((From: azimuths[^1], To: azimuths[0] + 360));
        var widest = gaps.OrderByDescending(g => g.To - g.From).First();
        return (widest.From + widest.To) / 2 % 360;
    }

    private static double ClampAzimuth(double value) => Math.Clamp(value, 0, 360);

    private static double ClampAltitude(double value) => Math.Clamp(value, 0, 90);

    public static string Degrees(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);
}

/// <summary>
/// The Sites editor of the Settings page (#145; docs/adr/0007). It edits the Site files in sites/ and their dated horizons in horizons/
/// of the data folder directly: what is shown is read from the files, a save writes them in place with unknown fields kept, and each is
/// read back with the loader the app uses, so the loader's messages are the validation. The editor catches what it can first (numbers,
/// dates, point ranges, one horizon per date) and nothing is written while anything is wrong. A Site is never renamed or deleted here:
/// its file name is its name, and removing a file is left to the owner.
/// </summary>
public sealed class SiteEditorViewModel : ViewModelBase, IProfileEditor
{
    public static readonly IReadOnlyList<string> PierChoices = new[] { "permanent", "portable" };
    public static readonly IReadOnlyList<string> SkyKindChoices = new[] { "none", "measuredSqm", "modelledSqm", "manualBortle" };

    /// <summary>The words the editor shows for the values the Site file keeps.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Words = new Avalonia.Data.Converters.FuncValueConverter<string?, string?>(value => value switch
    {
        "permanent" => "Permanent pier",
        "portable" => "Portable",
        "none" => "Not set",
        "measuredSqm" => "Measured SQM",
        "modelledSqm" => "Modelled SQM",
        "manualBortle" => "Bortle class",
        _ => value,
    });

    private static readonly string DefaultMinAltitude = Number(Site.DefaultMinAltitudeDeg);

    private readonly string _dataFolder;
    private readonly Action<string> _saved;
    private readonly Func<DateTimeOffset> _clock;
    private IReadOnlyList<string> _names;
    private string? _selected;
    private bool _isNew;
    private string? _message;
    private string _name = "", _latitude = "", _longitude = "", _elevation = "", _timeZone = "", _minAltitude = DefaultMinAltitude;
    private string _pier = "permanent", _skyKind = "none", _skyValue = "", _skySource = "";
    private (string Kind, string Value, string Source) _filedSky = ("none", "", "");
    private IReadOnlyList<HorizonEditItem> _horizons = Array.Empty<HorizonEditItem>();
    private HorizonEditItem? _selectedHorizon;
    private IReadOnlyList<LightDomeRow> _lightDomes = Array.Empty<LightDomeRow>();
    private readonly ICredentialStore? _credentials;
    private IReadOnlyList<SiteDeviceRow> _devices;
    private string? _loadedPrint, _loadedHorizons, _loadedFiles;

    /// <param name="saved">Called with the Site's name after a save, so the rest of the app can look again.</param>
    /// <param name="initial">The Site to show first: the one in use; the first file when null.</param>
    /// <param name="credentials">Where device logins are kept (the system's store); none in tests that do not need them.</param>
    public SiteEditorViewModel(string dataFolder, Action<string> saved, Func<DateTimeOffset> clock, string? initial = null,
        ICredentialStore? credentials = null)
    {
        _credentials = credentials;
        _devices = DeviceRows(null);
        _dataFolder = dataFolder;
        _saved = saved;
        _clock = clock;
        _names = DataLists.Names(dataFolder, "sites");
        NewCommand = new ParameterCommand(_ => StartNew());
        SaveCommand = new ParameterCommand(_ => Save());
        ReloadMapCommand = new AsyncRelayCommand(async () =>
        {
            if (ReloadMap is { } reload && !_isNew && _selected is { } name)
            {
                Message = "Reloading the map from OpenStreetMap…";
                Message = await reload(name);
            }
        });
        RevertCommand = new ParameterCommand(_ => Revert());
        ResetMinAltitudeCommand = new ParameterCommand(_ => MinAltitude = DefaultMinAltitude);
        ResetPierCommand = new ParameterCommand(_ => Pier = "permanent");
        ClearSkyCommand = new ParameterCommand(_ => SkyKind = "none");
        AddHorizonCommand = new ParameterCommand(_ => AddHorizon());
        AddLightDomeCommand = new ParameterCommand(_ => LightDomes = _lightDomes.Append(new LightDomeRow("", "", "30")).ToList());
        RemoveLightDomeCommand = new ParameterCommand(row => LightDomes = _lightDomes.Where(r => r != row).ToList());
        RemoveHorizonCommand = new ParameterCommand(item =>
        {
            if (item is HorizonEditItem horizon)
                RemoveHorizon(horizon);
        });
        ImportHorizonCommand = new AsyncRelayCommand(async () =>
        {
            if (PickHorizonFile is { } pick && await pick() is { } path)
                ImportHorizonFrom(path);
        });
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(IsDirty) or nameof(Message) or nameof(Names) or nameof(SelectedHorizon) or nameof(HasSelectedHorizon)))
                Raise(nameof(IsDirty));
        };
        Load(initial is not null && _names.Contains(initial) ? initial : _names.FirstOrDefault());
    }

    public string Tab => "Sites";

    private EditorSyncChoice? _syncChoice;

    /// <summary>Set while a sync changed this Site's file under unsaved edits (SYNC-025): Save waits for the pick.</summary>
    public EditorSyncChoice? SyncChoice { get => _syncChoice; private set { if (Set(ref _syncChoice, value)) Raise(nameof(HasSyncChoice)); } }

    public bool HasSyncChoice => _syncChoice is not null;

    /// <summary>Raised after the user picked a version, so the Save bar reports it.</summary>
    public event Action? SyncPicked;

    /// <summary>
    /// A sync changed files of the data folder (relative, forward slashes). When the Site's file or its horizons are among them: a form without
    /// unsaved edits shows the new files; one with unsaved edits keeps them and asks on Save which version to keep (SYNC-025).
    /// </summary>
    public void FilesReceived(IReadOnlyList<string> files, Func<string, Planner.Sync.SyncVersion?> lastChange)
    {
        if (_selected is not { } name || _isNew || !EditorSyncChoice.Touches(files, $"sites/{name}.json", $"horizons/{name}.json"))
            return;
        if (!IsDirty)
        {
            Load(name);
            return;
        }

        SyncChoice = new EditorSyncChoice($"Site {name}", lastChange(files.First(f => f.Equals($"sites/{name}.json", StringComparison.OrdinalIgnoreCase) || f.Equals($"horizons/{name}.json", StringComparison.OrdinalIgnoreCase))), KeepMine, TakeTheirs);
    }

    /// <summary>Reads the Site again when its files were changed outside Settings; a form with unsaved edits stays, and Save asks.</summary>
    public void ReloadIfChanged()
    {
        if (_selected is { } name && !IsDirty && FilesText(name) != _loadedFiles)
            Load(name);
    }

    /// <summary>The Site's file and its horizons as they are on the disk, to see a change made outside Settings; null when one cannot be read.</summary>
    private string? FilesText(string name)
    {
        try
        {
            return string.Join("\n", new[] { "sites", "horizons" }.Select(folder => Path.Combine(_dataFolder, folder, name + ".json"))
                .Select(path => File.Exists(path) ? File.ReadAllText(path) : ""));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void KeepMine()
    {
        SyncChoice = null;
        _loadedFiles = _selected is { } name ? FilesText(name) : null;   // the other version was seen and turned down
        _loadedHorizons = "\0";                           // the whole version is kept: the horizons too, even when unchanged here
        Save();
        SyncPicked?.Invoke();
    }

    private void TakeTheirs()
    {
        var name = _selected;
        var fromSync = _syncChoice?.IsFromSync ?? true;
        Load(name);
        Message = fromSync
            ? $"Took the other computer's version of Site {name}; your unsaved edits were dropped."
            : $"Took the file of Site {name}; your unsaved edits were dropped.";
        SyncPicked?.Invoke();
    }

    public void ClearMessage() => Message = null;

    public IReadOnlyList<string> Names { get => _names; private set => Set(ref _names, value); }

    public string? Selected
    {
        get => _selected;
        set
        {
            if (value is null || value == _selected && !_isNew)
                return;

            Load(value);
        }
    }

    /// <summary>The form holds a Site that has no file yet; its name can be typed.</summary>
    public bool IsNew { get => _isNew; private set { if (Set(ref _isNew, value)) Raise(nameof(NameIsEditable)); } }

    public bool NameIsEditable => _isNew;

    public bool HasForm => _isNew || _selected is not null;

    public ParameterCommand NewCommand { get; }

    public ParameterCommand SaveCommand { get; }

    /// <summary>
    /// Reload map (#218): the saved Site's map tiles already kept are asked again from OpenStreetMap, conditionally; the result in
    /// words. Set by the main view model, which has the tile cache; null hides the button.
    /// </summary>
    public Func<string, Task<string>>? ReloadMap
    {
        get => _reloadMap;
        set { _reloadMap = value; Raise(nameof(CanReloadMap)); }
    }

    private Func<string, Task<string>>? _reloadMap;

    public bool CanReloadMap => _reloadMap is not null;

    public AsyncRelayCommand ReloadMapCommand { get; }

    public ParameterCommand RevertCommand { get; }

    public ParameterCommand ResetMinAltitudeCommand { get; }

    public ParameterCommand ResetPierCommand { get; }

    public ParameterCommand ClearSkyCommand { get; }

    public ParameterCommand AddHorizonCommand { get; }

    public ParameterCommand RemoveHorizonCommand { get; }

    /// <summary>Asks for a horizon file (a NINA .hrz or a Theodolite log) and imports it as a new dated horizon.</summary>
    public AsyncRelayCommand ImportHorizonCommand { get; }

    /// <summary>Opens the system file picker; set by the app, which has the window. Null in tests, which import by path.</summary>
    public Func<Task<string?>>? PickHorizonFile { get; set; }

    public string? Message { get => _message; private set => Set(ref _message, value); }

    public string Name { get => _name; set => Set(ref _name, value); }

    /// <summary>The Site's photo landscape, whose skyline the horizon chart draws under the edited line (#296); null without one.</summary>
    public StellariumLandscape? Landscape { get => _landscape; private set => Set(ref _landscape, value); }

    private StellariumLandscape? _landscape;

    /// <summary>Degrees, north positive.</summary>
    public string Latitude { get => _latitude; set => Set(ref _latitude, value); }

    /// <summary>Degrees, east positive.</summary>
    public string Longitude { get => _longitude; set => Set(ref _longitude, value); }

    /// <summary>Metres above sea level.</summary>
    public string Elevation { get => _elevation; set => Set(ref _elevation, value); }

    /// <summary>An IANA time zone such as Europe/Prague.</summary>
    public string TimeZone { get => _timeZone; set => Set(ref _timeZone, value); }

    /// <summary>The time zones offered while typing; any IANA name the system knows is accepted.</summary>
    public static IReadOnlyList<string> TimeZoneChoices { get; } = TimeZoneInfo.GetSystemTimeZones()
        .Select(z => TimeZoneInfo.TryConvertWindowsIdToIanaId(z.Id, out var iana) ? iana : z.Id)
        .Where(id => id.Contains('/'))
        .Append("Europe/Prague")
        .Distinct()
        .OrderBy(id => id, StringComparer.Ordinal)
        .ToList();

    /// <summary>The flat minimum altitude in degrees, used on the nights no dated horizon applies.</summary>
    public string MinAltitude { get => _minAltitude; set { if (Set(ref _minAltitude, value)) Raise(nameof(MinAltitudeSource)); } }

    public string MinAltitudeSource => SettingRow.TryNumber(_minAltitude, out var v) && v == Site.DefaultMinAltitudeDeg ? "default" : "manual";

    public string Pier { get => _pier; set { if (Set(ref _pier, value)) Raise(nameof(PierSource)); } }

    public string PierSource => _pier == "permanent" ? "default" : "manual";

    /// <summary>The kind of sky darkness in the file, or "none".</summary>
    public string SkyKind { get => _skyKind; set { if (Set(ref _skyKind, value)) SkyEdited(); } }

    public string SkyValue { get => _skyValue; set { if (Set(ref _skyValue, value)) SkyEdited(); } }

    /// <summary>The source the file gives the sky darkness (computed, files, station, manual); "manual" once it is changed here.</summary>
    public string SkySource { get => _skySource; private set => Set(ref _skySource, value); }

    public bool HasSky => _skyKind != "none";

    public IReadOnlyList<HorizonEditItem> Horizons
    {
        get => _horizons;
        private set
        {
            if (!Set(ref _horizons, value))
                return;
            foreach (var item in value)
                item.PropertyChanged += (_, _) => Raise(nameof(IsDirty));
            Raise(nameof(HasHorizons));
        }
    }

    public bool HasHorizons => _horizons.Count > 0;

    /// <summary>The glows of light pollution over the horizon (#215), shown on the Site page; the plan does not use them.</summary>
    public IReadOnlyList<LightDomeRow> LightDomes
    {
        get => _lightDomes;
        private set
        {
            if (!Set(ref _lightDomes, value))
                return;
            foreach (var row in value)
                row.PropertyChanged += (_, _) => Raise(nameof(IsDirty));
        }
    }

    public ParameterCommand AddLightDomeCommand { get; }

    /// <summary>The Site's power control, camera and all-sky camera (#227), always the three places; shown on the Site page only.</summary>
    public IReadOnlyList<SiteDeviceRow> Devices
    {
        get => _devices;
        private set
        {
            if (!Set(ref _devices, value))
                return;
            foreach (var row in value)
                row.PropertyChanged += (_, _) => Raise(nameof(IsDirty));
        }
    }

    private IReadOnlyList<SiteDeviceRow> DeviceRows(IReadOnlyList<SiteDevice>? devices, string? site = null)
    {
        SiteDevice? Of(SiteDeviceRole role) => devices?.FirstOrDefault(d => d.Role == role);
        var rows = new[]
        {
            new SiteDeviceRow(SiteDeviceRole.Power, "Site power", "for example Shelly", Of(SiteDeviceRole.Power)),
            new SiteDeviceRow(SiteDeviceRole.Camera, "Site camera", "for example Reolink", Of(SiteDeviceRole.Camera)),
            new SiteDeviceRow(SiteDeviceRole.AllSky, "All-sky camera", "for example indi-allsky", Of(SiteDeviceRole.AllSky)),
            new SiteDeviceRow(SiteDeviceRole.Light, "Site light", "for example a Zigbee LED; address: the MQTT broker", Of(SiteDeviceRole.Light)),
        };
        if (site is not null)
            _ = ShowPasswordStatesAsync(site, rows);
        return rows;
    }

    /// <summary>Asks the store which of the Site's devices have a password on this machine; the secret itself is not kept.</summary>
    private async Task ShowPasswordStatesAsync(string site, IReadOnlyList<SiteDeviceRow> rows)
    {
        if (_credentials is null)
            return;
        foreach (var row in rows.Where(r => r.HasLogin))
            row.PasswordState = (await _credentials.GetAsync(DeviceLogin.Key(site, row.Role))).State;
    }

    /// <summary>
    /// After the Site file is written: a typed password replaces the stored one, an empty field keeps it, and a device without a user
    /// name (or a place without a device) keeps none. A store that refuses is said, and the Site file stays saved.
    /// </summary>
    private async Task StoreLoginsAsync(string site, IReadOnlyList<(SiteDeviceRole Role, string Title, bool HasLogin, string Password)> logins)
    {
        if (_credentials is null)
            return;

        var problems = new List<string>();
        foreach (var login in logins)
        {
            var key = DeviceLogin.Key(site, login.Role);
            if (!login.HasLogin)
                await _credentials.RemoveAsync(key);
            else if (login.Password.Length > 0)
                switch (await _credentials.SetAsync(key, login.Password))
                {
                    case SecretWrite.Unavailable:
                        problems.Add($"{login.Title}: the password was not kept, the credential store ({_credentials.Name}) is unavailable.");
                        break;
                    case SecretWrite.TooLong:
                        problems.Add($"{login.Title}: the password was not kept, it is longer than {CredentialKeys.MaxSecretLength} characters.");
                        break;
                }
        }

        if (problems.Count > 0)
            Message += " " + string.Join(" ", problems);
        if (_selected == site)
            await ShowPasswordStatesAsync(site, _devices);
    }

    public ParameterCommand RemoveLightDomeCommand { get; }

    /// <summary>The horizon whose points the chart and the fields show.</summary>
    public HorizonEditItem? SelectedHorizon { get => _selectedHorizon; set { if (Set(ref _selectedHorizon, value)) Raise(nameof(HasSelectedHorizon)); } }

    public bool HasSelectedHorizon => _selectedHorizon is not null;

    /// <summary>The form differs from the files it shows, or is a new Site not yet saved (#129: the Settings Save bar shows it).</summary>
    public bool IsDirty => _isNew || (_selected is not null && _loadedPrint is not null && (Print() != _loadedPrint || HorizonsPrint() != _loadedHorizons));

    public bool SaveNow()
    {
        Save();
        return !IsDirty;
    }

    public void Revert() => Load(_selected);

    /// <summary>Reads a horizon file and adds it as a new dated horizon (from the date the log gives, else today); nothing is written yet.</summary>
    public void ImportHorizonFrom(string path)
    {
        try
        {
            var imported = HorizonImport.Parse(File.ReadAllText(path));
            var date = imported.SuggestedDate ?? Today();
            var item = new HorizonEditItem(Date(date), $"{imported.Format}: {Path.GetFileName(path)}", imported.Points);
            Horizons = _horizons.Append(item).ToList();
            SelectedHorizon = item;
            var warnings = imported.Warnings.Count > 0 ? " " + string.Join("; ", imported.Warnings) + "." : "";
            Message = $"Imported a {imported.Format}, {imported.Summary}, from {Date(date)}.{warnings} Save to keep it.";
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Message = "Nothing was imported: " + ex.Message;
        }
    }

    private void AddHorizon()
    {
        // A new horizon starts as a copy of the chosen one (a changed skyline is usually a small edit), else flat at the minimum altitude.
        var flat = SettingRow.TryNumber(_minAltitude, out var min) ? min : Site.DefaultMinAltitudeDeg;
        var points = _selectedHorizon?.ChartPoints is { Count: > 0 } chosen
            ? chosen
            : new[] { 0.0, 90, 180, 270 }.Select(az => new HorizonPoint(az, flat)).ToList();
        var item = new HorizonEditItem(_selectedHorizon?.Date ?? Date(Today()), HorizonEditItem.ManualSource, points);
        Horizons = _horizons.Append(item).ToList();
        SelectedHorizon = item;
        Message = "A new horizon: set the date it applies from and edit its points, then save.";
    }

    private void RemoveHorizon(HorizonEditItem item)
    {
        Horizons = _horizons.Where(h => !ReferenceEquals(h, item)).ToList();
        if (ReferenceEquals(_selectedHorizon, item))
            SelectedHorizon = _horizons.LastOrDefault();
        Raise(nameof(IsDirty));
    }

    private DateOnly Today()
    {
        var now = _clock();
        try
        {
            return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(_timeZone.Trim())).DateTime);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return DateOnly.FromDateTime(now.UtcDateTime);
        }
    }

    private void SkyEdited()
    {
        Raise(nameof(HasSky));
        SkySource = (_skyKind, _skyValue) == (_filedSky.Kind, _filedSky.Value) ? _filedSky.Source : _skyKind == "none" ? "" : "manual";
    }

    private string Print() => string.Join("|", _name, _latitude, _longitude, _elevation, _timeZone, _minAltitude, _pier, _skyKind, _skyValue,
        string.Join(",", _lightDomes.Select(d => d.Print())), string.Join(",", _devices.Select(d => d.Print())));

    private string HorizonsPrint() => string.Join("||", _horizons.Select(h => h.Print()));

    private static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string KindName(SkyDarknessKind kind) => kind switch
    {
        SkyDarknessKind.MeasuredSqm => "measuredSqm", SkyDarknessKind.ModelledSqm => "modelledSqm", _ => "manualBortle",
    };

    /// <summary>Shows a Site and its horizons from their files; nothing when the name is null or a file cannot be read (the message says why).</summary>
    private void Load(string? name)
    {
        SyncChoice = null;
        IsNew = false;
        _selected = name;
        Raise(nameof(Selected));
        Raise(nameof(HasForm));
        if (name is null)
            return;

        Landscape = null;
        _loadedFiles = FilesText(name);
        try
        {
            var site = SiteFile.Parse(File.ReadAllText(Path.Combine(_dataFolder, "sites", name + ".json")));
            Name = name;
            Latitude = Number(site.LatitudeDeg);
            Longitude = Number(site.LongitudeDeg);
            Elevation = Number(site.ElevationM);
            TimeZone = site.TimeZone;
            MinAltitude = Number(site.MinAltitudeDeg);
            Pier = site.Pier == PierType.Portable ? "portable" : "permanent";
            LightDomes = (site.LightDomes ?? Array.Empty<LightDome>()).Select(d => new LightDomeRow(d.Name, Number(d.AzimuthDeg), Number(d.WidthDeg))).ToList();
            Devices = DeviceRows(site.Devices, site.Name);
            Landscape = StellariumLandscapes.Find(_dataFolder, site);
            _filedSky = site.SkyDarkness is { } sky
                ? (KindName(sky.Value.Kind), Number(sky.Value.Value), sky.Source.ToString().ToLowerInvariant())
                : ("none", "", "");
            _skyKind = _filedSky.Kind;
            _skyValue = _filedSky.Value;
            Raise(nameof(SkyKind));
            Raise(nameof(SkyValue));
            SkyEdited();
            Message = null;
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Message = $"{Path.Combine(_dataFolder, "sites", name + ".json")}: {ex.Message}";
        }

        try
        {
            Horizons = HorizonFile.Entries(_dataFolder, name)
                .Select(e => new HorizonEditItem(Date(e.Horizon.EffectiveFrom), e.Source, e.Horizon.Points)).ToList();
        }
        catch (DataFileException ex)
        {
            Horizons = Array.Empty<HorizonEditItem>();
            Message = (Message is null ? "" : Message + " ") + ex.Message;
        }

        SelectedHorizon = _horizons.LastOrDefault();
        _loadedPrint = Print();
        _loadedHorizons = HorizonsPrint();
        Raise(nameof(IsDirty));
    }

    /// <summary>
    /// The IANA zone of this computer for a new Site (#394). Windows names a zone by offset rules ("Central Europe Standard Time"), which
    /// many IANA zones share, so the id alone maps to the first of them (Europe/Budapest); the computer's region picks the right one
    /// (CZ gives Europe/Prague). An IANA id (Linux, macOS) is used as it is. When no zone is found, the fallback is used: the zone of the Site shown until now.
    /// </summary>
    public static string SystemTimeZone(string localId, string region, string? fallback)
    {
        if (localId.Contains('/'))
            return localId;
        if (region.Length == 2 && System.TimeZoneInfo.TryConvertWindowsIdToIanaId(localId, region, out var byRegion) && byRegion is { Length: > 0 })
            return byRegion;
        if (System.TimeZoneInfo.TryConvertWindowsIdToIanaId(localId, out var any) && any is { Length: > 0 })
            return any;
        return fallback ?? "";
    }

    private void StartNew()
    {
        SyncChoice = null;
        IsNew = true;
        _selected = null;
        Raise(nameof(Selected));
        Raise(nameof(HasForm));
        Name = Latitude = Longitude = Elevation = "";
        TimeZone = SystemTimeZone(System.TimeZoneInfo.Local.Id, System.Globalization.RegionInfo.CurrentRegion.TwoLetterISORegionName, _timeZone);   // the zone of the Site shown until now is the fallback
        MinAltitude = DefaultMinAltitude;
        Pier = "permanent";
        LightDomes = Array.Empty<LightDomeRow>();
        Landscape = null;
        Devices = DeviceRows(null);
        _filedSky = ("none", "", "");
        SkyKind = "none";
        SkyValue = "";
        Horizons = Array.Empty<HorizonEditItem>();
        SelectedHorizon = null;
        Message = "A new Site: fill in the fields and save. The name becomes the file name.";
    }

    private static double? Read(string label, string text, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            problems.Add($"{label} is empty.");
            return null;
        }

        if (!SettingRow.TryNumber(text, out var number))
        {
            problems.Add($"{label} must be a number.");
            return null;
        }

        return number;
    }

    private List<HorizonEntry> ReadHorizons(List<string> problems)
    {
        var entries = new List<HorizonEntry>();
        foreach (var item in _horizons)
        {
            if (!DateOnly.TryParseExact(item.Date.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                problems.Add($"Horizon date '{item.Date}' is not a date; use yyyy-MM-dd.");
                continue;
            }

            if (item.Points.Count == 0)
            {
                problems.Add($"Horizon from {Date(date)} has no points.");
                continue;
            }

            var points = new List<HorizonPoint>();
            foreach (var (row, index) in item.Points.Select((r, i) => (r, i + 1)))
            {
                var where = $"Horizon from {Date(date)}, point {index}";
                if (!SettingRow.TryNumber(row.Azimuth, out var az) || az < 0 || az > 360)
                    problems.Add($"{where}: azimuth must be from 0 to 360.");
                else if (!SettingRow.TryNumber(row.Altitude, out var alt) || alt < 0 || alt > 90)
                    problems.Add($"{where}: altitude must be from 0 to 90.");
                else
                    points.Add(new HorizonPoint(az, alt));
            }

            entries.Add(new HorizonEntry(new Horizon(date, points), item.Source));
        }

        foreach (var twice in entries.GroupBy(e => e.Horizon.EffectiveFrom).Where(g => g.Count() > 1))
            problems.Add($"Two horizons are from {Date(twice.Key)}; each date may have one horizon.");
        return entries;
    }

    private void Save()
    {
        if (_syncChoice is { } choice)
        {
            Message = $"Nothing was saved: {choice.What} was changed {(choice.IsFromSync ? "on another computer" : "outside Settings")} since you opened it; choose a version on the Sites tab.";
            return;
        }

        if (!_isNew && _selected is { } open && FilesText(open) != _loadedFiles)
        {
            try
            {
                SiteFile.RefuseNewer(_dataFolder, open);         // neither version could be saved: the reason is said, not asked about
            }
            catch (DataFileException ex)
            {
                Message = "Nothing was saved: " + ex.Message;
                return;
            }

            SyncChoice = EditorSyncChoice.ForFile($"Site {open}", KeepMine, TakeTheirs);
            Message = $"Nothing was saved: Site {open} was changed outside Settings since you opened it; choose a version on the Sites tab.";
            return;
        }

        var problems = new List<string>();
        var latitude = Read("Latitude", _latitude, problems);
        var longitude = Read("Longitude", _longitude, problems);
        var elevation = Read("Elevation", _elevation, problems);
        var minAltitude = string.IsNullOrWhiteSpace(_minAltitude) ? Site.DefaultMinAltitudeDeg : Read("Minimum altitude", _minAltitude, problems);
        if (string.IsNullOrWhiteSpace(_timeZone))
            problems.Add("Time zone is empty.");

        Sourced<SkyDarkness>? sky = null;
        if (_skyKind != "none")
        {
            if (string.IsNullOrWhiteSpace(_skyValue))
                problems.Add("Sky darkness needs a value.");
            else if (Read("Sky darkness", _skyValue, problems) is { } value)
            {
                var kind = _skyKind switch
                {
                    "measuredSqm" => SkyDarknessKind.MeasuredSqm, "modelledSqm" => SkyDarknessKind.ModelledSqm, _ => SkyDarknessKind.ManualBortle,
                };
                var source = _skySource switch { "computed" => Source.Computed, "files" => Source.Files, "station" => Source.Station, _ => Source.Manual };
                sky = new Sourced<SkyDarkness>(new SkyDarkness(kind, value), source);
            }
        }

        var horizons = ReadHorizons(problems);
        var domes = new List<LightDome>();
        foreach (var (row, index) in _lightDomes.Select((r, i) => (r, i + 1)))
        {
            var where = $"Light dome {index}";
            if (string.IsNullOrWhiteSpace(row.Name))
                problems.Add($"{where} needs a name.");
            else if (!SettingRow.TryNumber(row.Azimuth, out var az) || az < 0 || az > 360)
                problems.Add($"{where}: azimuth must be from 0 to 360.");
            else if (!SettingRow.TryNumber(row.Width, out var width) || width < 1 || width > 360)
                problems.Add($"{where}: width must be from 1 to 360.");
            else
                domes.Add(new LightDome(row.Name.Trim(), az, width));
        }

        var devices = _devices.Select(d => d.Read(problems)).OfType<SiteDevice>().ToList();

        if (problems.Count > 0)
        {
            Message = "Nothing was saved: " + string.Join(" ", problems);
            return;
        }

        var site = new Site(
            _name.Trim(), latitude!.Value, longitude!.Value, elevation!.Value, _timeZone.Trim(), minAltitude!.Value, sky,
            _pier == "portable" ? PierType.Portable : PierType.Permanent, LightDomes: domes, Devices: devices);
        string path;
        try
        {
            path = SiteFile.Write(_dataFolder, site, create: _isNew);
        }
        catch (DataFileException ex)
        {
            Message = "Nothing was saved: " + ex.Message;
            return;
        }

        // Device passwords go to this machine's credential store, never the Site file. Taken now: loading the saved Site clears the fields.
        var logins = _devices.Select(row => (row.Role, row.Title, row.HasLogin, row.Password)).ToList();

        // The horizons are written only when they changed, so a Site without horizons gets no empty horizon file. They were checked
        // above, so a refusal here is a file problem (damaged, newer schema, no access), and the form keeps them for another try.
        var horizonsChanged = HorizonsPrint() != (_isNew ? "" : _loadedHorizons);
        string? horizonProblem = null;
        try
        {
            if (horizonsChanged)
                path += $" and {HorizonFile.Write(_dataFolder, site.Name, horizons)}";
        }
        catch (DataFileException ex)
        {
            horizonProblem = ex.Message;
        }

        Names = DataLists.Names(_dataFolder, "sites");
        if (horizonProblem is null)
        {
            Load(site.Name);
            Message = $"Saved {path}.";
        }
        else
        {
            var kept = _horizons;
            var chosen = _selectedHorizon;
            Load(site.Name);
            Horizons = kept;
            SelectedHorizon = chosen;
            Message = $"Saved {path}; the horizons were not saved: {horizonProblem}";
        }

        _ = StoreLoginsAsync(site.Name, logins);
        _saved(site.Name);
    }
}
