using System.Collections.ObjectModel;
using Planner.Data;

namespace Planner.App.ViewModels;

/// <summary>One labelled template in the editor: its label, its file, and the Rigs it is the default for (comma-separated).</summary>
public sealed class NinaTemplateRow : ViewModelBase
{
    private string _label, _file, _defaultFor;

    public NinaTemplateRow(string label, string file, string defaultFor)
    {
        _label = label;
        _file = file;
        _defaultFor = defaultFor;
    }

    public string Label { get => _label; set => Set(ref _label, value); }

    /// <summary>A path relative to the data folder's nina folder (templates/lrgb.json) or a full path.</summary>
    public string File { get => _file; set => Set(ref _file, value); }

    public string DefaultFor { get => _defaultFor; set => Set(ref _defaultFor, value); }
}

/// <summary>
/// The labelled NINA templates of Settings, Stations (#139): add, change and remove the entries of <c>nina/templates.json</c>, and
/// name the Rigs each is the default for at Export. Asterly never changes the templates themselves. A save reads the list back and
/// tells the Export screen.
/// </summary>
public sealed class NinaTemplatesViewModel : ViewModelBase
{
    private readonly string _dataFolder;
    private readonly Action _saved;
    private string? _message;
    private bool _isError;

    public NinaTemplatesViewModel(string dataFolder, IReadOnlyList<string> rigs, Action saved)
    {
        _dataFolder = dataFolder;
        _saved = saved;
        RigsText = rigs.Count == 0 ? "No Rigs yet." : "Rigs: " + string.Join(", ", rigs);
        AddCommand = new ParameterCommand(_ => Rows.Add(new NinaTemplateRow("", "", "")));
        RemoveCommand = new ParameterCommand(row =>
        {
            if (row is NinaTemplateRow r)
                Rows.Remove(r);
        });
        SaveCommand = new ParameterCommand(_ => Save());
        Load();
    }

    public ObservableCollection<NinaTemplateRow> Rows { get; } = new();

    /// <summary>The Rig names the "default for" field can use, so a typo is easy to see.</summary>
    public string RigsText { get; }

    public ParameterCommand AddCommand { get; }

    public ParameterCommand RemoveCommand { get; }

    public ParameterCommand SaveCommand { get; }

    public string? Message { get => _message; private set => Set(ref _message, value); }

    /// <summary>True when the last message is a refused save or an unreadable list, shown with a mark, not by hue alone.</summary>
    public bool IsError { get => _isError; private set => Set(ref _isError, value); }

    public void Load()
    {
        Rows.Clear();
        try
        {
            foreach (var entry in NinaTemplateList.Load(_dataFolder))
                Rows.Add(new NinaTemplateRow(entry.Label, entry.File, string.Join(", ", entry.DefaultForRigs)));
            Message = null;
            IsError = false;
        }
        catch (DataFileException ex)
        {
            Message = "The list cannot be read: " + ex.Message;
            IsError = true;
        }
    }

    public bool Save()
    {
        var entries = Rows
            .Where(r => r.Label.Trim().Length > 0 || r.File.Trim().Length > 0 || r.DefaultFor.Trim().Length > 0)
            .Select(r => new NinaTemplateEntry(r.Label.Trim(), r.File.Trim(),
                r.DefaultFor.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)))
            .ToList();
        var missing = entries.FirstOrDefault(e => e.File.Length > 0 && !System.IO.File.Exists(e.PathIn(_dataFolder)));
        if (missing is not null)
        {
            Message = $"Nothing was saved: the file of '{missing.Label}' is not there ({missing.PathIn(_dataFolder)}).";
            IsError = true;
            return false;
        }

        try
        {
            NinaTemplateList.Save(_dataFolder, entries);
        }
        catch (Exception ex) when (ex is DataFileException or IOException or UnauthorizedAccessException)
        {
            Message = "Nothing was saved: " + ex.Message;
            IsError = true;
            return false;
        }

        Load();
        Message = entries.Count == 0 ? "Saved: no labelled templates; Export uses the template file." : $"Saved {entries.Count} template{(entries.Count == 1 ? "" : "s")}.";
        IsError = false;
        _saved();
        return true;
    }
}
