using Planner.Core;
using Planner.Data;
using Planner.Engine;

namespace Planner.App.ViewModels;

/// <summary>One remembered folder on the Project card: its path, what it holds, and Remove.</summary>
public sealed class FrameFolderRowViewModel
{
    public FrameFolderRowViewModel(string path, string state, Func<string, Task> remove)
    {
        Path = path;
        State = state;
        RemoveCommand = new AsyncRelayCommand(() => remove(path));
    }

    public string Path { get; }

    public string State { get; }

    public AsyncRelayCommand RemoveCommand { get; }
}

/// <summary>
/// Existing frames on the Project tab (#310): the Project's remembered folders, Add folder and Rescan, and the preview of what a scan
/// found, which is written only on Apply. The scan runs in the background and only reads the files' headers; it never moves, renames,
/// writes or deletes a file in the folders.
/// </summary>
public sealed class ExistingFramesViewModel : ViewModelBase
{
    /// <summary>At most this many skipped files are listed by name; the counts by reason cover them all.</summary>
    public const int SkippedListed = 200;

    private readonly Func<ProjectScan> _scan;
    private readonly Func<string?> _rig;
    private readonly Func<Task> _applied;
    private string? _project, _status;
    private IReadOnlyList<FrameFolderRowViewModel> _folders = Array.Empty<FrameFolderRowViewModel>();
    private ScanPreview? _preview;
    private bool _isScanning;
    private int _filesRead;
    private CancellationTokenSource? _running;

    public ExistingFramesViewModel(Func<ProjectScan> scan, Func<string?> rig, Func<Task> applied)
    {
        _scan = scan;
        _rig = rig;
        _applied = applied;
        AddFolderCommand = new AsyncRelayCommand(AddFolderAsync);
        RescanCommand = new AsyncRelayCommand(() => PreviewAsync(FolderPaths, rescan: null));
        ApplyCommand = new AsyncRelayCommand(ApplyAsync);
        CancelCommand = new ParameterCommand(_ => Cancel());
    }

    /// <summary>The system folder picker of the window; set by the app.</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    public IReadOnlyList<FrameFolderRowViewModel> Folders { get => _folders; private set { if (Set(ref _folders, value)) Raise(nameof(HasFolders)); } }

    public bool HasFolders => _folders.Count > 0;

    public ScanPreview? Preview
    {
        get => _preview;
        private set
        {
            if (!Set(ref _preview, value))
                return;
            Raise(nameof(HasPreview));
            Raise(nameof(PreviewFilters));
            Raise(nameof(PreviewSkippedByReason));
            Raise(nameof(PreviewSkipped));
            Raise(nameof(PreviewSkippedHeader));
            Raise(nameof(HasPreviewSkipped));
            Raise(nameof(PreviewFolders));
        }
    }

    public bool HasPreview => _preview is not null;

    public IReadOnlyList<ScanFilterLine> PreviewFilters => _preview?.Filters ?? Array.Empty<ScanFilterLine>();

    public IReadOnlyList<FolderResult> PreviewFolders => _preview?.Folders ?? Array.Empty<FolderResult>();

    public IReadOnlyList<string> PreviewSkippedByReason => _preview?.SkippedByReason ?? Array.Empty<string>();

    public IReadOnlyList<string> PreviewSkipped =>
        _preview?.Skipped.Take(SkippedListed).Select(s => $"{s.File}: {s.Reason}").ToList() ?? (IReadOnlyList<string>)Array.Empty<string>();

    public bool HasPreviewSkipped => _preview?.Skipped.Count > 0;

    public string PreviewSkippedHeader => _preview is { } preview && preview.Skipped.Count > SkippedListed
        ? $"Skipped files (the first {SkippedListed} of {preview.Skipped.Count})"
        : "Skipped files";

    public bool IsScanning { get => _isScanning; private set { if (Set(ref _isScanning, value)) Raise(nameof(ScanningText)); } }

