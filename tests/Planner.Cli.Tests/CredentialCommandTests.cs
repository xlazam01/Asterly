using Planner.Core;
using Planner.Core.Tests;
using Planner.Data;
using Planner.Engine;

namespace Planner.Cli.Tests;

/// <summary>asterly credential (#234) against a store in memory: the real store is covered by the contract tests in Planner.Core.Tests.</summary>
public sealed class CredentialCommandTests
{
    private readonly MemoryCredentialStore _store = new();

    private (int Code, string Output, string Error) Run(string? secret, params string[] args) => RunOn(_store, secret, args);

    private static (int Code, string Output, string Error) RunOn(ICredentialStore store, string? secret, params string[] args)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = CredentialCommand.Run(args, output, error, store, () => secret);
        return (code, output.ToString(), error.ToString());
    }

    [Fact]
    [Trait("Requirement", "CRED-007")]
    public void Set_stores_the_secret_under_the_scheme_key_and_never_prints_it()
    {
        var (code, output, error) = Run("s3cret", "set", "NINA", "AstroPC");

        Assert.Equal(0, code);
        Assert.Equal("s3cret", _store.Secrets["Asterly NINA AstroPC"]);
        Assert.Contains("Stored Asterly NINA AstroPC in memory.", output);
        Assert.DoesNotContain("s3cret", output + error);
    }

    [Fact]
    [Trait("Requirement", "CRED-007")]
    public void A_name_of_several_words_is_one_key_and_the_secret_is_never_an_argument()
    {
        Assert.Equal(0, Run("cam-pass", "set", "device", "home", "Camera").Code);
        Assert.Equal("cam-pass", _store.Secrets[DeviceLogin.Key("home", SiteDeviceRole.Camera)]);

        var asOption = Run("x", "set", "NINA", "AstroPC", "--password", "s3cret");

        Assert.Equal(2, asOption.Code);
        Assert.Contains("asterly credential set <kind> <name>", asOption.Error);
        Assert.False(_store.Secrets.ContainsKey("Asterly NINA AstroPC"));
    }

    [Theory]
    [Trait("Requirement", "CRED-007")]
    [InlineData(null)]
    [InlineData("")]
    public void Set_without_a_secret_stores_nothing(string? secret)
    {
        var (code, _, error) = Run(secret, "set", "NINA", "AstroPC");

        Assert.Equal(2, code);
        Assert.Contains("No secret was given", error);
        Assert.Empty(_store.Secrets);
    }

    [Fact]
    [Trait("Requirement", "CRED-007")]
    public void Remove_takes_the_entry_away_and_is_fine_when_there_is_none()
    {
        _store.Secrets["Asterly NINA AstroPC"] = "s3cret";

        Assert.Equal(0, Run(null, "remove", "NINA", "AstroPC").Code);
        Assert.Equal(0, Run(null, "remove", "NINA", "AstroPC").Code);

        Assert.Empty(_store.Secrets);
    }

    [Fact]
    [Trait("Requirement", "CRED-007")]
    public void List_prints_keys_and_states_only_and_with_a_data_folder_the_device_logins_that_are_missing()
    {
        using var data = new TestData();
        var home = SiteFile.Load(data.Folder, "home");
        SiteFile.Write(data.Folder, home with
        {
            Devices = new[] { new SiteDevice(SiteDeviceRole.Power, "Pier power", "Shelly", "192.0.2.131", null, Source.Manual, User: "admin") },
        }, create: false);
        _store.Secrets["Asterly NINA AstroPC"] = "s3cret";

        var plain = Run(null, "list");
        var withData = Run(null, "list", "--data", data.Folder);

        Assert.Equal(0, plain.Code);
        Assert.Equal(new[] { "memory:", "  stored   Asterly NINA AstroPC" }, plain.Output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
        Assert.Contains("  stored   Asterly NINA AstroPC", withData.Output);
        Assert.Contains("  missing  Asterly device home Power", withData.Output);
        Assert.DoesNotContain("s3cret", plain.Output + withData.Output);
    }

    [Fact]
    [Trait("Requirement", "CRED-007")]
    public void An_unavailable_store_is_said_with_exit_code_1()
    {
        var none = new UnavailableCredentialStore("none on this system");

        var set = RunOn(none, "s3cret", "set", "NINA", "AstroPC");
        var list = RunOn(none, null, "list");

        Assert.Equal(1, set.Code);
        Assert.Contains("Not stored: the credential store (none on this system) is unavailable.", set.Error);
        Assert.Equal(1, list.Code);
        Assert.Equal(1, RunOn(none, null, "remove", "NINA", "AstroPC").Code);
    }

    [Fact]
    [Trait("Requirement", "CRED-007")]
    public void The_command_is_reached_through_asterly_and_a_bad_form_shows_the_usage()
    {
        var output = new StringWriter();
        var error = new StringWriter();

        var code = CliApp.Run(new[] { "credential", "show", "NINA", "AstroPC" }, output, error, DateTimeOffset.UnixEpoch);

        Assert.Equal(2, code);                                         // there is no command that prints a secret
        Assert.Contains("asterly credential list", error.ToString());
    }
}
