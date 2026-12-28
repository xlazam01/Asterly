using System.Globalization;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>
/// Setting a project's mosaic by hand on the Framing tab (#303), as NINA's Framing Assistant does: panels across and down, the
/// overlap and NINA's camera angle. The fields hold a draft; DraftPlan is the mosaic they make, for the picture to draw while it is
/// being set. Saving keeps it as the project's lock; Reset brings back the computed mosaic. The view model decides nothing: it
/// holds the numbers and builds the panels from them with the engine.
/// </summary>
public sealed class MosaicSettingsViewModel : ViewModelBase
{
    private Rig? _rig;
    private double _centerRaHours, _centerDecDeg, _savedRaHours, _savedDecDeg;
    private MosaicSettings? _saved, _computed;
    private decimal? _across, _down, _overlap, _angle;
    private MosaicPlan? _draftPlan;
    private string? _loadedId;

    public MosaicSettingsViewModel() => RevertCommand = new ParameterCommand(_ => Revert());

    /// <summary>True for a project kept as a mosaic with a Rig to size its panels.</summary>
    public bool IsAvailable => _saved is not null && _rig is not null;

    /// <summary>True when the kept mosaic is not the one Asterly computes for the Rig and the target.</summary>
    public bool IsManual => _saved is not null && _computed is not null && !Same(_saved, _computed);

    public decimal? Across { get => _across; set { if (Set(ref _across, value)) Changed(); } }

    public decimal? Down { get => _down; set { if (Set(ref _down, value)) Changed(); } }

    /// <summary>The overlap of neighbouring panels, in percent of a panel side.</summary>
    public decimal? OverlapPercent { get => _overlap; set { if (Set(ref _overlap, value)) Changed(); } }

    /// <summary>NINA's camera angle, 0 up to 360 degrees.</summary>
    public decimal? CameraAngle { get => _angle; set { if (Set(ref _angle, value)) { Raise(nameof(AngleSlider)); Changed(); } } }

    /// <summary>The camera angle for the slider, in whole degrees.</summary>
    public double AngleSlider { get => (double)(_angle ?? 0m); set => CameraAngle = Math.Round((decimal)value, 0); }

    /// <summary>The settings in the fields, or null while one is empty or out of range.</summary>
    public MosaicSettings? Draft =>
        _across is { } across && _down is { } down && _overlap is { } overlap && _angle is { } angle
            ? new MosaicSettings((int)across, (int)down, (double)overlap / 100.0, (double)angle) is { Problem: null } settings ? settings : null
            : null;

    /// <summary>The mosaic the fields make, centred where the kept one is; null without a valid draft.</summary>
    public MosaicPlan? DraftPlan { get => _draftPlan; private set => Set(ref _draftPlan, value); }

    public bool IsChanged => _saved is not null && Draft is { } draft && (!Same(draft, _saved) || IsMoved);

    /// <summary>True when the grid has been dragged off where the kept mosaic is centred (#306).</summary>
    public bool IsMoved =>
        Math.Abs(_centerDecDeg - _savedDecDeg) > 1e-6 || Math.Abs(_centerRaHours - _savedRaHours) > 1e-7;

    /// <summary>Where the draft is centred: right ascension in hours, declination in degrees.</summary>
    public (double RaHours, double DecDeg) Centre => (_centerRaHours, _centerDecDeg);

    /// <summary>Centres the draft on a point of the sky: what dragging the mosaic on the picture does (#306).</summary>
    public void MoveTo(double raHours, double decDeg)
    {
        if (!IsAvailable)
            return;

        (_centerRaHours, _centerDecDeg) = (raHours, decDeg);
        Changed();
    }

    public ParameterCommand RevertCommand { get; }

    public string ComputedText => _computed is { } computed
        ? $"Computed: {computed.Columns} x {computed.Rows} panels, {(computed.OverlapFraction * 100).ToString("0", CultureInfo.InvariantCulture)} % overlap, camera angle {computed.CameraAngleDeg.ToString("0", CultureInfo.InvariantCulture)} degrees"
        : "";

    /// <summary>Shows the selected pick's kept mosaic in the fields, with the computed one to compare it with.</summary>
    public void Load(MosaicPlan? kept, MosaicPlan? computed, Rig? rig, string? id = null)
    {
        // #389: the same target loaded again keeps the draft; Save and Reset call Forget first.
        var keep = id is not null && id == _loadedId && IsChanged
            ? (Across: _across, Down: _down, Overlap: _overlap, Angle: _angle, Ra: _centerRaHours, Dec: _centerDecDeg)
            : ((decimal?, decimal?, decimal?, decimal?, double, double)?)null;
        _loadedId = id;
        _rig = rig;
        _saved = kept is null ? null : Rounded(MosaicSettings.From(kept));
        _computed = computed is null ? null : Rounded(MosaicSettings.From(computed));
        (_savedRaHours, _savedDecDeg) = kept is null ? (0, 0) : (kept.CenterRaHours, kept.CenterDecDeg);
        Raise(nameof(IsAvailable));
        Raise(nameof(IsManual));
        Raise(nameof(ComputedText));
        Revert();
        if (keep is { } draft && IsAvailable)
        {
            (_across, _down, _overlap, _angle) = (draft.Item1, draft.Item2, draft.Item3, draft.Item4);
            (_centerRaHours, _centerDecDeg) = (draft.Item5, draft.Item6);
            Raise(nameof(Across));
            Raise(nameof(Down));
            Raise(nameof(OverlapPercent));
            Raise(nameof(CameraAngle));
            Raise(nameof(AngleSlider));
            Changed();
        }
    }

    /// <summary>The next load shows the kept mosaic, not the draft: called when the draft was saved or reset.</summary>
    public void Forget() => _loadedId = null;

    private void Revert()
    {
        (_centerRaHours, _centerDecDeg) = (_savedRaHours, _savedDecDeg);
        _across = _saved?.Columns;
        _down = _saved?.Rows;
        _overlap = _saved is null ? null : (decimal)Math.Round(_saved.OverlapFraction * 100, 0);
        _angle = _saved is null ? null : (decimal)_saved.CameraAngleDeg;
        Raise(nameof(Across));
        Raise(nameof(Down));
        Raise(nameof(OverlapPercent));
        Raise(nameof(CameraAngle));
        Raise(nameof(AngleSlider));
        Changed();
    }

    private void Changed()
    {
        DraftPlan = _rig is { } rig && Draft is { } draft
            ? Mosaic.FromLock(Mosaic.LockFor(rig, _centerRaHours, _centerDecDeg, draft, DateOnly.MinValue))
            : null;
        Raise(nameof(Draft));
        Raise(nameof(IsChanged));
    }

    // To the tenth of a degree and the whole percent the fields show, so a mosaic just loaded is not "changed".
    private static MosaicSettings Rounded(MosaicSettings s) =>
        s with { OverlapFraction = Math.Round(s.OverlapFraction * 100, 0) / 100.0, CameraAngleDeg = Math.Round(s.CameraAngleDeg, 1) };

    private static bool Same(MosaicSettings a, MosaicSettings b) =>
        a.Columns == b.Columns && a.Rows == b.Rows && Math.Abs(a.OverlapFraction - b.OverlapFraction) < 0.005
        && Math.Abs(FramingRules.LongSideDeg(a.CameraAngleDeg - b.CameraAngleDeg + 90.0) - 90.0) > 89.95;
}
