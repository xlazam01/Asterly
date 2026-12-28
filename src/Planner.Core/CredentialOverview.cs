using Planner.Engine;

namespace Planner.Core;

/// <summary>A login the configuration expects a secret for: its key, what it belongs to in words, and the user name.</summary>
public sealed record ExpectedLogin(string Key, string Owner, string User)
{
    /// <summary>The device logins of a Site: every device that names a user.</summary>
    public static IEnumerable<ExpectedLogin> OfSite(Site site) =>
        (site.Devices ?? Array.Empty<SiteDevice>())
        .Where(d => d.User is { Length: > 0 })
        .Select(d => new ExpectedLogin(DeviceLogin.Key(site.Name, d.Role), $"{site.Name}: {d.Name}", d.User!));
}

public sealed record LoginState(ExpectedLogin Login, SecretState State);

/// <summary>
/// What Settings and the CLI show about the store (#234): which store, whether it answers, every expected login as stored, missing or
/// unavailable, and the entries under Asterly's prefix that nothing expects (orphans: a removed or renamed Site, an old entry). Built from
/// the key list alone, so no secret is read.
/// </summary>
public sealed record CredentialOverview(string Store, bool Available, IReadOnlyList<LoginState> Logins, IReadOnlyList<string> Orphans)
{
    public int Stored => Logins.Count(l => l.State == SecretState.Stored);

    public int Missing => Logins.Count(l => l.State == SecretState.Missing);

    public static async Task<CredentialOverview> ReadAsync(ICredentialStore store, IReadOnlyList<ExpectedLogin> expected, CancellationToken cancellationToken = default)
    {
        var keys = await store.ListAsync(cancellationToken);
        if (!keys.Available)
            return new CredentialOverview(store.Name, false, expected.Select(e => new LoginState(e, SecretState.Unavailable)).ToList(), Array.Empty<string>());

        var stored = keys.Keys.ToHashSet(StringComparer.Ordinal);
        var wanted = expected.Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
        return new CredentialOverview(store.Name, true,
            expected.Select(e => new LoginState(e, stored.Contains(e.Key) ? SecretState.Stored : SecretState.Missing)).ToList(),
            keys.Keys.Where(k => !wanted.Contains(k)).ToList());
    }

    /// <summary>For a bug report: the store and counts only. Key names carry Site and instance names, so none is given.</summary>
    public string DiagnosticsLine => Available
        ? $"Credential store: {Store}, available; {Stored} stored, {Missing} missing, {Orphans.Count} not expected"
        : $"Credential store: {Store}, unavailable; {Logins.Count} expected";
}
