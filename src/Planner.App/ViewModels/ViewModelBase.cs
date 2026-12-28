using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>Plain change notification, so views can bind to view models without any framework on top.</summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        Raise(name);
        return true;
    }
}

/// <summary>A command that runs an async action and is disabled while that action is running.</summary>
public sealed class AsyncRelayCommand : ICommand
{
    private readonly Func<Task> _action;
    private Task _running = Task.CompletedTask;
    private bool _isRunning;

    public AsyncRelayCommand(Func<Task> action) => _action = action;

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_isRunning;

    public async void Execute(object? parameter)
    {
        if (_isRunning)
            return;

        SetRunning(true);
        try
        {
            _running = Start();
            await _running;
        }
        catch (Exception ex)
        {
            // Nobody awaits a command, so an error thrown on from here would end the app.
            if (!UnexpectedErrors.Report("command", ex))
                throw;
        }
        finally
        {
            SetRunning(false);
        }
    }

    /// <summary>The action's task, also when it fails before its first await, so <see cref="WaitAsync"/> tells of either.</summary>
    private async Task Start() => await _action();

    /// <summary>Completes when the action started by the last Execute has finished; fails when it failed.</summary>
    public Task WaitAsync() => _running;

    private void SetRunning(bool running)
    {
        _isRunning = running;
        CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>One night of the week strip; its command plans that night.</summary>
public sealed class WeekNightViewModel
{
    public WeekNightViewModel(Planner.Core.WeekNightRow row, bool isPlanned, Func<DateOnly, Task> plan)
    {
        Row = row;
        IsPlanned = isPlanned;
        PlanCommand = new AsyncRelayCommand(() => plan(row.Date));
    }

    public Planner.Core.WeekNightRow Row { get; }

    /// <summary>The night the rest of the app is showing.</summary>
    public bool IsPlanned { get; }

    public AsyncRelayCommand PlanCommand { get; }

    /// <summary>Faded for an outlook night, too far past the forecast's issue to be trusted (#138).</summary>
    public double Fade => Row.Outlook ? 0.75 : 1.0;      // still readable at 4.5 : 1 with the dimmer lines inside (#103)


    /// <summary>An outlook's clear bar is drawn lighter on top of the card's fade: less weight by brightness, so it reads at night too (#138).</summary>
    public double GaugeFade => Row.Outlook ? 0.5 : 1.0;

    /// <summary>The card's tooltip: the Moon, and for an outlook the engine's reason.</summary>
    public string Tip => Row.OutlookReason is { } reason ? $"{Row.MoonText}\n{reason}" : Row.MoonText;

    /// <summary>The longest clear stretch as a share of the dark hours, in the colour of the night's rating (#98); none without a rating.</summary>
    /// <summary>"Go · 7/10": the rating with the night's weather score, as on Today (#131).</summary>
    public string RatingText => Row.WeatherScore is { } score ? $"{Rating} · {score}/10" : Rating;

    public Planner.Core.TileGauge? ClearGauge => Row.Rating switch
    {
        "Go" => new(Row.ClearFraction, null, Planner.Engine.SignalLevel.Green),
        "Marginal" => new(Row.ClearFraction, null, Planner.Engine.SignalLevel.Yellow),
        "No-go" => new(Row.ClearFraction, null, Planner.Engine.SignalLevel.Red),
        _ => null,
    };

    public static readonly Avalonia.Data.Converters.IValueConverter PlannedBorder =
        new Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Thickness>(planned => new Avalonia.Thickness(planned ? 2 : 1));

    public string Rating => (Row.Rating ?? (Row.OldForecast ? "old forecast" : "no forecast")) + (Row.Warning ? " - warning" : "");

    /// <summary>What a screen reader announces for the night's card (#92).</summary>
    public string Spoken => $"{Row.DateLabel}, " + (Row.Outlook ? "outlook, " : "") + Rating + (Row.ClearText is { } clear ? $", {clear}" : "") + $", {Row.DarkText}";
}

/// <summary>
/// A project on Pick, Projects (#110): the row the screen made, whether its target is the one selected, the command that opens it, and
/// its year from the Season panel (#259), once that is worked out.
/// </summary>
public sealed class ProjectRowViewModel
{
    public ProjectRowViewModel(Planner.Core.ProjectRow row, bool isSelected, Action<Planner.Core.ProjectRow> open, Planner.Core.SeasonLine? season = null,
        double seasonMarkerAt = 0, IReadOnlyList<Planner.Core.AxisTick>? seasonMonths = null)
    {
        Row = row;
        IsSelected = isSelected;
        Open = new ParameterCommand(_ => open(row));
        Season = season;
        SeasonMarkerAt = seasonMarkerAt;
        SeasonMonths = seasonMonths;
    }

    /// <summary>The project's year, a cell per night (#259); null until the Season panel has worked it out.</summary>
    public Planner.Core.SeasonLine? Season { get; }

    public double SeasonMarkerAt { get; }

    /// <summary>The month ticks under the year, so it reads without the Season panel's own axis.</summary>
    public IReadOnlyList<Planner.Core.AxisTick>? SeasonMonths { get; }

    /// <summary>The target's strip and score as on its Pick row (#259), shown while it has usable time on the night.</summary>
    public bool ShowTonight => Row.UsableTonight && Row.Target is not null;

    public Planner.Core.ProjectRow Row { get; }

    /// <summary>#297: a card whose target is never usable at the Site is dimmed (and listed last); the reason is its own line.</summary>
    public double Fade => Row.Possible ? 1.0 : 0.55;

    /// <summary>Why not tonight, said only when the target is possible at the Site at all; otherwise the Site line says it.</summary>
    public bool ShowTonightLine => !Row.UsableTonight && Row.Possible;

    public bool IsSelected { get; }

    public ParameterCommand Open { get; }

    /// <summary>"L-Pro 4 of 10 h · Dual-band 2 of 12 h": the progress per filter in one line.</summary>
    public string ProgressText => string.Join(" · ", Row.Progress.Select(p =>
        $"{p.Filter} {p.Hours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} of {p.GoalHours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)} h"));

    /// <summary>The state as the Project tab writes it: "Active", not "active" (#127).</summary>
    public string StateLabel => Row.State.Length == 0 ? "" : char.ToUpperInvariant(Row.State[0]) + Row.State[1..];

    // #295: the state chip's look follows the state.
    public bool IsActiveState => Is(ProjectState.Active);

    public bool IsPlannedState => Is(ProjectState.Planned);

    public bool IsPausedState => Is(ProjectState.Paused);

    public bool IsDoneState => Is(ProjectState.Complete) || Is(ProjectState.Archived);

    private bool Is(ProjectState state) => string.Equals(Row.State, state.ToString(), StringComparison.OrdinalIgnoreCase);

    public string Spoken => $"{Row.Title}, {StateLabel}, {Row.HoursNeededText}, {(Row.Possible ? Row.TonightText : Row.PossibleText)}";
}

/// <summary>
/// One of the best targets for the night on Today: choosing it changes the keogram; its Pick button opens it on the Pick stage, and
/// its Export button, shown when every Preflight check for it passes (#262), opens its Export.
/// </summary>
public sealed class BestPickViewModel
{
    public BestPickViewModel(Planner.Core.BestPick pick, Planner.Core.PickRow row, bool isSelected, Action<Planner.Core.PickRow> select, Action<Planner.Core.PickRow> open,
        bool canExport = false, Action<Planner.Core.PickRow>? export = null)
    {
        Pick = pick;
        Moon = row.Moon;
        IsSelected = isSelected;
        CanExport = canExport && export is not null;
        ExportCommand = new AsyncRelayCommand(() =>
        {
            export?.Invoke(row);
            return Task.CompletedTask;
        });
        SelectCommand = new AsyncRelayCommand(() =>
        {
            select(row);
            return Task.CompletedTask;
        });
        OpenCommand = new AsyncRelayCommand(() =>
        {
            open(row);
            return Task.CompletedTask;
        });
    }

    /// <summary>Chooses this target for the keogram, the clock and the other stages without leaving Today.</summary>
    public AsyncRelayCommand SelectCommand { get; }

    public Planner.Core.BestPick Pick { get; }

    /// <summary>The target the clock, Frame, Preflight and Export are showing.</summary>
    public bool IsSelected { get; }

    public bool IsActiveProject => Pick.ActiveProject;

    /// <summary>How close the Moon comes while it could block the target (#113); null for the Moon itself.</summary>
    public Planner.Core.TrafficScore? Moon { get; }

    public AsyncRelayCommand OpenCommand { get; }

    /// <summary>Every Preflight check that could run for this target passes, so the card goes straight to Export (#262).</summary>
    public bool CanExport { get; }

    public AsyncRelayCommand ExportCommand { get; }

    public string HoursAndMode => $"{Pick.Hours} {Pick.Mode}";

    /// <summary>What a screen reader announces for the card (#92).</summary>
    public string Spoken => string.Join(", ", new[] { Pick.Title, HoursAndMode, Pick.Window, Pick.ScoreText }.Where(s => s.Length > 0));
}

/// <summary>A command that runs an action with its parameter, for the keyboard shortcuts (Ctrl+1 to Ctrl+5 choose a stage).</summary>
public sealed class ParameterCommand : ICommand
{
    private readonly Action<object?> _action;
    private readonly Func<object?, bool>? _canExecute;

    public ParameterCommand(Action<object?> action, Func<object?, bool>? canExecute = null)
    {
        _action = action;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged { add { } remove { } }

    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;

    public void Execute(object? parameter) => _action(parameter);
}
