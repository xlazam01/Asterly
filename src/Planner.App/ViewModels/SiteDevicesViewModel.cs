using Avalonia.Media.Imaging;
using Planner.Core;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>What the Site page's device cards talk to; tests give fakes, the app the real clients.</summary>
public sealed record SiteDeviceClients(ShellyClient Shelly, PictureFeedClient Pictures, OnvifClient Onvif, ICredentialStore Credentials,
    Zigbee2MqttClient? Zigbee = null);

/// <summary>
/// The Site's devices live on the Site page (#227, owner 2026-10-31): the pier power as an on/off switch, the site camera's stream (with
/// pan, tilt and zoom when it speaks ONVIF and has them) and the all-sky camera's latest picture. They are asked only while the Site page
/// is shown (<see cref="Active"/>), so Asterly makes no device call elsewhere. The user name comes from the Site file, the password from the
/// system's credential store; a device whose password is missing or cannot be read is not called, and says so.
/// </summary>
public sealed class SiteDevicesViewModel : ViewModelBase
{
    private readonly SiteDeviceClients? _clients;
    private string? _site;
    private bool _active;

    public SiteDevicesViewModel(SiteDeviceClients? clients) => _clients = clients;

    public PowerDeviceViewModel? Power { get; private set; }

    public CameraDeviceViewModel? Camera { get; private set; }

    public PictureDeviceViewModel? AllSky { get; private set; }

    /// <summary>The light at the pier (#233), switched like the power and shown on the same tile.</summary>
    public PowerDeviceViewModel? Light { get; private set; }

    /// <summary>Whether any place has a device, so the page shows the device row at all.</summary>
    public bool HasAny => Power is not null || Camera is not null || AllSky is not null || Light is not null;

    /// <summary>The Site page is shown: the devices are asked; hidden: every poll and stream stops.</summary>
    public bool Active
    {
        get => _active;
        set
        {
            if (!Set(ref _active, value))
                return;
            foreach (var device in All)
                device.SetActive(value);
        }
    }

    private IEnumerable<DeviceViewModel> All => new DeviceViewModel?[] { Power, Camera, AllSky, Light }.OfType<DeviceViewModel>();

    /// <summary>Shows the Site's devices; the same Site and devices keep the cards (and their streams) as they are.</summary>
    public void Show(string? site, IReadOnlyList<SiteDevice>? devices)
    {
        SiteDevice? Of(SiteDeviceRole role) => devices?.FirstOrDefault(d => d.Role == role);
        if (site == _site && Same(Power, Of(SiteDeviceRole.Power)) && Same(Camera, Of(SiteDeviceRole.Camera)) && Same(AllSky, Of(SiteDeviceRole.AllSky))
            && Same(Light, Of(SiteDeviceRole.Light)))
            return;

        foreach (var device in All)
            device.SetActive(false);
        _site = site;
        Power = site is not null && Of(SiteDeviceRole.Power) is { } power ? new PowerDeviceViewModel(site, power, _clients) : null;
        Camera = site is not null && Of(SiteDeviceRole.Camera) is { } camera ? new CameraDeviceViewModel(site, camera, _clients) : null;
        AllSky = site is not null && Of(SiteDeviceRole.AllSky) is { } allSky ? new PictureDeviceViewModel(site, allSky, _clients) : null;
        Light = site is not null && Of(SiteDeviceRole.Light) is { } light
            ? new PowerDeviceViewModel(site, light, _clients) { FedBy = light.PoweredBy == SiteDeviceRole.Power ? Power : null }
            : null;
        Raise(nameof(Power));
        Raise(nameof(Light));
        Raise(nameof(Camera));
        Raise(nameof(AllSky));
        Raise(nameof(HasAny));
        if (_active)
            foreach (var device in All)
                device.SetActive(true);
    }

    private static bool Same(DeviceViewModel? shown, SiteDevice? device) => shown?.Device == device;
}

