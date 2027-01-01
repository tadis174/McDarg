using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace McDarg;

/// <summary>
/// The backup that the user downloads with the symbol in the web view's header, for an occasion
/// such as an update: a ZIP archive of every file McDarg keeps in the data folder, the
/// journal, the reads and the history of the header's figures included, as the folder stood at
/// one moment. Unpacked into an empty folder, the archive is a data folder, which a server serves
/// as it stood, so that a change made before the backup can still be taken back. Regular backups
/// belong to the backup of the machine, which does them for the data of every program.
/// </summary>
internal sealed class Backup : IDisposable
{
    // Reading the files is what takes the time where the system does not hold them in memory, and
    // reading several at once shortens it: 78,000 files took 169 s one after another and 26 s with
    // eight at once, on an NVMe drive under Windows.
    const int ReadAtOnce = 8;

    // A larger file, such as a copy's content, waits for its packing in a temporary file rather than in memory.
    const long MostInMemory = 1 << 20;

    // The previous contents a change keeps lie in a folder of the change's own, below which no
    // link to another place is followed.
    static readonly EnumerationOptions Below = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    readonly Store store;
    readonly List<string> paths;
    readonly string reads, history;

    // The files not packed yet. Whoever asks for a file's content first, the packing or a change
    // about to touch it, reads the file, and the other one waits for that read.
    readonly ConcurrentDictionary<string, Lazy<(Stream Content, DateTime Written)>> waiting = new(StringComparer.Ordinal);

    /// <summary>The time of the backup, whose state of the data folder the archive shows.</summary>
    public DateTime At { get; }

    /// <summary>The archive's name, by the time of the backup in UTC to the minute, such as McDarg-backup-2026-12-03T11-52Z.zip.</summary>
    public string FileName => $"McDarg-backup-{At.ToString("yyyy-MM-dd'T'HH-mm", CultureInfo.InvariantCulture)}Z.zip";

    Backup(Store store)
    {
        this.store = store;
        At = Clock.Now();
        paths = Files(store.Folder).ToList();
        foreach (string path in paths)
            waiting[path] = new(() => ReadFile(Path.Combine(store.Folder, path)));
        // The server writes reads.yaml at most once a minute and history.yaml once an hour, both
        // outside the lock, so memory holds what the files lack, and neither file is read while the
        // server replaces it.
        reads = store.Reads.Text(store);
        history = store.History.Text();
    }

    /// <summary>
    /// Begins a backup: while the store's lock for reading holds every change back, it lists the
    /// files, takes the reads and the history from memory and joins the store's running backups.
    /// From then on every change first hands it the files it touches, through <see cref="Keep"/>,
    /// until it is disposed.
    /// </summary>
    public static Backup Begin(Store store)
    {
        store.Gate.EnterReadLock();
        try
        {
            var backup = new Backup(store);
            store.Backups[backup] = true;
            return backup;
        }
        finally
        {
            store.Gate.ExitReadLock();
        }
    }

    /// <summary>
    /// Reads the file at <paramref name="path"/> in the data folder, where it is not packed yet,
    /// before a change replaces or deletes it. The archive then holds the content from the moment
    /// of the backup. Where the file cannot be read, the packing fails on it, not the change.
    /// </summary>
    public void Keep(string path)
    {
        if (!waiting.TryGetValue(path, out var file))
            return;
        try { _ = file.Value; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Takes the backup off the store's running ones, frees what it still holds, and has the store trim the journal where that waited for it.</summary>
    public void Dispose()
    {
        store.Gate.EnterWriteLock();
        try
        {
            store.Backups.TryRemove(this, out _);
            foreach (var file in waiting.Values.Where(file => file.IsValueCreated))
                file.Value.Content.Dispose();
            store.TrimAfterBackups();
        }
        finally
        {
            store.Gate.ExitWriteLock();
        }
    }

    /// <summary>
    /// Packs the backup into <paramref name="target"/>, while changes go on. The archive is packed
    /// fast rather than small, since the user waits for it. Where it fails or is cancelled, the
    /// archive lacks the directory at its end, so that no program takes it for a whole one.
    /// </summary>
    public async Task Write(Stream target, CancellationToken cancel)
    {
        // Not disposed on a failure, since that would write the directory of the files packed so far.
        var zip = await ZipArchive.CreateAsync(target, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancel);
        var ahead = new Queue<(string Path, Task<(Stream Content, DateTime Written)> Read)>();
        try
        {
            int next = 0;
            while (next < paths.Count || ahead.Count > 0)
            {
                cancel.ThrowIfCancellationRequested();
                for (; next < paths.Count && ahead.Count < ReadAtOnce; next++)
                {
                    var file = waiting[paths[next]];
                    ahead.Enqueue((paths[next], Task.Run(() => file.Value, CancellationToken.None)));
                }
                var (path, read) = ahead.Dequeue();
                var (content, written) = await read;
                waiting.TryRemove(path, out _);
                await using (content)
                    await Add(zip, path, content, written, cancel);
            }
        }
        finally
        {
            // A file still being read is open, and a change of it would fail once the backup no longer runs.
            await Task.WhenAll(ahead.Select(file => (Task)file.Read)).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }
        await Add(zip, Reads.FileName, new MemoryStream(Encoding.UTF8.GetBytes(reads)), At.ToLocalTime(), cancel);
        await Add(zip, History.FileName, new MemoryStream(Encoding.UTF8.GetBytes(history)), At.ToLocalTime(), cancel);
        await zip.DisposeAsync();
    }

    /// <summary>Adds a file, whose time of writing an archive keeps in local time and only for the years 1980 to 2107.</summary>
    static async Task Add(ZipArchive zip, string name, Stream content, DateTime written, CancellationToken cancel)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Fastest);
        if (written.Year is >= 1980 and <= 2107)
            entry.LastWriteTime = written;
        await using var stream = await entry.OpenAsync(cancel);
        await content.CopyToAsync(stream, cancel);
    }

