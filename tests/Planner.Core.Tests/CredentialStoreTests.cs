using System.Diagnostics;

namespace Planner.Core.Tests;

/// <summary>
/// The rules every credential store keeps (docs/credentials.md), run against the store in memory everywhere and against the real store
/// of the system the tests run on. Real stores are written only under <c>Asterly test …</c> keys, removed again afterwards.
/// </summary>
/// <remarks>
/// A real store is shared by every test process of the user, and Windows Credential Manager loses writes when several processes write
/// at the same moment (a write that returned success reads back as missing or as the old value), even under different keys. Each test
/// on a real store therefore holds a lock that all test processes of the machine share, from <see cref="InitializeAsync"/> to the end
/// of <see cref="DisposeAsync"/>.
/// </remarks>
public abstract class CredentialStoreContract : IAsyncLifetime
{
    private static readonly string LockPath = Path.Combine(Path.GetTempPath(), "Asterly test credential store.lock");
    private static readonly TimeSpan LockTimeout = TimeSpan.FromMinutes(2);

    private readonly string _run = "test " + Guid.NewGuid().ToString("N")[..8];
    private FileStream? _lock;

    protected abstract ICredentialStore Store { get; }

    /// <summary>False only for a store that lives in this process; a real store is shared with other test processes.</summary>
    protected virtual bool SharedAcrossProcesses => true;

    private string Key(string name) => CredentialKeys.Of(_run, name);

    public async Task InitializeAsync()
    {
        if (SharedAcrossProcesses)
            _lock = await AcquireMachineLockAsync();
    }

    public async Task DisposeAsync()
    {
        try
        {
            foreach (var key in (await Store.ListAsync()).Keys.Where(k => k.StartsWith(CredentialKeys.Prefix + _run, StringComparison.Ordinal)))
                await Store.RemoveAsync(key);
        }
        finally
        {
            _lock?.Dispose();
        }
    }

    /// <summary>
    /// An exclusive handle on one file in the temp folder: not tied to a thread, so it holds across the awaits of a test, and the system
    /// lets go of it when a test process dies.
    /// </summary>
    private static async Task<FileStream> AcquireMachineLockAsync()
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                return new FileStream(LockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (waited.Elapsed < LockTimeout)
            {
                await Task.Delay(Random.Shared.Next(10, 40));
            }
        }
    }

    protected async Task Reads_back_what_was_stored_and_tells_missing_from_stored()
    {
        Assert.Equal(SecretRead.Missing, await Store.GetAsync(Key("a")));

        Assert.Equal(SecretWrite.Done, await Store.SetAsync(Key("a"), "pa\"ss wörd ž\n2"));

        Assert.Equal(SecretRead.Of("pa\"ss wörd ž\n2"), await Store.GetAsync(Key("a")));
        Assert.Equal(SecretRead.Missing, await Store.GetAsync(Key("b")));
    }

    protected async Task A_second_write_replaces_the_entry_in_place()
    {
        await Store.SetAsync(Key("token"), "first");

        Assert.Equal(SecretWrite.Done, await Store.SetAsync(Key("token"), "second"));

        Assert.Equal(SecretRead.Of("second"), await Store.GetAsync(Key("token")));
        Assert.Single((await Store.ListAsync()).Keys, k => k == Key("token"));
    }

    protected async Task Remove_takes_the_entry_away_and_is_fine_when_there_is_none()
    {
        await Store.SetAsync(Key("a"), "secret");

        Assert.True(await Store.RemoveAsync(Key("a")));
        Assert.True(await Store.RemoveAsync(Key("a")));

        Assert.Equal(SecretRead.Missing, await Store.GetAsync(Key("a")));
    }

    protected async Task List_names_the_keys_and_never_a_secret()
    {
        await Store.SetAsync(Key("one"), "secret-1");
        await Store.SetAsync(Key("two with spaces"), "secret-2");

        var keys = await Store.ListAsync();

        Assert.True(keys.Available);
        Assert.Contains(Key("one"), keys.Keys);
        Assert.Contains(Key("two with spaces"), keys.Keys);
        Assert.All(keys.Keys, k => Assert.StartsWith(CredentialKeys.Prefix, k));
        Assert.DoesNotContain(keys.Keys, k => k.Contains("secret-"));
    }

    protected async Task A_secret_at_the_limit_is_kept_and_a_longer_one_is_refused()
    {
        var longest = new string('x', CredentialKeys.MaxSecretLength);

        Assert.Equal(SecretWrite.Done, await Store.SetAsync(Key("long"), longest));
        Assert.Equal(SecretWrite.TooLong, await Store.SetAsync(Key("long"), longest + "x"));

        Assert.Equal(SecretRead.Of(longest), await Store.GetAsync(Key("long")));   // the refused write left the entry alone
    }

    protected async Task A_key_outside_the_scheme_or_an_empty_secret_is_a_mistake_in_the_code()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => Store.SetAsync("Other app", "secret"));
        await Assert.ThrowsAsync<ArgumentException>(() => Store.SetAsync(Key("a"), ""));
    }
}

