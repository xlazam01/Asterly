using System.Globalization;
using Planner.Core;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>
/// One setting as a line of the Settings page: a label, a hint, an editable value, the default it falls back to, and the source of what
/// is in use ("default" or "manual", docs rule: every value carries a source). Reset puts the default back.
/// </summary>
public sealed class SettingRow : ViewModelBase
{
    private string _text;
    private string? _error;

    private readonly bool _numeric;
    private readonly Func<string, string?>? _check;

    public SettingRow(string key, string label, string hint, string unit, string defaultText, string text, bool numeric = false, PathKind pathKind = PathKind.None, Func<PathKind, string, Task<string?>>? pick = null,
        Func<string, string?>? check = null, string placeholder = "")
    {
        _check = check;
        Placeholder = placeholder;
        PathKind = pathKind;
        _numeric = numeric;
        Key = key;
        Label = label;
        Hint = hint;
        Unit = unit;
        DefaultText = defaultText;
        _text = text;
        InitialText = text;
        Baseline = text;
        ResetCommand = new ParameterCommand(_ => Text = DefaultText);
        BrowseCommand = new ParameterCommand(async _ =>
        {
            if (pick is null)
                return;

            // A cancelled picker returns null and changes nothing; a picked path is set like typed text.
            if (await pick(PathKind, Text) is { Length: > 0 } picked)
                Text = picked;
        });
    }

    public ParameterCommand BrowseCommand { get; }

    public string Key { get; }

    public PathKind PathKind { get; }

    public bool CanBrowse => PathKind != PathKind.None;

    public string Label { get; }

    public string Hint { get; }

    public string Unit { get; }

    public string DefaultText { get; }

    /// <summary>What the empty field shows: the range a number may take (#395), so it is known before it is typed wrong.</summary>
    public string Placeholder { get; }

    /// <summary>The check of the text as it is now: null when it passes (or the line has no check). Save and typing use the same one (#395).</summary>
    public string? Check() => _check?.Invoke(Text);

