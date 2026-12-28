namespace Planner.Data;

/// <summary>
/// Says that Asterly wrote or removed a file of a data folder, with the file's full path. Data sync listens, so a Save becomes a commit
/// that says what was saved (docs/data-sync.md, SYNC-004). A write that is not reported is still synced, as a change made outside Asterly.
/// </summary>
public static class DataWrites
{
    public static event Action<string>? Written;

    internal static void Report(string path) => Written?.Invoke(Path.GetFullPath(path));
}
