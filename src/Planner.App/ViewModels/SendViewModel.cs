namespace Planner.App.ViewModels;

public enum SendPhase { None, Checking, Confirm, Refused, Sending, Done, Failed }

/// <summary>
/// Send on the Export screen (STN-005): reads the chosen station, shows what the upload will replace, asks, and only then loads the
/// sequence. It refuses unless the station's sequencer is idle, never starts a sequence, and shows the station's own validation
/// afterwards. The password is read from the credential store for each call and not kept.
/// </summary>
public sealed class SendViewModel : ViewModelBase
{
    private readonly Func<Station, Task<string?>> _password;
    private readonly IStationSender _sender;
    private SendPhase _phase = SendPhase.None;
    private IReadOnlyList<string> _lines = Array.Empty<string>();
    private (Station Station, string Json, string What)? _pending;

    public SendViewModel(Func<Station, Task<string?>> password, IStationSender sender)
    {
        _password = password;
        _sender = sender;
        ConfirmCommand = new AsyncRelayCommand(ConfirmAsync);
        CancelCommand = new ParameterCommand(_ =>
        {
            if (_phase != SendPhase.Sending)   // a load that is out cannot be called back; its result is shown
                Reset();
        });
    }

    public SendPhase Phase { get => _phase; private set { if (Set(ref _phase, value)) { Raise(nameof(IsOpen)); Raise(nameof(CanConfirm)); Raise(nameof(Title)); Raise(nameof(Level)); Raise(nameof(CancelText)); Raise(nameof(CanClose)); } } }

    /// <summary>The panel is shown: from reading the station until the owner closes the result.</summary>
    public bool IsOpen => _phase != SendPhase.None;

    public bool CanConfirm => _phase == SendPhase.Confirm;

    public IReadOnlyList<string> Lines { get => _lines; private set => Set(ref _lines, value); }

    public string Title => _phase switch
    {
        SendPhase.Checking => $"Reading {_pending?.Station.Name}…",
        SendPhase.Confirm => $"Replace the sequence in {_pending?.Station.Name}?",
        SendPhase.Refused => $"Not sent to {_pending?.Station.Name}",
        SendPhase.Sending => $"Sending to {_pending?.Station.Name}…",
        SendPhase.Done => $"Loaded into {_pending?.Station.Name}",
        SendPhase.Failed => $"Not loaded into {_pending?.Station.Name}",
        _ => "",
    };

    /// <summary>A mark for the panel: green when loaded, yellow while it waits for the answer, red when nothing was sent.</summary>
    public Planner.Engine.SignalLevel? Level => _phase switch
    {
        SendPhase.Done => Planner.Engine.SignalLevel.Green,
        SendPhase.Confirm => Planner.Engine.SignalLevel.Yellow,
        SendPhase.Refused or SendPhase.Failed => Planner.Engine.SignalLevel.Red,
        _ => null,
    };

    public string CancelText => _phase == SendPhase.Confirm ? "Cancel" : "Close";

    /// <summary>The panel can be closed except while a load is out.</summary>
    public bool CanClose => _phase != SendPhase.Sending;

    public AsyncRelayCommand ConfirmCommand { get; }

    /// <summary>Cancels the question, or closes the result.</summary>
    public ParameterCommand CancelCommand { get; }

    /// <summary>
    /// Reads the station and asks. <paramref name="what"/> says what is being sent (target and night). Nothing is changed on the
    /// station here: the owner's Confirm does that.
    /// </summary>
    public async Task BeginAsync(Station station, string sequenceJson, string what)
    {
        _pending = (station, sequenceJson, what);
        Lines = Array.Empty<string>();
        Phase = SendPhase.Checking;
        var inspection = await _sender.InspectAsync(station, await _password(station), CancellationToken.None);
        if (_pending is not { } current || current.Station != station || _phase != SendPhase.Checking)
            return;   // cancelled or restarted while the station was being read

        if (!inspection.Reached)
        {
            Lines = new[] { $"{station.Name} could not be read: {inspection.Reason}", "Nothing was sent." };
            Phase = SendPhase.Refused;
            return;
        }

        if (!inspection.Idle)
        {
            Lines = new[]
            {
                $"The sequencer of {station.Name} is {inspection.State}, not idle. A sequence is only loaded while it is idle.",
                "Nothing was sent. Stop or finish the run on the station, then send again.",
            };
            Phase = SendPhase.Refused;
            return;
        }

        Lines = new[]
        {
            $"Sends: {what}",
            $"Replaces what {station.Name} holds now: {string.Join(", ", inspection.Replaces)}",
            "The sequencer is idle. It is loaded and not started.",
        };
        Phase = SendPhase.Confirm;
    }

    private async Task ConfirmAsync()
    {
        if (_phase != SendPhase.Confirm || _pending is not { } pending)
            return;

        Phase = SendPhase.Sending;
        var outcome = await _sender.SendAsync(pending.Station, await _password(pending.Station), pending.Json, CancellationToken.None);
        if (_phase != SendPhase.Sending)
            return;

        if (!outcome.Loaded)
        {
            Lines = new[] { $"The station did not take it: {outcome.Reason}", "The sequence it held before is unchanged unless it says otherwise." };
            Phase = SendPhase.Failed;
            return;
        }

        var lines = new List<string> { $"{pending.What} is loaded. It is not started: start it on the station." };
        if (pending.Station.Kind == StationKind.Polaris)
            lines.Add(outcome.Validation.Count == 0
                ? "The station's own validation reported nothing."
                : "The station's own validation:");
        else
            lines.Add("NINA gives no validation over its API. Look at the Sequencer tab in NINA before starting.");
        lines.AddRange(outcome.Validation.Select(v => "  " + v));
        Lines = lines;
        Phase = SendPhase.Done;
    }

    /// <summary>Drops a question or a refusal that belonged to an earlier export; a load that is out, and a shown result, stay.</summary>
    public void Invalidate()
    {
        if (_phase is SendPhase.Checking or SendPhase.Confirm or SendPhase.Refused)
            Reset();
    }

    private void Reset()
    {
        _pending = null;
        Lines = Array.Empty<string>();
        Phase = SendPhase.None;
    }
}
