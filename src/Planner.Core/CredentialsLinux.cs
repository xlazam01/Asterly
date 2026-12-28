using System.ComponentModel;
using System.Diagnostics;

namespace Planner.Core;

/// <summary>
/// The Secret Service of a Linux desktop (GNOME Keyring, KWallet) through libsecret's <c>secret-tool</c>, in the default collection:
/// attributes <c>service Asterly</c> and <c>account &lt;key&gt;</c>. The secret goes over standard input, never on the command line.
/// Without <c>secret-tool</c>, without a running Secret Service, or when a call takes longer than <see cref="Timeout"/> (a keyring
/// waiting to be unlocked), the store is unavailable; Asterly installs nothing.
/// </summary>
public sealed class SecretServiceCredentialStore : ICredentialStore
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private const string Tool = "secret-tool";

    public string Name => "Secret Service (secret-tool)";

    public async Task<SecretRead> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var run = await RunAsync(new[] { "lookup", "service", "Asterly", "account", key }, null, cancellationToken);
        return run switch
        {
            { Exit: 0, Output.Length: > 0 } => SecretRead.Of(run.Output),
            { Exit: 0 } or { Exit: 1, Error.Length: 0 } => SecretRead.Missing,   // secret-tool says "not found" as exit 1 with no message
            _ => SecretRead.Unavailable,
        };
    }

    public async Task<SecretWrite> SetAsync(string key, string secret, CancellationToken cancellationToken = default)
    {
        if (CredentialKeys.Refusal(key, secret) is { } refusal)
            return refusal;

        // Storing with the same attributes replaces the item in place.
        var run = await RunAsync(new[] { "store", "--label", key, "service", "Asterly", "account", key }, secret, cancellationToken);
        return run.Exit == 0 ? SecretWrite.Done : SecretWrite.Unavailable;
    }

    public async Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        var run = await RunAsync(new[] { "clear", "service", "Asterly", "account", key }, null, cancellationToken);
        return run.Exit == 0 || (run.Exit == 1 && run.Error.Length == 0);
    }

    public async Task<SecretKeys> ListAsync(CancellationToken cancellationToken = default)
    {
        // search prints each item's attributes (and its secret, which is dropped here unread).
        var run = await RunAsync(new[] { "search", "--all", "service", "Asterly" }, null, cancellationToken);
        if (run.Exit != 0 && !(run.Exit == 1 && run.Error.Length == 0))
            return SecretKeys.Unavailable;

        const string account = "attribute.account = ";
        var keys = (run.Output + "\n" + run.Error).Split('\n')
            .Where(line => line.StartsWith(account, StringComparison.Ordinal))
            .Select(line => line[account.Length..].TrimEnd('\r'))
            .Where(key => key.StartsWith(CredentialKeys.Prefix, StringComparison.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToList();
        return new SecretKeys(true, keys);
    }

    /// <summary>Exit -1 stands for "could not be run or did not finish in time".</summary>
    private static async Task<(int Exit, string Output, string Error)> RunAsync(string[] arguments, string? input, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsLinux())
            return (-1, "", "");

        var info = new ProcessStartInfo(Tool)
        {
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
        };
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException)
        {
            return (-1, "", "");                                       // no secret-tool on this system
        }

        if (process is null)
            return (-1, "", "");

        using (process)
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(Timeout);
            try
            {
                if (input is not null)
                    await process.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
                process.StandardInput.Close();
                var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
                var error = process.StandardError.ReadToEndAsync(timeout.Token);
                await process.WaitForExitAsync(timeout.Token);
                return (process.ExitCode, await output, (await error).Trim());
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception kill) when (kill is InvalidOperationException or Win32Exception)
                {
                }

                cancellationToken.ThrowIfCancellationRequested();
                return (-1, "", "");
            }
        }
    }
}
