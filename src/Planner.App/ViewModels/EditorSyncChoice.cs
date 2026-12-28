using Planner.Sync;

namespace Planner.App.ViewModels;

/// <summary>
/// The file open in a profile editor was changed by a sync while the editor held unsaved edits (SYNC-025, #325). Save writes nothing
/// until the user picks one of the two whole versions, as for a conflict (SYNC-010): this computer's unsaved edits, or the version the
/// sync brought in, with its date and the commit that names the machine. The other stays in the history.
/// </summary>
public sealed class EditorSyncChoice
{
    public EditorSyncChoice(string what, SyncVersion? theirs, Action keepMine, Action takeTheirs)
    {
        What = what;
        Heading = $"{what} was changed on another computer while you edited it here. Choose the version to keep; the other stays in the history.";
        TheirsText = theirs is null ? "the version the last sync brought in" : SyncPickRow.Text(theirs);
        KeepMineCommand = new ParameterCommand(_ => keepMine());
        TakeTheirsCommand = new ParameterCommand(_ => takeTheirs());
    }

    /// <summary>"Rig main", "Site home".</summary>
    public string What { get; }

    public string Heading { get; }

    public string MineText => "your unsaved edits";

    public string TheirsText { get; }

    /// <summary>Writes this computer's edits over the other version.</summary>
    public ParameterCommand KeepMineCommand { get; }

    /// <summary>Shows the other computer's version and drops the unsaved edits.</summary>
    public ParameterCommand TakeTheirsCommand { get; }

    /// <summary>Whether a sync changed one of the editor's files (relative, forward slashes; case is ignored, as on Windows).</summary>
    public static bool Touches(IReadOnlyList<string> received, params string[] files) =>
        received.Any(r => files.Contains(r, StringComparer.OrdinalIgnoreCase));
}