/// <summary>A device card: the device as named in Settings, its state in words and as a mark, and the last problem.</summary>
public abstract class DeviceViewModel : ViewModelBase
{
    private string _state = "not connected";
    private SignalLevel? _level;
    private CancellationTokenSource? _running;
    private DateTime? _answeredUtc;
    private bool _failed, _live, _noPower;

    protected DeviceViewModel(string site, SiteDevice device, SiteDeviceClients? clients)
    {
        Site = site;
        Device = device;
        Clients = clients;
    }

    public string Site { get; }

    public SiteDevice Device { get; }

    /// <summary>The clock the chip's age uses; tests set it.</summary>
    public Func<DateTime> UtcNow { get; init; } = () => DateTime.UtcNow;

    /// <summary>How often the device is asked; the chip turns ▲ a little after this passes (#379).</summary>
    protected virtual TimeSpan CheckEvery => TimeSpan.FromSeconds(30);

    /// <summary>
    /// The device chip (#379): ● answering, ▲ stale, ✕ no answer, with the age of the last answer. Reachability only; a switch's on or
    /// off is <see cref="PowerDeviceViewModel.SwitchWord"/>. A stream that shows new frames is "● live".
    /// </summary>
    public DeviceChip Chip => _noPower ? NoPowerChip : _live ? DeviceChip.Live() : DeviceChip.Of(_answeredUtc, _failed, CheckEvery + TimeSpan.FromSeconds(5), UtcNow());

    public string ChipText => Chip.Text;

    /// <summary>#429: the device hangs on a power that is off, so its silence is expected: "○ no power", hollow, not ✕.</summary>
    public static readonly DeviceChip NoPowerChip = new(DeviceLink.NotChecked, null, "no power");

    /// <summary>Whether the card shows "no power" (#429) rather than an answer or a failure.</summary>
    public bool NoPower => _noPower;

    protected void Answered()
    {
        _answeredUtc = UtcNow();
        _failed = false;
        SetNoPower(false);
        RaiseChip();
    }

    /// <summary>#429: the power the device hangs on is off: said in a neutral style, the chip ○ "no power", the mark hollow.</summary>
    protected void Unpowered(string state)
    {
        State = state;
        Level = null;
        _failed = false;
        _live = false;
        SetNoPower(true);
        RaiseChip();
    }

    private void SetNoPower(bool noPower)
    {
        if (_noPower == noPower)
            return;
        _noPower = noPower;
        Raise(nameof(NoPower));
    }

    protected void SetLive(bool live)
    {
        _live = live;
        if (live)
        {
            _failed = false;
            _answeredUtc = UtcNow();
        }
        RaiseChip();
    }

    /// <summary>A stream that stopped: ✕ at once, as a refused request is.</summary>
    protected void MarkNoAnswer()
    {
        _failed = true;
        _live = false;
        RaiseChip();
    }

    protected void RaiseChip()
    {
        Raise(nameof(Chip));
        Raise(nameof(ChipText));
    }

    /// <summary>Re-reads the age: called every second while the page is shown, so ● turns ▲ and then ✕ with no new answer.</summary>
    internal void TickChip() => RaiseChip();

    protected SiteDeviceClients? Clients { get; }

    public string Name => Device.Name;

    public string Kind => Device.Kind;

    public string Address => Device.Address;

    public string? WebAddress => Device.WebAddress;

    /// <summary>The state in words: "on", "updated 21:40", "live", "did not answer", "not connected".</summary>
    public string State { get => _state; protected set => Set(ref _state, value); }

    /// <summary>Green when it works, red when it does not answer or refuses the login, none (hollow) while not connected.</summary>
    public SignalLevel? Level { get => _level; protected set => Set(ref _level, value); }

    /// <summary>The login read from the store when the card was switched on; null when the device needs none.</summary>
    protected DeviceLogin? Login { get; private set; }

