namespace Planner.Core.Tests;

/// <summary>A throwaway data folder: a Prague Site, a Rig, and a two-galaxy catalogue next to it.</summary>
public sealed class TestData : IDisposable
{
    public const string HomeSite = """
        { "schemaVersion": 1, "name": "home", "latitude": 50.0755, "longitude": 14.4378,
          "elevationM": 250, "timeZone": "Europe/Prague" }
        """;

    public const string MainRig = """
        { "schemaVersion": 1, "name": "main",
          "scope": { "name": "Refractor", "focalLengthMm": 900 },
          "camera": { "name": "Colour camera", "sensorWidthMm": 23.5, "sensorHeightMm": 15.7, "pixelSizeUm": 3.76 },
          "filters": [ { "name": "L-Pro", "kind": "broadband" } ],
          "flatsMethod": "panel" }
        """;

    /// <summary>Gives the Rig "main" a narrowband filter beside its L-Pro, for tests that plan narrowband targets (#487).</summary>
    public void AddNarrowbandFilter()
    {
        var path = Path.Combine(Folder, "rigs", "main.json");
        const string only = """{ "name": "L-Pro", "kind": "broadband" }""";
        var text = File.ReadAllText(path);
        if (!text.Contains(only, StringComparison.Ordinal))
            throw new InvalidOperationException("the Rig's filter line changed");
        File.WriteAllText(path, text.Replace(only, only + """, { "name": "L-Extreme", "kind": "narrowband" }""", StringComparison.Ordinal));
    }

    private const string Header =
        "Name;Type;RA;Dec;Const;MajAx;MinAx;PosAng;B-Mag;V-Mag;J-Mag;H-Mag;K-Mag;SurfBr;Hubble;Pax;Pm-RA;Pm-Dec;RadVel;Redshift;Cstar U-Mag;Cstar B-Mag;Cstar V-Mag;M;NGC;IC;Cstar Names;Identifiers;Common names;NED notes;OpenNGC notes;Sources";

    public static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");

    public string Folder { get; } = Path.Combine(Path.GetTempPath(), "asterly-app-" + Guid.NewGuid().ToString("N"));

    public TestData()
    {
        Directory.CreateDirectory(Path.Combine(Folder, "sites"));
        Directory.CreateDirectory(Path.Combine(Folder, "rigs"));
        File.WriteAllText(Path.Combine(Folder, "sites", "home.json"), HomeSite);
        File.WriteAllText(Path.Combine(Folder, "rigs", "main.json"), MainRig);
        // The app asks MET Norway, 7Timer! and Open-Meteo by default; tests stay off the network unless they switch a source on.
        File.WriteAllText(Path.Combine(Folder, "app-settings.json"), """{ "settingsVersion": 2, "weatherOnStart": false, "seeingOnStart": false, "modelsOnStart": false }""");
    }

    public string Catalogue => Path.Combine(Folder, "catalogue");

    public string WriteCatalogue()
    {
        Directory.CreateDirectory(Catalogue);
        // A second session in the same test may come while the first one still reads the file: it is the same file, so it stays.
        if (File.Exists(Path.Combine(Catalogue, "NGC.csv")))
            return Catalogue;
        File.WriteAllText(Path.Combine(Catalogue, "NGC.csv"), string.Join("\n", Header,
            "NGC0224;G;00:42:44.30;+41:16:09.0;And;177.83;69.66;35;;;;;;;;;;;;;;;;031;;;;;Andromeda Galaxy;;;",
            "NGC3031;G;09:55:33.00;+69:03:55.0;UMa;20;10;;;;;;;;;;;;;;;;;081;;;;;Bode's Galaxy;;;"));
        return Catalogue;
    }

    /// <summary>
    /// The app may still read the catalogue in the background when a test ends (the picture prefetch after a new survey), and Windows
    /// deletes no open file. So the clean-up tries again for a while; a file that stays open still fails the test.
    /// </summary>
    public void Dispose()
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (Directory.Exists(Folder))
        {
            try
            {
                Directory.Delete(Folder, recursive: true);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && waited.Elapsed < TimeSpan.FromSeconds(10))
            {
                Thread.Sleep(50);
            }
        }
    }
}