public sealed class MemoryCredentialStoreTests : CredentialStoreContract
{
    protected override ICredentialStore Store { get; } = new MemoryCredentialStore();

    protected override bool SharedAcrossProcesses => false;

    [Fact, Trait("Requirement", "CRED-001")]
    public Task Reads_back() => Reads_back_what_was_stored_and_tells_missing_from_stored();

    [Fact, Trait("Requirement", "CRED-001")]
    public Task Replaces_in_place() => A_second_write_replaces_the_entry_in_place();

    [Fact, Trait("Requirement", "CRED-001")]
    public Task Removes() => Remove_takes_the_entry_away_and_is_fine_when_there_is_none();

    [Fact, Trait("Requirement", "CRED-001")]
    public Task Lists() => List_names_the_keys_and_never_a_secret();

    [Fact, Trait("Requirement", "CRED-001")]
    public Task Limit() => A_secret_at_the_limit_is_kept_and_a_longer_one_is_refused();

    [Fact, Trait("Requirement", "CRED-001")]
    public Task Mistakes() => A_key_outside_the_scheme_or_an_empty_secret_is_a_mistake_in_the_code();
}

/// <summary>Runs on Windows only, against the Credential Manager of the user running the tests.</summary>
public sealed class WindowsCredentialStoreTests : CredentialStoreContract
{
    private sealed class OnWindowsFactAttribute : FactAttribute
    {
        public OnWindowsFactAttribute() => Skip = OperatingSystem.IsWindows() ? null : "needs Windows Credential Manager";
    }

    protected override ICredentialStore Store { get; } = new WindowsCredentialStore();

    [OnWindowsFact, Trait("Requirement", "CRED-001")]
    public Task Reads_back() => Reads_back_what_was_stored_and_tells_missing_from_stored();

    [OnWindowsFact, Trait("Requirement", "CRED-001")]
    public Task Replaces_in_place() => A_second_write_replaces_the_entry_in_place();

    [OnWindowsFact, Trait("Requirement", "CRED-001")]
    public Task Removes() => Remove_takes_the_entry_away_and_is_fine_when_there_is_none();

    [OnWindowsFact, Trait("Requirement", "CRED-001")]
    public Task Lists() => List_names_the_keys_and_never_a_secret();

    [OnWindowsFact, Trait("Requirement", "CRED-001")]
    public Task Limit() => A_secret_at_the_limit_is_kept_and_a_longer_one_is_refused();

    [OnWindowsFact, Trait("Requirement", "CRED-001")]
    public Task Mistakes() => A_key_outside_the_scheme_or_an_empty_secret_is_a_mistake_in_the_code();
}

/// <summary>Runs on macOS only, against the login Keychain of the user running the tests.</summary>
public sealed class KeychainCredentialStoreTests : CredentialStoreContract
{
    private sealed class OnMacFactAttribute : FactAttribute
    {
        public OnMacFactAttribute() => Skip = OperatingSystem.IsMacOS() ? null : "needs the macOS Keychain";
    }

