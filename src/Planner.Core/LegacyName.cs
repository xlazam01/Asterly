namespace Planner.Core;

/// <summary>
/// The app was called Jasno until 2026-12-04 (docs/adr/0014-the-app-is-called-asterly.md). A machine set up under that name keeps
/// working: its local folder is moved to the new name once, its credentials move to the new key on first read, and its NINA template
/// and region packs are still read under their old names.
/// </summary>
public static class LegacyName
{
    public const string Name = "Jasno";

    /// <summary>The credential key prefix before the rename: "Jasno ".</summary>
    public const string CredentialPrefix = Name + " ";

    /// <summary>The template group prefix before the rename ("Jasno: target"), still read beside "Asterly: ".</summary>
    public const string TemplateGroupPrefix = Name + ": ";

    /// <summary>The same key under the old prefix ("Asterly NINA home" gives "Jasno NINA home"), or null for a key of another form.</summary>
    public static string? CredentialKeyOf(string key) =>
        key.StartsWith(CredentialKeys.Prefix, StringComparison.Ordinal) ? CredentialPrefix + key[CredentialKeys.Prefix.Length..] : null;
}

/// <summary>The per-user folder of this machine (settings, stations, caches): %LOCALAPPDATA%\Asterly.</summary>
public static class AppFolders
{
    public const string Name = "Asterly";

    /// <summary>
    /// Names another folder than %LOCALAPPDATA%\Asterly, for a check that must not see or change this PC's own Asterly
    /// (tools/publish.ps1, tools/update-e2e.ps1).
    /// </summary>
    public const string LocalVariable = "ASTERLY_LOCAL_FOLDER";

    private static readonly Lazy<string> Local = new(() =>
        Environment.GetEnvironmentVariable(LocalVariable) is { Length: > 0 } folder
            ? Path.GetFullPath(folder)
            : LocalUnder(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)));

    /// <summary>%LOCALAPPDATA%\Asterly, after the one move of a Jasno folder into its place, or <see cref="LocalVariable"/>.</summary>
    public static string LocalData() => Local.Value;

    /// <summary>
    /// The app's folder under <paramref name="root"/>. When only the folder of the old name exists, it is renamed to the new one (one move
    /// on one drive). When the move fails (a file held open by a Jasno still running), the old folder is used as it is, and the move is
    /// tried again at the next start, so nothing is lost and nothing is copied.
    /// </summary>
    public static string LocalUnder(string root)
    {
        var current = Path.Combine(root, Name);
        var legacy = Path.Combine(root, LegacyName.Name);
        if (Directory.Exists(current) || !Directory.Exists(legacy))
            return current;

        try
        {
            Directory.Move(legacy, current);
            return current;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return legacy;
        }
    }
}

/// <summary>
/// A store that finds a secret kept under the old prefix: a read that misses "Asterly NINA home" looks for "Jasno NINA home", writes it
/// under the new key and removes the old one, so each secret moves once and is never typed again. A removal takes both keys, so a
/// removed secret does not come back from its old entry.
/// </summary>
public sealed class LegacyKeyCredentialStore : ICredentialStore
{
    private readonly ICredentialStore _inner;

    public LegacyKeyCredentialStore(ICredentialStore inner) => _inner = inner;

    public string Name => _inner.Name;

    public async Task<SecretRead> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        var read = await _inner.GetAsync(key, cancellationToken);
        if (read.State != SecretState.Missing || LegacyName.CredentialKeyOf(key) is not { } legacy)
            return read;

        var old = await _inner.GetAsync(legacy, cancellationToken);
        if (old.State != SecretState.Stored)
            return read;

        if (await _inner.SetAsync(key, old.Value!, cancellationToken) == SecretWrite.Done)
            await _inner.RemoveAsync(legacy, cancellationToken);
        return old;
    }

    public Task<SecretWrite> SetAsync(string key, string secret, CancellationToken cancellationToken = default) =>
        _inner.SetAsync(key, secret, cancellationToken);

    public async Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        var removed = await _inner.RemoveAsync(key, cancellationToken);
        if (LegacyName.CredentialKeyOf(key) is { } legacy)
            removed &= await _inner.RemoveAsync(legacy, cancellationToken);
        return removed;
    }

    public Task<SecretKeys> ListAsync(CancellationToken cancellationToken = default) => _inner.ListAsync(cancellationToken);
}