    /// <summary>Reads a file whole, so that it is closed again and a change can replace or delete it.</summary>
    static (Stream Content, DateTime Written) ReadFile(string full)
    {
        var written = File.GetLastWriteTime(full);
        using var file = File.OpenRead(full);
        Stream content = file.Length <= MostInMemory
            ? new MemoryStream((int)file.Length)
            : Temporary();
        try
        {
            file.CopyTo(content);
            content.Position = 0;
            return (content, written);
        }
        catch
        {
            content.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Creates a file in the system's temporary folder that goes when it is closed or the server
    /// ends. On Linux and macOS, where other users may read that folder and only a running server
    /// deletes the file it closes, it is the user's alone and loses its name at once.
    /// </summary>
    static FileStream Temporary()
    {
        string path = Path.Combine(Path.GetTempPath(), $"mcdarg-backup-{Guid.NewGuid():N}.tmp");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.ReadWrite, Share = FileShare.None, BufferSize = 81920, Options = FileOptions.DeleteOnClose };
        if (OperatingSystem.IsWindows())
            return new FileStream(path, options);
        options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        var file = new FileStream(path, options);
        File.Delete(path);
        return file;
    }

    /// <summary>
    /// The files McDarg keeps in <paramref name="data"/>, but reads.yaml and history.yaml, by
    /// their paths there with forward slashes and without a top folder, so that the archive
    /// unpacked into an empty folder is a data folder: in each kind's folder the files that an
    /// identifier of that kind names, a copy's content included; in the journal each day's entries
    /// and the previous contents their changes keep, and the record of the trimmed days; the last
    /// number given to a task; and settings.yaml. Left out are the lock file of the running server, the temporary files of
    /// writes and uploads, a day of the journal that the trimming renamed to delete it, and every
    /// file that is not McDarg's. The uninstaller's InstallerCommands.DeleteStore deletes the
    /// same files, so a change of what McDarg keeps in the data folder changes both.
    /// </summary>
    static IEnumerable<string> Files(string data)
    {
        foreach (Kind kind in Ids.KindsWithFiles)
        {
            string folder = Path.Combine(data, Ids.Folder(kind));
            if (!Directory.Exists(folder))
                continue;
            foreach (string name in Directory.EnumerateFiles(folder).Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal))
            {
                int dot = name.IndexOf('.');
                if (Ids.KindOf(dot < 0 ? name : name[..dot]) == kind && !SafeFile.IsTemporary(name))
                    yield return $"{Ids.Folder(kind)}/{name}";
            }
        }

        foreach (string day in Journal.Days(data))
        {
            string folder = Path.Combine(data, Journal.FolderName, day);
            foreach (string name in Directory.EnumerateFileSystemEntries(folder).Select(entry => Path.GetFileName(entry)).Order(StringComparer.Ordinal))
            {
                if (!Journal.IsChange(name))
                    continue;
                string change = Path.Combine(folder, name);
                if (!Directory.Exists(change))
                {
                    yield return $"{Journal.FolderName}/{day}/{name}";
                    continue;
                }
                foreach (string kept in Directory.EnumerateFiles(change, "*", Below).Order(StringComparer.Ordinal))
                {
                    if (!SafeFile.IsTemporary(Path.GetFileName(kept)))
                        yield return $"{Journal.FolderName}/{day}/{name}/{Path.GetRelativePath(change, kept).Replace(Path.DirectorySeparatorChar, '/')}";
                }
            }
        }

        if (File.Exists(Path.Combine(data, Journal.FolderName, Journal.TrimmedFileName)))
            yield return $"{Journal.FolderName}/{Journal.TrimmedFileName}";

        if (File.Exists(Path.Combine(data, TaskNumbers.FileName)))
            yield return TaskNumbers.FileName;

        if (File.Exists(Path.Combine(data, Settings.FileName)))
            yield return Settings.FileName;
    }
}