    protected override ICredentialStore Store { get; } = new KeychainCredentialStore();

    [OnMacFact, Trait("Requirement", "CRED-001")]
    public Task Reads_back() => Reads_back_what_was_stored_and_tells_missing_from_stored();

    [OnMacFact, Trait("Requirement", "CRED-001")]
    public Task Replaces_in_place() => A_second_write_replaces_the_entry_in_place();

    [OnMacFact, Trait("Requirement", "CRED-001")]
    public Task Removes() => Remove_takes_the_entry_away_and_is_fine_when_there_is_none();

    [OnMacFact, Trait("Requirement", "CRED-001")]
    public Task Lists() => List_names_the_keys_and_never_a_secret();

    [OnMacFact, Trait("Requirement", "CRED-001")]
    public Task Limit() => A_secret_at_the_limit_is_kept_and_a_longer_one_is_refused();

    [OnMacFact, Trait("Requirement", "CRED-001")]
    public Task Mistakes() => A_key_outside_the_scheme_or_an_empty_secret_is_a_mistake_in_the_code();
}

/// <summary>Runs on Linux only, and only where secret-tool reaches a Secret Service (a desktop session, or the container of docs/credentials.md).</summary>
public sealed class SecretServiceCredentialStoreTests : CredentialStoreContract
{
    private sealed class OnSecretServiceFactAttribute : FactAttribute
    {
        private static readonly bool Reachable =
            OperatingSystem.IsLinux() && new SecretServiceCredentialStore().ListAsync().GetAwaiter().GetResult().Available;

        public OnSecretServiceFactAttribute() => Skip = Reachable ? null : "needs Linux with secret-tool and a running Secret Service";
    }

    protected override ICredentialStore Store { get; } = new SecretServiceCredentialStore();

    [OnSecretServiceFact, Trait("Requirement", "CRED-001")]
    public Task Reads_back() => Reads_back_what_was_stored_and_tells_missing_from_stored();

    [OnSecretServiceFact, Trait("Requirement", "CRED-001")]
    public Task Replaces_in_place() => A_second_write_replaces_the_entry_in_place();

    [OnSecretServiceFact, Trait("Requirement", "CRED-001")]
    public Task Removes() => Remove_takes_the_entry_away_and_is_fine_when_there_is_none();

    [OnSecretServiceFact, Trait("Requirement", "CRED-001")]
    public Task Lists() => List_names_the_keys_and_never_a_secret();

    [OnSecretServiceFact, Trait("Requirement", "CRED-001")]
    public Task Limit() => A_secret_at_the_limit_is_kept_and_a_longer_one_is_refused();

    [OnSecretServiceFact, Trait("Requirement", "CRED-001")]
    public Task Mistakes() => A_key_outside_the_scheme_or_an_empty_secret_is_a_mistake_in_the_code();
}

public sealed class UnavailableCredentialStoreTests
{
    [Fact, Trait("Requirement", "CRED-002")]
    public async Task A_system_without_a_store_keeps_nothing_and_says_unavailable()
    {
        var store = new UnavailableCredentialStore("none on this system");
        var key = CredentialKeys.Of("NINA", "AstroPC");

        Assert.Equal(SecretWrite.Unavailable, await store.SetAsync(key, "secret"));
        Assert.Equal(SecretRead.Unavailable, await store.GetAsync(key));
        Assert.False(await store.RemoveAsync(key));
        Assert.False((await store.ListAsync()).Available);
    }

    [Fact, Trait("Requirement", "CRED-002")]
    public void The_store_of_this_system_is_a_real_one_on_Windows()
    {
        var store = CredentialStores.ForThisSystem();

        if (OperatingSystem.IsWindows())
            Assert.IsType<LegacyKeyCredentialStore>(store);   // the Windows store, reading old Jasno keys too (docs/adr/0014)
        Assert.NotEqual("", store.Name);
    }
}
