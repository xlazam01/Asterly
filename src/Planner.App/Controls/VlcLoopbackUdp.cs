using System.Buffers.Binary;
using System.Net;
using System.Runtime.InteropServices;

namespace Planner.App.Controls;

/// <summary>
/// Keeps LibVLC's UDP ports off the network on Windows (#438). VLC's RTSP library (live555) opens UDP ports on every address for each track
/// before it asks the camera for a transport, also with <c>:rtsp-tcp</c>, and closes them once TCP is agreed. No VLC option turns this off, and
/// Windows Firewall asks about it for each new copy of the app. So the <c>bind</c> that file imports is replaced, in this process only: a UDP
/// port asked for on every address opens on 127.0.0.1. TCP is left alone, so the stream itself is not touched.
/// </summary>
public static class VlcLoopbackUdp
{
    private const int SolSocket = 0xFFFF, SoType = 0x1008, SockDgram = 2, AfInet = 2, AfInet6 = 23;
    private const int BindOrdinal = 2;
    private const uint PageReadWrite = 4;

    private delegate int BindCall(nint socket, nint address, int length);

    // Held for the life of the process: native code keeps the pointer.
    private static readonly BindCall Replacement = Bind;

    /// <summary>
    /// Replaces the import in the RTSP library under VLC's <paramref name="folder"/>, before the first stream opens. False when the file is
    /// missing or built another way; it is then left as it is, and the stream still plays.
    /// </summary>
    public static bool Install(string folder)
    {
        // The plugin stays loaded from here on, so VLC gets this same copy when it opens a stream.
        return OperatingSystem.IsWindows() && Environment.Is64BitProcess
            && NativeLibrary.TryLoad(Path.Combine(folder, "plugins", "access", "liblive555_plugin.dll"), out var module) && Replace(module);
    }

    /// <summary>The socket address to open instead: 127.0.0.1 or ::1 with the same port for "every address", null for any other address.</summary>
    public static byte[]? Loopback(ReadOnlySpan<byte> address)
    {
        if (address.Length < 2)
            return null;
        var (offset, any, loopback) = BinaryPrimitives.ReadUInt16LittleEndian(address) switch
        {
            AfInet => (4, IPAddress.Any, IPAddress.Loopback),
            AfInet6 => (8, IPAddress.IPv6Any, IPAddress.IPv6Loopback),
            _ => (0, IPAddress.None, IPAddress.None),
        };
        var bytes = any.GetAddressBytes();
        if (offset == 0 || address.Length < offset + bytes.Length || !address.Slice(offset, bytes.Length).SequenceEqual(bytes))
            return null;
        var changed = address.ToArray();
        loopback.GetAddressBytes().CopyTo(changed, offset);
        return changed;
    }

    private static int Bind(nint socket, nint address, int length)
    {
        int type = 0, size = sizeof(int);
        if (address == 0 || length <= 0 || getsockopt(socket, SolSocket, SoType, ref type, ref size) != 0 || type != SockDgram)
            return bind(socket, address, length);
        var asked = new byte[length];
        Marshal.Copy(address, asked, 0, length);
        return Loopback(asked) is { } loopback ? bind(socket, loopback, length) : bind(socket, address, length);
    }

    /// <summary>Walks the import table of a loaded 64-bit file and points its <c>ws2_32!bind</c> entry at <see cref="Replacement"/>.</summary>
    private static bool Replace(nint module)
    {
        int At(int offset) => Marshal.ReadInt32(module, offset);
        var header = At(0x3C);
        var imports = At(header + 24 + 112 + 8); // the optional header's second data directory (PE32+)
        if (imports == 0)
            return false;
        for (; At(imports + 12) != 0; imports += 20)
        {
            if (!string.Equals(Marshal.PtrToStringAnsi(module + At(imports + 12)), "ws2_32.dll", StringComparison.OrdinalIgnoreCase))
                continue;
            var names = At(imports) != 0 ? At(imports) : At(imports + 16);
            for (var i = 0; Marshal.ReadInt64(module, names + i * 8) is var name && name != 0; i++)
            {
                var isBind = name < 0 ? (name & 0xFFFF) == BindOrdinal : Marshal.PtrToStringAnsi(module + (int)name + 2) == "bind";
                if (!isBind)
                    continue;
                var entry = module + At(imports + 16) + i * 8;
                if (!VirtualProtect(entry, 8, PageReadWrite, out var before))
                    return false;
                Marshal.WriteIntPtr(entry, Marshal.GetFunctionPointerForDelegate(Replacement));
                VirtualProtect(entry, 8, before, out _);
                return true;
            }
        }

        return false;
    }

    [DllImport("ws2_32.dll")]
    private static extern int bind(nint socket, nint address, int length);

    [DllImport("ws2_32.dll")]
    private static extern int bind(nint socket, byte[] address, int length);

    [DllImport("ws2_32.dll")]
    private static extern int getsockopt(nint socket, int level, int name, ref int value, ref int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualProtect(nint address, nint size, uint protection, out uint before);
}
