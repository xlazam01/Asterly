using Avalonia;
using Avalonia.Media;
using System.Runtime.InteropServices;
using Planner.Core;

namespace Planner.App;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        // First of all, so an error at any later point has a place to go (docs/error-handling.md).
        AppLog.Start(new RollingLog(Path.Combine(AppFolders.LocalData(), "logs")));
        AppLog.Info($"Asterly {Diagnostics.AppVersion} started, {RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSDescription}");
        UnexpectedErrors.Install();
        try
        {
            return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        catch (Exception ex)
        {
            UnexpectedErrors.Fatal("main thread", ex);
            return 1;
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UsePlatformDetect().WithAsterlyFonts();
}

public static class AsterlyFonts
{
    /// <summary>
    /// Source Sans 3 and Source Serif 4 do not carry every sign the interface writes (the dots of the status bar, the star of a favourite,
    /// arrows). A glyph they lack is taken from these system fonts instead of being drawn as an empty box.
    /// </summary>
    public static AppBuilder WithAsterlyFonts(this AppBuilder builder) =>
        builder.With(new FontManagerOptions
        {
            FontFallbacks = new[]
            {
                new FontFallback { FontFamily = new FontFamily("Segoe UI Symbol") },
                new FontFallback { FontFamily = new FontFamily("Segoe UI") },
                new FontFallback { FontFamily = new FontFamily("Arial Unicode MS") },
            },
        });
}