    /// <summary>What the line held when the page was opened, to tell a value the owner changed from one that was already in use.</summary>
    public string InitialText { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (!Set(ref _text, value))
                return;

            Error = Check();                   // checked as you type (#395); an unfinished entry says so at once
            Raise(nameof(IsCustom));
            Raise(nameof(Source));
            Raise(nameof(IsChanged));
        }
    }

    /// <summary>What was last saved (or what the page opened with); a line that differs is an unsaved change (#129).</summary>
    public string Baseline { get; private set; } = "";

    public bool IsChanged => !string.Equals(Text, Baseline, StringComparison.Ordinal);

    public void MarkSaved()
    {
        Baseline = Text;
        Raise(nameof(IsChanged));
    }

    public void Revert() => Text = Baseline;

    public string? Error { get => _error; set => Set(ref _error, value); }

    public bool IsCustom => _numeric && TryNumber(Text, out var now) && TryNumber(DefaultText, out var standard)
        ? now != standard
        : !string.Equals(Text.Trim(), DefaultText, StringComparison.Ordinal);

    /// <summary>A number as the owner may type it: a point or a comma for the decimals.</summary>
    public static bool TryNumber(string text, out double value) =>
        double.TryParse(text.Trim().Replace(',','.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    /// <summary>Where the value in use comes from: the built-in default, or what the owner set.</summary>
    public string Source => IsCustom ? "manual" : "default";

    public ParameterCommand ResetCommand { get; }
}

/// <summary>Whether a line holds a folder or a file path, which gets a Browse button.</summary>
public enum PathKind { None, Folder, File }

/// <summary>The Expert lines of one group (Weather, Preflight, Score).</summary>
public sealed record SettingGroup(string Name, IReadOnlyList<SettingRow> Rows);

/// <summary>How one tab's part of a Save ended (#323).</summary>
public enum SaveOutcome { Saved, Warning, Refused }

/// <summary>
/// One tab's result of a Save, shown beside the Save button (#323): "Rigs: not saved. Name is empty." The mark is the signal shape
/// (disc saved, triangle saved with a warning, square refused), so the outcome is never told by hue alone; night mode draws it in
/// the signal brightness steps.
/// </summary>
public sealed record SaveResult(SaveOutcome Outcome, string Tab, string Detail)
{
    public string Text => $"{Tab}: {Detail}";

    public SignalLevel Level => Outcome switch { SaveOutcome.Saved => SignalLevel.Green, SaveOutcome.Warning => SignalLevel.Yellow, _ => SignalLevel.Red };

    private const string Refusal = "Nothing was saved: ";

    /// <summary>A profile editor's result, from whether it saved and what its message said ("Saved ...", "Nothing was saved: ...").</summary>
    public static SaveResult FromEditor(string tab, bool saved, string? message)
    {
        var text = message?.Trim() ?? "";
        if (text.StartsWith(Refusal, StringComparison.Ordinal))
            return new(SaveOutcome.Refused, tab, "not saved. " + text[Refusal.Length..]);
        if (saved)
            return new(SaveOutcome.Saved, tab, text.Length == 0 ? "saved." : Lower(text));
        return text.StartsWith("Saved", StringComparison.Ordinal)
            ? new(SaveOutcome.Warning, tab, Lower(text))                     // the file was written, a part of it was not
            : new(SaveOutcome.Refused, tab, text.Length == 0 ? "not saved." : "not saved. " + text);
    }

    private static string Lower(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];
}

/// <summary>
/// The Settings page. Basic: what the app used to fix in code or take only as a start-up argument. Expert: the thresholds the engine judges with. Look, the default Site and Rig and
/// the forecast switches apply at once; folders apply at the next start. A value that does not pass its check is not saved and says why.
/// </summary>
public sealed class SettingsViewModel : ViewModelBase
{
    public const string NoDefault = "(first one found)";

    private readonly Func<AppSettings> _get;
    private readonly Action<Func<AppSettings, AppSettings>> _update;
    private readonly string? _localFolder;
    private readonly Func<Thresholds, string?> _applyThresholds;
    private string _look, _defaultSite, _defaultRig, _tab = "Basic";
    private bool _weatherOnStart, _seeingOnStart, _modelsOnStart;

    public SettingsViewModel(
        Func<AppSettings> get, Action<Func<AppSettings, AppSettings>> update, IReadOnlyList<string> sites, IReadOnlyList<string> rigs,
        string dataFolder, string? catalogueFolder, string? templatePath, string? localFolder, Action close,
        Thresholds thresholds, Func<Thresholds, string?> applyThresholds, RigEditorViewModel rigEditor, SiteEditorViewModel siteEditor, PartsViewModel partsEditor)
    {
        RigEditor = rigEditor;
        Parts = partsEditor;
        SiteEditor = siteEditor;
        Editors = new IProfileEditor[] { partsEditor, rigEditor, siteEditor };
        _applyThresholds = applyThresholds;
        CloseCommand = new ParameterCommand(_ =>
        {
            ForgetPreviousThresholds();
            close();
        });
        _get = get;
        _update = update;
        _localFolder = localFolder;
        var settings = get();
        _siteChoices = new[] { NoDefault }.Concat(sites).ToList();
        RigChoices = new[] { NoDefault }.Concat(rigs).ToList();
        _look = settings.Look == "light" ? "Light" : "Dark";
        _defaultSite = settings.DefaultSite is { } s && sites.Contains(s) ? s : NoDefault;
        _defaultRig = settings.DefaultRig is { } r && rigs.Contains(r) ? r : NoDefault;
        _weatherOnStart = settings.WeatherOnStart;
        _seeingOnStart = settings.SeeingOnStart;
        _modelsOnStart = settings.ModelsOnStart;

        string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
        Paths = new[]
        {
            new SettingRow("dataFolder", "Data folder", "Sites, Rigs, Projects, horizons and the exported sequences. Applies at the next start.", "", StartupOptions.DefaultDataFolder, dataFolder, pathKind: PathKind.Folder, pick: PickPathFor,
                check: text => text.Trim() is var data && (data.Length == 0 || (data != StartupOptions.DefaultDataFolder && !Directory.Exists(data))) ? "This folder does not exist." : null),
            new SettingRow("catalogueFolder", "Catalogue folder", "The OpenNGC files. Empty means the one shipped with Asterly. Applies at the next start.", "", "", catalogueFolder ?? "", pathKind: PathKind.Folder, pick: PickPathFor,
                check: text => text.Trim() is { Length: > 0 } folder && !Directory.Exists(folder) ? "This folder does not exist." : null),
            new SettingRow("templatePath", "NINA template", "The NINA sequence the export fills in. Empty means nina/template.json in the data folder, or Asterly's simple template when that is not there. Applies when saved.", "", "", templatePath ?? "", pathKind: PathKind.File, pick: PickPathFor,
                check: text => text.Trim() is { Length: > 0 } file && !File.Exists(file) ? "This file does not exist." : null),
        };
        Rows = new[]
        {
            new SettingRow("userAgent", "User-Agent for weather", "MET Norway and 7Timer! ask for a User-Agent that says who you are, such as Asterly/0.1 you@example.com.", "", PlanService.DefaultUserAgent, settings.UserAgent,
                check: text => text.Trim().Length == 0 ? "The User-Agent must not be empty; MET Norway requires an identifying one." : null),
            new SettingRow("pickListLength", "Pick list length", "How many targets Pick lists besides the project targets.", "targets", Number(PickScreen.DefaultTop), Number(settings.PickListLength),
                check: text => WholeProblem(text, AppSettings.MinPickListLength, AppSettings.MaxPickListLength), placeholder: $"{AppSettings.MinPickListLength} to {AppSettings.MaxPickListLength}"),
            new SettingRow("recentLimit", "Recent targets kept", "How many opened targets the sidebar remembers.", "targets", Number(AppSettings.DefaultRecentLimit), Number(settings.RecentLimit),
                check: text => WholeProblem(text, AppSettings.MinRecentLimit, AppSettings.MaxRecentLimit), placeholder: $"{AppSettings.MinRecentLimit} to {AppSettings.MaxRecentLimit}"),
            new SettingRow("ninaSkyCacheFolder", "NINA sky map cache", "Where you unpacked N.I.N.A.'s Full offline sky map cache (download it from nighttime-imaging.eu/download). Framing pictures are cut from it before the network is asked. Applies when saved.", "", "", settings.NinaSkyCacheFolder ?? "", pathKind: PathKind.Folder, pick: PickPathFor,
                check: text => text.Trim() is { Length: > 0 } cache && !File.Exists(Path.Combine(cache, NinaSkyCache.IndexFile))
                    ? $"No {NinaSkyCache.IndexFile} in this folder. Unpack the Full cache zip here." : null),
            new SettingRow("hipsFolder", "Local HiPS folder", "A HiPS of a Framing survey you already have on disk (the folder with its properties file). Framing pictures of that survey are cut from it when it holds the field; region packs are found on their own. Applies when saved.", "", "", settings.HipsFolder ?? "", pathKind: PathKind.Folder, pick: PickPathFor),
        };
        Groups = ThresholdCatalogue.Groups.Select(group => new SettingGroup(
            group,
            ThresholdCatalogue.All.Where(spec => spec.Group == group).Select(spec => new SettingRow(
                spec.Key, spec.Label, spec.Hint, spec.Unit, Format(spec.DefaultValue), Format(spec.Get(thresholds)), numeric: true,
                check: text => NumberProblem(text, spec.Min, spec.Max), placeholder: $"{Format(spec.Min)} to {Format(spec.Max)}")).ToList())).ToList();
        All = Paths.Concat(Rows).Concat(Groups.SelectMany(g => g.Rows)).ToList();
        SaveCommand = new ParameterCommand(_ => SaveAll());
        RevertCommand = new ParameterCommand(_ => RevertAll());
        ResetCommand = new ParameterCommand(_ => ResetAll());
        foreach (var row in All)
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SettingRow.IsChanged)) RaiseChanges(); };
        foreach (var editor in Editors)
            editor.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IProfileEditor.IsDirty)) RaiseChanges(); };
        MakeRigDefaultCommand = new ParameterCommand(_ => EditedRigIsDefault = true);
        ClearRigDefaultCommand = new ParameterCommand(_ => EditedRigIsDefault = false);
        MakeSiteDefaultCommand = new ParameterCommand(_ => EditedSiteIsDefault = true);
        ClearSiteDefaultCommand = new ParameterCommand(_ => EditedSiteIsDefault = false);
        rigEditor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(RigEditorViewModel.Selected) or nameof(RigEditorViewModel.IsNew))
                Raise(nameof(EditedRigIsDefault));
        };
        // A version picked after a sync changed an editor's file (SYNC-025) is reported in the Save bar like a Save (#323).
        partsEditor.SyncPicked += () => ReportPick(partsEditor);
        rigEditor.SyncPicked += () => ReportPick(rigEditor);
        siteEditor.SyncPicked += () => ReportPick(siteEditor);
        siteEditor.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SiteEditorViewModel.Selected) or nameof(SiteEditorViewModel.IsNew))
                Raise(nameof(EditedSiteIsDefault));
        };
    }

    /// <summary>Opens the system folder or file picker (set by the app shell); returns the picked path, or null when cancelled.</summary>
    public Func<PathKind, string, Task<string?>>? PickPath { get; set; }

    private Task<string?> PickPathFor(PathKind kind, string start) => PickPath?.Invoke(kind, start) ?? Task.FromResult<string?>(null);

    /// <summary>
    /// Opens the Site and Rig editors on the rail's choice (#391), when they hold no unsaved edit: the Sites and Rigs tabs then start on
    /// what the rest of the app shows. An editor with edits, or a name it has no file for, stays as it is.
    /// </summary>
    public void ShowRailChoices(string? site, string? rig)
    {
        SiteEditor.ReloadIfChanged();                      // a file edited outside the app (F5) is not shown with its old values
        RigEditor.ReloadIfChanged();
        Parts.ReloadIfChanged();
        if (site is not null && !SiteEditor.IsDirty && SiteEditor.Names.Contains(site) && SiteEditor.Selected != site)
            SiteEditor.Selected = site;
        if (rig is not null && !RigEditor.IsDirty && RigEditor.Names.Contains(rig) && RigEditor.Selected != rig)
            RigEditor.Selected = rig;
    }

    /// <summary>The Rig editor (Rigs tab): edits the Rig files in the data folder directly.</summary>
    public RigEditorViewModel RigEditor { get; }

    /// <summary>The Parts editor (Parts tab, #322): every piece of equipment kept once; Rigs only pick them.</summary>
    public PartsViewModel Parts { get; }

    /// <summary>The Site editor (Sites tab, #145): edits the Site files and their dated horizons in the data folder directly.</summary>
    public SiteEditorViewModel SiteEditor { get; }

    /// <summary>The profile editors, one per tab (docs/adr/0007): the Save bar saves and reverts each the same way.</summary>
    public IReadOnlyList<IProfileEditor> Editors { get; }

    public IReadOnlyList<string> Tabs { get; } = new[] { "Basic", "Expert", "Cards", "Parts", "Rigs", "Sites", "Stations", "Sync", "Credentials", "About" };

    public string SelectedTab
    {
        get => _tab;
        set
        {
            if (!Set(ref _tab, value))
                return;

            if (value != "Expert")
                ForgetPreviousThresholds();
            if (HasSaveResults)
                SaveResults = Array.Empty<SaveResult>();           // a message belongs to the moment of the Save, not to the next tab (#395)
            Raise(nameof(IsBasicTab));
            Raise(nameof(IsExpertTab));
            Raise(nameof(IsCardsTab));
            Raise(nameof(IsRigsTab));
            Raise(nameof(IsPartsTab));
            Raise(nameof(IsStationsTab));
            Raise(nameof(IsSyncTab));
            Raise(nameof(IsCredentialsTab));
            if (IsCredentialsTab)
                Credentials?.RefreshCommand.Execute(null);             // a Site or instance may have changed since it was last shown
            Raise(nameof(IsAboutTab));
            if (IsLocationsTab)
                SiteEditor.ReloadIfChanged();
            if (IsRigsTab)
                RigEditor.ReloadIfChanged();
            if (IsPartsTab)
                Parts.ReloadIfChanged();
            Raise(nameof(IsLocationsTab));
            Raise(nameof(HasSaveAndReset));
        }
    }

    public bool IsBasicTab => _tab == "Basic";

    public bool IsExpertTab => _tab == "Expert";

    /// <summary>#430: each card Basic, Pro or Off. Each switch saves itself, as the pages' "Show cards" menus do.</summary>
    public bool IsCardsTab => _tab == "Cards";

    public bool IsRigsTab => _tab == "Rigs";

    public bool IsPartsTab => _tab == "Parts";

    /// <summary>The NINA connection (#95): the same panel the status bar opened before, which saves each change itself.</summary>
    public bool IsStationsTab => _tab == "Stations";

    /// <summary>The Credentials tab (#234): the store of this machine and every login it should hold. Each action saves itself.</summary>
    public bool IsCredentialsTab => _tab == "Credentials";

    /// <summary>The Sync tab (docs/data-sync.md): sign in, pick the repo, see the state.</summary>
    public bool IsSyncTab => _tab == "Sync";

    /// <summary>The About tab (#141): version, data sources with their licences and credits, and the disclaimer. Nothing to save.</summary>
    public bool IsAboutTab => _tab == "About";

    public string AboutVersion => About.VersionLine;

    public string AboutDisclaimer => About.Disclaimer;

    public IReadOnlyList<AboutSource> AboutSources => About.Sources;

    /// <summary>The Location in use, with its sky darkness to set by hand (#107; it was at the foot of Today).</summary>
    public bool IsLocationsTab => _tab == "Sites";

    /// <summary>"Reset all to defaults" belongs to the lines with defaults: Basic and Expert.</summary>
    public bool HasSaveAndReset => IsBasicTab || IsExpertTab;

    // ---- one save model for the whole page (#129) -------------------------------------------------------------------

    /// <summary>
    /// Every change on the page waits for the one Save bar: Basic and Expert lines, the look, size, defaults and forecast switches,
    /// the Rig being edited, and the Location's sky darkness. The NINA tab connects and disconnects, which is an action, not a value.
    /// </summary>
    public bool HasChanges => ChangedTabs.Count > 0;

    public IReadOnlyList<string> ChangedTabs
    {
        get
        {
            var tabs = new List<string>();
            if (Paths.Concat(Rows).Any(r => r.IsChanged) || Look != _look || Size != SizeNow || DefaultSite != _defaultSite
                || DefaultRig != _defaultRig || WeatherOnStart != _weatherOnStart || SeeingOnStart != _seeingOnStart || ModelsOnStart != _modelsOnStart || SkyMode != SkyModeNow)
                tabs.Add("Basic");
            if (Groups.SelectMany(g => g.Rows).Any(r => r.IsChanged))
                tabs.Add("Expert");
            tabs.AddRange(Editors.Where(e => e.IsDirty).Select(e => e.Tab));
            if (Planner?.SkyDarknessPending == true)
                tabs.Add("Sites");
            return tabs.Distinct().ToList();
        }
    }

    public string ChangesText => HasChanges ? $"Unsaved changes on {string.Join(", ", ChangedTabs)}." : "No unsaved changes.";

    public void RaiseChanges()
    {
        Raise(nameof(HasChanges));
        Raise(nameof(ChangedTabs));
        Raise(nameof(ChangesText));
    }

    public ParameterCommand RevertCommand { get; }

    private void SaveAll()
    {
        // Basic and Expert are always checked and saved; a profile editor and the sky darkness only when they changed. Each part reports
        // what went wrong; nothing half-valid is saved in a part. The sky darkness and the editors go first: saving Basic may plan again,
        // which puts the sky darkness back to what is in use.
        var changed = ChangedTabs;
        if (Planner is { SkyDarknessPending: true } planner)
            planner.SetSkyDarknessCommand.Execute(null);
        var results = new List<SaveResult>();
        foreach (var editor in Editors.Where(e => e.IsDirty).ToList())
        {
            var saved = editor.SaveNow();
            results.Add(SaveResult.FromEditor(editor.Tab, saved, editor.Message));
            editor.ClearMessage();                         // the bar says it now (#323); the tab does not repeat it
        }

        // Basic and Expert speak when they changed or were refused, or when nothing else did (a Save with nothing else to report).
        var editorsSpoke = results.Count > 0;
        results.AddRange(Save(changed).Where(r => r.Outcome == SaveOutcome.Refused || changed.Contains(r.Tab) || !editorsSpoke));
        SaveResults = results.OrderBy(r => Tabs.ToList().IndexOf(r.Tab)).ToList();
        RaiseChanges();
    }

    private void ReportPick(IProfileEditor editor)
    {
        SaveResults = new[] { SaveResult.FromEditor(editor.Tab, !editor.IsDirty, editor.Message) };
        editor.ClearMessage();
        RaiseChanges();
    }

    private void RevertAll()
    {
        foreach (var row in All)
            row.Revert();
        Look = _look;
        Size = SizeNow;
        DefaultSite = _defaultSite;
        DefaultRig = _defaultRig;
        WeatherOnStart = _weatherOnStart;
        SeeingOnStart = _seeingOnStart;
        ModelsOnStart = _modelsOnStart;
        SkyMode = SkyModeNow;
        foreach (var editor in Editors.Where(e => e.IsDirty))
            editor.Revert();
        Planner?.RevertSkyDarkness();
        SaveResults = Array.Empty<SaveResult>();
        RaiseChanges();
    }

    public StationsViewModel? Stations { get; set; }

    /// <summary>#447: the updater's choices on Basic and the latest version on About; null when the app has none (tests).</summary>
    public UpdaterViewModel? Updater { get => _updater; set { _updater = value; Raise(); } }

    private UpdaterViewModel? _updater;

    /// <summary>The labelled NINA templates (#139), on the Stations tab under the stations.</summary>
    public NinaTemplatesViewModel? NinaTemplates { get; set; }

    /// <summary>The credentials overview; none where the app runs without device clients (some tests).</summary>
    public CredentialsViewModel? Credentials { get; set; }

    /// <summary>Data sync, shown on the Sync tab; null when the app was started without it (tests of other pages).</summary>
    public SyncViewModel? Sync { get; set; }

    /// <summary>The planner, whose Location and sky darkness editor the Locations tab shows.</summary>
    public MainViewModel? Planner { get; set; }

    private string? _diagnostics;

    /// <summary>The diagnostics text (#71), shown on the page before anything is copied; null until asked for.</summary>
    public string? DiagnosticsText { get => _diagnostics; private set => Set(ref _diagnostics, value); }

    /// <summary>Builds the text and shows it; Copy is offered only once it is on the page.</summary>
    public ParameterCommand ShowDiagnosticsCommand => _showDiagnostics ??= new ParameterCommand(_ => DiagnosticsText = Planner?.DiagnosticsText());

    private ParameterCommand? _showDiagnostics;

    /// <summary>Puts a text on the clipboard; set by the view, which has the window's clipboard.</summary>
    public Func<string, Task>? CopyText { get; set; }

    /// <summary>Opens the first start wizard again (#339) on the data folder in use; set by the app.</summary>
    public Action? RunWizard { get; set; }

    public ParameterCommand RunWizardCommand => _runWizard ??= new ParameterCommand(_ => RunWizard?.Invoke());

    private ParameterCommand? _runWizard;

    public AsyncRelayCommand CopyDiagnosticsCommand => _copyDiagnostics ??= new AsyncRelayCommand(async () =>
    {
        if (DiagnosticsText is { } text && CopyText is { } copy)
        {
            await copy(text);
            DiagnosticsCopied = "Copied. Paste it into the issue.";
        }
    });

    private AsyncRelayCommand? _copyDiagnostics;

    private string? _diagnosticsCopied;

    public string? DiagnosticsCopied { get => _diagnosticsCopied; private set => Set(ref _diagnosticsCopied, value); }

    /// <summary>Called after a Rig was saved or added, so the choice of Rig at start lists it.</summary>
    /// <summary>Shows a template chosen elsewhere (Export's Choose template), so the field never disagrees with what is in use (#85).</summary>
    public void ShowTemplate(string? path) => Row("templatePath").Text = path ?? "";

    /// <summary>Puts a template saved here into use at once (#85); the data and catalogue folders still apply at the next start.</summary>
    public Action<string?>? ApplyTemplate { get; set; }

    /// <summary>A Rig was renamed (#330): the default Rig, saved or pending, follows it.</summary>
    public void RigRenamed(string old, string name)
    {
        if (_defaultRig == old)
            _defaultRig = name;
        if (_pendingRig == old)
            _pendingRig = name;
        Raise(nameof(DefaultRig));
        Raise(nameof(EditedRigIsDefault));
        RaiseChanges();
    }

    /// <summary>Whether a Rig name is the default Rig at start, saved or waiting for the Save bar.</summary>
    public bool IsDefaultRig(string name) => _defaultRig == name || DefaultRig == name;

    public void SetRigs(IReadOnlyList<string> rigs)
    {
        RigChoices = new[] { NoDefault }.Concat(rigs).ToList();
        Raise(nameof(RigChoices));
        if (!RigChoices.Contains(DefaultRig))
            DefaultRig = NoDefault;                         // a deleted default Rig clears the default (#331)
    }

    /// <summary>The thresholds, grouped; a changed value changes recommendations, and Today says so while any differs.</summary>
    public IReadOnlyList<SettingGroup> Groups { get; }

    private static string Format(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string? WholeProblem(string text, int min, int max) =>
        int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max
            ? null : $"Enter a whole number from {min} to {max}.";

    private static string? NumberProblem(string text, double min, double max) =>
        SettingRow.TryNumber(text, out var number) && number >= min && number <= max ? null : $"Enter a number from {Format(min)} to {Format(max)}.";

    public IReadOnlyList<string> LookChoices { get; } = new[] { "Dark", "Light" };

    public IReadOnlyList<string> SizeChoices { get; } = AppSettings.UiScales.Select(s => $"{(s * 100).ToString("0", CultureInfo.InvariantCulture)} %").ToList();

    private string SizeNow => $"{(_get().UiScale * 100).ToString("0", CultureInfo.InvariantCulture)} %";

    /// <summary>The size of the interface, as a percentage; applies on Save (#129). Ctrl+Plus and Ctrl+Minus change it at once.</summary>
    public string Size
    {
        get => _pendingSize ??= SizeNow;
        set
        {
            if (value == _pendingSize)
                return;
            _pendingSize = value;
            Raise();
            RaiseChanges();
        }
    }

    private string? _pendingSize;

    /// <summary>Tells the page the look changed from the top bar, so it neither shows the old one nor saves it back.</summary>
    public void SyncLook()
    {
        _look = _get().Look == "light" ? "Light" : "Dark";
        _pendingLook = _look;
        Raise(nameof(Look));
        RaiseChanges();
    }

    /// <summary>Tells the page the size changed from the keyboard.</summary>
    public void SyncScale()
    {
        _pendingSize = SizeNow;
        Raise(nameof(Size));
        RaiseChanges();
    }

    public IReadOnlyList<string> SiteChoices { get => _siteChoices; private set => Set(ref _siteChoices, value); }

    private IReadOnlyList<string> _siteChoices;

    /// <summary>Called after a Site was saved or added, so the choice of Site at start lists it.</summary>
    public void SetSites(IReadOnlyList<string> sites)
    {
        SiteChoices = new[] { NoDefault }.Concat(sites).ToList();
        if (!SiteChoices.Contains(DefaultSite))
            DefaultSite = NoDefault;                        // a deleted default Site clears the default (#331)
    }

    public IReadOnlyList<string> RigChoices { get; private set; }

    /// <summary>The three folders (applied at the next start).</summary>
    public IReadOnlyList<SettingRow> Paths { get; }

    /// <summary>The text and number settings that apply as soon as they are saved.</summary>
    public IReadOnlyList<SettingRow> Rows { get; }

    private IReadOnlyList<SettingRow> All { get; }

    /// <summary>Takes effect at once, and is remembered.</summary>
    public string Look
    {
        get => _pendingLook ??= _look;
        set
        {
            if (value == _pendingLook)
                return;
            _pendingLook = value;
            Raise();
            RaiseChanges();
        }
    }

    private string? _pendingLook;

    public string DefaultSite
    {
        get => _pendingSite ??= _defaultSite;
        set
        {
            if (value == _pendingSite)
                return;
            _pendingSite = value;
            Raise();
            Raise(nameof(EditedSiteIsDefault));
            RaiseChanges();
        }
    }

    private string? _pendingSite;

    /// <summary>
    /// The Site open in the Sites tab is the one Asterly opens with (#296): the same choice as Site at start on Basic, pending until the
    /// Save bar saves it. Clearing it goes back to the first one found.
    /// </summary>
    public bool EditedSiteIsDefault
    {
        get => SiteEditor.Selected is { } site && !SiteEditor.IsNew && DefaultSite == site;
        set
        {
            if (SiteEditor.Selected is not { } site || SiteEditor.IsNew || value == EditedSiteIsDefault)
                return;
            DefaultSite = value ? site : NoDefault;
        }
    }

    public string DefaultRig
    {
        get => _pendingRig ??= _defaultRig;
        set
        {
            if (value == _pendingRig)
                return;
            _pendingRig = value;
            Raise();
            Raise(nameof(EditedRigIsDefault));
            RaiseChanges();
        }
    }

    /// <summary>The Rig open in the Rigs tab is the one Asterly opens with (#331): the same choice as Rig at start on Basic, pending until the Save bar saves it.</summary>
    public bool EditedRigIsDefault
    {
        get => RigEditor.Selected is { } rig && !RigEditor.IsNew && DefaultRig == rig;
        set
        {
            if (RigEditor.Selected is not { } rig || RigEditor.IsNew || value == EditedRigIsDefault)
                return;
            DefaultRig = value ? rig : NoDefault;
        }
    }

    public ParameterCommand MakeRigDefaultCommand { get; }

    public ParameterCommand ClearRigDefaultCommand { get; }

    public ParameterCommand MakeSiteDefaultCommand { get; }

    public ParameterCommand ClearSiteDefaultCommand { get; }

    /// <summary>The name shown in a Rig or Site list: a default carries the word "default" after it, so the mark is text, not hue.</summary>
    public static readonly Avalonia.Data.Converters.IMultiValueConverter DefaultMarker =
        new Avalonia.Data.Converters.FuncMultiValueConverter<object?, string?>(values =>
        {
            var v = values.ToList();
            var name = v.Count > 0 ? v[0] as string : null;
            return name is not null && v.Count > 1 && v[1] is string def && def == name && name != NoDefault ? name + "  (default)" : name;
        });

    private string? _pendingRig;

    public bool WeatherOnStart
    {
        get => _pendingWeather ??= _weatherOnStart;
        set
        {
            if (value == _pendingWeather)
                return;
            _pendingWeather = value;
            Raise();
            RaiseChanges();
        }
    }

    private bool? _pendingWeather;

    /// <summary>The choice in use, read live, so a choice made on the picture toolbar shows here too (#334).</summary>
    private string SkyModeNow => _get().SkyMode;

    /// <summary>#334: the same Online / Cached / Offline choice as the picture toolbar, kept until Save.</summary>
    public IReadOnlyList<string> SkyModes => AppSettings.SkyModes;

    public string SkyMode
    {
        get => _pendingSkyMode ?? SkyModeNow;
        set
        {
            if (!AppSettings.SkyModes.Contains(value) || value == SkyMode)
                return;
            _pendingSkyMode = value;
            Raise();
            RaiseChanges();
        }
    }

    private string? _pendingSkyMode;

    public bool SeeingOnStart
    {
        get => _pendingSeeing ??= _seeingOnStart;
        set
        {
            if (value == _pendingSeeing)
                return;
            _pendingSeeing = value;
            Raise();
            RaiseChanges();
        }
    }

    private bool? _pendingSeeing;

    /// <summary>The other models from Open-Meteo, for their agreement with MET Norway (#237), kept until Save.</summary>
    public bool ModelsOnStart
    {
        get => _pendingModels ??= _modelsOnStart;
        set
        {
            if (value == _pendingModels)
                return;
            _pendingModels = value;
            Raise();
            RaiseChanges();
        }
    }

    private bool? _pendingModels;

    public ParameterCommand CloseCommand { get; }

    public ParameterCommand SaveCommand { get; }

    public ParameterCommand ResetCommand { get; }

    /// <summary>What the last Save, Reset or Restore did, one line per tab, shown beside the Save button (#323).</summary>
    public IReadOnlyList<SaveResult> SaveResults
    {
        get => _saveResults;
        private set
        {
            _saveResults = value;
            Raise();
            Raise(nameof(HasSaveResults));
            Raise(nameof(Message));
        }
    }

    private IReadOnlyList<SaveResult> _saveResults = Array.Empty<SaveResult>();

    public bool HasSaveResults => _saveResults.Count > 0;

    /// <summary>The result lines as one text; null when there are none.</summary>
    public string? Message => _saveResults.Count == 0 ? null : string.Join(" ", _saveResults.Select(r => r.Text));

    private SettingRow Row(string key) => All.Single(r => r.Key == key);

    private IReadOnlyList<string>? _previousThresholds;

    /// <summary>
    /// The threshold lines as they were saved before the last Save that changed one (#74), in <see cref="ThresholdCatalogue.All"/>'s order;
    /// null when there is nothing to restore. Kept once: it goes after use and when the page or the Expert tab is left.
    /// </summary>
    private IReadOnlyList<string>? PreviousThresholds
    {
        get => _previousThresholds;
        set
        {
            _previousThresholds = value;
            Raise(nameof(CanRestorePrevious));
        }
    }

    public bool CanRestorePrevious => _previousThresholds is not null;

    public ParameterCommand RestorePreviousCommand => _restorePrevious ??= new ParameterCommand(_ => RestorePrevious());

    private ParameterCommand? _restorePrevious;

    /// <summary>Puts the thresholds from before the last Save back and saves them (#74); the other lines are left as they are.</summary>
    private void RestorePrevious()
    {
        if (_previousThresholds is not { } previous)
            return;

        var thresholds = Thresholds.Default;
        foreach (var (spec, text) in ThresholdCatalogue.All.Zip(previous))
            if (SettingRow.TryNumber(text, out var number))
                thresholds = spec.With(thresholds, number);
        if (_applyThresholds(thresholds) is { } problem)
        {
            SaveResults = new[] { new SaveResult(SaveOutcome.Refused, "Expert", "nothing was restored. " + problem) };
            return;
        }

        foreach (var (spec, text) in ThresholdCatalogue.All.Zip(previous))
        {
            var row = Row(spec.Key);
            row.Error = null;
            row.Text = text;
            row.MarkSaved();
        }

        PreviousThresholds = null;
        SaveResults = new[] { new SaveResult(SaveOutcome.Saved, "Expert", "restored the thresholds from before the last Save.") };
        RaiseChanges();
    }

    /// <summary>Leaving the page or the Expert tab drops Restore previous (#74).</summary>
    public void ForgetPreviousThresholds() => PreviousThresholds = null;

    private void ResetAll()
    {
        foreach (var row in All)
            row.Text = row.DefaultText;
        SaveResults = Save(ChangedTabs);
    }

    private string TabOf(SettingRow row) => Paths.Contains(row) || Rows.Contains(row) ? "Basic" : "Expert";

    /// <summary>
    /// Checks every line; saves nothing when one is wrong, so a half-valid page never changes anything. Returns a result for Basic and
    /// one for Expert; a refusal names each wrong line ("Basic: not saved. Pick list length: Enter a whole number from 5 to 100.").
    /// </summary>
    private IReadOnlyList<SaveResult> Save(IReadOnlyCollection<string>? changedTabs = null)
    {
        // The same checks that ran while typing (#395); the one that is too slow for every key press runs only here.
        foreach (var row in All)
            row.Error = row.Check();
        var data = Row("dataFolder").Text.Trim();
        var catalogue = Row("catalogueFolder").Text.Trim();
        var template = Row("templatePath").Text.Trim();
        var agent = Row("userAgent").Text.Trim();
        var skyCache = Row("ninaSkyCacheFolder").Text.Trim();
        var hipsFolder = Row("hipsFolder").Text.Trim();
        if (hipsFolder.Length > 0 && HipsFolder.Open(hipsFolder) is null)
            Row("hipsFolder").Error = "No HiPS of a Framing survey here: the folder needs a properties file naming DSS2 colour, Pan-STARRS, 2MASS or H-alpha, in equatorial coordinates, and its Norder folders.";
        var pick = Whole("pickListLength", AppSettings.MinPickListLength);
        var recent = Whole("recentLimit", AppSettings.MinRecentLimit);

        var thresholds = Thresholds.Default;
        foreach (var spec in ThresholdCatalogue.All)
        {
            var row = Row(spec.Key);
            if (row.Error is null && SettingRow.TryNumber(row.Text, out var number))
                thresholds = spec.With(thresholds, number);
        }

        var contradictions = All.Any(r => r.Error is not null) ? Array.Empty<string>() : thresholds.Problems();
        if (All.Any(r => r.Error is not null) || contradictions.Count > 0)
        {
            var wrong = All.Where(r => r.Error is not null).GroupBy(TabOf).ToDictionary(g => g.Key, g => g.Select(r => $"{r.Label}: {r.Error}").ToList());
            if (contradictions.Count > 0)
                wrong["Expert"] = contradictions.ToList();
            // A tab with nothing wrong and nothing changed says nothing (#395); one that changed is told its part waits for the fix.
            return new[] { "Basic", "Expert" }.Where(tab => wrong.ContainsKey(tab) || changedTabs is null || changedTabs.Contains(tab))
                .Select(tab => new SaveResult(SaveOutcome.Refused, tab, wrong.TryGetValue(tab, out var lines)
                    ? "not saved. " + string.Join(" ", lines)
                    : $"not saved until the marked lines on {string.Join(" and ", wrong.Keys)} are fixed.")).ToList();
        }

        // What the thresholds were before this Save, as saved, for Restore previous (#74).
        var thresholdRows = ThresholdCatalogue.All.Select(spec => Row(spec.Key)).ToList();
        var previous = thresholdRows.Select(r => r.Baseline).ToList();
        var thresholdsChanged = thresholdRows.Any(r => r.IsChanged);

        if (_applyThresholds(thresholds) is { } thresholdProblem)
            return new[]
            {
                new SaveResult(SaveOutcome.Refused, "Basic", "not saved until the thresholds on Expert can be written."),
                new SaveResult(SaveOutcome.Refused, "Expert", "not saved. " + thresholdProblem),
            };

        PreviousThresholds = thresholdsChanged ? previous : null;

        _update(s => s.With(userAgent: agent, pickListLength: pick, recentLimit: recent, ninaSkyCacheFolder: skyCache, hipsFolder: hipsFolder));

        var pathsChanged = false;
        if (_localFolder is not null)
        {
            // Only a folder the owner changed here is written; one that was given as a start argument stays a start argument.
            var before = LocalPaths.Load(_localFolder);
            string? Chosen(string key, string text, string? kept, string defaultText) =>
                Row(key).Text == Row(key).InitialText ? kept : text.Length == 0 || text == defaultText ? null : text;
            var saved = new LocalPaths(
                Chosen("dataFolder", data, before.DataFolder, StartupOptions.DefaultDataFolder),
                Chosen("catalogueFolder", catalogue, before.CatalogueFolder, ""),
                Chosen("templatePath", template, before.TemplatePath, ""));
            pathsChanged = true;
            if (!saved.Save(_localFolder))
                return new[]
                {
                    new SaveResult(SaveOutcome.Warning, "Basic", "saved, but the folders could not be written to the local settings file."),
                    new SaveResult(SaveOutcome.Saved, "Expert", "saved."),
                };
        }

        ApplyTemplate?.Invoke(template.Length == 0 ? null : template);
        ApplyBasic();
        foreach (var row in All)
            row.MarkSaved();
        return new[]
        {
            pathsChanged
                ? new SaveResult(SaveOutcome.Saved, "Basic", "saved. The data and catalogue folders apply at the next start; everything else applies now.")
                : new SaveResult(SaveOutcome.Warning, "Basic", "saved. The folders cannot be saved in this session."),
            new SaveResult(SaveOutcome.Saved, "Expert", "saved."),
        };
    }

    /// <summary>Puts the pending look, size, defaults and forecast switches into use and remembers them.</summary>
    private void ApplyBasic()
    {
        string? Pick(string? pending, string current) => pending ?? current;
        var look = Pick(_pendingLook, _look);
        var site = Pick(_pendingSite, _defaultSite);
        var rig = Pick(_pendingRig, _defaultRig);
        var weather = _pendingWeather ?? _weatherOnStart;
        var seeing = _pendingSeeing ?? _seeingOnStart;
        var models = _pendingModels ?? _modelsOnStart;
        var skyMode = _pendingSkyMode ?? SkyModeNow;
        if (look != _look) { _look = look!; _update(s => s.With(look: look == "Light" ? "light" : "dark")); }
        if (site != _defaultSite) { _defaultSite = site!; _update(s => s.With(defaultSite: site == NoDefault ? "" : site)); }
        if (rig != _defaultRig) { _defaultRig = rig!; _update(s => s.With(defaultRig: rig == NoDefault ? "" : rig)); }
        if (weather != _weatherOnStart) { _weatherOnStart = weather; _update(s => s.With(weatherOnStart: weather)); }
        if (seeing != _seeingOnStart) { _seeingOnStart = seeing; _update(s => s.With(seeingOnStart: seeing)); }
        if (models != _modelsOnStart) { _modelsOnStart = models; _update(s => s.With(modelsOnStart: models)); }
        if (skyMode != SkyModeNow) _update(s => s.WithSkyMode(skyMode));
        _pendingSkyMode = null;
        var index = SizeChoices.ToList().IndexOf(Size);
        if (index >= 0 && AppSettings.UiScales[index] != _get().UiScale)
            _update(s => s.With(uiScale: AppSettings.UiScales[index]));
    }

    /// <summary>The whole number of a line that passed its check; the minimum for one that did not (nothing is saved then).</summary>
    private int Whole(string key, int fallback) =>
        int.TryParse(Row(key).Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : fallback;
}
