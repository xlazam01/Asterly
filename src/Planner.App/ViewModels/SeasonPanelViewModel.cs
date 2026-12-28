using Planner.Core;

namespace Planner.App.ViewModels;

/// <summary>
/// The Season panel (#111): the year of each project and favourite, worked out in the background after each plan, since it plans every
/// night of a year. The year is kept while the location, the year, the targets, their modes and the thresholds stay the same, so
/// choosing another night only moves the marker. Collapsed in Basic and open in Pro; the owner can open or close it either way.
/// The selected target's best nights from the chosen night on can be saved as an .ics file beside the exports (#143).
/// </summary>
public sealed class SeasonPanelViewModel : ViewModelBase
{
    private readonly string _dataFolder;
    private readonly Func<DateTimeOffset> _clock;
    private readonly Action<string, string?> _openFolder;
    private PlanResult? _result;
    private string? _calendarStatus;
    private SeasonScreen? _screen;
    private string? _selectedId;
    private string? _status;
    private bool _isExpanded;
    private string? _key;
    private Engine.Season? _season;
    private int _version;

    public SeasonScreen? Screen
    {
        get => _screen;
        private set
        {
            if (!Set(ref _screen, value))
                return;

            Raise(nameof(ProjectLines));
            Raise(nameof(SelectedLine));
            Raise(nameof(HasProjectLines));
            RaiseCalendar();
        }
    }

    /// <param name="openFolder">Opens a folder in Explorer, with the file selected when it is there.</param>
    public SeasonPanelViewModel(string dataFolder, Func<DateTimeOffset> clock, Action<string, string?> openFolder)
    {
        _dataFolder = dataFolder;
        _clock = clock;
        _openFolder = openFolder;
        SaveCalendarCommand = new ParameterCommand(_ => SaveCalendar());
        OpenCalendarFolderCommand = new ParameterCommand(_ =>
        {
            if (CalendarFilePath is { } path)
                _openFolder(Path.GetDirectoryName(path)!, path);
        });
    }

    /// <summary>"Working out the year..." while the year is planned; null once it is there.</summary>
    public string? Status { get => _status; private set => Set(ref _status, value); }

    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value); }

    /// <summary>Above the list on Pick, Projects: one line per project.</summary>
    public IReadOnlyList<SeasonLine> ProjectLines => _screen?.Lines.Where(l => l.IsProject).ToList() ?? (IReadOnlyList<SeasonLine>)Array.Empty<SeasonLine>();

    public bool HasProjectLines => ProjectLines.Count > 0;

    /// <summary>In the detail: the year of the selected target, when it is a project or a favourite; null otherwise.</summary>
    public SeasonLine? SelectedLine => _screen?.Lines.FirstOrDefault(l => l.TargetId == _selectedId);

    /// <summary>Completes when the year asked for last is shown.</summary>
    public Task Loading { get; private set; } = Task.CompletedTask;

    public void Select(string? targetId)
    {
        _selectedId = targetId;
        CalendarStatus = null;
        Raise(nameof(SelectedLine));
        RaiseCalendar();
    }

    /// <summary>The selected target's best nights from the chosen night to the end of the year, by the astronomy alone (#143).</summary>
    public IReadOnlyList<CalendarNight> CalendarNights =>
        _season is not null && _result is not null && SelectedLine is { } line
            ? SeasonCalendar.BestNights(_season, line.TargetId, _result.Plan.Night.Night.LocalDate)
            : Array.Empty<CalendarNight>();

    public bool CanSaveCalendar => CalendarNights.Count > 0;

    /// <summary>The .ics file for the selected target, in full: in the data folder's exports, like the NINA export (#126).</summary>
    public string? CalendarFilePath => _result is not null && SelectedLine is { } line
        ? Path.GetFullPath(SeasonCalendar.PathFor(_dataFolder, _result.Plan.Night.Night.LocalDate, line.TargetId))
        : null;

    public bool CalendarWouldOverwrite => CalendarFilePath is { } path && File.Exists(path);

    public string CalendarButtonText => CalendarWouldOverwrite ? "Add best nights to calendar and replace the file" : "Add best nights to calendar (.ics)";

    /// <summary>What the file holds and where it goes, said before it is written; that it replaces a file, when it does.</summary>
    public string? CalendarNote
    {
        get
        {
            if (_result is null || _season is null || SelectedLine is null)
                return null;

            var nights = CalendarNights;
            var date = _result.Plan.Night.Night.LocalDate;
            if (nights.Count == 0)
                return $"No usable night from {LocalTime.Date(date)} to the end of {date.Year}: nothing to add to a calendar.";

            var what = $"{nights.Count} best {(nights.Count == 1 ? "night" : "nights")} from {LocalTime.Date(date)} to the end of the year, "
                + "by geometry and Moon only, no weather.";
            var path = CalendarFilePath!;
            return CalendarWouldOverwrite
                ? $"Replaces {path}, written {File.GetLastWriteTime(path):yyyy-MM-dd HH:mm}. {what}"
                : $"{what} Writes {path}.";
        }
    }

    public bool CanOpenCalendarFolder => CalendarFilePath is { } path && Directory.Exists(Path.GetDirectoryName(path));

    /// <summary>"Wrote ..." after saving, or why it could not.</summary>
    public string? CalendarStatus { get => _calendarStatus; private set => Set(ref _calendarStatus, value); }

    public ParameterCommand SaveCalendarCommand { get; }

    public ParameterCommand OpenCalendarFolderCommand { get; }

    private void SaveCalendar()
    {
        var nights = CalendarNights;
        if (nights.Count == 0 || _result is null || CalendarFilePath is not { } path
            || _result.Plan.Picks.FirstOrDefault(p => p.Target.Id == SelectedLine?.TargetId)?.Target is not { } target)
            return;

        try
        {
            SeasonCalendar.Save(path, SeasonCalendar.Ics(_result.Site, target, nights, _clock().UtcDateTime));
            CalendarStatus = $"Wrote {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            CalendarStatus = ex.Message;
        }

        RaiseCalendar();
    }

    private void RaiseCalendar()
    {
        Raise(nameof(CalendarNights));
        Raise(nameof(CanSaveCalendar));
        Raise(nameof(CalendarFilePath));
        Raise(nameof(CalendarWouldOverwrite));
        Raise(nameof(CalendarButtonText));
        Raise(nameof(CalendarNote));
        Raise(nameof(CanOpenCalendarFolder));
    }

    public void Clear()
    {
        _version++;
        _key = null;
        _season = null;
        _result = null;
        Status = null;
        Screen = null;
    }

    public Task LoadAsync(PlanResult result) => Loading = LoadCoreAsync(result);

    private async Task LoadCoreAsync(PlanResult result)
    {
        var version = ++_version;
        var targets = SeasonScreen.TargetsFor(result);
        var key = string.Join("|", new[] { result.Site.Name, result.Plan.Night.Night.LocalDate.Year.ToString(System.Globalization.CultureInfo.InvariantCulture),
            System.Text.Json.JsonSerializer.Serialize(result.Limits) }
            .Concat(targets.Select(t => $"{t.Id}:{result.Projects.FirstOrDefault(p => p.TargetId == t.Id && p.State != Engine.ProjectState.Archived)?.ModeOverride}")));

        if (key != _key || _season is null)
        {
            Status = "Working out the year...";
            var season = await Task.Run(() => SeasonScreen.Compute(result));
            if (version != _version)
                return;

            (_key, _season) = (key, season);
        }

        Status = null;
        _result = result;
        CalendarStatus = null;
        Screen = SeasonScreen.From(result, _season);
        RaiseCalendar();
    }
}
