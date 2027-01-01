using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace McDarg;

/// <summary>
/// What the server holds of a file a change touches: the SHA-256 of the file as the server last
/// read or wrote it, null where it holds no such file, and its own version of the content, where
/// it holds the entry or the settings in memory.
/// </summary>
internal sealed record Held(byte[]? Hash, Func<byte[]?> Version);

/// <summary>
/// The change journal: journal/ holds a folder for each day in UTC, and in it a file for each
/// change with the previous content of every file the change touched. At start the server takes
/// back a change that a crash interrupted, and trims the journal to the space limit.
/// </summary>
internal static partial class Journal
{
    public const string FolderName = "journal";
    const string TrimmedSuffix = ".trimmed";

    /// <summary>
    /// The file in the journal that names the last day the trimming deleted, which tells a journal
    /// that holds the store's whole history from one that lost its oldest days.
    /// </summary>
    public const string TrimmedFileName = "trimmed.yaml";

    // The space a file takes is estimated as whole blocks of 4,096 bytes, the cluster of NTFS and
    // the block of ext4 and APFS. A file system that keeps small files without a block of their
    // own, such as Btrfs, then counts as fuller than it is, and the journal is trimmed a little early.
    const long Block = 4096;

    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };

    [GeneratedRegex(@"^\d{2}-\d{2}-\d{2}-\d{3}(-\d+)?\.md\z")]
    private static partial Regex EntryName();

    // The folder that keeps a change's previous contents is named like its entry, without .md.
    [GeneratedRegex(@"^\d{2}-\d{2}-\d{2}-\d{3}(-\d+)?\z")]
    private static partial Regex ChangeFolderName();

    /// <summary>Whether <paramref name="name"/> names a day's folder of the journal, also one the trimming renamed to delete it.</summary>
    public static bool IsDay(string name) => DateTime.TryParseExact(
        name.EndsWith(TrimmedSuffix, StringComparison.Ordinal) ? name[..^TrimmedSuffix.Length] : name,
        "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>Whether <paramref name="name"/>, in a day's folder, names a change's entry or the folder of its previous contents.</summary>
    public static bool IsChange(string name) => EntryName().IsMatch(name) || ChangeFolderName().IsMatch(name);

    // The files a change can touch: the settings and the files of entries, a copy's content and a
    // diagram included, whose labels may be translated, such as texts/txt-4k8m2q7w.de.svg, and a task's history.
    [GeneratedRegex(@"^(settings\.yaml|(origins|sources|statements|pages|tags|terms|texts|areas|tasks|attachments)/[0-9a-z-]+\.[0-9A-Za-z]+|texts/[0-9a-z-]+\.[a-z]{2}\.svg|tasks/[0-9a-z-]+\.history\.md)\z")]
    private static partial Regex ChangeablePath();

    public static bool HasDays(string dataFolder) => Days(dataFolder).Count > 0;

    /// <summary>
    /// Writes the journal entry of a change before the change touches a file: who made it and
    /// when, done: false, and every file it touches with whether it existed and, where it did, its
    /// previous content. A previous content that is no UTF-8 text ending in a line break, such as a
    /// copy's content, is kept byte for byte in a folder named like the entry.
    ///
    /// A file the server holds, an entry's file or settings.yaml, is compared with the state the
    /// server last read or wrote. Where something outside the server changed, deleted or created
    /// it meanwhile, the server's state counts: the previous content is the server's own version,
    /// where it holds one in memory, and the content found is kept beside it under the heading
    /// outside: and the file's path, or in the folder outside of the change's folder.
    ///
    /// Returns the entry's path, the change's name as the tools show it, the entry's text once the
    /// change is done, the space the kept files take, and the files found changed outside. Where
    /// the entry cannot be written, nothing of it stays.
    /// </summary>
    public static (string Path, string Name, string DoneText, long Kept, List<(string Path, string What)> Outside) Begin(string dataFolder, Stamp stamp, IReadOnlyList<(string Path, Held? Held)> paths)
    {
        string dayFolder = Path.Combine(dataFolder, FolderName, stamp.At.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        Directory.CreateDirectory(dayFolder);
        string time = stamp.At.ToString("HH-mm-ss-fff", CultureInfo.InvariantCulture);
        string name = time;
        // A change in the same millisecond as another gets the suffix -2, -3 and so on.
        for (int suffix = 2; File.Exists(Path.Combine(dayFolder, name + ".md")) || Directory.Exists(Path.Combine(dayFolder, name)); suffix++)
            name = $"{time}-{suffix}";
        string entryPath = Path.Combine(dayFolder, name + ".md");
        string changeFolder = Path.Combine(dayFolder, name);

        var files = new StringBuilder();
        var body = new StringBuilder();
        var outside = new List<(string Path, string What)>();
        long kept = 0;
        string Entry(bool done) =>
            $"---\nchanged: {EntryWriter.Stamp(stamp)}\ndone: {(done ? "true" : "false")}\nfiles:\n{files}---\n{body}";
        void Keep(string heading, string keptPath, byte[] content)
        {
            if (body.Length > 0)
                body.Append('\n');
            body.Append("## ").Append(heading).Append('\n');
            if (AsText(content) is { } text)
            {
                string fence = new('`', Math.Max(3, LongestBackticks(text) + 1));
                body.Append('\n').Append(fence).Append('\n').Append(text).Append(fence).Append('\n');
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(keptPath)!);
                SafeFile.Write(keptPath, content);
                kept += Blocks(content.Length);
            }
        }
        try
        {
            foreach (var (path, held) in paths)
            {
                string full = Path.Combine(dataFolder, path);
                byte[]? found = File.Exists(full) ? File.ReadAllBytes(full) : null;
                byte[]? previous = found;
                string? what = held is null ? null : Outside(held, found);
                if (what is not null)
                {
                    outside.Add((path, what));
                    // The server's state counts: a file it held none of did not exist, and otherwise its
                    // own version, which it holds of every file it compares, is the previous content.
                    previous = held!.Hash is null ? null : held.Version() ?? found;
                }
                files.Append("  - path: ").Append(path).Append("\n    existed: ").Append(previous is not null ? "true" : "false").Append('\n');
                if (what is not null)
                    files.Append("    outside: ").Append(what).Append('\n');
                if (previous is not null)
                    Keep(path, Path.Combine(changeFolder, path), previous);
                if (what is not null && found is not null)
                    Keep(OutsideHeading + path, Path.Combine(changeFolder, OutsideFolder, path), found);
            }
            SafeFile.Write(entryPath, Encoding.UTF8.GetBytes(Entry(done: false)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The change has touched no file yet, so the contents kept for it go as well.
            try
            {
                if (Directory.Exists(changeFolder))
                    Directory.Delete(changeFolder, recursive: true);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            throw;
        }
        string changeName = Clock.Exact(stamp.At) + name[time.Length..];
        return (entryPath, changeName, Entry(done: true), kept, outside);
    }

    /// <summary>The heading of a content found changed outside the server, before the file's path.</summary>
    public const string OutsideHeading = "outside: ";

    /// <summary>The folder of a change's folder that keeps a content found outside that is no UTF-8 text ending in a line break.</summary>
    public const string OutsideFolder = "outside";

    /// <summary>
    /// How the file stands against what the server holds of it: changed, deleted or created
    /// outside the server, or null where it stands as the server last read or wrote it.
    /// </summary>
    static string? Outside(Held held, byte[]? found) =>
        held.Hash is null ? (found is null ? null : "created")
        : found is null ? "deleted"
        : SHA256.HashData(found).AsSpan().SequenceEqual(held.Hash) ? null
        : "changed";

    /// <summary>Marks a change's entry done, once every file of the change is written.</summary>
    public static void Finish(string entryPath, string doneText) => SafeFile.Write(entryPath, Encoding.UTF8.GetBytes(doneText));

    /// <summary>
    /// Takes back a change that failed on the way, at once rather than at the next start, and calls
    /// <paramref name="keep"/> with the path of each file before it replaces or deletes that file.
    /// </summary>
    public static void TakeBack(string dataFolder, string entryPath, Action<string> keep) => TakeBackIfUnfinished(dataFolder, entryPath, keep);

    /// <summary>A previous content as the text of a block, where it is UTF-8 text that ends in a line break.</summary>
    static string? AsText(byte[] content)
    {
        if (content.Length == 0 || content[^1] != (byte)'\n')
            return null;
        try
        {
            return StrictUtf8.GetString(content);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    static int LongestBackticks(string text)
    {
        int longest = 0, run = 0;
        foreach (char character in text)
        {
            run = character == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }

    /// <summary>The space the folder's files take on disk, each counted in whole blocks.</summary>
    public static long SpaceOf(string folder) => SpaceTaken(folder);

    /// <summary>The space the data folder may take by the settings, or null where its drive's size cannot be read.</summary>
    public static double? Limit(string dataFolder, Settings settings)
    {
        try
        {
            string full = Path.GetFullPath(dataFolder);
            return new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(full)! : full).TotalSize * settings.SpacePercent / 100;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>A size as the space it takes, in whole blocks.</summary>
    public static long Blocks(long length) => (length + Block - 1) / Block * Block;

    /// <summary>
    /// Removes what a crash can leave behind: the temporary file of a write, and a day that the
    /// trimming renamed but did not delete. What cannot be removed is reported, and the next start
    /// tries again.
    /// </summary>
    public static void RemoveLeftovers(string dataFolder, List<Report> reports)
    {
        foreach (string file in Directory.EnumerateFiles(dataFolder, "*" + SafeFile.TemporarySuffix, Everywhere).ToList())
            Remove(file, () => File.Delete(file));
        string journal = Path.Combine(dataFolder, FolderName);
        if (Directory.Exists(journal))
        {
            foreach (string day in Directory.EnumerateDirectories(journal, "*" + TrimmedSuffix).ToList())
                Remove(day, () => Directory.Delete(day, recursive: true));
        }

        void Remove(string path, Action remove)
        {
            try
            {
                remove();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                reports.Add(new Report(Path.GetRelativePath(dataFolder, path).Replace('\\', '/'),
                    $"What a crash left behind could not be removed, and the next start tries again: {e.Message}"));
            }
        }
    }

    /// <summary>
    /// Takes back each change whose entry is not marked done: restores the previous content of
    /// every file it touched, deletes the files it created, and then deletes the entry, since the
    /// change never happened. A file the change found changed outside the server goes back to how
    /// it was found. Returns the entries taken back, and the days holding an entry that could not
    /// be taken back, which the trimming keeps.
    /// </summary>
    public static (List<string> TakenBack, HashSet<string> Unfinished) Recover(string dataFolder, List<Report> reports)
    {
        var takenBack = new List<string>();
        var unfinished = new HashSet<string>(StringComparer.Ordinal);
        // A change marks its entry done before the next one begins, so an entry not done can only
        // be the newest. The day before the newest is searched as well, since a clock set back
        // across midnight files a later change under an earlier day.
        foreach (string day in Days(dataFolder).TakeLast(2))
        {
            var entries = Directory.EnumerateFiles(Path.Combine(dataFolder, FolderName, day), "*.md")
                .Where(path => EntryName().IsMatch(Path.GetFileName(path)))
                .Order(StringComparer.Ordinal);
            foreach (string entry in entries)
            {
                string relative = $"{FolderName}/{day}/{Path.GetFileName(entry)}";
                try
                {
                    if (TakeBackIfUnfinished(dataFolder, entry))
                        takenBack.Add(relative);
                }
                catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
                {
                    unfinished.Add(day);
                    reports.Add(new Report(relative, $"An unfinished change could not be taken back: {e.Message}"));
                }
            }
        }
        return (takenBack, unfinished);
    }

    static bool TakeBackIfUnfinished(string dataFolder, string entryPath, Action<string>? keep = null)
    {
        var change = ReadChange(entryPath, Path.GetFileName(Path.GetDirectoryName(entryPath)!));
        if (change.Done)
            return false;

        foreach (var file in change.Files)
        {
            if (!ChangeablePath().IsMatch(file.Path))
                throw new FaultException($"It names {file.Path}, which is no file a change touches.");
        }
        // Every previous content is found before the first file changes, so that a change whose
        // entry lacks one is left as it is rather than taken back in part. The files stood on disk
        // as the change found them, which for a file changed outside is the content found.
        var previous = PreviousContents(change);
        var found = FoundContents(change);
        string changeFolder = Path.ChangeExtension(entryPath, null);
        var restores = change.Files
            .Select(file => (Target: Path.Combine(dataFolder, file.Path),
                Content: file.Outside is null ? (file.Existed ? previous[file.Path] : null) : found.GetValueOrDefault(file.Path)))
            .ToList();

        void Keep(string full) => keep?.Invoke(Path.GetRelativePath(dataFolder, full).Replace(Path.DirectorySeparatorChar, '/'));
        foreach (var (target, content) in restores)
        {
            Keep(target);
            if (content is null)
            {
                if (File.Exists(target))
                    File.Delete(target);
                continue;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            SafeFile.Write(target, content);
        }
        Keep(entryPath);
        File.Delete(entryPath);
        if (Directory.Exists(changeFolder))
        {
            foreach (string kept in Directory.EnumerateFiles(changeFolder, "*", Everywhere))
                Keep(kept);
            Directory.Delete(changeFolder, recursive: true);
        }
        return true;
    }

    /// <summary>
    /// The previous contents an entry's body holds: under a heading with a file's path, the content
    /// in a fenced block whose fence is longer than any run of backticks in it. A heading without a
    /// block belongs to a copy's content, which lies in the change's folder.
    /// </summary>
    static Dictionary<string, string> PreviousContents(string body, int bodyLine)
    {
        var contents = new Dictionary<string, string>(StringComparer.Ordinal);
        string[] lines = body.Split('\n');
        for (int index = 0; index < lines.Length; index++)
        {
            if (!lines[index].StartsWith("## ", StringComparison.Ordinal))
                continue;
            string path = lines[index][3..].TrimEnd('\r');
            int opening = index + 1;
            while (opening < lines.Length && lines[opening].Trim().Length == 0)
                opening++;
            string fence = opening < lines.Length ? lines[opening].TrimEnd('\r') : "";
            if (fence.Length < 3 || fence.Any(character => character != '`'))
                continue;
            int closing = Array.FindIndex(lines, opening + 1, line => line.TrimEnd('\r') == fence);
            if (closing < 0)
                throw new FaultException($"Line {bodyLine + opening}: the block of {path} has no closing fence.");
            contents[path] = string.Concat(lines[(opening + 1)..closing].Select(line => line + "\n"));
            index = closing;
        }
        return contents;
    }

    /// <summary>
    /// Deletes the oldest days while the data folder takes more space than the settings allow,
    /// except the days in <paramref name="keep"/>, which hold a change not taken back yet, and
    /// reports a journal that then reaches back fewer days than journal-reach-days. Returns a line
    /// for the log where it deleted a day.
    /// </summary>
    public static string? Trim(string dataFolder, Settings settings, IReadOnlySet<string> keep, List<Report> reports)
    {
        var days = Days(dataFolder);
        if (days.Count == 0)
            return null;
        long driveSize;
        try
        {
            string full = Path.GetFullPath(dataFolder);
            driveSize = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(full)! : full).TotalSize;
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            reports.Add(new Report(FolderName, $"The journal is not trimmed, since the size of the data folder's drive cannot be read: {e.Message}"));
            return null;
        }

        double limit = driveSize * settings.SpacePercent / 100;
        long taken = SpaceTaken(dataFolder);
        var remaining = new List<string>(days);
        string? lastDeleted = null;
        string record = Path.Combine(dataFolder, FolderName, TrimmedFileName);
        foreach (string day in days)
        {
            if (taken <= limit)
                break;
            if (keep.Contains(day))
                continue;
            string folder = Path.Combine(dataFolder, FolderName, day);
            long dayTaken = SpaceTaken(folder);
            try
            {
                // Renamed first, the day leaves the journal at one stroke.
                Directory.Move(folder, folder + TrimmedSuffix);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The older day stays, so no newer one goes before it.
                reports.Add(new Report($"{FolderName}/{day}", $"The day could not be trimmed: {e.Message}"));
                break;
            }
            remaining.Remove(day);
            // The record of the trimmed days, written after the loop, takes a block of its own
            // where it is new, which counts now, so that it does not push the folder over the limit.
            if (lastDeleted is null && !File.Exists(record))
                taken += Block;
            lastDeleted = day;
            try
            {
                Directory.Delete(folder + TrimmedSuffix, recursive: true);
                taken -= dayTaken;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                reports.Add(new Report($"{FolderName}/{day}{TrimmedSuffix}", $"The trimmed day could not be deleted, and the next start tries again: {e.Message}"));
            }
        }
        if (lastDeleted is null)
            return null;

        try
        {
            // A day kept for a change not taken back yet can go at a later trimming, after newer
            // days went at this one, so the record keeps the later of its day and this trimming's.
            string through = RecordedDay(record) is { } recorded && string.CompareOrdinal(recorded, lastDeleted) > 0 ? recorded : lastDeleted;
            SafeFile.Write(record, Encoding.UTF8.GetBytes($"# The last day the journal deleted to keep to the space limit.\nthrough: {through}\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            reports.Add(new Report($"{FolderName}/{TrimmedFileName}", $"The record of the trimmed days could not be written, and the next trimming tries again: {e.Message}"));
        }

        int reach = Reach(remaining);
        if (reach < settings.JournalReachDays)
            reports.Add(ShortReach(reach, settings));
        return $"The journal was trimmed to the space limit: its days up to {lastDeleted} are deleted, and it now reaches back {reach} days.";
    }

    // The opening of the report on a journal trimmed below journal-reach-days, by which a change
    // of the settings finds the report again.
    const string ShortReachOpening = "The journal reaches back ";

    static Report ShortReach(int reach, Settings settings) => new(FolderName,
        $"{ShortReachOpening}{reach} days, fewer than the {settings.JournalReachDays} of journal-reach-days, since the data folder holds more than space-percent allows.");

    /// <summary>How many days back the oldest of <paramref name="days"/> lies, or 0 where there is none.</summary>
    static int Reach(List<string> days) => days.Count > 0 ? (DateTime.UtcNow.Date - Day(days[0])).Days : 0;

    /// <summary>How many days back the journal of <paramref name="dataFolder"/> reaches, or 0 where it holds no day.</summary>
    public static int Reach(string dataFolder) => Reach(Days(dataFolder));

    /// <summary>
    /// The last day the trimming deleted, as its record in the journal names it, or null where the
    /// journal never deleted a day. A record that cannot be read counts as a trimming of an
    /// unknown day, since it exists only where days were deleted.
    /// </summary>
    public static string? TrimmedThrough(string dataFolder)
    {
        string path = Path.Combine(dataFolder, FolderName, TrimmedFileName);
        if (!File.Exists(path))
            return null;
        return RecordedDay(path) ?? "an unknown day";
    }

    /// <summary>The day the record of the trimmed days at <paramref name="path"/> names, or null where it is missing or names none.</summary>
    static string? RecordedDay(string path)
    {
        try
        {
            foreach (string line in File.ReadLines(path))
            {
                string day = line.StartsWith("through: ", StringComparison.Ordinal) ? line["through: ".Length..].Trim() : "";
                if (DateTime.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
                    return day;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        return null;
    }

    /// <summary>
    /// Checks the report on a journal trimmed below journal-reach-days against the settings in
    /// force, after the user changed them: the report goes where the journal reaches back far
    /// enough now, and names the new threshold otherwise. Where the journal cannot be read, the
    /// report stays as it was.
    /// </summary>
    public static void CheckReach(string dataFolder, Settings settings, List<Report> reports)
    {
        int index = reports.FindIndex(report => report.Subject == FolderName && report.Text.StartsWith(ShortReachOpening, StringComparison.Ordinal));
        if (index < 0)
            return;
        int reach;
        try
        {
            reach = Reach(Days(dataFolder));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return;
        }
        reports.RemoveAt(index);
        if (reach < settings.JournalReachDays)
            reports.Insert(index, ShortReach(reach, settings));
    }

    /// <summary>The days of the journal, the oldest first, without a day that the trimming renamed to delete it.</summary>
    public static List<string> Days(string dataFolder)
    {
        string journal = Path.Combine(dataFolder, FolderName);
        if (!Directory.Exists(journal))
            return [];
        return Directory.EnumerateDirectories(journal)
            .Select(path => Path.GetFileName(path))
            .Where(name => DateTime.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    static DateTime Day(string name) => DateTime.ParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture);

    static long SpaceTaken(string folder) =>
        new DirectoryInfo(folder).EnumerateFiles("*", Everywhere).Sum(file => (file.Length + Block - 1) / Block * Block);
}
