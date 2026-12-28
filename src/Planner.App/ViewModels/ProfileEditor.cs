using System.ComponentModel;

namespace Planner.App.ViewModels;

/// <summary>
/// One editor of the owner's profile files on the Settings page (docs/adr/0007): Rigs, Sites and what follows (#146, #147). Each is a tab;
/// it shows a file as it is, keeps its changes until the page's one Save bar saves or reverts them (#129), and writes the file in place
/// through the loader, so nothing invalid is written. The page asks every editor the same four things and knows nothing else about it.
/// </summary>
public interface IProfileEditor : INotifyPropertyChanged
{
    /// <summary>The Settings tab the editor sits on; the Save bar names it while the editor has unsaved changes.</summary>
    string Tab { get; }

    /// <summary>The form differs from the file it shows, or holds a new file not yet saved. Raised as a property change.</summary>
    bool IsDirty { get; }

    /// <summary>What the last save, import or load said: "Saved ...", or "Nothing was saved: ..." with every reason.</summary>
    string? Message { get; }

    /// <summary>Drops <see cref="Message"/> once the page's Save bar shows it (#323), so the tab does not repeat it.</summary>
    void ClearMessage() { }

    /// <summary>Checks and writes the form; true when it was written. A refusal writes nothing and says why in <see cref="Message"/>.</summary>
    bool SaveNow();

    /// <summary>Shows the file again as it is on disk, dropping the unsaved changes.</summary>
    void Revert();
}
