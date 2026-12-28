using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Planner.App.Controls;
using Planner.Data;
using Xunit;

namespace Planner.App.Tests;

/// <summary>
/// #226: the horizon strip drew the photo too high (tree tops about a third above the horizon line) when the strip made for the default
/// top (45°) finished after the one for the chart's real top (60°) and replaced it.
/// </summary>
public sealed class LandscapeStripAppTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-strip-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private StellariumLandscape Landscape()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(Path.Combine(_folder, "landscape.ini"), """
            [landscape]
            name = Strip test
            type = spherical
            maptex = pano.png
            maptex_top = 45
            maptex_bottom = -90
            angle_rotatez = -90
            """);
        using (var photo = new SkiaSharp.SKBitmap(2048, 768))
        {
            photo.Erase(new SkiaSharp.SKColor(20, 200, 40));
            using var file = File.Create(Path.Combine(_folder, "pano.png"));
            photo.Encode(file, SkiaSharp.SKEncodedImageFormat.Png, 100);
        }

        return StellariumLandscapes.Read(_folder)!;
    }

    [AvaloniaFact]
    public async Task The_strip_drawn_is_the_one_for_the_charts_top_when_an_earlier_one_finishes_later()
    {
        var landscape = Landscape();
        // The real top's strip is ready (another chart made it), the default top's is not: it finishes last.
        var first = new HorizonChart { StripTop = 60, Landscape = landscape };
        for (var i = 0; i < 100 && !first.HasPhoto; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        var chart = new HorizonChart { Landscape = landscape };   // starts the 45° strip
        chart.StripTop = 60;                                        // the binding's value: ready at once
        for (var i = 0; i < 50; i++)
        {
            await Task.Delay(20);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(chart.HasPhoto);
        Assert.Equal(60, chart.PhotoStripTop);
    }
}
