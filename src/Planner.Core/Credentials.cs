namespace Planner.Core;

/// <summary>What a read of one secret found. "Unavailable" is the store failing (none on this system, locked, timed out), not a missing entry.</summary>
public enum SecretState
{
    Stored,
    Missing,
    Unavailable,
}

/// <summary>The answer to a read: the state, and the secret only when it is stored.</summary>
public readonly record struct SecretRead(SecretState State, string? Value)
{
    public static SecretRead Missing => new(SecretState.Missing, null);

    public static SecretRead Unavailable => new(SecretState.Unavailable, null);

    public static SecretRead Of(string value) => new(SecretState.Stored, value);
}

/// <summary>The answer to a write. "TooLong" is the same limit on every system (<see cref="CredentialKeys.MaxSecretLength"/>).</summary>
public enum SecretWrite
{
    Done,
    Unavailable,
    TooLong,
}

/// <summary>The keys Asterly has in the store, or <see cref="Available"/> false when the store could not be asked. Never any secret.</summary>
public sealed record SecretKeys(bool Available, IReadOnlyList<string> Keys)
{
    public static SecretKeys Unavailable { get; } = new(false, Array.Empty<string>());
}

/// <summary>
/// Where secrets are kept (NINA passwords, device passwords, later tokens): the system's own store on each machine, never the data
/// folder or a settings file (docs/adr/0009, docs/credentials.md). An entry holds the secret only; the user name lives in the
/// configuration. <see cref="CredentialStores.ForThisSystem"/> picks the store; tests use <see cref="MemoryCredentialStore"/>.
/// </summary>
public interface ICredentialStore
{
    /// <summary>The store in words, for Settings and diagnostics: "Windows Credential Manager".</summary>
    string Name { get; }

    Task<SecretRead> GetAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Stores the secret, replacing an entry of the same key in place (a rotating token is never absent in between).</summary>
    Task<SecretWrite> SetAsync(string key, string secret, CancellationToken cancellationToken = default);

    /// <summary>True when the entry is gone afterwards (also when there was none); false when the store could not be asked.</summary>
    Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default);

    /// <summary>Every key that starts with <see cref="CredentialKeys.Prefix"/>.</summary>
    Task<SecretKeys> ListAsync(CancellationToken cancellationToken = default);
}

/// <summary>The one naming scheme of entries: <c>Asterly &lt;kind&gt; &lt;name&gt;</c>.</summary>
public static class CredentialKeys
{
    public const string Prefix = "Asterly ";

    /// <summary>
    /// 1280 characters: Windows Credential Manager takes 2560 bytes and stores UTF-16. The same limit holds on every system, so a secret
    /// that fits on one machine fits on all.
    /// </summary>
    public const int MaxSecretLength = 1280;

    public static string Of(string kind, string name) => $"{Prefix}{kind} {name}";

    /// <summary>The checks every store makes before it writes: a Asterly key and a secret that is not empty.</summary>
    internal static SecretWrite? Refusal(string key, string secret)
    {
        if (!key.StartsWith(Prefix, StringComparison.Ordinal) || key.Length == Prefix.Length)
            throw new ArgumentException($"A credential key starts with \"{Prefix}\".", nameof(key));
        if (secret.Length == 0)
            throw new ArgumentException("An empty secret is removed, not stored.", nameof(secret));
        return secret.Length > MaxSecretLength ? SecretWrite.TooLong : null;
    }
}

/// <summary>
/// The store of the system Asterly runs on: Windows Credential Manager, the login Keychain on macOS, the Secret Service on Linux. A system
/// without one gets a store that is never available, so a secret is typed again and never written in the clear. A phone or tablet head
/// adds its own store (Android Keystore, iOS Keychain) behind the same interface.
/// </summary>
public static class CredentialStores
{
    public static ICredentialStore ForThisSystem() =>
        // Windows is the one system where Jasno kept secrets before the rename (docs/adr/0014), so only there an old key is looked for.
        OperatingSystem.IsWindows() ? new LegacyKeyCredentialStore(new WindowsCredentialStore())
        : OperatingSystem.IsMacOS() ? new KeychainCredentialStore()
        : OperatingSystem.IsLinux() ? new SecretServiceCredentialStore()
        : new UnavailableCredentialStore("none on this system");
}

/// <summary>Keeps nothing and says so: every read and write answers "unavailable".</summary>
public sealed class UnavailableCredentialStore(string name) : ICredentialStore
{
    public string Name { get; } = name;

    public Task<SecretRead> GetAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult(SecretRead.Unavailable);

    public Task<SecretWrite> SetAsync(string key, string secret, CancellationToken cancellationToken = default) =>
        Task.FromResult(CredentialKeys.Refusal(key, secret) ?? SecretWrite.Unavailable);

    public Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult(false);

    public Task<SecretKeys> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(SecretKeys.Unavailable);
}

/// <summary>A store in memory, for tests: it follows the same rules as the real ones and is gone with the process.</summary>
public sealed class MemoryCredentialStore : ICredentialStore
{
    public string Name => "memory";

    /// <summary>What is stored, for a test to prepare and to read.</summary>
    public Dictionary<string, string> Secrets { get; } = new(StringComparer.Ordinal);

    public Task<SecretRead> GetAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(Secrets.TryGetValue(key, out var value) ? SecretRead.Of(value) : SecretRead.Missing);

    public Task<SecretWrite> SetAsync(string key, string secret, CancellationToken cancellationToken = default)
    {
        if (CredentialKeys.Refusal(key, secret) is { } refusal)
            return Task.FromResult(refusal);

        Secrets[key] = secret;
        return Task.FromResult(SecretWrite.Done);
    }

    public Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        Secrets.Remove(key);
        return Task.FromResult(true);
    }

    public Task<SecretKeys> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(new SecretKeys(true, Secrets.Keys.Where(k => k.StartsWith(CredentialKeys.Prefix, StringComparison.Ordinal)).OrderBy(k => k, StringComparer.Ordinal).ToList()));
}