    /// <summary>Starts or stops one card on its own, as the Site page does for all of them; for tests.</summary>
    public void SetActiveForTests(bool active) => SetActive(active);

    internal void SetActive(bool active)
    {
        _running?.Cancel();
        _running = null;
        if (!active || Clients is null)
        {
            Stopped();
            return;
        }

        _running = new CancellationTokenSource();
        _ = StartAsync(_running.Token);
    }

    private async Task StartAsync(CancellationToken token)
    {
        DeviceLoginRead read;
        try
        {
            read = await DeviceLogin.ReadAsync(Clients!.Credentials, Site, Device, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (token.IsCancellationRequested)
            return;
        Login = read.Login;
        if (!read.CanCall)
        {
            // No call without the password: a wrong login counts toward a device's lockout.
            State = read.Problem!;
            Level = SignalLevel.Red;
            _failed = true;
            RaiseChip();
            return;
        }

        _ = TickAsync(token);
        await RunAsync(token);
    }

    private async Task TickAsync(CancellationToken token)
    {
        while (await WaitAsync(TimeSpan.FromSeconds(1), token))
            TickChip();
    }

    /// <summary>Runs while the page is shown; returns when the token is cancelled.</summary>
    protected abstract Task RunAsync(CancellationToken token);

    protected virtual void Stopped()
    {
        State = "not connected";
        Level = null;
        _answeredUtc = null;
        _failed = false;
        _live = false;
        SetNoPower(false);
        RaiseChip();
    }

    protected void Failed(Exception ex)
    {
        State = ex is DeviceException ? ex.Message : "did not answer";
        Level = SignalLevel.Red;
        _failed = true;
        _live = false;
        SetNoPower(false);
        RaiseChip();
    }

    /// <summary>Waits, and says false when the page was left meanwhile.</summary>
    protected static async Task<bool> WaitAsync(TimeSpan delay, CancellationToken token)
    {
        try
        {
            await Task.Delay(delay, token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}

/// <summary>
/// A switch at the pier: the pier power (Shelly) or the pier light (zigbee2mqtt, #233). On or off, asked every 10 s while the Site page is
/// shown. Switching on is one click; switching the power off asks again first, as it cuts the mount, camera and PC at the pier; the light
/// switches off at once. Details (#233) say what the output is, its state and since when Asterly has seen it so, and when it was last switched
/// from Asterly; both times are this machine's and start when Asterly starts watching.
/// A light behind the pier power (#429, <see cref="SiteDevice.PoweredBy"/>) that does not answer while that power is off, or within
/// <see cref="WakeUpGrace"/> after it came on, shows "no power" in a neutral style; it is asked on every poll all the same, and its first
/// answer brings the card back by itself.
/// </summary>
public sealed class PowerDeviceViewModel : DeviceViewModel
{
    public static readonly TimeSpan PollEvery = TimeSpan.FromSeconds(10);

    /// <summary>How long a light may take to answer after its power came on (it has to start and rejoin the Zigbee network).</summary>
    public static readonly TimeSpan DefaultWakeUpGrace = TimeSpan.FromSeconds(60);

    /// <summary>How often the switch is asked; 10 s, tests shorten it.</summary>
    public TimeSpan CheckInterval { get; init; } = PollEvery;

    /// <summary>After the power it hangs on came on, how long the light's silence still counts as "no power" rather than a fault.</summary>
    public TimeSpan WakeUpGrace { get; init; } = DefaultWakeUpGrace;

    protected override TimeSpan CheckEvery => CheckInterval;

    private readonly PowerDeviceViewModel? _fedBy;
    private DateTime? _cameOnUtc;

    /// <summary>
    /// The power this switch hangs on (#429): the pier power card for a light whose Site file says <c>"poweredBy": "power"</c>, else null.
    /// When that power is seen switching off, the light shows "no power" at once.
    /// </summary>
    public PowerDeviceViewModel? FedBy
    {
        get => _fedBy;
        init
        {
            _fedBy = value;
            if (value is not null)
                value.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName != nameof(IsOn))
                        return;
                    if (value.IsOn == false && !NoPower)
                        ShowNoPower();
                    Raise(nameof(SwitchWord));
                };
        }
    }

    /// <summary>Why a switch behind this power cannot answer now, or null when it should: off, or on only since less than the grace.</summary>
    internal string? NoPowerReason(DateTime nowUtc, TimeSpan grace) => _isOn switch
    {
        false => "Site power is off",
        true when _cameOnUtc is { } at && nowUtc - at < grace => "Site power just came on; waiting for the light",
        _ => null,
    };

    private string? WhyNoPower() => _fedBy?.NoPowerReason(UtcNow(), WakeUpGrace);

    private void ShowNoPower()
    {
        if (WhyNoPower() is not { } reason)
            return;
        IsOn = null;
        _since = null;
        Unpowered(reason);
        Raise(nameof(SwitchWord));
        Raise(nameof(Details));
    }

    /// <summary>
    /// The switch on its own, apart from the chip (#379): "on", "off", or "unknown" while the device has not answered. A light whose power
    /// is off is off: "off (no power)", so the card does not say "no power" and "unknown" at once (#429).
    /// </summary>
    public string SwitchWord => _isOn is { } on ? (on ? "on" : "off") : NoPower && _fedBy?.IsOn == false ? "off (no power)" : "unknown";

    /// <summary>The clock the details use; tests set it.</summary>
    public Func<DateTime> Now { get; init; } = () => DateTime.Now;

    private bool? _isOn;
    private bool _confirmingOff;
    private bool _busy;
    private bool _showDetails;
    private DateTime? _since;
    private DateTime? _switched;

    public PowerDeviceViewModel(string site, SiteDevice device, SiteDeviceClients? clients) : base(site, device, clients)
    {
        SwitchOnCommand = new AsyncRelayCommand(() => SwitchAsync(true));
        AskSwitchOffCommand = new ParameterCommand(_ =>
        {
            if (IsLight)
                SwitchOffCommand!.Execute(null);
            else
                ConfirmingOff = true;
        });
        SwitchOffCommand = new AsyncRelayCommand(() => SwitchAsync(false));
        CancelCommand = new ParameterCommand(_ => ConfirmingOff = false);
        ToggleDetailsCommand = new ParameterCommand(_ => ShowDetails = !ShowDetails);
    }

    /// <summary>The pier light rather than the pier power: no second step to switch it off.</summary>
    public bool IsLight => Device.Role == SiteDeviceRole.Light;

    /// <summary>#380: the id the card's open state is kept under; the light and the power output are different cards.</summary>
    public string CardId => IsLight ? "site.light" : "site.power";

    /// <summary>The card's heading.</summary>
    public string Title => IsLight ? "Site light" : "Site power";

    public ParameterCommand ToggleDetailsCommand { get; }

    public bool ShowDetails
    {
        get => _showDetails;
        private set
        {
            if (Set(ref _showDetails, value))
                Raise(nameof(Details));
        }
    }

    /// <summary>The details lines: the output, its state and since when, the last switch from Asterly.</summary>
    public IReadOnlyList<string> Details
    {
        get
        {
            var output = Device.ProtocolOrDefault == DeviceProtocol.Zigbee2Mqtt
                ? $"Output: {Device.Kind}, {Zigbee2MqttClient.Topic(Device)} on {Device.Address}"
                : $"Output: relay 0 of the {Device.Kind} at {Device.Address}";
            var state = _isOn is { } on
                ? $"{(on ? "On" : "Off")} since {Clock(_since)}{(_since is null ? "" : " (as Asterly has seen it)")}"
                : NoPower ? $"State: {State}; asked again every {CheckInterval.TotalSeconds:0} s"
                : $"State: {State}";
            var switched = _switched is { } at ? $"Last switched from Asterly at {Clock(at)}" : "Not switched from Asterly since it started";
            return new[] { output, state, switched };
        }
    }

    private static string Clock(DateTime? at) => at is { } t ? t.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "unknown";

    /// <summary>The relay's state as last read; null while unknown.</summary>
    public bool? IsOn
    {
        get => _isOn;
        private set
        {
            if (!Set(ref _isOn, value))
                return;
            Raise(nameof(CanSwitchOn));
            Raise(nameof(CanSwitchOff));
            Raise(nameof(SwitchWord));
        }
    }

    public bool CanSwitchOn => _isOn == false && !_busy;

    public bool CanSwitchOff => _isOn == true && !_busy && !_confirmingOff;

    /// <summary>The second step of switching off: "Switch the pier off?" with Switch off and Cancel.</summary>
    public bool ConfirmingOff
    {
        get => _confirmingOff;
        private set
        {
            if (Set(ref _confirmingOff, value))
                Raise(nameof(CanSwitchOff));
        }
    }

    public AsyncRelayCommand SwitchOnCommand { get; }

    public ParameterCommand AskSwitchOffCommand { get; }

    public AsyncRelayCommand SwitchOffCommand { get; }

    public ParameterCommand CancelCommand { get; }

    protected override async Task RunAsync(CancellationToken token)
    {
        do
        {
            await ReadAsync(token);
        } while (await WaitAsync(CheckInterval, token));
    }

    protected override void Stopped()
    {
        base.Stopped();
        IsOn = null;
        _since = null;
        _cameOnUtc = null;
        ConfirmingOff = false;
        Raise(nameof(Details));
    }

    private Task<bool> GetAsync(CancellationToken token) => Device.ProtocolOrDefault == DeviceProtocol.Zigbee2Mqtt
        ? (Clients!.Zigbee ?? throw new DeviceException("zigbee2mqtt is not available here.")).GetAsync(Device, Login, token)
        : Clients!.Shelly.GetAsync(Device, Login, token);

    private Task<bool> SetAsync(bool on, CancellationToken token) => Device.ProtocolOrDefault == DeviceProtocol.Zigbee2Mqtt
        ? (Clients!.Zigbee ?? throw new DeviceException("zigbee2mqtt is not available here.")).SetAsync(Device, Login, on, token)
        : Clients!.Shelly.SetAsync(Device, Login, on, token);

    private async Task ReadAsync(CancellationToken token)
    {
        try
        {
            Show(await GetAsync(token));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is DeviceException or HttpRequestException or TaskCanceledException)
        {
            IsOn = null;
            _since = null;
            if (WhyNoPower() is { } reason)
                Unpowered(reason);   // #429: expected while the power it hangs on is off; asked again on the next poll
            else
                Failed(ex);
            Raise(nameof(Details));
        }
    }

    private async Task SwitchAsync(bool on)
    {
        ConfirmingOff = false;
        if (Clients is null)
            return;
        _busy = true;
        Raise(nameof(CanSwitchOn));
        Raise(nameof(CanSwitchOff));
        try
        {
            var state = await SetAsync(on, CancellationToken.None);
            _switched = Now();
            Show(state);
        }
        catch (Exception ex) when (ex is DeviceException or HttpRequestException or TaskCanceledException)
        {
            Failed(ex);
        }
        finally
        {
            _busy = false;
            Raise(nameof(CanSwitchOn));
            Raise(nameof(CanSwitchOff));
        }
    }

    private void Show(bool on)
    {
        if (_isOn != on)
            _since = _isOn is null && _switched is null ? null : Now();   // the first reading says the state, not when it began
        if (on && _isOn == false)
            _cameOnUtc = UtcNow();                                        // #429: a light behind it gets a moment to wake up
        else if (!on)
            _cameOnUtc = null;
        IsOn = on;
        State = on ? "on" : "off";
        Level = on ? SignalLevel.Green : SignalLevel.Yellow;
        Answered();
        Raise(nameof(Details));
    }
}

/// <summary>The all-sky camera: its latest picture, fetched again every <see cref="SiteDevice.RefreshSeconds"/> (30 s unless set).</summary>
public sealed class PictureDeviceViewModel : DeviceViewModel
{
    private Bitmap? _picture;

    public PictureDeviceViewModel(string site, SiteDevice device, SiteDeviceClients? clients) : base(site, device, clients)
    {
    }

    public Bitmap? Picture { get => _picture; private set => Set(ref _picture, value); }

    /// <summary>#449: the part of the picture that is sky; the page shows only this circle.</summary>
    public SkyCircle SkyCircle => Device.SkyCircleOrAuto;

    /// <summary>#449: the camera's own web page ("Open web page"); null hides the button.</summary>
    public Uri? WebPage => DeviceAddress.WebPage(Device);

    public bool HasWebPage => WebPage is not null;

    /// <summary>Opens a page in the default browser; tests replace it.</summary>
    public static Action<string> OpenUrl { get; set; } =
        url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });

    private ParameterCommand? _openWebPage;

    public ParameterCommand OpenWebPageCommand => _openWebPage ??= new ParameterCommand(_ =>
    {
        if (WebPage is not { } page)
            return;
        try
        {
            OpenUrl(page.AbsoluteUri);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            State = "web page did not open: " + ex.Message;
        }
    });

    public TimeSpan RefreshEvery => TimeSpan.FromSeconds(Device.RefreshSeconds ?? SiteDevice.DefaultRefreshSeconds);

    protected override TimeSpan CheckEvery => RefreshEvery;

    protected override async Task RunAsync(CancellationToken token)
    {
        do
        {
            try
            {
                var (bytes, taken) = await Clients!.Pictures.GetAsync(Device, Login, token);
                using var stream = new MemoryStream(bytes);
                Picture = new Bitmap(stream);
                State = "updated " + (taken ?? DateTimeOffset.Now).ToLocalTime().ToString("HH:mm:ss");
                Level = SignalLevel.Green;
                Answered();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is DeviceException or HttpRequestException or TaskCanceledException or ArgumentException
                                           or InvalidOperationException or NullReferenceException)
            {
                Failed(ex);
            }
        } while (await WaitAsync(RefreshEvery, token));
    }
}

/// <summary>
/// The site camera: the RTSP stream the view plays (the feed, Reolink's main stream, or what ONVIF names) with the login as player
/// options (never in the address), and pan, tilt and zoom when the camera speaks ONVIF and has them. A move runs while its button is held,
/// and for at least <see cref="ShortestMove"/>, so a click moves the camera far enough to see. The stop always follows its own move.
/// </summary>
public sealed class CameraDeviceViewModel : DeviceViewModel
{
    /// <summary>How long a move runs at least: a quick click sends the stop a few milliseconds after the move otherwise.</summary>
    public static TimeSpan ShortestMove { get; set; } = TimeSpan.FromMilliseconds(600);

