using Planner.Data;

namespace Planner.App.ViewModels;

/// <summary>One typed field of an optional equipment part in the Rig editor: its label with the unit, and the text as typed.</summary>
public sealed class ExtraFieldRow : ViewModelBase
{
    private string _value = "";

    public ExtraFieldRow(PartField field)
    {
        Field = field;
        Label = field.Unit.Length > 0 ? $"{field.Label} ({field.Unit})" : field.Label;
    }

    public PartField Field { get; }

    public string Label { get; }

    public string Value { get => _value; set => Set(ref _value, value); }
}

/// <summary>
/// An optional part of a Rig in the editor (a reducer or flattener, a guide scope and camera, a focuser, a flat panel, a power box): whether
/// the Rig has one, its name and fields, and the part file it is kept as. The editor owns the rules; this holds the typed state.
/// </summary>
public sealed class ExtraSectionViewModel : ViewModelBase
{
    private readonly Func<string> _part;
    private readonly Action<string> _choose;
    private readonly Func<PartKind, string?> _note;
    private bool _present;
    private string _name = "";
    private IReadOnlyList<string> _parts = new[] { "" };

    public ExtraSectionViewModel(
        PartKind kind, Func<string> part, Action<string> choose, Action keep, Action delete, Func<PartKind, string?> note)
    {
        Kind = kind;
        _part = part;
        _choose = choose;
        _note = note;
        Fields = ExtraFields.Of(kind).Select(f => new ExtraFieldRow(f)).ToList();
        foreach (var row in Fields)
            row.PropertyChanged += (_, _) => Raise(nameof(Summary));
        KeepAsPartCommand = new ParameterCommand(_ => keep());
        DeletePartCommand = new ParameterCommand(_ => delete());
    }

    public PartKind Kind { get; }

    public string Title => ExtraFields.Title(Kind);

    public IReadOnlyList<ExtraFieldRow> Fields { get; }

    public bool HasFields => Fields.Count > 0;

    /// <summary>The Rig has one: its fields show and are saved; unticked, the Rig has none.</summary>
    public bool IsPresent { get => _present; set { if (Set(ref _present, value)) Raise(nameof(Summary)); } }

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(Summary)); } }

    /// <summary>The part file in use; empty keeps the values in this Rig's file only.</summary>
    public string Part
    {
        get => _part();
        set => _choose(value ?? "");
    }

    public IReadOnlyList<string> Parts { get => _parts; set => Set(ref _parts, value); }

    public bool HasPart => _part().Length > 0;

    /// <summary>The other Rigs that use this part, or null (#412).</summary>
    public string? PartShared => _note(Kind);

    public ParameterCommand KeepAsPartCommand { get; }

    public ParameterCommand DeletePartCommand { get; }

    /// <summary>One line for a collapsed view: the name and the first field.</summary>
    public string Summary => !_present
        ? "none"
        : string.Join(", ", new[] { _name }.Concat(Fields.Where(f => f.Value.Length > 0).Take(1).Select(f => $"{f.Value} {f.Field.Unit}".Trim())).Where(t => t.Length > 0));

    public string Value(string key) => Fields.FirstOrDefault(f => f.Field.Key == key)?.Value ?? "";

    public void SetValue(string key, string value)
    {
        if (Fields.FirstOrDefault(f => f.Field.Key == key) is { } row)
            row.Value = value;
    }

    public ExtraEquipment ToEquipment() => new(_name, Fields.ToDictionary(f => f.Field.Key, f => f.Value));

    public void Load(ExtraEquipment value, bool present)
    {
        Name = value.Name;
        foreach (var row in Fields)
            row.Value = value.ValueOf(row.Field.Key);
        IsPresent = present;
    }

    public void Clear()
    {
        Name = "";
        foreach (var row in Fields)
            row.Value = "";
        IsPresent = false;
    }

    public void RaisePart()
    {
        Raise(nameof(Part));
        Raise(nameof(HasPart));
        Raise(nameof(PartShared));
    }

    public void RaiseShared() => Raise(nameof(PartShared));

    public string Print() => string.Join(";", new[] { _present.ToString(), _name, _part() }.Concat(Fields.Select(f => f.Value)));
}
