using System.Runtime.InteropServices;

namespace Planner.Core;

/// <summary>
/// Generic credentials of the current Windows user (Credential Manager), kept on this machine only (they do not roam). The secret is
/// stored as UTF-16, the way Credential Manager's own tools read it. Never available on other systems.
/// </summary>
public sealed class WindowsCredentialStore : ICredentialStore
{
    private const uint TypeGeneric = 1, PersistLocalMachine = 2;
    private const int ErrorNotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public uint Flags;
        public uint Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public uint CredentialBlobSize;
        public IntPtr CredentialBlob;
        public uint Persist;
        public uint AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredWrite(ref Credential credential, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredRead(string target, uint type, uint flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredDelete(string target, uint type, uint flags);

    [DllImport("advapi32.dll", EntryPoint = "CredEnumerateW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CredEnumerate(string filter, uint flags, out uint count, out IntPtr credentials);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);

    public string Name => "Windows Credential Manager";

    public Task<SecretRead> GetAsync(string key, CancellationToken cancellationToken = default) => Task.FromResult(Get(key));

    public Task<SecretWrite> SetAsync(string key, string secret, CancellationToken cancellationToken = default) =>
        Task.FromResult(CredentialKeys.Refusal(key, secret) ?? Set(key, secret));

    public Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        Task.FromResult(OperatingSystem.IsWindows() && (CredDelete(key, TypeGeneric, 0) || Marshal.GetLastWin32Error() == ErrorNotFound));

    public Task<SecretKeys> ListAsync(CancellationToken cancellationToken = default) => Task.FromResult(List());

    private static SecretRead Get(string key)
    {
        if (!OperatingSystem.IsWindows())
            return SecretRead.Unavailable;
        if (!CredRead(key, TypeGeneric, 0, out var pointer))
            return Marshal.GetLastWin32Error() == ErrorNotFound ? SecretRead.Missing : SecretRead.Unavailable;

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            return credential.CredentialBlobSize == 0
                ? SecretRead.Missing
                : SecretRead.Of(Marshal.PtrToStringUni(credential.CredentialBlob, (int)credential.CredentialBlobSize / 2));
        }
        finally
        {
            CredFree(pointer);
        }
    }

    private static SecretWrite Set(string key, string secret)
    {
        if (!OperatingSystem.IsWindows())
            return SecretWrite.Unavailable;

        var blob = Marshal.StringToCoTaskMemUni(secret);
        try
        {
            // CredWrite replaces an entry of the same target and type in one call.
            var credential = new Credential
            {
                Type = TypeGeneric,
                TargetName = key,
                CredentialBlobSize = (uint)(secret.Length * 2),
                CredentialBlob = blob,
                Persist = PersistLocalMachine,
                UserName = "Asterly",
            };
            return CredWrite(ref credential, 0) ? SecretWrite.Done : SecretWrite.Unavailable;
        }
        finally
        {
            Marshal.ZeroFreeCoTaskMemUnicode(blob);
        }
    }

    private static SecretKeys List()
    {
        if (!OperatingSystem.IsWindows())
            return SecretKeys.Unavailable;
        if (!CredEnumerate(CredentialKeys.Prefix + "*", 0, out var count, out var array))
            return Marshal.GetLastWin32Error() == ErrorNotFound ? new SecretKeys(true, Array.Empty<string>()) : SecretKeys.Unavailable;

        try
        {
            var keys = new List<string>();
            for (var i = 0; i < count; i++)
            {
                var credential = Marshal.PtrToStructure<Credential>(Marshal.ReadIntPtr(array, i * IntPtr.Size));
                if (credential.Type == TypeGeneric && credential.TargetName.StartsWith(CredentialKeys.Prefix, StringComparison.Ordinal))
                    keys.Add(credential.TargetName);
            }

            keys.Sort(StringComparer.Ordinal);
            return new SecretKeys(true, keys);
        }
        finally
        {
            CredFree(array);
        }
    }
}
