using System.Reflection;
using System.Runtime.InteropServices;

namespace Planner.App;

/// <summary>
/// The text Settings shows and copies for a bug report (#71): versions, folder names, the last errors, the NINA status and the
/// thresholds that differ from the default. It takes only these facts, so nothing else (passwords, NINA user names, coordinates, file
/// contents, credential entries) can reach it; folders are given by name only, without the path above them. Of the credential store it
/// carries the store's name, whether it answers, and counts; never a key, since keys hold Site and instance names (#234). Of data
/// sync it carries the state and the last error, with the repo, the account and every address taken out (SYNC-023).
/// The log file is named (without the Windows user name), not copied in: the user attaches it when they choose to (#482).
/// </summary>
public static class Diagnostics
{
    public sealed record Facts(
        string? DataFolder,
        string? CatalogueFolder,
        IReadOnlyList<string> RecentErrors,
        string NinaStatus,
        IReadOnlyList<string> NinaDetails,
        IReadOnlyList<string> CustomThresholds,
        string? Template = null,
        string? CredentialStore = null,
        string? DataSync = null,
        string? LogFile = null);

    /// <summary>The app's version, from the assembly (set in Planner.App.csproj).</summary>
    public static string AppVersion =>
        typeof(Diagnostics).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(Diagnostics).Assembly.GetName().Version?.ToString() ?? "unknown";

    public static string Build(Facts facts)
    {
        var lines = new List<string>
        {
            $"Asterly {AppVersion}",
            $".NET {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})",
            $"Data folder: {Name(facts.DataFolder)}",
            $"Catalogue folder: {Name(facts.CatalogueFolder)}",
            $"NINA template: {Name(facts.Template)}",
            facts.NinaStatus.TrimStart('●', '○', ' ') is { Length: > 0 } nina ? nina : "Station: not set up",
        };
        lines.AddRange(facts.NinaDetails.Select(d => "  " + d));
        lines.Add(facts.CredentialStore ?? "Credential store: not asked");
        lines.Add(facts.DataSync ?? "Data sync: off");
        lines.Add($"Log file: {facts.LogFile ?? "(none)"}");

        lines.Add(facts.CustomThresholds.Count == 0 ? "Thresholds: all default" : "Thresholds that differ from the default:");
        lines.AddRange(facts.CustomThresholds.Select(t => "  " + t));

        lines.Add(facts.RecentErrors.Count == 0 ? "Errors shown: none" : "Last errors shown, newest first:");
        lines.AddRange(facts.RecentErrors.Select(e => "  " + e));
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>The last part of a path only: the folder's name, not where it sits (which carries the Windows user name).</summary>
    private static string Name(string? path) =>
        string.IsNullOrWhiteSpace(path) ? "(none)" : Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)) is { Length: > 0 } name ? name : path;
}
