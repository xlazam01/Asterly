using Planner.Cli;
using Planner.Data;

namespace Planner.Cli.Tests;

public sealed class HorizonCommandTests : IDisposable
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-10-21T14:00:00Z");
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-cli-horizon-" + Guid.NewGuid().ToString("N"));
    private readonly string _source;

    public HorizonCommandTests()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "sites"));
        File.WriteAllText(Path.Combine(_folder, "sites", "home.json"), """
            { "schemaVersion": 1, "name": "home", "latitude": 50.0, "longitude": 14.4, "elevationM": 250, "timeZone": "Europe/Prague" }
            """);
        _source = Path.Combine(_folder, "skyline.hrz");
        File.WriteAllText(_source, "Azimuth,Altitude\n0,10.4\n90,38.3\n180,25.7\n270,23.8\n360,10.4\n");
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private (int Code, string Out, string Err) Run(params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = CliApp.Run(args, output, error, Now);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void Import_stores_the_horizon_and_says_what_it_did()
    {
        var result = Run("horizon", "import", "--site", "home", "--from", _source, "--effective", "2025-09-21", "--data", _folder);

        Assert.Equal(0, result.Code);
        Assert.Contains("Imported a NINA horizon (5 points as given) for site 'home', effective from 2025-09-21", result.Out);
        Assert.Contains(Path.Combine(_folder, "horizons", "home.json"), result.Out);
        Assert.Equal(25.7, SiteFile.Load(_folder, "home").HorizonFor(new DateOnly(2026, 1, 1))!.AltitudeAt(180));
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void Without_an_effective_date_a_plain_file_applies_from_today()
    {
        var result = Run("horizon", "import", "--site", "home", "--from", _source, "--data", _folder);

        Assert.Equal(0, result.Code);
        Assert.Contains("effective from 2026-10-21", result.Out);
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void A_theodolite_log_applies_from_the_day_it_was_measured()
    {
        var log = Path.Combine(_folder, "Theodolite_Log.csv");
        var header = "DATE_TIME,LAT_DEG,LON_DEG,POS_STRING,ALT,ALT_UNITS,DATUM,HDG_DEG,HDG_MILS,HDG_TYPE,VERT,HORIZ,VH_UNITS,NOTE";
        File.WriteAllLines(log, new[] { header }.Concat(Enumerable.Range(0, 12).Select(i =>
            $"2025.09.21_18.36.{i:00},50.1,14.4,\"+050.1d / +014.4d\",250,METERS,WGE,{i * 30},0,TRUE,{5 + i},1.2,DEG")));

        var result = Run("horizon", "import", "--site", "home", "--from", log, "--data", _folder);

        Assert.Equal(0, result.Code);
        Assert.Contains("Imported a Theodolite log", result.Out);
        Assert.Contains("effective from 2025-09-21", result.Out);
    }

    [Fact]
    [Trait("Requirement", "DATA-008")]
    public void An_existing_date_is_refused_until_replace_is_given_and_warnings_are_printed()
    {
        File.WriteAllText(_source, "Azimuth,Altitude\n0,-3\n90,10\n");
        Assert.Equal(0, Run("horizon", "import", "--site", "home", "--from", _source, "--effective", "2025-09-21", "--data", _folder).Code);

        var again = Run("horizon", "import", "--site", "home", "--from", _source, "--effective", "2025-09-21", "--data", _folder);
        Assert.Equal(1, again.Code);
        Assert.Contains("already has a horizon from 2025-09-21; use --replace", again.Err);

        var replaced = Run("horizon", "import", "--site", "home", "--from", _source, "--effective", "2025-09-21", "--replace", "--data", _folder);
        Assert.Equal(0, replaced.Code);
        Assert.Contains("Warning: 1 altitude below the horizon was raised to 0", replaced.Out);
    }

    [Theory]
    [Trait("Requirement", "DATA-008")]
    [InlineData(new[] { "horizon", "import", "--from", "x.hrz" }, "--site and --from are required")]
    [InlineData(new[] { "horizon", "import", "--site", "home" }, "--site and --from are required")]
    [InlineData(new[] { "horizon", "import", "--site", "home", "--from", "missing.hrz", "--data", "." }, "was not found")]
    [InlineData(new[] { "horizon", "import", "--site", "home", "--from", "skyline.hrz", "--effective", "21.9.2025" }, "yyyy-MM-dd")]
    [InlineData(new[] { "horizon", "frobnicate" }, "Usage")]
    public void Bad_commands_say_what_is_wrong(string[] args, string message)
    {
        // "skyline.hrz" and "." resolve inside the test folder.
        var resolved = args.Select(a => a == "skyline.hrz" ? _source : a == "." ? _folder : a).ToList();
        if (!resolved.Contains("--data"))
        {
            resolved.Add("--data");
            resolved.Add(_folder);
        }

        var result = Run(resolved.ToArray());

        Assert.NotEqual(0, result.Code);
        Assert.Contains(message, result.Err);
    }
}
