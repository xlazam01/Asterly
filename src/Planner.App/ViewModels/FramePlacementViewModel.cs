using System.Globalization;
using Planner.Core;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>
/// Placing and turning a single frame on the survey picture (#58, FRAME-007). The fields hold a draft: dragging on the picture or
/// typing moves it and the outline follows; Save keeps it with the Project as a manual value and Reset brings back the computed
/// framing (DATA-003). The angle is NINA's camera angle, the number the export writes. A mosaic keeps its panels instead.
/// </summary>
public sealed class FramePlacementViewModel : ViewModelBase
{
    private const decimal OffsetLimit = 600m;

    private readonly Func<FramePlacement, Task> _save;
    private readonly Func<Task> _reset;
    private PictureSky? _sky;
    private FramePlacement _base = new(0, 0, 0);
    private bool _isAvailable;
    private bool _isManual;
    private decimal? _east, _north, _angle;
    private double _computedAngle;
    private IReadOnlyList<FramePoint>? _outline;
    private string? _loadedId;

    public FramePlacementViewModel(Func<FramePlacement, Task> save, Func<Task> reset)
    {
        _save = save;
        _reset = reset;
        SaveCommand = new AsyncRelayCommand(SaveAsync);
        ResetCommand = new AsyncRelayCommand(ResetAsync);
        RevertCommand = new ParameterCommand(_ => Revert());
        MoveCommand = new ParameterCommand(p => { if (p is FramePoint point) MoveTo(point); });
    }

    /// <summary>True for a single frame of a Project with a Rig; the Moon and a mosaic have no frame to place.</summary>
    public bool IsAvailable { get => _isAvailable; private set => Set(ref _isAvailable, value); }

    /// <summary>True when the Project keeps a frame placed by hand.</summary>
    public bool IsManual { get => _isManual; private set { if (Set(ref _isManual, value)) Raise(nameof(SourceText)); } }

    public string SourceText => _isManual ? "manual" : "computed";

    /// <summary>The computed camera angle, to the degree; the line under the fields names it beside the draft.</summary>
    public double ComputedAngle => _computedAngle;

    public string ComputedText => $"Computed: on the target, camera angle {_computedAngle.ToString("0", CultureInfo.InvariantCulture)} degrees";

    public decimal? EastArcmin { get => _east; set { if (Set(ref _east, value)) Changed(); } }

    public decimal? NorthArcmin { get => _north; set { if (Set(ref _north, value)) Changed(); } }

    /// <summary>NINA's camera angle, 0 up to 360 degrees.</summary>
    public decimal? CameraAngle { get => _angle; set { if (Set(ref _angle, value)) { Raise(nameof(AngleSlider)); Changed(); } } }

    /// <summary>The camera angle for the slider, in whole degrees.</summary>
    public double AngleSlider { get => (double)(_angle ?? 0m); set => CameraAngle = Math.Round((decimal)value, 0); }

    /// <summary>The frame's corners on the picture, for drawing; null without a picture to draw on.</summary>
    public IReadOnlyList<FramePoint>? Outline { get => _outline; private set => Set(ref _outline, value); }

    public bool IsChanged => Draft is { } draft && draft != _base;

    public AsyncRelayCommand SaveCommand { get; }

    public AsyncRelayCommand ResetCommand { get; }

    public ParameterCommand RevertCommand { get; }

    /// <summary>Takes a point on the picture (a FramePoint) as the new centre: what a click or a drag on the picture does.</summary>
    public ParameterCommand MoveCommand { get; }

    private FramePlacement? Draft =>
        _east is { } east && _north is { } north && _angle is { } angle
            ? new FramePlacement((double)east, (double)north, (double)angle)
            : null;

    /// <summary>Shows the selected pick's frame: its placement when it has one, else the computed framing.</summary>
    public void Load(Pick? pick, PictureSky? sky)
    {
        // #389: the same target loaded again (another page, a tab, a plan) keeps the draft; Save, Reset and Undo clear it first.
        var id = pick?.Target.Id;
        var keep = id is not null && id == _loadedId && IsChanged ? Draft : null;
        _loadedId = id;
        _sky = sky;
        IsAvailable = pick is { Project: not null, Mosaic: null } && pick.Target.Kind != TargetKind.Moon && sky is not null;
        _computedAngle = pick is null ? 0 : FrameAim.ComputedCameraAngleDeg(pick);
        // To the tenth the fields show, so a frame just loaded is not "changed".
        var shown = pick?.Placement ?? new FramePlacement(0, 0, _computedAngle);
        _base = new FramePlacement(
            Math.Round(shown.OffsetEastArcmin, 1), Math.Round(shown.OffsetNorthArcmin, 1), Math.Round(shown.CameraAngleDeg, 1));
        IsManual = pick?.Placement is not null;
        Raise(nameof(ComputedText));
        Raise(nameof(ComputedAngle));
        Revert();
        if (keep is { } draft && IsAvailable)
        {
            _east = (decimal)draft.OffsetEastArcmin;
            _north = (decimal)draft.OffsetNorthArcmin;
            _angle = (decimal)draft.CameraAngleDeg;
            Raise(nameof(EastArcmin));
            Raise(nameof(NorthArcmin));
            Raise(nameof(CameraAngle));
            Raise(nameof(AngleSlider));
            Changed();
        }
    }

    /// <summary>Forgets the draft's claim to survive the next load: a saved, reset or undone frame is loaded as it is kept.</summary>
    public void Forget() => _loadedId = null;

    public void MoveTo(FramePoint point)
    {
        // Without a Project there is nowhere to keep the frame, so the computed one is shown and stays put.
        if (_sky is null || !_isAvailable)
            return;

        var (east, north) = _sky.ToOffset(point);
        _east = Math.Clamp(Math.Round((decimal)east, 1), -OffsetLimit, OffsetLimit);
        _north = Math.Clamp(Math.Round((decimal)north, 1), -OffsetLimit, OffsetLimit);
        Raise(nameof(EastArcmin));
        Raise(nameof(NorthArcmin));
        Changed();
    }

    public Task SaveAsync()
    {
        Forget();
        return Draft is { } draft ? _save(draft) : Task.CompletedTask;
    }

    public Task ResetAsync()
    {
        Forget();
        return _reset();
    }

    private void Revert()
    {
        _east = (decimal)_base.OffsetEastArcmin;
        _north = (decimal)_base.OffsetNorthArcmin;
        _angle = (decimal)_base.CameraAngleDeg;
        Raise(nameof(EastArcmin));
        Raise(nameof(NorthArcmin));
        Raise(nameof(CameraAngle));
        Raise(nameof(AngleSlider));
        Changed();
    }

    private void Changed()
    {
        Outline = _sky is not null && Draft is { } draft ? _sky.Outline(draft) : null;
        Raise(nameof(IsChanged));
    }
}
