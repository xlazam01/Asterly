using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Planner.Core;

namespace Planner.App;

/// <summary>
/// What happens to an error no other code expected (docs/error-handling.md): it goes to the log, the open window says so in plain
/// words with the log file's name, and Asterly keeps running. Only when no window can say it, or when errors keep coming, does the
/// app close, with a message box.
/// </summary>
public static class UnexpectedErrors
{
    /// <summary>Shows a message in the window that is open. Null where no app runs (the tests): an error is then thrown on.</summary>
    public static Action<string>? Show { get; set; }

    /// <summary>"Details: %LOCALAPPDATA%\Asterly\logs\asterly.log", or nothing when there is no log.</summary>
    public static string Details => AppLog.DisplayPath is { } path ? $" Details: {path}" : "";

    public static string Message => "Something unexpected went wrong. Asterly keeps running." + Details;

    /// <summary>Logs the error and shows it. False when no window is there to show it.</summary>
    public static bool Report(string where, Exception exception)
    {
        AppLog.Error(where, exception);
        if (Show is not { } show)
            return false;
        show(Message);
        return true;
    }

    /// <summary>Runs work nobody awaits, such as a timer's, so an error in it cannot close the app.</summary>
    public static async Task GuardAsync(string where, Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception ex)
        {
            if (!Report(where, ex))
                throw;
        }
    }

    /// <summary>The handlers that need no window yet: other threads, and tasks nobody awaited.</summary>
    public static void Install()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            // .NET ends the process after this, whatever is done here.
            if (e.ExceptionObject is Exception ex)
                Fatal("background thread", ex);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            AppLog.Error("task nobody awaited", e.Exception);
            e.SetObserved();
        };
    }

    /// <summary>The handler for everything that runs on the window's thread.</summary>
    public static void InstallDispatcher(Dispatcher dispatcher)
    {
        var limit = new ErrorLimit(10, TimeSpan.FromSeconds(10));
        dispatcher.UnhandledException += (_, e) =>
            e.Handled = HasWindow() && limit.Allows(DateTimeOffset.UtcNow) && Report("window", e.Exception);
    }

    private static bool HasWindow() =>
        Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { Windows: var windows } && windows.Any(w => w.IsVisible);

    /// <summary>Asterly has to close: the log gets the error and a message box says where to find it.</summary>
    public static void Fatal(string where, Exception exception)
    {
        AppLog.Error($"{where}, Asterly closes", exception);
        var text = "Asterly has to close because of an unexpected error." + Details;
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine(text);
            return;
        }

        // The box has a thread of its own. On the window's thread it would run that thread's messages, and with errors that keep coming
        // the next one ended the process before the box could be read. A second error waits for the same box.
        Thread box;
        lock (Gate)
        {
            if (_box is null)
            {
                _box = new Thread(() => _ = MessageBox(IntPtr.Zero, text, "Asterly", 0x10)) { IsBackground = true };
                _box.Start();
            }

            box = _box;
        }

        box.Join();
    }

    private static readonly object Gate = new();
    private static Thread? _box;

    [DllImport("user32.dll", EntryPoint = "MessageBoxW", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}

/// <summary>
/// Tells one error from an endless run of them (a control that fails each time it is drawn): past the limit the app must close, since
/// it would only fill the log and never draw again.
/// </summary>
public sealed class ErrorLimit(int count, TimeSpan within)
{
    private readonly Queue<DateTimeOffset> _times = new();

    public bool Allows(DateTimeOffset now)
    {
        while (_times.TryPeek(out var first) && now - first > within)
            _times.Dequeue();
        _times.Enqueue(now);
        return _times.Count <= count;
    }
}