    private Uri? _stream;
    private OnvifCamera? _onvif;
    private Task _move = Task.CompletedTask;
    private DateTime _moveStarted;
    private string? _moving;
    private bool _isLive;

    public CameraDeviceViewModel(string site, SiteDevice device, SiteDeviceClients? clients) : base(site, device, clients)
    {
    }

    /// <summary>The stream to play while the page is shown; null when stopped or not known yet.</summary>
    public Uri? Stream { get => _stream; private set => Set(ref _stream, value); }

    /// <summary>
    /// The login as the player's RTSP options. The video comes over the RTSP connection itself (<c>:rtsp-tcp</c>): over RTP/UDP, LibVLC
    /// opens UDP ports on every address and Windows Firewall asks about them for each new build of the app. It still opens some for a moment
    /// before TCP is agreed; <see cref="Controls.VlcLoopbackUdp"/> keeps those on this PC, so a camera has to offer RTSP over TCP on Windows.
    /// </summary>
    public IReadOnlyList<string> StreamOptions => Login is { } login
        ? new[] { ":rtsp-tcp", ":rtsp-user=" + login.User, ":rtsp-pwd=" + login.Password, ":network-caching=300" }
        : new[] { ":rtsp-tcp", ":network-caching=300" };

    public bool CanMove => _onvif?.CanMove == true;

