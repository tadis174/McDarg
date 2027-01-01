using System.Text;

namespace McDarg;

/// <summary>
/// The server's log, mcdarg.log in the setup folder. It records each start and end, the
/// reason a start failed, a crash, and what the framework reports as a warning or worse. A log
/// that has grown above 1 MB becomes mcdarg.old.log before its next line, replacing the one
/// before, so that the two take about 2 MB at most. Each line opens the file anew, so that a
/// second process, such as a server started twice, appends to it rather than finding it locked.
/// </summary>
internal sealed class ServerLog : ILoggerProvider
{
    public const string FileName = "mcdarg.log";
    public const string OldFileName = "mcdarg.old.log";
    const long RotateAbove = 1_000_000;

    readonly string path;
    readonly string oldPath;
    readonly Lock gate = new();

    ServerLog(string folder)
    {
        path = Path.Combine(folder, FileName);
        oldPath = Path.Combine(folder, OldFileName);
    }

    public static ServerLog Open(string folder)
    {
        Directory.CreateDirectory(folder);
        return new ServerLog(folder);
    }

    /// <summary>
    /// Appends a line. A line that cannot be written, such as while the drive is full or another
    /// program holds the log without sharing writing, is lost: the log must not stop the server,
    /// and it has no other place to report to.
    /// </summary>
    public void Write(string message)
    {
        byte[] line = Encoding.UTF8.GetBytes($"{DateTime.UtcNow:yyyy-MM-ddTHH:mm:ss.fffZ} {message}\n");
        lock (gate)
        {
            try
            {
                if (new FileInfo(path) is { Exists: true, Length: > RotateAbove })
                {
                    // A second process may have moved it a moment before, and a log that cannot
                    // be moved still takes the line.
                    try { File.Move(path, oldPath, overwrite: true); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
                }
                using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                file.Write(line);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public ILogger CreateLogger(string categoryName) => new Logger(this, categoryName);

    public void Dispose() { }

    sealed class Logger(ServerLog log, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                log.Write($"{logLevel} {category}: {formatter(state, exception)}{(exception is null ? "" : $" {exception}")}");
        }
    }
}
