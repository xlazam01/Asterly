using System.Globalization;
using Planner.Core;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>One filter line of the Rig editor: its name, kind and role, and the typical flat exposure (empty for none).</summary>
public sealed class FilterEditRow : ViewModelBase
{
    private string _name, _kind, _role, _flatExposure, _stationName;

    public FilterEditRow(string name, string kind, string role, string flatExposure, string stationName = "")
    {
        _name = name;
        _kind = kind;
        _role = role;
        _flatExposure = flatExposure;
        _stationName = stationName;
    }

    /// <summary>The filter's name on NINA's filter wheel when it differs (#125); empty means the same as Name.</summary>
    public string StationName { get => _stationName; set => Set(ref _stationName, value); }

    public string Name { get => _name; set => Set(ref _name, value); }

    public string Kind { get => _kind; set => Set(ref _kind, value); }

    public string Role { get => _role; set => Set(ref _role, value); }

    /// <summary>Seconds, as typed; empty means no typical flat exposure is set for the filter.</summary>
    public string FlatExposure { get => _flatExposure; set => Set(ref _flatExposure, value); }

    /// <summary>The catalogue filter the line was added from (#342); null for a line typed by hand.</summary>
    public string? CatalogueId { get; init; }

    public static FilterEditRow From(FilterLine line) =>
        new(line.Name, line.Kind, line.Role, line.FlatExposure, line.StationName) { CatalogueId = line.CatalogueId };
}

/// <summary>
/// The Rig editor of the Settings page. It edits the Rig files in the data folder directly (ticket #53): what is shown is read from
/// the file, a save writes the same file in place with unknown fields kept, and the file is read back with the loader the app uses, so
/// the loader's own messages are the validation. Nothing is written while a line is wrong. A Rig is never renamed or deleted here: its
/// file name is its name, and removing a file is left to the owner.
/// </summary>
public sealed class RigEditorViewModel : ViewModelBase, IProfileEditor
{
    public static readonly IReadOnlyList<string> DarksChoices = new[] { "none", "shared", "perSession" };
    public static readonly IReadOnlyList<string> OffsetChoices = new[] { "synthetic", "biasFrames", "none" };
    public static readonly IReadOnlyList<string> AmpGlowChoices = new[] { "none", "mild", "strong" };
    public static readonly IReadOnlyList<string> FlatsChoices = new[] { "panel", "sky" };
    public static readonly IReadOnlyList<string> KindChoices = new[] { "narrowband", "broadband" };
    public static readonly IReadOnlyList<string> RoleChoices = new[] { "other", "dualBand", "siiOiii", "lightPollution", "uvIrCut" };

