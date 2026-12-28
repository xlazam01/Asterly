using System.Runtime.InteropServices;
using System.Text;

namespace Planner.Core;

/// <summary>
/// Generic passwords in the login Keychain of macOS (Security framework, SecItem calls): service "Asterly", the key as the account, the
/// secret as UTF-8. The items are not marked synchronizable, so they stay on this Mac and out of iCloud Keychain. A call can wait on the
/// system's own prompt (unlock, or "allow access" for an unsigned build), so each runs off the caller's thread. Never available on other
/// systems.
/// </summary>
public sealed class KeychainCredentialStore : ICredentialStore
{
    private const string Service = "Asterly";
    private const string SecurityLibrary = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundationLibrary = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint Utf8 = 0x08000100;
    private const int Success = 0, ItemNotFound = -25300, DuplicateItem = -25299;

    [DllImport(SecurityLibrary)]
    private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DllImport(SecurityLibrary)]
    private static extern int SecItemAdd(IntPtr attributes, IntPtr result);

    [DllImport(SecurityLibrary)]
    private static extern int SecItemUpdate(IntPtr query, IntPtr attributesToUpdate);

    [DllImport(SecurityLibrary)]
    private static extern int SecItemDelete(IntPtr query);

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFDictionaryCreateMutable(IntPtr allocator, nint capacity, IntPtr keyCallBacks, IntPtr valueCallBacks);

    [DllImport(CoreFoundationLibrary)]
    private static extern void CFDictionarySetValue(IntPtr dictionary, IntPtr key, IntPtr value);

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFDictionaryGetValue(IntPtr dictionary, IntPtr key);

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFStringCreateWithBytes(IntPtr allocator, byte[] bytes, nint length, uint encoding, byte isExternalRepresentation);

    [DllImport(CoreFoundationLibrary)]
    private static extern nint CFStringGetLength(IntPtr text);

    [DllImport(CoreFoundationLibrary)]
    private static extern nint CFStringGetMaximumSizeForEncoding(nint length, uint encoding);

    [DllImport(CoreFoundationLibrary)]
    private static extern byte CFStringGetCString(IntPtr text, byte[] buffer, nint bufferSize, uint encoding);

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);

    [DllImport(CoreFoundationLibrary)]
    private static extern nint CFDataGetLength(IntPtr data);

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFDataGetBytePtr(IntPtr data);

    [DllImport(CoreFoundationLibrary)]
    private static extern nint CFArrayGetCount(IntPtr array);

    [DllImport(CoreFoundationLibrary)]
    private static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, nint index);

    [DllImport(CoreFoundationLibrary)]
    private static extern void CFRelease(IntPtr value);

    public string Name => "macOS Keychain";

    public Task<SecretRead> GetAsync(string key, CancellationToken cancellationToken = default) =>
        OperatingSystem.IsMacOS() ? Task.Run(() => Get(key), cancellationToken) : Task.FromResult(SecretRead.Unavailable);

    public Task<SecretWrite> SetAsync(string key, string secret, CancellationToken cancellationToken = default) =>
        CredentialKeys.Refusal(key, secret) is { } refusal ? Task.FromResult(refusal)
        : OperatingSystem.IsMacOS() ? Task.Run(() => Set(key, secret), cancellationToken)
        : Task.FromResult(SecretWrite.Unavailable);

    public Task<bool> RemoveAsync(string key, CancellationToken cancellationToken = default) =>
        OperatingSystem.IsMacOS() ? Task.Run(() => Remove(key), cancellationToken) : Task.FromResult(false);

    public Task<SecretKeys> ListAsync(CancellationToken cancellationToken = default) =>
        OperatingSystem.IsMacOS() ? Task.Run(List, cancellationToken) : Task.FromResult(SecretKeys.Unavailable);

    private static SecretRead Get(string key)
    {
        using var cf = new Scope();
        var query = cf.Query(key);
        CFDictionarySetValue(query, cf.Constant("kSecReturnData"), cf.True);
        CFDictionarySetValue(query, cf.Constant("kSecMatchLimit"), cf.Constant("kSecMatchLimitOne"));

        var status = SecItemCopyMatching(query, out var data);
        if (status == ItemNotFound)
            return SecretRead.Missing;
        if (status != Success || data == IntPtr.Zero)
            return SecretRead.Unavailable;

        cf.Own(data);
        var bytes = new byte[CFDataGetLength(data)];
        if (bytes.Length == 0)
            return SecretRead.Missing;
        Marshal.Copy(CFDataGetBytePtr(data), bytes, 0, bytes.Length);
        try
        {
            return SecretRead.Of(Encoding.UTF8.GetString(bytes));
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    private static SecretWrite Set(string key, string secret)
    {
        using var cf = new Scope();
        var bytes = Encoding.UTF8.GetBytes(secret);
        try
        {
            var data = cf.Own(CFDataCreate(IntPtr.Zero, bytes, bytes.Length));

            // Update first, so an entry that exists is replaced in place; add only when there was none.
            var change = cf.Dictionary();
            CFDictionarySetValue(change, cf.Constant("kSecValueData"), data);
            var status = SecItemUpdate(cf.Query(key), change);
            if (status == ItemNotFound)
            {
                var item = cf.Query(key);
                CFDictionarySetValue(item, cf.Constant("kSecAttrLabel"), cf.Text(key));
                CFDictionarySetValue(item, cf.Constant("kSecValueData"), data);
                status = SecItemAdd(item, IntPtr.Zero);
                if (status == DuplicateItem)                          // written by another Asterly between the two calls
                    status = SecItemUpdate(cf.Query(key), change);
            }

            return status == Success ? SecretWrite.Done : SecretWrite.Unavailable;
        }
        finally
        {
            Array.Clear(bytes);
        }
    }

    private static bool Remove(string key)
    {
        using var cf = new Scope();
        return SecItemDelete(cf.Query(key)) is Success or ItemNotFound;
    }

    private static SecretKeys List()
    {
        using var cf = new Scope();
        var query = cf.Query(null);
        CFDictionarySetValue(query, cf.Constant("kSecReturnAttributes"), cf.True);
        CFDictionarySetValue(query, cf.Constant("kSecMatchLimit"), cf.Constant("kSecMatchLimitAll"));

        var status = SecItemCopyMatching(query, out var items);
        if (status == ItemNotFound)
            return new SecretKeys(true, Array.Empty<string>());
        if (status != Success || items == IntPtr.Zero)
            return SecretKeys.Unavailable;

        cf.Own(items);
        var account = cf.Constant("kSecAttrAccount");
        var keys = new List<string>();
        for (nint i = 0; i < CFArrayGetCount(items); i++)
        {
            var name = CFDictionaryGetValue(CFArrayGetValueAtIndex(items, i), account);
            if (name != IntPtr.Zero && Scope.Read(name) is { } key && key.StartsWith(CredentialKeys.Prefix, StringComparison.Ordinal))
                keys.Add(key);
        }

        keys.Sort(StringComparer.Ordinal);
        return new SecretKeys(true, keys);
    }

    /// <summary>The CoreFoundation objects of one call, released together; and the frameworks' constants by name.</summary>
    private sealed class Scope : IDisposable
    {
        private static readonly IntPtr Security = NativeLibrary.Load(SecurityLibrary);
        private static readonly IntPtr CoreFoundation = NativeLibrary.Load(CoreFoundationLibrary);
        private readonly List<IntPtr> _owned = new();

        public IntPtr True { get; } = Marshal.ReadIntPtr(NativeLibrary.GetExport(CoreFoundation, "kCFBooleanTrue"));

        /// <summary>A constant of the Security framework such as kSecClass: the exported symbol holds the CFString.</summary>
        public IntPtr Constant(string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(Security, name));

        public IntPtr Own(IntPtr value)
        {
            if (value != IntPtr.Zero)
                _owned.Add(value);
            return value;
        }

        public IntPtr Text(string text)
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            return Own(CFStringCreateWithBytes(IntPtr.Zero, bytes, bytes.Length, Utf8, 0));
        }

        public IntPtr Dictionary() => Own(CFDictionaryCreateMutable(IntPtr.Zero, 0,
            NativeLibrary.GetExport(CoreFoundation, "kCFTypeDictionaryKeyCallBacks"),
            NativeLibrary.GetExport(CoreFoundation, "kCFTypeDictionaryValueCallBacks")));

        /// <summary>Asterly's generic passwords: all of them, or the one of this key.</summary>
        public IntPtr Query(string? key)
        {
            var query = Dictionary();
            CFDictionarySetValue(query, Constant("kSecClass"), Constant("kSecClassGenericPassword"));
            CFDictionarySetValue(query, Constant("kSecAttrService"), Text(Service));
            if (key is not null)
                CFDictionarySetValue(query, Constant("kSecAttrAccount"), Text(key));
            return query;
        }

        public static string? Read(IntPtr text)
        {
            var size = CFStringGetMaximumSizeForEncoding(CFStringGetLength(text), Utf8) + 1;
            var buffer = new byte[size];
            if (CFStringGetCString(text, buffer, size, Utf8) == 0)
                return null;
            return Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0));
        }

        public void Dispose()
        {
            foreach (var value in _owned)
                CFRelease(value);
        }
    }
}
