using System.IO.Compression;

namespace Planner.Core;

/// <summary>
/// Which files in a folder are Asterly's own (#481, docs/adr/0013). Every release carries <see cref="ListName"/>, a list of its files made
/// by <c>tools/publish.ps1</c>. A folder is swapped or deleted only when it holds nothing else, because the user may have unzipped
/// Asterly into a folder with files of their own, such as Downloads.
/// </summary>
public static class AppFiles
{
    /// <summary>The list in the app folder: one path per line, relative to that folder, with forward slashes.</summary>
    public const string ListName = "asterly-files.txt";

    /// <summary>Files Windows itself puts into any folder; they are nobody's work.</summary>
    internal static readonly string[] MadeByWindows = { "desktop.ini", "Thumbs.db" };

    // Enough to recognise the folder by; the rest of a full Downloads folder need not be read.
    private const int Named = 3;

    public static bool HasList(string folder) => File.Exists(Path.Combine(folder, ListName));

    /// <summary>
    /// What is in the folder and not on its list, at most a few (relative paths); empty when all of it is Asterly's. Without a list every
    /// file is foreign. A link to another folder always is: deleting through it would reach that folder's files.
    /// </summary>
    public static IReadOnlyList<string> Foreign(string folder)
    {
        var own = HasList(folder) ? Listed(folder).ToHashSet(StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        own.Add(ListName);
        var foreign = new List<string>();
        var left = new Stack<string>();
        left.Push("");
        while (left.Count > 0 && foreign.Count <= Named)
        {
            var inside = left.Pop();
            foreach (var item in new DirectoryInfo(Path.Combine(folder, inside)).EnumerateFileSystemInfos())
            {
                var path = inside.Length == 0 ? item.Name : inside + "/" + item.Name;
                if (item is DirectoryInfo && item.LinkTarget is null)
                    left.Push(path);
                else if (item is DirectoryInfo || !own.Contains(path) && !MadeByWindows.Contains(item.Name, StringComparer.OrdinalIgnoreCase))
                    foreign.Add(path);
                if (foreign.Count > Named)
                    break;
            }
        }

        return foreign;
    }

    /// <summary>"holiday.jpg, taxes.xlsx and more": the foreign files as a message names them.</summary>
    public static string Say(IReadOnlyList<string> foreign) =>
        string.Join(", ", foreign.Take(Named)) + (foreign.Count > Named ? " and more" : "");

    /// <summary>
    /// Why a new build must not be put in place: without a complete list, the update after it could not tell its files from the user's.
    /// Null when the build and its list agree.
    /// </summary>
    public static string? BuildProblem(string folder)
    {
        if (!HasList(folder))
            return $"The release zip holds no {ListName}; nothing was changed.";
        if (Listed(folder).FirstOrDefault(f => !File.Exists(Path.Combine(folder, f))) is { } missing)
            return $"The release zip is not complete ({missing} is missing); nothing was changed.";
        return Foreign(folder) is { Count: > 0 } foreign
            ? $"The release zip holds files that are not on its list ({Say(foreign)}); nothing was changed."
            : null;
    }

    /// <summary>
    /// Unpacks a release zip into a folder. The files may be at the zip's root or in one top folder, which is left out. The list comes
    /// first, so what an interrupted unpacking leaves behind can still be told to be Asterly's.
    /// </summary>
    public static void Unpack(string zipPath, string folder, string exeName)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        // Windows PowerShell's Compress-Archive writes backslashes.
        var files = zip.Entries.Select(e => (Entry: e, Path: e.FullName.Replace('\\', '/'))).Where(f => !f.Path.EndsWith('/')).ToList();
        var top = TopFolder(files.Select(f => f.Path).ToList(), exeName);
        var root = Path.GetFullPath(folder) + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(folder);
        foreach (var (entry, path) in files.Select(f => (f.Entry, Path: f.Path[top.Length..])).OrderBy(f => f.Path == ListName ? 0 : 1))
        {
            var target = Path.GetFullPath(Path.Combine(root, path));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"The zip holds a path outside its folder ({path}).");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target);
        }
    }

    /// <summary>"Asterly/" when every file is in that one folder and the exe is directly in it; otherwise nothing.</summary>
    private static string TopFolder(IReadOnlyList<string> paths, string exeName)
    {
        if (paths.Count == 0 || paths[0].IndexOf('/') is var slash && slash <= 0)
            return "";
        var top = paths[0][..(slash + 1)];
        return paths.All(p => p.StartsWith(top, StringComparison.Ordinal)) && paths.Contains(top + exeName, StringComparer.OrdinalIgnoreCase) ? top : "";
    }

    private static IEnumerable<string> Listed(string folder) =>
        File.ReadLines(Path.Combine(folder, ListName)).Select(l => l.Trim().Replace('\\', '/')).Where(l => l.Length > 0);
}