    /// <summary>The words the editor shows for the values the Rig file keeps (#132): "Dual-band", not "dualBand".</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter Words = new Avalonia.Data.Converters.FuncValueConverter<string?, string?>(value => value switch
    {
        "other" => "Other",
        "dualBand" => "Dual-band",
        "siiOiii" => "SII-OIII",
        "lightPollution" => "Light pollution",
        "uvIrCut" => "UV-IR cut",
        "narrowband" => "Narrowband",
        "broadband" => "Broadband",
        "" => "This Rig only",
        "none" => "None",
        "shared" => "Shared library",
        "perSession" => "Each session",
        "synthetic" => "Synthetic",
        "biasFrames" => "Bias frames",
        "yes" => "Yes",
        "no" => "No",
        "mild" => "Mild",
        "strong" => "Strong",
        "panel" => "Flat panel",
        "sky" => "Sky flats",
        _ => value,
    });

    /// <summary>For the pickers of an optional part: no part means the Rig has none.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter NoneWords = new Avalonia.Data.Converters.FuncValueConverter<string?, string?>(
        value => string.IsNullOrEmpty(value) ? "None" : value);

    /// <summary>For the pickers of a mandatory part: no part means an older Rig that keeps the values in its own file.</summary>
    public static readonly Avalonia.Data.Converters.IValueConverter InlineWords = new Avalonia.Data.Converters.FuncValueConverter<string?, string?>(
        value => string.IsNullOrEmpty(value) ? "In this Rig's file (convert to parts)" : value);

    /// <summary>
    /// For the slots of a mandatory part (#391): on a new Rig no part means None, as the Rig has no file yet; on a Rig that has one it means
    /// an older Rig that keeps the values in its own file. Values: the part, and whether the Rig is new.
    /// </summary>
    public static readonly Avalonia.Data.Converters.IMultiValueConverter SlotWords = new Avalonia.Data.Converters.FuncMultiValueConverter<object?, string?>(values =>
    {
        var v = values.ToList();
        var part = v.Count > 0 ? v[0] as string : null;
        var isNew = v.Count > 1 && v[1] is true;
        return string.IsNullOrEmpty(part) ? (isNew ? "None" : "In this Rig's file (convert to parts)") : part;
    });

    private readonly string _dataFolder;
    private readonly Action<string> _saved;
    private readonly Func<IReadOnlyList<string>?>? _ninaFilters;
    private IReadOnlyList<string> _names;
    private string? _selected;
    private bool _isNew;
    private string? _message;
    private string _name = "", _scopeName = "", _focalLength = "", _cameraName = "", _sensorWidth = "", _sensorHeight = "", _pixelSize = "";
    private string _darks = "none", _flatDarkMin = "", _offset = "synthetic", _ampGlow = "none", _flatsMethod = "panel", _mount = "";
    private string _lightExposure = "", _lightGain = "", _lightOffset = "", _lightBinning = "";
    private bool _cooled, _rotator;
    private IReadOnlyList<FilterEditRow> _filters = Array.Empty<FilterEditRow>();

    // #322: the equipment part each section is kept as ("" keeps it in the Rig file), and the parts the data folder has.
    private readonly Dictionary<PartKind, string> _parts = Enum.GetValues<PartKind>().ToDictionary(k => k, _ => "");
    private readonly Dictionary<PartKind, IReadOnlyList<string>> _partChoices = new();
    private string _rotatorName = "";
    private readonly Dictionary<PartKind, ExtraSectionViewModel> _sections = new();

    /// <param name="saved">Called with the Rig's name after a save, so the rest of the app can look again.</param>
    /// <param name="ninaFilters">The filter names the active station's wheel reported at the last check, or null when it has not listed them.</param>
    /// <param name="initial">The Rig to show first: the one chosen in the rail (#391); the first file when null.</param>
    public RigEditorViewModel(string dataFolder, Action<string> saved, Func<IReadOnlyList<string>?>? ninaFilters = null, string? initial = null)
    {
        _dataFolder = dataFolder;
        _saved = saved;
        _ninaFilters = ninaFilters;
        _names = DataLists.Names(dataFolder, "rigs");
        foreach (var kind in ExtraFields.Kinds)
        {
            var section = new ExtraSectionViewModel(
                kind, () => _parts[kind], part => ChoosePart(kind, part), () => KeepAsPart(kind), () => DeletePart(kind), SharedFor);
            section.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(ExtraSectionViewModel.IsPresent) or nameof(ExtraSectionViewModel.Name))
                {
                    Raise(nameof(IsDirty));
                    RaiseShared();
                    Raise(nameof(SkyText));
                    Raise(nameof(GuideText));
                }
            };
            foreach (var row in section.Fields)
                row.PropertyChanged += (_, _) =>
                {
                    Raise(nameof(IsDirty));
                    Raise(nameof(SkyText));
                    Raise(nameof(GuideText));
                };
            _sections[kind] = section;
        }

        NewCommand = new ParameterCommand(_ => StartNew());
        StartRenameCommand = new ParameterCommand(_ => StartRename());
        PreviewRenameCommand = new ParameterCommand(_ => PreviewRename());
        ApplyRenameCommand = new ParameterCommand(_ => ApplyRename());
        CancelRenameCommand = new ParameterCommand(_ => CancelRename());
        DeletePartCommand = new ParameterCommand(kind => { if (kind is string text && Enum.TryParse<PartKind>(text, out var parsed)) DeletePart(parsed); });
        SaveCommand = new ParameterCommand(_ => Save());
        RevertCommand = new ParameterCommand(_ => Revert());
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not null && !e.PropertyName.EndsWith("Shared", StringComparison.Ordinal) && e.PropertyName is not (nameof(IsDirty) or nameof(Message) or nameof(Names) or nameof(SkyText)
                or nameof(ScopeParts) or nameof(CameraParts) or nameof(FilterSetParts) or nameof(MountParts) or nameof(RotatorParts)
                or nameof(SmartTelescopeParts) or nameof(IsSmartTelescope) or nameof(Errors)))
            {
                Raise(nameof(IsDirty));
                if (!Errors.IsEmpty)
                    Errors = RigFieldErrors.None;                   // an edit takes the marks away; the next Save checks again
            }
            if (e.PropertyName is nameof(FocalLength) or nameof(SensorWidth) or nameof(SensorHeight) or nameof(PixelSize))
                Raise(nameof(SkyText));
        };
        AddFilterCommand = new ParameterCommand(_ => Filters = Filters.Append(new FilterEditRow("", "broadband", "other", "")).ToList());
        RemoveFilterCommand = new ParameterCommand(row => Filters = Filters.Where(f => !ReferenceEquals(f, row)).ToList());
        AddNinaFiltersCommand = new ParameterCommand(_ => AddNinaFilters());
        ResetDarksCommand = new ParameterCommand(_ => Darks = "none");
        ResetFlatDarkMinCommand = new ParameterCommand(_ => FlatDarkMin = Number(RigFile.DefaultFlatDarkMinExposureSec));
        ResetOffsetCorrectionCommand = new ParameterCommand(_ => OffsetCorrection = "synthetic");
        ResetAmpGlowCommand = new ParameterCommand(_ => AmpGlow = "none");
        KeepAsPartCommand = new ParameterCommand(kind => { if (kind is string text && Enum.TryParse<PartKind>(text, out var parsed)) KeepAsPart(parsed); });
        RefreshPartChoices();
        Load(initial is not null && _names.Contains(initial) ? initial : _names.FirstOrDefault());
    }

    // ---- #322: equipment parts. A section chosen from the library is loaded into the fields; saving the Rig writes the fields back to the
    // part file, so every Rig that uses the part changes with it. "Keep as part" starts a new part from the fields of the section.

    public IReadOnlyList<string> ScopeParts => _partChoices[PartKind.Scope];

    public IReadOnlyList<string> CameraParts => _partChoices[PartKind.Camera];

    public IReadOnlyList<string> FilterSetParts => _partChoices[PartKind.FilterSet];

    public IReadOnlyList<string> MountParts => _partChoices[PartKind.Mount];

    public IReadOnlyList<string> RotatorParts => _partChoices[PartKind.Rotator];

    /// <summary>The smart telescope parts (CAT-006); one stands for the telescope, camera and filters of the Rig.</summary>
    public IReadOnlyList<string> SmartTelescopeParts => _partChoices[PartKind.SmartTelescope];

    public string SmartTelescopePart { get => _parts[PartKind.SmartTelescope]; set => ChoosePart(PartKind.SmartTelescope, value); }

    /// <summary>The Rig is a smart telescope: its telescope, camera and filters come from that part and are not chosen apart.</summary>
    public bool IsSmartTelescope => _parts[PartKind.SmartTelescope].Length > 0;

    public string ScopePart { get => _parts[PartKind.Scope]; set => ChoosePart(PartKind.Scope, value); }

    public string CameraPart { get => _parts[PartKind.Camera]; set => ChoosePart(PartKind.Camera, value); }

    public string FilterSetPart { get => _parts[PartKind.FilterSet]; set => ChoosePart(PartKind.FilterSet, value); }

    public string MountPart { get => _parts[PartKind.Mount]; set => ChoosePart(PartKind.Mount, value); }

    public string RotatorPart { get => _parts[PartKind.Rotator]; set => ChoosePart(PartKind.Rotator, value); }

    /// <summary>The name a rotator is kept under as a part; a Rig file only records that there is a rotator.</summary>
    public string RotatorName { get => _rotatorName; set => Set(ref _rotatorName, value); }

    /// <summary>Starts a part from the fields of a section: the parameter is a PartKind name.</summary>
    public ParameterCommand KeepAsPartCommand { get; }

    /// <summary>Deletes the part file chosen for a section, if no Rig uses it: the parameter is a PartKind name.</summary>
    public ParameterCommand DeletePartCommand { get; }

    /// <summary>Reads the part files again after the Parts tab changed one: the pickers list them and the values shown are the part's own.</summary>
    public void RefreshParts()
    {
        RefreshPartChoices(keepUnsaved: IsDirty);
        if (!IsDirty && _selected is not null)
            Load(_selected);
        else
            RaiseShared();
    }

    /// <summary>
    /// The Rig holds a section in its own file (an older Rig): it can only be changed on the Parts tab once it is a part. "Convert to parts"
    /// makes one part of each, named from the section.
    /// </summary>
    public bool HasInlineSections => HasForm && !_isNew && (
        (!IsSmartTelescope && (_parts[PartKind.Scope].Length == 0 || _parts[PartKind.Camera].Length == 0 || _parts[PartKind.FilterSet].Length == 0))
        || (_mount.Length > 0 && _parts[PartKind.Mount].Length == 0) || (_rotator && _parts[PartKind.Rotator].Length == 0)
        || ExtraFields.Kinds.Any(k => Has(k) && _parts[k].Length == 0));

    public ParameterCommand ConvertToPartsCommand => _convert ??= new ParameterCommand(_ => ConvertToParts());

    private ParameterCommand? _convert;

    private void ConvertToParts()
    {
        var made = new List<string>();
        foreach (var kind in Enum.GetValues<PartKind>())
        {
            if (_parts[kind].Length > 0)
                continue;
            var present = kind switch
            {
                PartKind.Scope or PartKind.Camera or PartKind.FilterSet => !IsSmartTelescope,
                PartKind.SmartTelescope => false,   // a smart telescope is only ever a part
                PartKind.Mount => _mount.Trim().Length > 0,
                PartKind.Rotator => _rotator,
                _ => Has(kind),
            };
            if (!present)
                continue;

            var display = kind switch
            {
                PartKind.Scope => _scopeName,
                PartKind.Camera => _cameraName,
                PartKind.FilterSet => string.IsNullOrWhiteSpace(_name) ? "" : _name.Trim() + "-filters",
                PartKind.Mount => _mount,
                PartKind.Rotator => string.IsNullOrWhiteSpace(_rotatorName) ? "Rotator" : _rotatorName,
                _ => string.IsNullOrWhiteSpace(_sections[kind].Name) && kind == PartKind.Reducer ? "Reducer" : _sections[kind].Name,
            };
            var baseName = EquipmentLibrary.FileName(display);
            if (baseName.Length == 0)
            {
                Message = kind == PartKind.FilterSet ? "Give the Rig a name first; the filter set is kept as <name>-filters." : $"Give the {PartWord(kind)} a name first; the part is kept under it.";
                return;
            }

            var file = baseName;
            for (var n = 2; _partChoices[kind].Contains(file); n++)
                file = $"{baseName}-{n}";
            if (ExtraFields.IsExtra(kind) && string.IsNullOrWhiteSpace(_sections[kind].Name))
                _sections[kind].Name = display;
            if (kind == PartKind.Rotator)
                RotatorName = display;
            SetNewPart(kind, file);
            made.Add($"{PartWord(kind)} {file}");
        }

        Message = made.Count == 0 ? "Every section is a part already." : $"Made parts from this Rig's own sections: {string.Join(", ", made)}. Save to write them and the Rig.";
    }

    public ExtraSectionViewModel ReducerSection => _sections[PartKind.Reducer];

    public ExtraSectionViewModel GuideScopeSection => _sections[PartKind.GuideScope];

    public ExtraSectionViewModel GuideCameraSection => _sections[PartKind.GuideCamera];

    public ExtraSectionViewModel FocuserSection => _sections[PartKind.Focuser];

    public ExtraSectionViewModel FlatPanelSection => _sections[PartKind.FlatPanel];

    public ExtraSectionViewModel PowerBoxSection => _sections[PartKind.PowerBox];

    public bool HasScopePart => _parts[PartKind.Scope].Length > 0;

    public bool HasCameraPart => _parts[PartKind.Camera].Length > 0;

    public bool HasFilterSetPart => _parts[PartKind.FilterSet].Length > 0;

    public bool HasMountPart => _parts[PartKind.Mount].Length > 0;

    public bool HasRotatorPart => _parts[PartKind.Rotator].Length > 0;

    /// <param name="keepUnsaved">Keeps a part this form will write on the next save in its list, although it has no file yet.</param>
    private void RefreshPartChoices(bool keepUnsaved = false)
    {
        // A list with the same items keeps its instance and raises nothing: a dropdown given a new ItemsSource keeps its old selection and
        // writes it back to the Rig, which put the rail Rig's parts into a new Rig (#391).
        var changed = false;
        foreach (var kind in Enum.GetValues<PartKind>())
        {
            var list = new[] { "" }.Concat(EquipmentLibrary.Names(_dataFolder, kind)).ToList();
            if (keepUnsaved && !list.Contains(_parts[kind]))
                list.Add(_parts[kind]);
            if (_partChoices.TryGetValue(kind, out var old) && old.SequenceEqual(list))
                continue;
            _partChoices[kind] = list;
            changed = true;
        }

        if (changed)
            RaisePartChoices();
    }

    /// <summary>
    /// Chooses a part that is written by the next save. Its name goes into the dropdown's list first: a dropdown given a selection it does
    /// not list clears it and writes that back, which undid "Convert to parts" on the open page.
    /// </summary>
    private void SetNewPart(PartKind kind, string file)
    {
        if (!_partChoices[kind].Contains(file))
        {
            _partChoices[kind] = _partChoices[kind].Append(file).ToList();
            RaisePartChoices();
        }

        SetPartValue(kind, file);
    }

    private void RaisePartChoices()
    {
        Raise(nameof(ScopeParts));
        Raise(nameof(CameraParts));
        Raise(nameof(FilterSetParts));
        Raise(nameof(MountParts));
        Raise(nameof(RotatorParts));
        Raise(nameof(SmartTelescopeParts));
        foreach (var section in _sections.Values)
            section.Parts = _partChoices[section.Kind];
    }

    private static string PartWord(PartKind kind) => kind switch
    {
        PartKind.Scope => "telescope", PartKind.Camera => "camera", PartKind.FilterSet => "filter set", PartKind.Mount => "mount",
        PartKind.Rotator => "rotator", PartKind.SmartTelescope => "smart telescope", _ => ExtraFields.Title(kind).ToLowerInvariant(),
    };

    private string PartProperty(PartKind kind) => kind switch
    {
        PartKind.Scope => nameof(ScopePart), PartKind.Camera => nameof(CameraPart), PartKind.FilterSet => nameof(FilterSetPart),
        PartKind.Mount => nameof(MountPart), PartKind.Rotator => nameof(RotatorPart), PartKind.SmartTelescope => nameof(SmartTelescopePart),
        _ => nameof(Message),
    };

    /// <summary>The Rigs that also use the part chosen for a slot, as "A, B"; null when this Rig is the only one, or the slot is empty (#412).</summary>
    private string? SharedFor(PartKind kind)
    {
        var part = _parts[kind];
        if (part.Length == 0 || (kind == PartKind.Rotator && !_rotator) || (_sections.TryGetValue(kind, out var section) && !section.IsPresent))
            return null;

        var others = EquipmentLibrary.UsedBy(_dataFolder, kind, part).Where(n => n != _selected).ToList();
        return others.Count == 0 ? null : string.Join(", ", others);
    }

    public string? SmartTelescopePartShared => SharedFor(PartKind.SmartTelescope);

    public string? ScopePartShared => SharedFor(PartKind.Scope);

    public string? CameraPartShared => SharedFor(PartKind.Camera);

    public string? FilterSetPartShared => SharedFor(PartKind.FilterSet);

    public string? MountPartShared => SharedFor(PartKind.Mount);

    public string? RotatorPartShared => SharedFor(PartKind.Rotator);

    private void RaiseShared()
    {
        Raise(nameof(SmartTelescopePartShared));
        Raise(nameof(ScopePartShared));
        Raise(nameof(CameraPartShared));
        Raise(nameof(FilterSetPartShared));
        Raise(nameof(MountPartShared));
        Raise(nameof(RotatorPartShared));
        foreach (var section in _sections.Values)
            section.RaiseShared();
    }

    private void SetPartValue(PartKind kind, string part)
    {
        _parts[kind] = part;
        RaisePart(kind);
        RaiseShared();
        Raise(nameof(IsDirty));
        Raise(nameof(HasInlineSections));
        Raise(nameof(IsSmartTelescope));
    }

    private void RaisePart(PartKind kind)
    {
        if (_sections.TryGetValue(kind, out var section))
        {
            section.RaisePart();
            return;
        }

        Raise(PartProperty(kind));
        Raise("Has" + PartProperty(kind));
    }

    private void DeletePart(PartKind kind)
    {
        var part = _parts[kind];
        if (part.Length == 0)
        {
            Message = $"Choose the {PartWord(kind)} part to delete first.";
            return;
        }

        try
        {
            EquipmentLibrary.Delete(_dataFolder, kind, part);
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Message = ex.Message;
            return;
        }

        SetPartValue(kind, "");
        RefreshPartChoices();
        Message = $"Deleted the {PartWord(kind)} part {part}. Its values stay in this Rig's fields and are saved inline.";
    }

    /// <summary>Picks a part from the library: its values are shown in the fields. "This Rig only" keeps the values as they are, inline.</summary>
    private void ChoosePart(PartKind kind, string? part)
    {
        part ??= "";
        if (_parts[kind] == part)
            return;

        SetPartValue(kind, part);
        if (part.Length == 0)
        {
            // Optional parts: no part means the Rig has none. The telescope, camera and filter set keep their values inline (an older Rig).
            if (ExtraFields.IsExtra(kind))
                _sections[kind].Clear();
            else if (kind == PartKind.Mount)
                Mount = "";
            else if (kind == PartKind.Rotator)
            {
                Rotator = false;
                RotatorName = "";
            }
            else if (kind == PartKind.SmartTelescope)
            {
                Message = "The Rig is no longer a smart telescope: choose its telescope, camera and filter set.";
                return;
            }

            Message = ExtraFields.IsExtra(kind) || kind is PartKind.Mount or PartKind.Rotator
                ? $"This Rig has no {PartWord(kind)}; the part file is not changed."
                : $"The {PartWord(kind)} is kept in this Rig's file only; the part file is not changed.";
            return;
        }

        try
        {
            if (ExtraFields.IsExtra(kind))
            {
                _sections[kind].Load(RigFile.ReadExtraPart(_dataFolder, kind, part), present: true);
                Message = $"Loaded the {PartWord(kind)} {part}. Saving this Rig saves any change here into the part.";
                return;
            }

            var rig = RigFile.ReadPart(_dataFolder, kind, part);
            switch (kind)
            {
                case PartKind.Scope:
                    ScopeName = rig.Scope.Name;
                    FocalLength = Number(rig.Scope.FocalLengthMm);
                    break;
                case PartKind.Camera:
                    LoadCamera(rig.Camera);
                    break;
                case PartKind.FilterSet:
                    Filters = FilterRows(rig.Filters);
                    break;
                case PartKind.Mount:
                    Mount = rig.Mount ?? "";
                    break;
                case PartKind.SmartTelescope:
                    // The device stands for the telescope, camera and filters (CAT-006); the fields show its values for the field of view.
                    ScopeName = rig.Scope.Name;
                    FocalLength = Number(rig.Scope.FocalLengthMm);
                    LoadCamera(rig.Camera);
                    Filters = FilterRows(rig.Filters);
                    Message = $"This Rig is the smart telescope {part}: its telescope, camera and filters come from the part. Export says it does not run NINA.";
                    return;
                default:
                    Rotator = true;
                    RotatorName = part;
                    break;
            }

            Message = $"Loaded the {PartWord(kind)} {part}. Saving this Rig saves any change here into the part.";
        }
        catch (DataFileException ex)
        {
            Message = ex.Message;
        }
    }

    private void KeepAsPart(PartKind kind)
    {
        var display = kind switch
        {
            PartKind.Scope => _scopeName,
            PartKind.Camera => _cameraName,
            PartKind.FilterSet => string.IsNullOrWhiteSpace(_name) ? "" : _name.Trim() + "-filters",
            PartKind.Mount => _mount,
            PartKind.Rotator => _rotatorName,
            _ => _sections[kind].Name,
        };
        var file = EquipmentLibrary.FileName(display);
        if (file.Length == 0)
        {
            Message = kind == PartKind.FilterSet
                ? "Give the Rig a name first; the filter set is kept as <name>-filters."
                : $"Give the {PartWord(kind)} a name first; the part is kept under it.";
            return;
        }

        if (kind == PartKind.Rotator && !_rotator)
        {
            Message = "Tick Rotator first.";
            return;
        }

        if (ExtraFields.IsExtra(kind) && !_sections[kind].IsPresent)
        {
            Message = $"Add the {PartWord(kind)} first.";
            return;
        }

        if (_partChoices[kind].Contains(file))
        {
            Message = $"There is already a {PartWord(kind)} part named {file}; choose it from the list instead.";
            return;
        }

        SetNewPart(kind, file);
        Message = $"The {PartWord(kind)} will be kept as the part {file} when you save; other Rigs can then use it.";
    }

    private void LoadCamera(Camera camera)
    {
        CameraName = camera.Name;
        SensorWidth = Number(camera.SensorWidthMm);
        SensorHeight = Number(camera.SensorHeightMm);
        PixelSize = Number(camera.PixelSizeUm);
        Cooled = camera.Cooled;
        Darks = camera.Darks switch { DarksSetting.Shared => "shared", DarksSetting.PerSession => "perSession", _ => "none" };
        FlatDarkMin = Number(camera.FlatDarkMinExposureSec);
        OffsetCorrection = camera.FlatOffsetCorrection switch { FlatOffsetCorrection.BiasFrames => "biasFrames", FlatOffsetCorrection.None => "none", _ => "synthetic" };
        AmpGlow = camera.AmpGlow switch { Engine.AmpGlow.Mild => "mild", Engine.AmpGlow.Strong => "strong", _ => "none" };
    }

    private static List<FilterEditRow> FilterRows(IEnumerable<Filter> filters) => filters.Select(f => new FilterEditRow(
        f.Name, f.Kind == FilterKind.Narrowband ? "narrowband" : "broadband", Role(f.Role), f.FlatExposureSec is { } e ? Number(e) : "",
        f.StationName ?? "")).ToList();

    private RigParts CurrentParts() => new(
        Link(PartKind.Scope), Link(PartKind.Camera), Link(PartKind.FilterSet), Link(PartKind.Mount), _rotator ? Link(PartKind.Rotator) : null,
        Used(PartKind.Reducer), Used(PartKind.GuideScope), Used(PartKind.GuideCamera), Used(PartKind.Focuser), Used(PartKind.FlatPanel), Used(PartKind.PowerBox),
        Link(PartKind.SmartTelescope));

    private string? Link(PartKind kind) => _parts[kind].Length == 0 ? null : _parts[kind];

    /// <summary>Whether the Rig has this optional part; a reducer with no factor typed is none.</summary>
    private bool Has(PartKind kind) => _sections[kind].IsPresent && (kind != PartKind.Reducer || _sections[kind].Value("factor").Trim().Length > 0);

    private string? Used(PartKind kind) => Has(kind) ? Link(kind) : null;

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

    /// <summary>The form holds a Rig that has no file yet; its name can be typed.</summary>
    public bool IsNew { get => _isNew; private set { if (Set(ref _isNew, value)) Raise(nameof(NameIsEditable)); } }

    public bool NameIsEditable => _isNew;

    // ---- rename (#330) --------------------------------------------------------------------------------------------

    private RigRename? _renamePlan;
    private string _renameName = "";
    private bool _renameOpen;

    /// <summary>The Rig's name is also its file name, so a rename moves the file and every reference in one step after the changes are listed.</summary>
    public bool CanRename => _selected is not null && !_isNew;

    /// <summary>Whether a Rig name is the default Rig at start (saved or waiting for the Save bar), set by the app; its setting follows a rename.</summary>
    public Func<string, bool>? IsDefaultRig { get; set; }

    /// <summary>Called with the old and the new name after a rename was done, so the rest of the app follows.</summary>
    public Action<string, string>? Renamed { get; set; }

    public bool RenameOpen { get => _renameOpen; private set => Set(ref _renameOpen, value); }

    public string RenameName
    {
        get => _renameName;
        set
        {
            if (Set(ref _renameName, value))
                ClearRenamePlan();
        }
    }

    /// <summary>The list of what the rename would change, or null before it was asked for.</summary>
    public IReadOnlyList<string>? RenameChanges { get; private set; }

    public bool CanApplyRename => _renamePlan is { CanApply: true };

    public ParameterCommand StartRenameCommand { get; }

    public ParameterCommand PreviewRenameCommand { get; }

    public ParameterCommand ApplyRenameCommand { get; }

    public ParameterCommand CancelRenameCommand { get; }

    private void ClearRenamePlan()
    {
        _renamePlan = null;
        RenameChanges = null;
        Raise(nameof(RenameChanges));
        Raise(nameof(CanApplyRename));
    }

    private void StartRename()
    {
        if (!CanRename)
            return;
        if (IsDirty)
        {
            Message = "Save or revert the changes to this Rig first, then rename it.";
            return;
        }

        Message = null;
        _renameName = _selected!;
        Raise(nameof(RenameName));
        ClearRenamePlan();
        RenameOpen = true;
    }

    private void CancelRename()
    {
        RenameOpen = false;
        ClearRenamePlan();
    }

    private void PreviewRename()
    {
        if (_selected is not { } old)
            return;

        var plan = RigRename.Plan(_dataFolder, old, _renameName.Trim());
        _renamePlan = plan;
        var lines = new List<string>(plan.Changes);
        if (plan.CanApply && IsDefaultRig?.Invoke(old) == true)
            lines.Add($"Rig at start in Settings: {old} becomes {_renameName.Trim()}");
        if (!plan.CanApply)
            lines = new List<string> { "Not renamed: " + plan.Refusal };
        RenameChanges = lines;
        Raise(nameof(RenameChanges));
        Raise(nameof(CanApplyRename));
    }

    private void ApplyRename()
    {
        if (_renamePlan is not { CanApply: true } plan || _selected is not { } old)
            return;

        try
        {
            plan.Apply();
        }
        catch (DataFileException ex)
        {
            Message = ex.Message;
            return;
        }

        RenameOpen = false;
        ClearRenamePlan();
        Names = DataLists.Names(_dataFolder, "rigs");
        Renamed?.Invoke(old, plan.New);
        Load(plan.New);
        Message = $"Renamed {old} to {plan.New}.";
    }

    public bool HasForm => _isNew || _selected is not null;

    public ParameterCommand NewCommand { get; }

    public ParameterCommand SaveCommand { get; }

    public ParameterCommand RevertCommand { get; }

    public ParameterCommand AddFilterCommand { get; }

    public ParameterCommand RemoveFilterCommand { get; }

    /// <summary>Adds the filters NINA's wheel lists that the Rig lacks, by name or by its name in NINA; their kind is left to choose.</summary>
    public ParameterCommand AddNinaFiltersCommand { get; }

    public ParameterCommand ResetDarksCommand { get; }

    public ParameterCommand ResetFlatDarkMinCommand { get; }

    public ParameterCommand ResetOffsetCorrectionCommand { get; }

    public ParameterCommand ResetAmpGlowCommand { get; }

    public string? Message { get => _message; private set => Set(ref _message, value); }

    /// <summary>What the last Save refused, at the field it belongs to (#391); empty when nothing was refused or a field was edited since.</summary>
    public RigFieldErrors Errors { get => _errors; private set => Set(ref _errors, value); }

    private RigFieldErrors _errors = RigFieldErrors.None;

    /// <summary>
    /// The field of view, pixel scale and sampling of the numbers in the form (#137), as they are typed; null while one of them is not a
    /// number yet. Computed, like Frame's lines, from the same engine rules.
    /// </summary>
    public string? SkyText
    {
        get
        {
            static double? Number(string text) =>
                double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
            if (Number(_focalLength) is not { } focal || Number(_sensorWidth) is not { } width || Number(_sensorHeight) is not { } height
                || Number(_pixelSize) is not { } pixel)
                return null;
            var reducerText = Reducer;
            double? reducer = string.IsNullOrWhiteSpace(reducerText) ? null : Number(reducerText);
            if (!string.IsNullOrWhiteSpace(reducerText) && reducer is null)
                return null;

            var effective = focal * (reducer ?? 1.0);
            double Side(double mm) => Planner.Engine.FieldOfView.Side(mm, effective) * 60.0;
            var invariant = System.Globalization.CultureInfo.InvariantCulture;
            return $"On the sky: {Side(width).ToString("0.0", invariant)} x {Side(height).ToString("0.0", invariant)} arcmin, "
                + $"{Planner.Engine.Sampling.Line(Planner.Engine.Sampling.ArcsecPerPixel(pixel, focal, reducer))} (computed)";
        }
    }

    public string Name { get => _name; set => Set(ref _name, value); }

    public string ScopeName { get => _scopeName; set => Set(ref _scopeName, value); }

    public string FocalLength { get => _focalLength; set => Set(ref _focalLength, value); }

    /// <summary>The reducer factor, for example 0.8; empty for none.</summary>
    public string Reducer
    {
        get => _sections[PartKind.Reducer].Value("factor");
        set
        {
            var section = _sections[PartKind.Reducer];
            section.SetValue("factor", value);
            if (value.Length > 0 && !section.IsPresent)
                section.IsPresent = true;
            Raise(nameof(Reducer));
        }
    }

    /// <summary>
    /// What the guide scope and guide camera give on the sky, as typed: the guiding scale and how it compares with the imaging scale.
    /// Null while one of the numbers is missing.
    /// </summary>
    public string? GuideText
    {
        get
        {
            static double? Num(string text) =>
                double.TryParse(text.Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
            var scope = _sections[PartKind.GuideScope];
            var camera = _sections[PartKind.GuideCamera];
            if (!scope.IsPresent || !camera.IsPresent || Num(scope.Value("focalLengthMm")) is not { } focal || Num(camera.Value("pixelSizeUm")) is not { } pixel)
                return null;

            var guide = Planner.Engine.Sampling.ArcsecPerPixel(pixel, focal, null);
            var text = $"Guiding: {Planner.Engine.Sampling.Line(guide)} (computed)";
            if (Num(_focalLength) is { } main && Num(_pixelSize) is { } mainPixel)
            {
                var imaging = Planner.Engine.Sampling.ArcsecPerPixel(mainPixel, main, Num(Reducer));
                text += $"; imaging scale is {imaging.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)} arcsec per pixel";
            }

            return text;
        }
    }

    public string CameraName { get => _cameraName; set => Set(ref _cameraName, value); }

    public string SensorWidth { get => _sensorWidth; set => Set(ref _sensorWidth, value); }

    public string SensorHeight { get => _sensorHeight; set => Set(ref _sensorHeight, value); }

    public string PixelSize { get => _pixelSize; set => Set(ref _pixelSize, value); }

    public bool Cooled { get => _cooled; set => Set(ref _cooled, value); }

    // The calibration values have a built-in default when the file names none; each says "default" or "manual" and can be reset.
    public string Darks { get => _darks; set { if (Set(ref _darks, value)) Raise(nameof(DarksSource)); } }

    public string DarksSource => _darks == "none" ? "default" : "manual";

    public string FlatDarkMin { get => _flatDarkMin; set { if (Set(ref _flatDarkMin, value)) Raise(nameof(FlatDarkMinSource)); } }

    public string FlatDarkMinSource =>
        SettingRow.TryNumber(_flatDarkMin, out var v) && v == RigFile.DefaultFlatDarkMinExposureSec ? "default" : "manual";

    public string OffsetCorrection { get => _offset; set { if (Set(ref _offset, value)) Raise(nameof(OffsetCorrectionSource)); } }

    public string OffsetCorrectionSource => _offset == "synthetic" ? "default" : "manual";

    public string AmpGlow { get => _ampGlow; set { if (Set(ref _ampGlow, value)) Raise(nameof(AmpGlowSource)); } }

    public string AmpGlowSource => _ampGlow == "none" ? "default" : "manual";

    public bool Rotator { get => _rotator; set => Set(ref _rotator, value); }

    public string Mount { get => _mount; set => Set(ref _mount, value); }

    public string FlatsMethod { get => _flatsMethod; set => Set(ref _flatsMethod, value); }

    // STN-003: the light frames' settings, for NINA and Polaris alike. Empty means not set: the export then keeps the NINA template's
    // value, or Polaris's default (180 s, the camera's own gain).
    public string LightExposure { get => _lightExposure; set => Set(ref _lightExposure, value); }

    public string LightGain { get => _lightGain; set => Set(ref _lightGain, value); }

    public string LightOffset { get => _lightOffset; set => Set(ref _lightOffset, value); }

    public string LightBinning { get => _lightBinning; set => Set(ref _lightBinning, value); }

    public IReadOnlyList<FilterEditRow> Filters
    {
        get => _filters;
        private set
        {
            if (!Set(ref _filters, value))
                return;
            foreach (var row in value)
                row.PropertyChanged += (_, _) => Raise(nameof(IsDirty));
        }
    }

    /// <summary>The form differs from the file it shows, or is a new Rig not yet saved (#129: the Settings Save bar shows it).</summary>
    public bool IsDirty => _isNew || (_selected is not null && _loadedPrint is not null && Print() != _loadedPrint);

    private string? _loadedPrint, _loadedFile, _loadedParts;

    private string Print() => string.Join("|", new[]
    {
        _name, _scopeName, _focalLength, string.Join("/", _sections.Values.Select(x => x.Print())), _cameraName, _sensorWidth, _sensorHeight, _pixelSize, _cooled.ToString(), _darks,
        _flatDarkMin, _offset, _ampGlow, _rotator.ToString(), _mount, _flatsMethod,
        _parts[PartKind.Scope], _parts[PartKind.Camera], _parts[PartKind.FilterSet], _parts[PartKind.Mount], _parts[PartKind.Rotator],
        _lightExposure, _lightGain, _lightOffset, _lightBinning,
    }.Concat(_filters.Select(f => $"{f.Name};{f.StationName};{f.Kind};{f.Role};{f.FlatExposure}")));

    public string Tab => "Rigs";

    private EditorSyncChoice? _syncChoice;

    /// <summary>Set while a sync changed this Rig's file under unsaved edits (SYNC-025): Save waits for the pick.</summary>
    public EditorSyncChoice? SyncChoice { get => _syncChoice; private set { if (Set(ref _syncChoice, value)) Raise(nameof(HasSyncChoice)); } }

    public bool HasSyncChoice => _syncChoice is not null;

    /// <summary>Raised after the user picked a version, so the Save bar reports it.</summary>
    public event Action? SyncPicked;

    /// <summary>
    /// A sync changed files of the data folder (relative, forward slashes). When the Rig's file is among them: a form without unsaved
    /// edits shows the new file; one with unsaved edits keeps them and asks on Save which version to keep (SYNC-025).
    /// </summary>
    public void FilesReceived(IReadOnlyList<string> files, Func<string, Planner.Sync.SyncVersion?> lastChange)
    {
        if (_selected is not { } name || _isNew || !EditorSyncChoice.Touches(files, $"rigs/{name}.json"))
            return;
        if (!IsDirty)
        {
            Load(name);
            return;
        }

        SyncChoice = new EditorSyncChoice($"Rig {name}", lastChange($"rigs/{name}.json"), KeepMine, TakeTheirs);
    }

    /// <summary>Reads the Rig again when its file or a part it uses was changed outside Settings; a form with unsaved edits stays, and Save asks.</summary>
    public void ReloadIfChanged()
    {
        if (_selected is { } name && !IsDirty && (RigText(name) != _loadedFile || PartsText(name) != _loadedParts))
            Load(name);
    }

    /// <summary>The Rig's own file as it is on the disk, to see a change made outside Settings; null when it cannot be read.</summary>
    private string? RigText(string name) => TextOf(() =>
    {
        var path = Path.Combine(_dataFolder, "rigs", name + ".json");
        return File.Exists(path) ? File.ReadAllText(path) : "";
    });

    /// <summary>The part files the Rig refers to. Only the values shown depend on them: a Save of the Rig never writes a part that exists.</summary>
    private string? PartsText(string name) => TextOf(() =>
    {
        var parts = RigFile.ReadParts(_dataFolder, name);
        return string.Join("\n", Enum.GetValues<PartKind>().Select(k => parts.Of(k) is { } part ? EquipmentLibrary.ReadText(_dataFolder, k, part) : ""));
    });

    private static string? TextOf(Func<string> read)
    {
        try
        {
            return read();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void KeepMine()
    {
        SyncChoice = null;
        _loadedFile = _selected is { } name ? RigText(name) : null;   // the other version was seen and turned down
        Save();
        SyncPicked?.Invoke();
    }

    private void TakeTheirs()
    {
        var name = _selected;
        var fromSync = _syncChoice?.IsFromSync ?? true;
        Load(name);
        // A file that cannot be read leaves the edits in the form, and the loader's message says why.
        Message ??= fromSync
            ? $"Took the other computer's version of Rig {name}; your unsaved edits were dropped."
            : $"Took the file of Rig {name}; your unsaved edits were dropped.";
        SyncPicked?.Invoke();
    }

    public void ClearMessage() => Message = null;

    public void Revert() => Load(_selected);

    /// <summary>Saves the form for the page's Save bar; true when the file was written.</summary>
    public bool SaveNow()
    {
        Save();
        return !IsDirty;
    }

    private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Role(FilterRole role) => role switch
    {
        FilterRole.DualBand => "dualBand", FilterRole.SiiOiii => "siiOiii", FilterRole.LightPollution => "lightPollution",
        FilterRole.UvIrCut => "uvIrCut", _ => "other",
    };

    /// <summary>Shows a Rig from its file; nothing when the name is null or the file cannot be read (the message then says why).</summary>
    private void Load(string? name)
    {
        SyncChoice = null;
        Errors = RigFieldErrors.None;
        IsNew = false;
        _selected = name;
        Raise(nameof(Selected));
        Raise(nameof(HasForm));
        Raise(nameof(CanRename));
        if (_renameOpen)
            CancelRename();
        if (name is null)
            return;

        var (file, partFiles) = (RigText(name), PartsText(name));
        try
        {
            var rig = RigFile.Load(_dataFolder, name);
            Name = rig.Name;
            ScopeName = rig.Scope.Name;
            FocalLength = Number(rig.Scope.FocalLengthMm);
            CameraName = rig.Camera.Name;
            SensorWidth = Number(rig.Camera.SensorWidthMm);
            SensorHeight = Number(rig.Camera.SensorHeightMm);
            PixelSize = Number(rig.Camera.PixelSizeUm);
            Cooled = rig.Camera.Cooled;
            Darks = rig.Camera.Darks switch { DarksSetting.Shared => "shared", DarksSetting.PerSession => "perSession", _ => "none" };
            FlatDarkMin = Number(rig.Camera.FlatDarkMinExposureSec);
            OffsetCorrection = rig.Camera.FlatOffsetCorrection switch { FlatOffsetCorrection.BiasFrames => "biasFrames", FlatOffsetCorrection.None => "none", _ => "synthetic" };
            AmpGlow = rig.Camera.AmpGlow switch { Engine.AmpGlow.Mild => "mild", Engine.AmpGlow.Strong => "strong", _ => "none" };
            Rotator = rig.HasRotator;
            Mount = rig.Mount ?? "";
            FlatsMethod = rig.FlatsMethod == Engine.FlatsMethod.Sky ? "sky" : "panel";
            LightExposure = rig.Light?.ExposureSec is { } light ? Number(light) : "";
            LightGain = rig.Light?.Gain?.ToString(CultureInfo.InvariantCulture) ?? "";
            LightOffset = rig.Light?.Offset?.ToString(CultureInfo.InvariantCulture) ?? "";
            LightBinning = rig.Light?.Binning?.ToString(CultureInfo.InvariantCulture) ?? "";
            Filters = FilterRows(rig.Filters);
            RefreshPartChoices();
            var parts = RigFile.ReadParts(_dataFolder, name);
            foreach (var kind in Enum.GetValues<PartKind>())
                _parts[kind] = parts.Of(kind) ?? "";
            RotatorName = parts.Rotator ?? "";
            var extras = RigFile.ReadExtras(_dataFolder, name);
            foreach (var kind in ExtraFields.Kinds)
            {
                if (extras.TryGetValue(kind, out var extra))
                    _sections[kind].Load(extra, present: true);
                else
                    _sections[kind].Clear();
            }

            // A reducer written the older way, as a number in the telescope, is shown as this Rig's own reducer and moves with the next save.
            if (!extras.ContainsKey(PartKind.Reducer) && rig.Scope.ReducerFactor is { } legacy)
                _sections[PartKind.Reducer].Load(new ExtraEquipment("Reducer", new Dictionary<string, string> { ["factor"] = Number(legacy) }), present: true);
            foreach (var kind in Enum.GetValues<PartKind>())
                RaisePart(kind);
            RaiseShared();
            _loadedPrint = Print();
            (_loadedFile, _loadedParts) = (file, partFiles);
            Raise(nameof(IsDirty));
            Raise(nameof(HasInlineSections));
            Message = null;
        }
        catch (DataFileException ex)
        {
            Message = ex.Message;
        }
    }

    private void AddNinaFilters()
    {
        if (_ninaFilters?.Invoke() is not { Count: > 0 } wheel)
        {
            Message = "The active station has not listed its filter wheel. Switch the connection on under Settings, Stations, and check it.";
            return;
        }

        static bool Blank(FilterEditRow row) =>
            string.IsNullOrWhiteSpace(row.Name) && string.IsNullOrWhiteSpace(row.StationName) && string.IsNullOrWhiteSpace(row.FlatExposure);
        var known = new HashSet<string>(
            _filters.SelectMany(f => new[] { f.Name.Trim(), f.StationName.Trim() }).Where(n => n.Length > 0), StringComparer.OrdinalIgnoreCase);
        var added = wheel.Select(n => n.Trim()).Where(n => n.Length > 0 && known.Add(n)).ToList();
        if (added.Count == 0)
        {
            Message = "Every filter the station lists is on this Rig already.";
            return;
        }

        // The kind is not guessed from a name: it decides what a filter is used for, so the owner chooses it before the save.
        Filters = _filters.Where(f => !Blank(f)).Concat(added.Select(n => new FilterEditRow(n, "", "other", ""))).ToList();
        Message = $"Added {added.Count} filter{(added.Count == 1 ? "" : "s")} from the station: {string.Join(", ", added)}. Choose the kind and role of each, then save.";
    }

    private void StartNew()
    {
        SyncChoice = null;
        Errors = RigFieldErrors.None;
        IsNew = true;
        _selected = null;
        Raise(nameof(Selected));
        Raise(nameof(HasForm));
        Raise(nameof(CanRename));
        if (_renameOpen)
            CancelRename();
        Name = ScopeName = CameraName = Mount = "";
        foreach (var section in _sections.Values)
            section.Clear();
        FocalLength = SensorWidth = SensorHeight = PixelSize = "";
        Cooled = false;
        Darks = "none";
        FlatDarkMin = Number(RigFile.DefaultFlatDarkMinExposureSec);
        OffsetCorrection = "synthetic";
        AmpGlow = "none";
        Rotator = false;
        RotatorName = "";
        foreach (var kind in Enum.GetValues<PartKind>())
            _parts[kind] = "";
        RefreshPartChoices();
        foreach (var kind in Enum.GetValues<PartKind>())
            RaisePart(kind);
        RaiseShared();
        FlatsMethod = "panel";
        LightExposure = LightGain = LightOffset = LightBinning = "";
        Filters = new[] { new FilterEditRow("", "broadband", "other", "") };
        Message = "A new Rig: choose its parts and save. The name becomes the file name.";
        Raise(nameof(HasInlineSections));
    }

    /// <summary>A number in the loader's range; an empty optional field gives null. A problem names the field as the form does.</summary>
    private static double? Checked(string label, string text, bool required, (double Min, double Max) range, string unit, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            if (required)
                problems.Add($"{label} is empty.");
            return null;
        }

        if (!SettingRow.TryNumber(text, out var number))
        {
            problems.Add($"{label} must be a number.");
            return null;
        }

        if (number < range.Min || number > range.Max)
        {
            problems.Add($"{label} must be from {Number(range.Min)} to {Number(range.Max)}{(unit.Length > 0 ? " " + unit : "")}.");
            return null;
        }

        return number;
    }

    private void Save()
    {
        if (_syncChoice is { } choice)
        {
            Message = $"Nothing was saved: {choice.What} was changed {(choice.IsFromSync ? "on another computer" : "outside Settings")} since you opened it; choose a version on the Rigs tab.";
            return;
        }

        if (!_isNew && _selected is { } open && RigText(open) != _loadedFile)
        {
            try
            {
                RigFile.RefuseNewer(_dataFolder, open);         // neither version could be saved: the reason is said, not asked about
            }
            catch (DataFileException ex)
            {
                Message = "Nothing was saved: " + ex.Message;
                return;
            }

            SyncChoice = EditorSyncChoice.ForFile($"Rig {open}", KeepMine, TakeTheirs);
            Message = $"Nothing was saved: Rig {open} was changed outside Settings since you opened it; choose a version on the Rigs tab.";
            return;
        }

        // Every field is checked here, in the form's words and against the loader's ranges (#146); the loader still reads the file back.
        var problems = new List<string>();
        if (_isNew && string.IsNullOrWhiteSpace(_name))
            problems.Add("Name is empty.");
        else if (_isNew && !RigFile.IsValidRigName(_name.Trim()))
            problems.Add($"Name '{_name.Trim()}' cannot be a file name; use {RigFile.RigNameRule}.");
        if (string.IsNullOrWhiteSpace(_scopeName))
            problems.Add("Telescope is empty.");
        var focal = Checked("Focal length", _focalLength, true, RigFile.FocalLengthMm, "mm", problems);
        var reducer = Checked("Reducer", Reducer, false, RigFile.Reducer, "", problems);
        if (string.IsNullOrWhiteSpace(_cameraName))
            problems.Add("Camera is empty.");
        var width = Checked("Sensor width", _sensorWidth, true, RigFile.SensorMm, "mm", problems);
        var height = Checked("Sensor height", _sensorHeight, true, RigFile.SensorMm, "mm", problems);
        var pixel = Checked("Pixel size", _pixelSize, true, RigFile.PixelSizeUm, "µm", problems);
        var flatDarkMin = Checked("Dark-flat threshold", _flatDarkMin, false, RigFile.FlatDarkMinExposureSec, "s", problems);
        var lightExposure = Checked("Light exposure", _lightExposure, false, RigFile.LightExposureSec, "s", problems);
        var lightGain = Checked("Gain", _lightGain, false, RigFile.GainOffset, "", problems);
        var lightOffset = Checked("Offset", _lightOffset, false, RigFile.GainOffset, "", problems);
        var lightBinning = Checked("Binning", _lightBinning, false, RigFile.Binning, "", problems);
        foreach (var (label, value) in new[] { ("Gain", lightGain), ("Offset", lightOffset), ("Binning", lightBinning) })
            if (value is { } whole && whole != Math.Floor(whole))
                problems.Add($"{label} must be a whole number.");

        var filters = new List<Filter>();
        foreach (var (row, index) in _filters.Select((r, i) => (r, i)))
        {
            var name = row.Name.Trim();
            var label = name.Length > 0 ? $"Filter {index + 1} ({name})" : $"Filter {index + 1}";
            if (name.Length == 0)
                problems.Add($"Filter {index + 1} has no name.");
            if (row.Kind is not ("narrowband" or "broadband"))
                problems.Add($"{label}: choose narrowband or broadband.");
            var exposure = Checked($"{label}: flat exposure", row.FlatExposure, false, RigFile.FlatExposureSec, "s", problems);
            filters.Add(new Filter(
                name, row.Kind == "narrowband" ? FilterKind.Narrowband : FilterKind.Broadband,
                row.Role switch
                {
                    "dualBand" => FilterRole.DualBand, "siiOiii" => FilterRole.SiiOiii, "lightPollution" => FilterRole.LightPollution,
                    "uvIrCut" => FilterRole.UvIrCut, _ => FilterRole.Other,
                },
                exposure,
                string.IsNullOrWhiteSpace(row.StationName) ? null : row.StationName.Trim()));
        }

        var extras = new Dictionary<PartKind, ExtraEquipment>();
        foreach (var kind in ExtraFields.Kinds.Where(Has))
        {
            var value = _sections[kind].ToEquipment();
            if (kind == PartKind.Reducer)
            {
                extras[kind] = string.IsNullOrWhiteSpace(value.Name) ? value with { Name = "Reducer" } : value;
                continue;   // the factor is checked above, in the form's words
            }

            problems.AddRange(ExtraFields.Problems(kind, value));
            extras[kind] = value;
        }

        if (filters.Count == 0)
            problems.Add("List at least one filter.");
        foreach (var twice in filters.Where(f => f.Name.Length > 0).GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"Two filters are named {twice.First().Name}; use each name once.");

        if (problems.Count > 0)
        {
            Errors = RigFieldErrors.Of(problems);
            Message = "Nothing was saved: " + string.Join(" ", problems);
            return;
        }

        var rig = new Rig(
            _name.Trim(),
            new Scope(_scopeName.Trim(), focal!.Value, reducer),
            new Camera(
                _cameraName.Trim(), width!.Value, height!.Value, pixel!.Value, _cooled,
                _darks switch { "shared" => DarksSetting.Shared, "perSession" => DarksSetting.PerSession, _ => DarksSetting.None },
                flatDarkMin ?? RigFile.DefaultFlatDarkMinExposureSec,
                _offset switch { "biasFrames" => FlatOffsetCorrection.BiasFrames, "none" => FlatOffsetCorrection.None, _ => FlatOffsetCorrection.Synthetic },
                _ampGlow switch { "mild" => Engine.AmpGlow.Mild, "strong" => Engine.AmpGlow.Strong, _ => Engine.AmpGlow.None }),
            filters,
            _rotator,
            string.IsNullOrWhiteSpace(_mount) ? null : _mount.Trim(),
            _flatsMethod == "sky" ? Engine.FlatsMethod.Sky : Engine.FlatsMethod.Panel,
            new LightFrames(lightExposure, lightGain is { } g ? (int)g : null, lightOffset is { } o ? (int)o : null, lightBinning is { } b ? (int)b : null) is { IsEmpty: false } frames ? frames : null);

        try
        {
            var wasNew = _isNew;
            var path = RigFile.Write(_dataFolder, rig, create: wasNew, CurrentParts(), extras, keepExistingParts: true);
            Names = DataLists.Names(_dataFolder, "rigs");
            Load(rig.Name);
            Message = $"Saved {path}.";
            _saved(rig.Name);
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Message = "Nothing was saved: " + ex.Message;
        }
    }
}

/// <summary>
/// The problems of a refused Rig save sorted by the form slot they belong to (#391), so each is shown at its field. A problem is
/// sorted by the first words of its text, which the editor writes itself ("Telescope is empty.", "Light exposure must be ...").
/// </summary>
public sealed record RigFieldErrors(string? Name, string? Scope, string? Camera, string? FilterSet, string? Light, string? Other)
{
    public static readonly RigFieldErrors None = new(null, null, null, null, null, null);

    public bool IsEmpty => this == None;

    public static RigFieldErrors Of(IEnumerable<string> problems)
    {
        var slots = new Dictionary<string, List<string>>();
        foreach (var problem in problems)
            (slots.TryGetValue(SlotOf(problem), out var list) ? list : slots[SlotOf(problem)] = new()).Add(problem);
        string? Join(string slot) => slots.TryGetValue(slot, out var list) ? string.Join(" ", list) : null;
        return new(Join("name"), Join("scope"), Join("camera"), Join("filters"), Join("light"), Join("other"));
    }

    private static string SlotOf(string problem) => problem switch
    {
        _ when problem.StartsWith("Name ", StringComparison.Ordinal) => "name",
        _ when problem.StartsWith("Telescope ", StringComparison.Ordinal) || problem.StartsWith("Focal length ", StringComparison.Ordinal)
            || problem.StartsWith("Reducer ", StringComparison.Ordinal) => "scope",
        _ when problem.StartsWith("Camera ", StringComparison.Ordinal) || problem.StartsWith("Sensor ", StringComparison.Ordinal)
            || problem.StartsWith("Pixel size ", StringComparison.Ordinal) || problem.StartsWith("Dark-flat ", StringComparison.Ordinal) => "camera",
        _ when problem.StartsWith("Filter ", StringComparison.Ordinal) || problem.StartsWith("Two filters ", StringComparison.Ordinal)
            || problem.StartsWith("List at least ", StringComparison.Ordinal) => "filters",
        _ when problem.StartsWith("Light exposure ", StringComparison.Ordinal) || problem.StartsWith("Gain ", StringComparison.Ordinal)
            || problem.StartsWith("Offset ", StringComparison.Ordinal) || problem.StartsWith("Binning ", StringComparison.Ordinal) => "light",
        _ => "other",
    };
}
