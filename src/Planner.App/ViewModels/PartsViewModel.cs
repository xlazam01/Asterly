using System.Collections.ObjectModel;
using Planner.Data;

namespace Planner.App.ViewModels;

/// <summary>One sub-tab button of the Parts tab (a category, or a kind inside it).</summary>
public sealed class PartTab : ViewModelBase
{
    private bool _chosen;

    public PartTab(string key, string label)
    {
        Key = key;
        Label = label;
    }

    public string Key { get; }

    public string Label { get; }

    public bool IsChosen { get => _chosen; set => Set(ref _chosen, value); }
}

/// <summary>
/// One typed field of the part being edited: its label with the unit, and either free text or a choice. For a part copied from the
/// catalogue (CAT-004) it shows its source: "catalogue &lt;version&gt;" while it holds the copied value, "manual" once changed, with Reset.
/// </summary>
public sealed class PartFieldRow : ViewModelBase
{
    private string _value;
    private string? _catalogueValue;
    private string? _catalogueVersion;

    public PartFieldRow(PartField field, string value, CatalogueOrigin? origin = null)
    {
        Field = field;
        _value = value.Length > 0 || field.Choices is null ? value : field.Choices[0];
        Label = field.Unit.Length > 0 ? $"{field.Label} ({field.Unit})" : field.Label;
        ResetCommand = new ParameterCommand(_ => { if (_catalogueValue is { } copied) Value = copied; });
        SetOrigin(origin);
    }

    public ParameterCommand ResetCommand { get; }

    /// <summary>The source of the value, for a part copied from the catalogue; null for a part typed by hand.</summary>
    public string? SourceText => _catalogueVersion is null ? null
        : _catalogueValue is not null && _catalogueValue == _value ? $"catalogue {_catalogueVersion}" : "manual";

    public bool HasSource => SourceText is not null;

    /// <summary>A changed value can go back to the catalogue's.</summary>
    public bool CanReset => _catalogueValue is not null && _catalogueValue != _value;

    public void SetOrigin(CatalogueOrigin? origin)
    {
        _catalogueVersion = origin?.Version;
        _catalogueValue = origin is not null && origin.Values.TryGetValue(Field.Key, out var copied) ? copied : null;
        Raise(nameof(SourceText));
        Raise(nameof(HasSource));
        Raise(nameof(CanReset));
    }

    public PartField Field { get; }

    public string Label { get; }

    public bool IsChoice => Field.Choices is not null;

    public bool IsText => Field.Choices is null;

    public IReadOnlyList<string> Choices => Field.Choices ?? Array.Empty<string>();

    public string Value
    {
        get => _value;
        set
        {
            if (!Set(ref _value, value))
                return;
            Raise(nameof(SourceText));
            Raise(nameof(CanReset));
        }
    }
}

/// <summary>One row of the catalogue picker (CAT-002): the entry, its name and its key values.</summary>
public sealed record CatalogueRow(CatalogueEntry Entry, string Title, string KeyValues, string Category);

/// <summary>
/// The Parts tab of Settings (#322): every piece of equipment kept once, in sub-tabs by category (optics, guiding, support). Each kind has
/// its list of part files and the editor of the chosen part. A part is edited in place through <see cref="PartFile"/>, which checks it with
/// the loader the Rigs use; the page's one Save bar saves it. A part is deleted only while no saved Rig uses it.
/// </summary>
public sealed class PartsViewModel : ViewModelBase, IProfileEditor
{
    public static readonly IReadOnlyList<(string Category, PartKind[] Kinds)> Categories = new (string, PartKind[])[]
    {
        ("Optics", new[] { PartKind.Scope, PartKind.Reducer, PartKind.FilterSet, PartKind.Camera, PartKind.SmartTelescope }),
        ("Guiding", new[] { PartKind.GuideScope, PartKind.GuideCamera }),
        ("Support", new[] { PartKind.Mount, PartKind.Rotator, PartKind.Focuser, PartKind.FlatPanel, PartKind.PowerBox }),
    };

