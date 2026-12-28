using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Planner.Core;

/// <summary>
/// The app's log file (docs/error-handling.md). Nothing is written until <see cref="Start"/> is called, which only the app does, so the
/// command line and the tests leave no file behind.
/// </summary>
public static class AppLog
{
    private static RollingLog? _log;

    /// <summary>The log file as a message names it, without the Windows user name; null before <see cref="Start"/>.</summary>
    public static string? DisplayPath => _log is { } log ? Display(log.File) : null;

    public static void Start(RollingLog log) => _log = log;

    public static void Info(string text) => _log?.Info(text);

    public static void Error(string where, Exception exception) => _log?.Error(where, exception);

    /// <summary>"%LOCALAPPDATA%\Asterly\logs\asterly.log": Explorer opens it as it is, and it carries no user name.</summary>
    private static string Display(string path)
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return OperatingSystem.IsWindows() && root.Length > 0 && path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? "%LOCALAPPDATA%" + path[root.Length..]
            : path;
    }
}

/// <summary>
/// A text log that keeps itself small: a file that reaches its size becomes asterly.1.log, and only the last few are kept. A log that
/// cannot be written is skipped without an error, since it must never be the reason the app fails.
/// </summary>
public sealed class RollingLog
{
    private readonly string _folder;
    private readonly Func<DateTimeOffset> _clock;
    private readonly long _maxBytes;
    private readonly int _keep;
    private readonly object _gate = new();
    private string? _lastError;

    public RollingLog(string folder, Func<DateTimeOffset>? clock = null, long maxBytes = 1_000_000, int keep = 3)
    {
        _folder = folder;
        _clock = clock ?? (() => DateTimeOffset.Now);
        _maxBytes = maxBytes;
        _keep = keep;
    }

    public string File => Path.Combine(_folder, "asterly.log");

    public void Info(string text)
    {
        lock (_gate)
            Append("INFO", LogText.Clean(text));
    }

    /// <summary>Writes an error with its stack. The same error again in a row (a timer that fails every minute) takes one line.</summary>
    public void Error(string where, Exception exception)
    {
        lock (_gate)
        {
            var text = LogText.Clean($"{where}: {exception}");
            Append("ERROR", text == _lastError ? $"{where}: the same {exception.GetType().Name} again" : text);
            _lastError = text;
        }
    }

    private void Append(string level, string text)
    {
        try
        {
            Directory.CreateDirectory(_folder);
            if (new FileInfo(File) is { Exists: true } file && file.Length >= _maxBytes)
                Roll();
            var time = _clock().ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture);
            using var stream = new FileStream(File, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            stream.Write(Encoding.UTF8.GetBytes($"{time} {level} {text}{Environment.NewLine}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
        {
        }
    }

    private void Roll()
    {
        for (var i = _keep - 1; i >= 1; i--)
        {
            var from = i == 1 ? File : Older(i - 1);
            if (System.IO.File.Exists(from))
                System.IO.File.Move(from, Older(i), overwrite: true);
        }
    }

    private string Older(int number) => Path.Combine(_folder, $"asterly.{number}.log");
}

/// <summary>Takes out of a log text what a user would not want to attach to a public bug report: secrets, coordinates, addresses, the user name.</summary>
public static partial class LogText
{
    public static string Clean(string text)
    {
        text = Address().Replace(text, m => Uri.TryCreate(m.Value, UriKind.Absolute, out var uri) && PublicHosts.Contains(uri.Host)
            ? $"{uri.Scheme}://{uri.Host}/…"
            : "(address)");
        text = Token().Replace(text, "(secret)");
        text = Named().Replace(text, "$1(secret)");
        text = Email().Replace(text, "(e-mail)");
        text = IpAddress().Replace(text, "(address)");
        text = Decimal().Replace(text, "(number)");

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return home.Length <= 3
            ? text
            : text.Replace(home, "~", StringComparison.OrdinalIgnoreCase).Replace(home.Replace('\\', '/'), "~", StringComparison.OrdinalIgnoreCase);
    }

    // The hosts Asterly itself calls. Any other host is the owner's own device or station.
    private static readonly HashSet<string> PublicHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "api.met.no", "www.7timer.info", "api.open-meteo.com", "github.com", "api.github.com", "view.eumetsat.int",
        "alasky.cds.unistra.fr", "alaskybis.cds.unistra.fr", "skyview.gsfc.nasa.gov", "tile.openstreetmap.org",
    };

    // The path and the query go with the rest: they hold coordinates, a repo's name or a login.
    [GeneratedRegex("""[a-z][a-z0-9+.-]*://[^\s'"<>)]+""", RegexOptions.IgnoreCase)]
    private static partial Regex Address();

    [GeneratedRegex(@"\b(gh[a-z]_\w+|github_pat_\w+|(Bearer|Basic)\s+[\w.~+/=-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Token();

    [GeneratedRegex("""\b((?:\w*(?:password|passwd|pwd|token|secret|api_?key|device_code))["']?\s*[=:]\s*)["']?[^\s"',;&]+["']?""", RegexOptions.IgnoreCase)]
    private static partial Regex Named();

    [GeneratedRegex(@"[\w.+-]+@[\w-]+(\.[\w-]+)+")]
    private static partial Regex Email();

    [GeneratedRegex(@"(?<![\d.])\d{1,3}(\.\d{1,3}){3}(?![\d.])")]
    private static partial Regex IpAddress();

    // A number with two decimals or more may be a coordinate (the forecast cache files are named by them); a version (8.0.32) is not one.
    [GeneratedRegex(@"(?<![\d.])(?:(?<!\w)-)?\d{1,3}[.,]\d{2,}(?!\d|\.\d)")]
    private static partial Regex Decimal();
}
