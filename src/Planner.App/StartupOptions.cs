namespace Planner.App;

/// <summary>
/// What the app is told at launch: <c>--data &lt;folder&gt;</c> (default Documents\Asterly, docs/startup.md) and
/// <c>--catalogue &lt;folder&gt;</c> (default: the one shipped beside the exe, else catalogue/openngc) and <c>--template &lt;file&gt;</c> (the NINA template Preflight looks for).
/// An argument wins over the folders saved on the Settings page (<see cref="LocalPaths"/>), which win over the defaults. Anything else is ignored.
/// </summary>
public sealed record StartupOptions(string DataFolder, string? CatalogueFolder, string? TemplatePath = null)
{
    /// <summary>Documents\Asterly since the first start wizard (#339); before, astro-data in the working folder.</summary>
    public static readonly string DefaultDataFolder = Planner.Core.FirstStart.DefaultDataFolder();

    public static StartupOptions Parse(IReadOnlyList<string> args, LocalPaths? saved = null)
    {
        string? Value(string name)
        {
            var index = args.ToList().IndexOf(name);
            return index >= 0 && index + 1 < args.Count && !args[index + 1].StartsWith("--") ? args[index + 1] : null;
        }

        return new StartupOptions(
            Value("--data") ?? saved?.DataFolder ?? DefaultDataFolder,
            Value("--catalogue") ?? saved?.CatalogueFolder,
            Value("--template") ?? saved?.TemplatePath);
    }
}