    /// <summary>
    /// True while new frames arrive: the corner mark of the video. The player says so (<see cref="Playing"/>), and so does the check that
    /// the video's time still advances, which catches a stream that hangs without an error.
    /// </summary>
    public bool IsLive { get => _isLive; private set => Set(ref _isLive, value); }

    /// <summary>The move under way in words ("moving left"), null when the camera is still; the card shows it beside the pad.</summary>
    public string? Moving { get => _moving; private set => Set(ref _moving, value); }

    /// <summary>The player says how the stream goes: playing, or the reason it stopped.</summary>
    public void Playing(bool playing, string? problem = null)
    {
        IsLive = playing;
        State = playing ? "live" : problem ?? "stream stopped";
        Level = playing ? SignalLevel.Green : SignalLevel.Red;
        SetLive(playing);
        if (!playing)
            MarkNoAnswer();
    }

    /// <summary>
    /// Starts a move (pan and tilt -1 to 1, right and up positive; zoom -1 to 1, in positive) until <see cref="StopAsync"/>. The stop waits
    /// for this call and for <see cref="ShortestMove"/>, so the two never cross on the network.
    /// </summary>
    public Task MoveAsync(double pan, double tilt, double zoom)
    {
        if (_onvif is not { CanMove: true } camera || Clients is null)
            return Task.CompletedTask;
        _moveStarted = DateTime.UtcNow;
        Moving = Words(pan, tilt, zoom);
        return _move = SendAsync(() => Clients.Onvif.MoveAsync(camera, Login, pan, tilt, zoom, CancellationToken.None));
    }

