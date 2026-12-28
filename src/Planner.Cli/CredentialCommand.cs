using Planner.Core;
using Planner.Data;
using Planner.Engine;

namespace Planner.Cli;

/// <summary>
/// asterly credential set | remove | list (#234, docs/credentials.md): the same store the app uses, for a machine set up from a terminal.
/// A secret is read from standard input or a masked prompt, never from an argument, and no command prints one.
/// </summary>
public static class CredentialCommand
{
    public const string Usage =
        "       asterly credential set <kind> <name>      (the secret from standard input, or asked for; kinds: NINA, device, Polaris)\n"
        + "       asterly credential remove <kind> <name>\n"
        + "       asterly credential list [--data <folder>]";

    /// <summary>Exit codes: 0 done, 1 the store refused or is unavailable, 2 bad command line.</summary>
    /// <param name="readSecret">Gives the secret, or null when none was given (the prompt was left empty, no input).</param>
    public static int Run(string[] args, TextWriter output, TextWriter error, ICredentialStore store, Func<string?> readSecret)
    {
        if (args.Length >= 3 && args[0] is "set" or "remove" && !args.Skip(1).Any(a => a.StartsWith("--", StringComparison.Ordinal)))
        {
            var key = CredentialKeys.Of(args[1], string.Join(' ', args.Skip(2)));
            return args[0] == "set" ? Set(key, output, error, store, readSecret) : Remove(key, output, error, store);
        }

        if (args.Length == 1 && args[0] == "list")
            return List(null, output, error, store);
        if (args.Length == 3 && args[0] == "list" && args[1] == "--data")
            return List(args[2], output, error, store);

        error.WriteLine("Usage:\n" + Usage);
        return 2;
    }

    private static int Set(string key, TextWriter output, TextWriter error, ICredentialStore store, Func<string?> readSecret)
    {
        if (readSecret() is not { Length: > 0 } secret)
        {
            error.WriteLine("No secret was given, so nothing was stored.");
            return 2;
        }

        switch (store.SetAsync(key, secret).GetAwaiter().GetResult())
        {
            case SecretWrite.Done:
                output.WriteLine($"Stored {key} in {store.Name}.");
                return 0;
            case SecretWrite.TooLong:
                error.WriteLine($"Not stored: the secret is longer than {CredentialKeys.MaxSecretLength} characters.");
                return 1;
            default:
                error.WriteLine($"Not stored: the credential store ({store.Name}) is unavailable.");
                return 1;
        }
    }

    private static int Remove(string key, TextWriter output, TextWriter error, ICredentialStore store)
    {
        if (!store.RemoveAsync(key).GetAwaiter().GetResult())
        {
            error.WriteLine($"Not removed: the credential store ({store.Name}) is unavailable.");
            return 1;
        }

        output.WriteLine($"{key} is not in {store.Name}.");
        return 0;
    }

    /// <summary>The stored keys; with a data folder also the Site device logins that have no password on this machine.</summary>
    private static int List(string? dataFolder, TextWriter output, TextWriter error, ICredentialStore store)
    {
        var expected = new List<ExpectedLogin>();
        if (dataFolder is not null)
            foreach (var name in DataLists.Names(dataFolder, "sites"))
            {
                try
                {
                    expected.AddRange(ExpectedLogin.OfSite(SiteFile.Load(dataFolder, name)));
                }
                catch (DataFileException ex)
                {
                    error.WriteLine($"Site {name} was not read: {ex.Message}");
                }
            }

        var overview = CredentialOverview.ReadAsync(store, expected).GetAwaiter().GetResult();
        if (!overview.Available)
        {
            error.WriteLine($"The credential store ({store.Name}) is unavailable.");
            return 1;
        }

        output.WriteLine($"{store.Name}:");
        foreach (var key in overview.Logins.Where(l => l.State == SecretState.Stored).Select(l => l.Login.Key).Concat(overview.Orphans).OrderBy(k => k, StringComparer.Ordinal))
            output.WriteLine($"  stored   {key}");
        foreach (var login in overview.Logins.Where(l => l.State == SecretState.Missing))
            output.WriteLine($"  missing  {login.Login.Key}");
        if (overview.Logins.Count + overview.Orphans.Count == 0)
            output.WriteLine("  nothing stored");
        return 0;
    }

    /// <summary>The secret from the terminal: all of redirected standard input (one trailing line end dropped), or a masked prompt.</summary>
    public static string? ReadFromConsole()
    {
        if (Console.IsInputRedirected)
        {
            var text = Console.In.ReadToEnd();
            return text.EndsWith("\r\n", StringComparison.Ordinal) ? text[..^2] : text.EndsWith('\n') ? text[..^1] : text;
        }

        Console.Error.Write("Secret: ");
        var typed = new System.Text.StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);
            if (key.Key == ConsoleKey.Enter)
                break;
            if (key.Key == ConsoleKey.Backspace)
            {
                if (typed.Length > 0)
                    typed.Length--;
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }

        Console.Error.WriteLine();
        return typed.ToString();
    }
}
