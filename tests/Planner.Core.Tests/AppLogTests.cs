namespace Planner.Core.Tests;

/// <summary>#482: the log file stays small, never fails the app, and holds nothing a user would not attach to a public bug report.</summary>
public sealed class AppLogTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "asterly-log-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private static Exception Thrown(string message)
    {
        try
        {
            throw new InvalidOperationException(message);
        }
        catch (Exception ex)
        {
            return ex;
        }
    }

    [Fact]
    public void An_error_is_written_with_its_time_place_type_and_stack()
    {
        var log = new RollingLog(_folder, () => new DateTimeOffset(2026, 12, 28, 21, 5, 6, TimeSpan.FromHours(1)));

        log.Error("sync", Thrown("it broke"));

        var text = File.ReadAllText(log.File);
        Assert.StartsWith("2026-12-28 21:05:06.000 +01:00 ERROR sync: System.InvalidOperationException: it broke", text);
        Assert.Contains(nameof(Thrown), text);
    }

    [Fact]
    public void The_same_error_again_takes_one_line()
    {
        var log = new RollingLog(_folder);
        var error = Thrown("it broke");

        log.Error("tick", error);
        log.Error("tick", error);
        log.Error("tick", Thrown("something else"));

        var text = File.ReadAllText(log.File);
        Assert.Equal(2, text.Split("it broke").Length);
        Assert.Contains("ERROR tick: the same InvalidOperationException again", text);
        Assert.Contains("something else", text);
    }

    [Fact]
    public void The_log_rolls_and_keeps_only_the_last_files()
    {
        var log = new RollingLog(_folder, maxBytes: 200, keep: 3);

        for (var i = 0; i < 100; i++)
            log.Info($"line {i} {new string('x', 60)}");

        var files = Directory.GetFiles(_folder).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(new[] { "asterly.1.log", "asterly.2.log", "asterly.log" }, files);
        Assert.Contains("line 99 ", File.ReadAllText(log.File));
        Assert.All(Directory.GetFiles(_folder), f => Assert.InRange(new FileInfo(f).Length, 1, 400));
    }

    [Fact]
    public void A_log_that_cannot_be_written_is_skipped()
    {
        // A file stands where the folder should be.
        File.WriteAllText(_folder, "");
        try
        {
            new RollingLog(_folder).Error("x", Thrown("y"));
        }
        finally
        {
            File.Delete(_folder);
        }
    }

    [Theory]
    [InlineData("GET https://api.met.no/weatherapi/locationforecast/2.0/complete?lat=50.0755&lon=14.4378 failed", "GET https://api.met.no/… failed")]
    [InlineData("rtsp://user:pw@203.0.113.20:554/live refused", "(address) refused")]
    [InlineData("cannot fetch https://github.com/octo/AsterlyData.git", "cannot fetch https://github.com/…")]
    [InlineData("connect to 203.0.113.20:80", "connect to (address):80")]
    [InlineData("the file met-50.0755-14.4378.json is in use", "the file met-(number)-(number).json is in use")]
    [InlineData("the file open-meteo-50.08-14.44.json is in use", "the file open-meteo-(number)-(number).json is in use")]
    [InlineData("""{"latitudeDeg": 50.0755, "longitudeDeg": -14.4378}""", """{"latitudeDeg": (number), "longitudeDeg": (number)}""")]
    [InlineData("""{"refresh_token":"abc-123","x":1}""", """{"refresh_token":(secret),"x":1}""")]
    [InlineData("Authorization: Bearer ghu_abcDEF123", "Authorization: (secret)")]
    [InlineData("token ghr_abcDEF123 refused", "token (secret) refused")]
    [InlineData("mail to joe@noreply.example.com", "mail to (e-mail)")]
    public void Secrets_coordinates_and_addresses_are_taken_out(string text, string expected) => Assert.Equal(expected, LogText.Clean(text));

    [Fact]
    public void A_named_password_is_taken_out_and_the_rest_stays()
    {
        var text = LogText.Clean("password=example1; next");

        Assert.DoesNotContain("example1", text);
        Assert.EndsWith("(secret); next", text);
    }

    [Theory]
    [InlineData(".NET 8.0.34, Microsoft Windows 10.0.26300")]
    [InlineData("at Planner.Core.PlanService.RunAsync(PlanRequest request) in PlanService.cs:line 161")]
    [InlineData("The timeout of 6 s passed after 12.5 s")]
    public void What_helps_to_find_the_error_stays(string text) => Assert.Equal(text, LogText.Clean(text));

    [Fact]
    public void The_Windows_user_name_is_not_in_a_path()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        Assert.Equal($"Access to '~{Path.DirectorySeparatorChar}x.json' is denied", LogText.Clean($"Access to '{Path.Combine(home, "x.json")}' is denied"));
    }
}