    public string ScanningText => $"Reading headers: {_filesRead} files so far";

    public string? Status { get => _status; private set => Set(ref _status, value); }

    public AsyncRelayCommand AddFolderCommand { get; }

    public AsyncRelayCommand RescanCommand { get; }

    public AsyncRelayCommand ApplyCommand { get; }

    /// <summary>Stops a running scan, or drops the preview; nothing is written either way.</summary>
    public ParameterCommand CancelCommand { get; }

    private IReadOnlyList<string> FolderPaths => _folders.Select(f => f.Path).ToList();

    /// <summary>Shows the remembered folders of a project (null: no project); a preview of another project is dropped.</summary>
    public void Load(string? project)
    {
        if (project != _project)
        {
            Cancel();
            Status = null;
        }

        _project = project;
        if (project is null)
        {
            Folders = Array.Empty<FrameFolderRowViewModel>();
            return;
        }

        try
        {
            Folders = _scan().Folders(project)
                .Select(f => new FrameFolderRowViewModel(f.Path, FolderState(f), RemoveAsync))
                .ToList();
        }
        catch (DataFileException ex)
        {
            Folders = Array.Empty<FrameFolderRowViewModel>();
            Status = ex.Message;
        }
    }

    private static string FolderState(ScannedFolder folder)
    {
        var frames = $"{folder.Frames.Count} light frame{(folder.Frames.Count == 1 ? "" : "s")}, scanned {folder.ScannedOn:yyyy-MM-dd}";
        return Directory.Exists(folder.Path) ? frames : "Not reachable on this machine: keeps " + frames;
    }

    /// <summary>Adds a folder and previews every folder again, the new one with them.</summary>
    public async Task AddFolderAsync()
    {
        if (_project is null || PickFolder is null || await PickFolder() is not { } folder)
            return;

        await AddFolderAsync(folder);
    }

    public Task AddFolderAsync(string folder) =>
        PreviewAsync(FolderPaths.Append(folder).Distinct(StringComparer.OrdinalIgnoreCase).ToList(), rescan: null);

    /// <summary>The preview without a folder: the others keep their last results and are not read again.</summary>
    private Task RemoveAsync(string folder) =>
        PreviewAsync(FolderPaths.Where(f => !string.Equals(f, folder, StringComparison.OrdinalIgnoreCase)).ToList(), rescan: _ => false);

    private async Task PreviewAsync(IReadOnlyList<string> folders, Func<string, bool>? rescan)
    {
        if (_project is not { } project || IsScanning)
            return;

        Cancel();
        var cancel = _running = new CancellationTokenSource();
        _filesRead = 0;
        IsScanning = true;
        Status = null;
        var rig = _rig();
        var progress = new Progress<int>(n => { _filesRead = n; Raise(nameof(ScanningText)); });
        try
        {
            var scan = _scan();
            Preview = await Task.Run(() => scan.Preview(project, folders, rig, rescan, progress, cancel.Token), cancel.Token);
        }
        catch (OperationCanceledException)
        {
            Status = "Scan stopped; nothing was applied.";
        }
        catch (DataFileException ex)
        {
            Status = "The scan could not run: " + ex.Message;
        }
        finally
        {
            if (_running == cancel)
                _running = null;
            IsScanning = false;
        }
    }

    private async Task ApplyAsync()
    {
        if (_preview is not { } preview || _project != preview.ProjectName)
            return;

        try
        {
            _scan().Apply(preview);
            Preview = null;
            Load(_project);
            await _applied();
            Status = $"Applied: {preview.Summary}. No file in the folders was changed.";
        }
        catch (DataFileException ex)
        {
            Status = "Nothing was applied: " + ex.Message;
        }
    }

    private void Cancel()
    {
        _running?.Cancel();
        _running = null;
        if (Preview is not null)
            Status = "Preview dropped; nothing was applied.";
        Preview = null;
    }
}