    public async Task StopAsync()
    {
        if (_onvif is not { } camera || Clients is null)
            return;
        await _move;
        var left = ShortestMove - (DateTime.UtcNow - _moveStarted);
        if (left > TimeSpan.Zero)
            await Task.Delay(left);
        await SendAsync(() => Clients.Onvif.StopAsync(camera, Login, CancellationToken.None));
        Moving = null;
    }

    private async Task SendAsync(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception ex) when (ex is DeviceException or HttpRequestException or TaskCanceledException)
        {
            // The camera refused or did not answer: said on the card, where the move was shown.
            Moving = null;
            Failed(ex);
        }
    }

    private static string Words(double pan, double tilt, double zoom) =>
        zoom > 0 ? "zooming in" : zoom < 0 ? "zooming out"
        : tilt > 0 ? "moving up" : tilt < 0 ? "moving down"
        : pan > 0 ? "moving right" : "moving left";

    protected override async Task RunAsync(CancellationToken token)
    {
        try
        {
            if (Device.ProtocolOrDefault == DeviceProtocol.Onvif)
            {
                State = "connecting";
                _onvif = await Clients!.Onvif.ConnectAsync(Device, Login, token);
                Raise(nameof(CanMove));
                Stream = Device.Feed is { Length: > 0 } ? DeviceAddress.Rtsp(Device) : _onvif.Stream;
            }
            else
            {
                Stream = DeviceAddress.Rtsp(Device);
            }

            State = "connecting";
            Level = null;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is DeviceException or HttpRequestException or TaskCanceledException or UriFormatException)
        {
            Failed(ex);
        }
    }

    protected override void Stopped()
    {
        base.Stopped();
        Stream = null;
        IsLive = false;
        Moving = null;
    }
}