    private readonly string _dataFolder;
    private readonly Action _changed;
    private string _category = Categories[0].Category;
    private PartKind _kind = PartKind.Scope;
    private string? _selected;
    private bool _isNew;
    private string? _message;
    private string _name = "";
    private string? _loadedPrint, _loadedFile;
    private IReadOnlyList<PartFieldRow> _fields = Array.Empty<PartFieldRow>();
    private IReadOnlyList<FilterEditRow> _filters = Array.Empty<FilterEditRow>();
    private readonly PartsCatalogue _catalogue;
    private readonly Action<string> _openUrl;
    private CatalogueOrigin? _origin;
    private bool _isPicking;
    private string _searchText = "";
    private string _categoryChoice = AllCategories;
    private string _vendorChoice = AllVendors;
    private IReadOnlyList<string> _categoryChoices = new[] { AllCategories };
    private IReadOnlyList<string> _vendorChoices = new[] { AllVendors };
    private IReadOnlyList<CatalogueRow> _results = Array.Empty<CatalogueRow>();

    public const string AllCategories = "All categories";
    public const string AllVendors = "All vendors";

    /// <summary>The picker lists at most this many rows; typing narrows it.</summary>
    public const int MaxResults = 200;

    /// <param name="changed">Called after a part was saved or deleted, so the Rig editor can look at its parts again.</param>
    /// <param name="catalogue">The parts catalogue (#342); the one shipped with the app unless a test gives another.</param>
    /// <param name="openUrl">Opens a web page in the browser (the catalogue request form, CAT-008).</param>
    public PartsViewModel(string dataFolder, Action changed, PartsCatalogue? catalogue = null, Action<string>? openUrl = null)
    {
        _dataFolder = dataFolder;
        _changed = changed;
        _catalogue = catalogue ?? PartsCatalogue.Shipped;
        _openUrl = openUrl ?? (url => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }));
        CatalogueCommand = new ParameterCommand(_ => IsPicking = !IsPicking);
        PickCommand = new ParameterCommand(row => { if (row is CatalogueRow chosen) Pick(chosen.Entry); });
        RequestCommand = new ParameterCommand(_ => _openUrl(PartsCatalogue.RequestUrl(_searchText, _kind)));
        ApplyCommand = new ParameterCommand(_ => ApplyCatalogue());
        UnlinkCommand = new ParameterCommand(_ => Unlink());
        CategoryTabs = Categories.Select(c => new PartTab(c.Category, c.Category)).ToList();
        KindTabs = new ObservableCollection<PartTab>();
        NewCommand = new ParameterCommand(_ => StartNew());
        SaveCommand = new ParameterCommand(_ => Save());
        RevertCommand = new ParameterCommand(_ => Revert());
        DeleteCommand = new ParameterCommand(_ => Delete());
        ChooseCategoryCommand = new ParameterCommand(key => { if (key is string text) ChooseCategory(text); });
        ChooseKindCommand = new ParameterCommand(key => { if (key is string text && Enum.TryParse<PartKind>(text, out var parsed)) ChooseKind(parsed); });
        AddFilterCommand = new ParameterCommand(_ => Filters = Filters.Append(new FilterEditRow("", "broadband", "other", "")).ToList());
        RemoveFilterCommand = new ParameterCommand(row => Filters = Filters.Where(f => !ReferenceEquals(f, row)).ToList());
        ChooseCategory(_category);
    }

    public string Tab => "Parts";

    private EditorSyncChoice? _syncChoice;

    /// <summary>Set while the part's file was changed outside Settings under unsaved edits: Save waits for the pick, as on the Rigs tab.</summary>
    public EditorSyncChoice? SyncChoice { get => _syncChoice; private set { if (Set(ref _syncChoice, value)) Raise(nameof(HasSyncChoice)); } }

    public bool HasSyncChoice => _syncChoice is not null;

    /// <summary>Raised after the user picked a version, so the Save bar reports it.</summary>
    public event Action? SyncPicked;

    /// <summary>Reads the part again when its file was changed outside Settings; a form with unsaved edits stays, and Save asks.</summary>
    public void ReloadIfChanged()
    {
        if (_selected is { } file && !IsDirty && TextOnDisk(file) != _loadedFile)
            Load(file);
    }

    /// <summary>The part's file as it is on the disk, to see a change made outside Settings; null when it cannot be read.</summary>
    private string? TextOnDisk(string file)
    {
        try
        {
            return EquipmentLibrary.ReadText(_dataFolder, _kind, file) ?? "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private string What(string file) => $"{KindTitle.ToLowerInvariant()} part {file}";

    private void KeepMine()
    {
        SyncChoice = null;
        _loadedFile = _selected is { } file ? TextOnDisk(file) : null;   // the other version was seen and turned down
        Save();
        SyncPicked?.Invoke();
    }

    private void TakeTheirs()
    {
        var file = _selected;
        Load(file);
        // A file that cannot be read leaves the edits in the form, and the loader's message says why.
        Message ??= $"Took the file of the {What(file!)}; your unsaved edits were dropped.";
        SyncPicked?.Invoke();
    }

    public IReadOnlyList<PartTab> CategoryTabs { get; }

    public ObservableCollection<PartTab> KindTabs { get; }

    /// <summary>The part files of the chosen kind; one collection changed in place, so a ListBox keeps its selection.</summary>
    public ObservableCollection<string> Names { get; } = new();

    public ParameterCommand NewCommand { get; }

    public ParameterCommand SaveCommand { get; }

    public ParameterCommand RevertCommand { get; }

    public ParameterCommand DeleteCommand { get; }

    public ParameterCommand ChooseCategoryCommand { get; }

    public ParameterCommand ChooseKindCommand { get; }

    public ParameterCommand AddFilterCommand { get; }

    public ParameterCommand RemoveFilterCommand { get; }

    /// <summary>Opens or closes the catalogue picker (CAT-002).</summary>
    public ParameterCommand CatalogueCommand { get; }

    public ParameterCommand PickCommand { get; }

    /// <summary>Not listed? Opens the Catalogue request form in the browser (CAT-008).</summary>
    public ParameterCommand RequestCommand { get; }

    /// <summary>Takes the values a newer catalogue gives for the entry this part was copied from (CAT-005).</summary>
    public ParameterCommand ApplyCommand { get; }

    /// <summary>Unlinks the part from its catalogue entry (CAT-004): every value becomes the user's own (manual), with no catalogue updates offered.</summary>
    public ParameterCommand UnlinkCommand { get; }

    /// <summary>The part was copied from the catalogue and is still linked to its entry.</summary>
    public bool HasOrigin => _origin is not null;

    public bool IsPicking
    {
        get => _isPicking;
        set
        {
            if (!Set(ref _isPicking, value))
                return;
            if (value)
                RefreshChoices();
        }
    }

    public string SearchText { get => _searchText; set { if (Set(ref _searchText, value ?? "")) RefreshResults(); } }

    public IReadOnlyList<string> CategoryChoices { get => _categoryChoices; private set => Set(ref _categoryChoices, value); }

    public string CategoryChoice
    {
        get => _categoryChoice;
        set
        {
            if (value is null || !Set(ref _categoryChoice, value))
                return;
            RefreshVendors();
            RefreshResults();
        }
    }

    public IReadOnlyList<string> VendorChoices { get => _vendorChoices; private set => Set(ref _vendorChoices, value); }

    public string VendorChoice { get => _vendorChoice; set { if (value is not null && Set(ref _vendorChoice, value)) RefreshResults(); } }

    public bool HasCategoryChoice => _categoryChoices.Count > 2;

    public IReadOnlyList<CatalogueRow> Results { get => _results; private set { if (Set(ref _results, value)) Raise(nameof(ResultsText)); } }

    /// <summary>"12 of 340 entries" under the list, or what to do when nothing matches.</summary>
    public string ResultsText
    {
        get
        {
            var all = _catalogue.For(_kind).Count();
            return _results.Count == 0
                ? (all == 0 ? $"The catalogue has no {KindTitle.ToLowerInvariant()} entries yet." : "Nothing matches. Type the part by hand with New part, or request it.")
                : $"{_results.Count} of {all} entries{(_results.Count == MaxResults ? "; type to narrow the list" : "")}";
        }
    }

    /// <summary>For a part copied from the catalogue: which entry and version, and the data sheet it was written from.</summary>
    public string? OriginText => _origin is null ? null
        : _catalogue.Find(_origin.Id) is { } entry
            ? $"From the catalogue {_origin.Version}: {entry.Title}{(entry.DataSheet is { } sheet ? $", data sheet {sheet} (checked {entry.Checked})" : "")}."
            : $"From the catalogue {_origin.Version} ({_origin.Id}).";

    /// <summary>What the shipped catalogue gives differently for the entry this saved part was copied from (CAT-005); null when nothing.</summary>
    public string? UpdateText
    {
        get
        {
            if (_origin is null || _isNew)
                return null;
            var changes = _catalogue.Changes(_origin, _kind);
            if (changes.Count == 0)
                return null;
            string Label(string key) => ExtraFields.Of(_kind).FirstOrDefault(f => f.Key == key)?.Label ?? key;
            static string Shown(string v) => v.Length == 0 ? "not given" : v;
            return $"The catalogue {_catalogue.Version} gives other values for this part: "
                + string.Join("; ", changes.Select(c => $"{Label(c.Key).ToLowerInvariant()} {Shown(c.Was)} → {Shown(c.Now)}")) + ".";
        }
    }

    public bool HasUpdate => UpdateText is not null;

    public PartKind Kind => _kind;

    public string KindTitle => ExtraFields.Title(_kind);

    public bool IsFilterSet => _kind == PartKind.FilterSet;

    /// <summary>The filter list shows for a filter set and a smart telescope (its built-in filters).</summary>
    public bool HasFilters => PartFile.HasFilters(_kind);

    public bool HasForm => _isNew || _selected is not null;

    public bool IsNew { get => _isNew; private set { if (Set(ref _isNew, value)) Raise(nameof(NameIsEditable)); } }

    public bool NameIsEditable => _isNew;

    public string? Message { get => _message; private set => Set(ref _message, value); }

    public string Name { get => _name; set { if (Set(ref _name, value)) Raise(nameof(IsDirty)); } }

    public IReadOnlyList<PartFieldRow> Fields { get => _fields; private set => Set(ref _fields, value); }

    public IReadOnlyList<FilterEditRow> Filters
    {
        get => _filters;
        private set
        {
            if (!Set(ref _filters, value))
                return;
            foreach (var row in value)
                row.PropertyChanged += (_, _) => Raise(nameof(IsDirty));
            Raise(nameof(IsDirty));
        }
    }

    public string? Selected
    {
        get => _selected;
        set
        {
            if (value is null || (value == _selected && !_isNew))
                return;
            Load(value);
        }
    }

    /// <summary>Which Rigs use the chosen part, so a change or a delete is not a surprise.</summary>
    public string? UsedByText
    {
        get
        {
            if (_selected is null || _isNew)
                return null;
            var users = EquipmentLibrary.UsedBy(_dataFolder, _kind, _selected);
            return users.Count == 0 ? "No Rig uses this part." : $"Used by {string.Join(", ", users)}; a change here changes them too.";
        }
    }

    public bool IsDirty => _isNew || (_selected is not null && _loadedPrint is not null && Print() != _loadedPrint);

    private string Print() => string.Join("|", new[] { _name, _origin is null ? "" : $"{_origin.Id}@{_origin.Version}" }
        .Concat(_fields.Select(f => f.Value))
        .Concat(_filters.Select(f => $"{f.Name};{f.StationName};{f.Kind};{f.Role};{f.FlatExposure}")));

    private void ChooseCategory(string category)
    {
        var entry = Categories.First(c => c.Category == category);
        _category = category;
        foreach (var tab in CategoryTabs)
            tab.IsChosen = tab.Key == category;
        KindTabs.Clear();
        foreach (var kind in entry.Kinds)
            KindTabs.Add(new PartTab(kind.ToString(), ExtraFields.Title(kind)));
        ChooseKind(entry.Kinds[0]);
    }

    private void ChooseKind(PartKind kind)
    {
        _kind = kind;
        foreach (var tab in KindTabs)
            tab.IsChosen = tab.Key == kind.ToString();
        Raise(nameof(Kind));
        Raise(nameof(KindTitle));
        Raise(nameof(IsFilterSet));
        Raise(nameof(HasFilters));
        RefreshNames();
        Load(Names.FirstOrDefault());
        _searchText = "";
        Raise(nameof(SearchText));
        RefreshChoices();
    }

    private void RefreshChoices()
    {
        var categories = PartsCatalogue.CategoriesFor(_kind);
        CategoryChoices = new[] { AllCategories }.Concat(categories.Select(PartsCatalogue.CategoryTitle)).ToList();
        Raise(nameof(HasCategoryChoice));
        _categoryChoice = AllCategories;
        Raise(nameof(CategoryChoice));
        RefreshVendors();
        RefreshResults();
    }

    private string? ChosenCategory => PartsCatalogue.CategoriesFor(_kind).FirstOrDefault(c => PartsCatalogue.CategoryTitle(c) == _categoryChoice);

    private void RefreshVendors()
    {
        var vendors = _catalogue.Search(_kind, null, ChosenCategory).Where(e => !e.Generic).Select(e => e.Vendor)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.OrdinalIgnoreCase);
        VendorChoices = new[] { AllVendors }.Concat(vendors).ToList();
        if (!_vendorChoices.Contains(_vendorChoice))
        {
            _vendorChoice = AllVendors;
            Raise(nameof(VendorChoice));
        }
    }

    private void RefreshResults() =>
        Results = _catalogue.Search(_kind, _searchText, ChosenCategory, _vendorChoice == AllVendors ? null : _vendorChoice)
            .Take(MaxResults)
            .Select(e => new CatalogueRow(e, e.Title, _catalogue.KeyValues(e), PartsCatalogue.CategoryTitle(e.Category)))
            .ToList();

    /// <summary>
    /// Picking an entry (CAT-003): a new part filled from it, saved with Save like any new part. A filter picked while a filter set is
    /// open is added to that set as one more line.
    /// </summary>
    private void Pick(CatalogueEntry entry)
    {
        if (_kind == PartKind.FilterSet && entry.Category == "filter" && HasForm)
        {
            Filters = Filters.Append(FilterEditRow.From(PartsCatalogue.FilterLineOf(entry))).ToList();
            Message = $"Added {entry.Title} to the filter set; save to keep it.";
            return;
        }

        var data = _catalogue.ToPart(entry, _kind);
        SyncChoice = null;
        IsNew = true;
        _selected = null;
        Raise(nameof(Selected));
        Raise(nameof(HasForm));
        Raise(nameof(UsedByText));
        Show(data);
        var missing = ExtraFields.Of(_kind)
            .Where(f => f.Required && (data.Values.TryGetValue(f.Key, out var v) ? v : "").Length == 0)
            .Select(f => f.Label.ToLowerInvariant()).ToList();
        Message = $"Copied {entry.Title} from the catalogue {_catalogue.Version}. "
            + (data.Name.Length == 0 ? "Give it a name. " : "")
            + (missing.Count > 0 ? $"The data sheet does not give the {string.Join(", ", missing)}; type {(missing.Count == 1 ? "it" : "them")}. " : "")
            + "Save to keep it.";
        IsPicking = false;
        Raise(nameof(IsDirty));
    }

    private void ApplyCatalogue()
    {
        if (_origin is null || _catalogue.Find(_origin.Id) is not { } entry)
            return;
        var fresh = _catalogue.ToPart(entry, _kind);
        foreach (var (key, _, now) in _catalogue.Changes(_origin, _kind))
            if (_fields.FirstOrDefault(f => f.Field.Key == key) is { } row)
                row.Value = now;
        SetOrigin(fresh.Origin);
        Message = $"Took the values of the catalogue {_catalogue.Version}; save to keep them.";
        Raise(nameof(IsDirty));
    }

    private void Unlink()
    {
        if (_origin is null)
            return;
        SetOrigin(null);
        Message = "Unlinked from the catalogue: every value is now manual. Save to keep it.";
        Raise(nameof(IsDirty));
    }

    private void SetOrigin(CatalogueOrigin? origin)
    {
        _origin = origin;
        foreach (var row in _fields)
            row.SetOrigin(origin);
        Raise(nameof(HasOrigin));
        Raise(nameof(OriginText));
        Raise(nameof(UpdateText));
        Raise(nameof(HasUpdate));
    }

    private void RefreshNames()
    {
        var names = EquipmentLibrary.Names(_dataFolder, _kind).ToList();
        for (var i = Names.Count - 1; i >= 0; i--)
            if (!names.Contains(Names[i]))
                Names.RemoveAt(i);
        for (var i = 0; i < names.Count; i++)
            if (i >= Names.Count || Names[i] != names[i])
                Names.Insert(i, names[i]);
    }

    private void Show(PartData data)
    {
        Name = data.Name;
        Fields = ExtraFields.Of(_kind).Select(f => new PartFieldRow(f, data.Values.TryGetValue(f.Key, out var v) ? v : "", data.Origin)).ToList();
        foreach (var row in _fields)
            row.PropertyChanged += (_, _) => Raise(nameof(IsDirty));
        Filters = data.Filters.Select(FilterEditRow.From).ToList();
        SetOrigin(data.Origin);
    }

    private PartData Current() => new(
        _name, _fields.ToDictionary(f => f.Field.Key, f => f.Value),
        _filters.Select(f => new FilterLine(f.Name, f.StationName, f.Kind, f.Role, f.FlatExposure, f.CatalogueId)).ToList(), _origin);

    private void Load(string? file)
    {
        SyncChoice = null;
        IsNew = false;
        _selected = file;
        Raise(nameof(Selected));
        Raise(nameof(HasForm));
        Raise(nameof(UsedByText));
        if (file is null)
        {
            Show(PartData.Empty(_kind));
            _loadedPrint = null;
            Raise(nameof(IsDirty));
            Message = null;
            return;
        }

        var text = TextOnDisk(file);
        try
        {
            Show(PartFile.Read(_dataFolder, _kind, file));
            _loadedPrint = Print();
            _loadedFile = text;
            Message = null;
        }
        catch (DataFileException ex)
        {
            Message = ex.Message;
        }

        Raise(nameof(IsDirty));
    }

    private void StartNew()
    {
        SyncChoice = null;
        IsNew = true;
        _selected = null;
        Raise(nameof(Selected));
        Raise(nameof(HasForm));
        Raise(nameof(UsedByText));
        Show(PartData.Empty(_kind));
        Message = $"A new {KindTitle.ToLowerInvariant()}: fill in the fields and save. The name becomes the file name.";
        Raise(nameof(IsDirty));
    }

    public void Revert() => Load(_selected);

    public bool SaveNow()
    {
        Save();
        return !IsDirty;
    }

    private void Save()
    {
        if (!HasForm)
            return;

        var file = _isNew ? EquipmentLibrary.FileName(_name) : _selected!;
        if (_isNew && file.Length == 0)
        {
            Message = "Nothing was saved: the name is empty; the part is kept under it.";
            return;
        }

        if (!_isNew && (_syncChoice is not null || TextOnDisk(file) != _loadedFile))
        {
            try
            {
                EquipmentLibrary.RefuseNewer(_dataFolder, _kind, file);         // neither version could be saved: the reason is said, not asked about
            }
            catch (DataFileException ex)
            {
                Message = "Nothing was saved: " + ex.Message;
                return;
            }

            SyncChoice ??= EditorSyncChoice.ForFile(What(file), KeepMine, TakeTheirs);
            Message = $"Nothing was saved: the {What(file)} was changed outside Settings since you opened it; choose a version on the Parts tab.";
            return;
        }

        try
        {
            var path = PartFile.Write(_dataFolder, _kind, file, Current(), create: _isNew);
            RefreshNames();
            Load(file);
            Message = $"Saved {path}.";
            _changed();
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Message = "Nothing was saved: " + ex.Message;
        }
    }

    private void Delete()
    {
        if (_selected is not { } file || _isNew)
        {
            Message = "Choose a saved part to delete first.";
            return;
        }

        try
        {
            EquipmentLibrary.Delete(_dataFolder, _kind, file);
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Message = ex.Message;
            return;
        }

        RefreshNames();
        Load(Names.FirstOrDefault());
        Message = $"Deleted the {KindTitle.ToLowerInvariant()} part {file}.";
        _changed();
    }

    /// <summary>The parts of a kind changed elsewhere (a Rig was saved): the list and the "used by" line are read again.</summary>
    public void Refresh()
    {
        RefreshNames();
        Raise(nameof(UsedByText));
    }
}
