using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace McDarg;

/// <summary>
/// Whether a port is fit for McDarg: a user port from 1024 to 49151, since the system gives the
/// ports above to any program for a while. Nothing on this machine may hold it now but the McDarg
/// the installation replaces, which the installer ends before it starts the new one. Which program
/// holds a port, Windows' table of TCP listeners tells.
/// </summary>
internal static class PortCheck
{
    public static bool TryParse(string text, out int port) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 49151;

    public static Verdict Check(string text, string programFolder)
    {
        if (!TryParse(text, out int port))
            return Verdict.Refuse($"{text} is no number from 1024 to 49151, the range of ports for a service such as McDarg.");
        // The server listens on both loopback addresses, so the port has to be free on both.
        string? taken = Taken(IPAddress.Loopback, port) ?? Taken(IPAddress.IPv6Loopback, port);
        if (taken is null)
            return Verdict.Fit;
        string? holder = Holder(port);
        if (holder is null)
            return Verdict.Refuse(taken);
        if (string.Equals(holder, Path.Combine(FolderCheck.Normalize(programFolder), InstallerCommands.ProgramFile), StringComparison.OrdinalIgnoreCase))
            return Verdict.Fit;
        return Verdict.Refuse(string.Equals(Path.GetFileName(holder), InstallerCommands.ProgramFile, StringComparison.OrdinalIgnoreCase)
            ? $"Another McDarg, which this installation does not replace, holds port {port}: {holder}."
            : taken);
    }

    static string? Taken(IPAddress address, int port)
    {
        // A machine without IPv6 lacks the second loopback address, which the server does without as well.
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !Socket.OSSupportsIPv6)
            return null;
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.Bind(new IPEndPoint(address, port));
            return null;
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressAlreadyInUse)
        {
            return $"Another program holds port {port} on this machine.";
        }
        catch (SocketException e) when (e.SocketErrorCode == SocketError.AddressNotAvailable)
        {
            return null;
        }
        catch (SocketException e)
        {
            // Such as a port in a range that Windows keeps from programs.
            return $"Port {port} cannot be used on this machine: {e.Message}";
        }
    }

    /// <summary>
    /// The program file of a process that listens on <paramref name="port"/>, as Windows' table of
    /// TCP listeners names the process, where this user can look into it; null elsewhere, such as
    /// for another user's process and on other systems.
    /// </summary>
    public static string? Holder(int port)
    {
        if (!OperatingSystem.IsWindows())
            return null;
        foreach (int id in Listeners(AddressFamilyInet, port).Concat(Listeners(AddressFamilyInet6, port)))
        {
            try
            {
                using var process = Process.GetProcessById(id);
                if (process.MainModule?.FileName is string path)
                    return path;
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or Win32Exception or NotSupportedException)
            {
                // A process that ended meanwhile or that this user cannot look into.
            }
        }
        return null;
    }

    const int AddressFamilyInet = 2;
    const int AddressFamilyInet6 = 23;
    const int TcpTableOwnerPidListener = 3;
    const uint ErrorInsufficientBuffer = 122;

    /// <summary>
    /// The identifiers of the processes that listen on <paramref name="port"/> for one address
    /// family. A row of MIB_TCPROW_OWNER_PID holds the port at byte 8 and the process at byte 20 of
    /// its 24 bytes, one of MIB_TCP6ROW_OWNER_PID at bytes 20 and 52 of its 56, both after the
    /// table's count of 4 bytes; the port stands in network byte order in the lower 16 bits.
    /// </summary>
    [SupportedOSPlatform("windows")]
    static List<int> Listeners(int family, int port)
    {
        var owners = new List<int>();
        (int rowSize, int portAt, int processAt) = family == AddressFamilyInet ? (24, 8, 20) : (56, 20, 52);
        // The table can grow between the call that measures it and the one that fills it.
        for (int attempt = 0; attempt < 3; attempt++)
        {
            int size = 0;
            GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, TcpTableOwnerPidListener, 0);
            IntPtr table = Marshal.AllocHGlobal(size);
            try
            {
                uint result = GetExtendedTcpTable(table, ref size, false, family, TcpTableOwnerPidListener, 0);
                if (result == ErrorInsufficientBuffer)
                    continue;
                if (result != 0)
                    return owners;
                int count = Marshal.ReadInt32(table);
                for (int row = 0; row < count; row++)
                {
                    IntPtr start = table + 4 + row * rowSize;
                    int localPort = Marshal.ReadInt32(start + portAt);
                    if ((((localPort & 0xFF) << 8) | ((localPort >> 8) & 0xFF)) == port)
                        owners.Add(Marshal.ReadInt32(start + processAt));
                }
                return owners;
            }
            finally
            {
                Marshal.FreeHGlobal(table);
            }
        }
        return owners;
    }

    [DllImport("iphlpapi.dll")]
    static extern uint GetExtendedTcpTable(IntPtr tcpTable, ref int size, [MarshalAs(UnmanagedType.Bool)] bool order,
        int addressFamily, int tableClass, uint reserved);
}
