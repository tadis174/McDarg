using System.Runtime.InteropServices;

namespace McDarg;

/// <summary>
/// Opens the data folder's lock file so that no other program holds it at the same time. On
/// Windows, .NET's FileShare.None opens the file with share mode 0, which keeps every other open
/// out. On Linux and macOS, .NET takes an advisory flock after opening the file and raises an
/// error only for EWOULDBLOCK: after any other error of flock, such as ENOTSUP, EACCES or ENOLCK,
/// and where its switch System.IO.DisableFileLocking or the variable
/// DOTNET_SYSTEM_IO_DISABLEFILELOCKING turns locking off, it keeps the file open without a lock
/// and raises nothing, so that a second server would use the same folder unnoticed. Here flock is
/// therefore called once more on the same file: where .NET's lock holds, the call succeeds, since
/// a flock lock belongs to the open file, and otherwise it takes the lock or names its error.
/// </summary>
internal static class FolderLock
{
    const int LockExclusive = 2, LockNonBlocking = 4;

    /// <summary>
    /// The open lock file at <paramref name="path"/>. Raises an <see cref="IOException"/> for which
    /// <see cref="HeldElsewhere"/> holds where another program holds the file, and another
    /// <see cref="IOException"/> where it cannot be opened or, on Linux and macOS, not locked.
    /// </summary>
    public static FileStream Open(string path, FileMode mode)
    {
        var file = new FileStream(path, mode, FileAccess.ReadWrite, FileShare.None);
        if (OperatingSystem.IsWindows())
            return file;
        int result, error;
        try
        {
            result = flock((int)file.SafeFileHandle.DangerousGetHandle(), LockExclusive | LockNonBlocking);
            error = Marshal.GetLastPInvokeError();
        }
        catch
        {
            // Where the call itself fails, as where the C library is not found, the file is not
            // left open: its lock would make a later attempt find the folder held by this server.
            file.Dispose();
            throw;
        }
        if (result == 0)
            return file;
        file.Dispose();
        string reason = Marshal.GetPInvokeErrorMessage(error);
        throw error == WouldBlock
            ? new IOException($"The file {path} is locked by another program: {reason}", error)
            : new IOException($"The file {path} could not be locked, since the system refused the lock: {reason}", error);
    }

    // Windows reports a file that another process holds as a sharing or lock violation, errors 32
    // and 33. Linux and macOS report a lock that another process holds as EWOULDBLOCK, which .NET
    // and Open pass on as the exception's HResult.
    /// <summary>Whether <paramref name="e"/> says that another program holds the lock file.</summary>
    public static bool HeldElsewhere(IOException e) => OperatingSystem.IsWindows()
        ? (e.HResult & 0xFFFF) is 32 or 33
        : e.HResult == WouldBlock;

    // EWOULDBLOCK, whose value differs between the two systems.
    static int WouldBlock => OperatingSystem.IsLinux() ? 11 : 35;

    // .NET maps the name libc to the system's C library, libc.so.6 on Linux with glibc and
    // /usr/lib/libc.dylib on macOS.
    [DllImport("libc", SetLastError = true)]
    static extern int flock(int fd, int operation);
}
