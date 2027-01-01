using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace McDarg;

/// <summary>
/// A file a change touched, by its path in the data folder; whether it existed before the change,
/// as taking the change back restores it; and where the change found it changed, deleted or
/// created outside the server, which of the three.
/// </summary>
internal sealed record TouchedFile(string Path, bool Existed, string? Outside = null);

/// <summary>
/// A change the journal keeps: its name as the tools show it, which is its time with a suffix
/// where several changes fell into one millisecond; the path of its entry; who made it; whether
/// it is done; and every file it touched.
/// </summary>
internal sealed record JournalChange(string Name, DateTime At, int Suffix, string EntryPath, Stamp Changed, bool Done, IReadOnlyList<TouchedFile> Files)
{
    /// <summary>The entries the change touched, each by identifier, in the order of their files; settings.yaml stands as itself.</summary>
    public IReadOnlyList<string> Entries => Files.Select(file => Journal.EntryOf(file.Path)).Distinct(StringComparer.Ordinal).ToList();
}

/// <summary>Reading the journal for the tools journal and take_back: its changes, the newest first, and their previous contents.</summary>
internal static partial class Journal
{
    [GeneratedRegex(@"^(?<day>\d{4}-\d{2}-\d{2})T(?<hours>\d{2}):(?<minutes>\d{2}):(?<seconds>\d{2})\.(?<milliseconds>\d{3})Z(?<suffix>-\d+)?\z")]
    private static partial Regex ChangeName();

    [GeneratedRegex(@"^(?<time>\d{2}-\d{2}-\d{2}-\d{3})(-(?<suffix>\d+))?\.md\z")]
    private static partial Regex EntryFile();

    /// <summary>
    /// The identifier of the entry a file belongs to, such as stm-3fq8wz2k for
    /// statements/stm-3fq8wz2k.md and src-r6t3n8wd for a copy's content sources/src-r6t3n8wd.pdf.
    /// </summary>
    public static string EntryOf(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.IndexOf('.');
        string stem = dot >= 0 ? name[..dot] : name;
        return Ids.KindOf(stem) is null ? path : stem;
    }

    /// <summary>Whether a text has the form of a change's name, such as 2026-11-28T14:52:07.310Z.</summary>
    public static bool IsChangeName(string name) => ChangeName().IsMatch(name);

    /// <summary>The change of that name, or null where the journal keeps none of it.</summary>
    public static JournalChange? Find(string dataFolder, string name)
    {
        var match = ChangeName().Match(name);
        if (!match.Success)
            return null;
        string file = $"{match.Groups["hours"].Value}-{match.Groups["minutes"].Value}-{match.Groups["seconds"].Value}-{match.Groups["milliseconds"].Value}{match.Groups["suffix"].Value}.md";
        string path = Path.Combine(dataFolder, FolderName, match.Groups["day"].Value, file);
        return File.Exists(path) ? ReadChange(path, match.Groups["day"].Value) : null;
    }

    /// <summary>
    /// The changes the journal keeps, the newest first, each read from its entry's front matter
    /// alone. An entry that cannot be read is passed over and named in <paramref name="unreadable"/>.
    ///
    /// The cache holds the front matter read before, so that only an entry new or changed since is
    /// opened: opening a file for the first time in a while took 4 to 8 ms even on an SSD, so
    /// that reading a journal of several thousand entries took longer than a client waits. A caller
    /// that does not hold the store's gate passes it in <paramref name="gate"/>, and each day's
    /// list and each entry is then read under its read lock, so that no change writes the journal
    /// meanwhile.
    /// </summary>
    public static IEnumerable<JournalChange> Changes(string dataFolder, JournalCache cache, List<string>? unreadable = null,
        ReaderWriterLockSlim? gate = null)
    {
        var days = Under(gate, () => Days(dataFolder));
        cache.KeepDays(days);
        foreach (string day in Enumerable.Reverse(days))
        {
            string folder = Path.Combine(dataFolder, FolderName, day);
            List<(FileInfo File, string Time, int Suffix)>? entries = Under(gate, () =>
            {
                try
                {
                    // A suffix sorts after its time, as the change it names came later in the same millisecond.
                    return new DirectoryInfo(folder).EnumerateFiles("*.md")
                        .Select(file => (File: file, Match: EntryFile().Match(file.Name)))
                        .Where(entry => entry.Match.Success)
                        .Select(entry => (
                            File: entry.File,
                            Time: entry.Match.Groups["time"].Value,
                            Suffix: !entry.Match.Groups["suffix"].Success ? 1
                                : int.TryParse(entry.Match.Groups["suffix"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int suffix) ? suffix : int.MaxValue))
                        .OrderByDescending(entry => entry.Time, StringComparer.Ordinal)
                        .ThenByDescending(entry => entry.Suffix)
                        .ToList();
                }
                catch (DirectoryNotFoundException)
                {
                    // The day was trimmed meanwhile.
                    return null;
                }
            });
            if (entries is null)
                continue;
            foreach (var (file, _, _) in entries)
            {
                if (cache.Find(day, file) is { } held)
                {
                    yield return held;
                    continue;
                }
                JournalChange? change = null;
                try
                {
                    change = Under(gate, () =>
                    {
                        // The file as it stands now, since a change may have finished it after the day was listed.
                        file.Refresh();
                        // The path as the data folder spells it, as Find builds it, since take_back compares the two.
                        var read = ReadChange(Path.Combine(folder, file.Name), day);
                        cache.Hold(day, file, read);
                        return read;
                    });
                }
                catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
                {
                    unreadable?.Add($"{FolderName}/{day}/{file.Name}: {e.Message}");
                }
                if (change is not null)
                    yield return change;
            }
        }
    }

    /// <summary>The value of <paramref name="read"/>, under the gate's read lock where a gate is given.</summary>
    static T Under<T>(ReaderWriterLockSlim? gate, Func<T> read)
    {
        if (gate is null)
            return read();
        gate.EnterReadLock();
        try
        {
            return read();
        }
        finally
        {
            gate.ExitReadLock();
        }
    }

    /// <summary>A change from its entry's front matter, which the file opens with, so that the previous contents below are not read.</summary>
    static JournalChange ReadChange(string entryPath, string day)
    {
        var head = new StringBuilder();
        using (var reader = new StreamReader(entryPath, StrictUtf8))
        {
            string? line = reader.ReadLine();
            if (line != "---")
                throw new FaultException("The entry does not open with a line ---.");
            head.Append(line).Append('\n');
            while ((line = reader.ReadLine()) is not null)
            {
                head.Append(line).Append('\n');
                if (line == "---")
                    break;
            }
        }
        var (fields, _, _) = EntryReader.Split(head.ToString());
        var changed = fields.Stamp("changed", required: true)!;
        bool done = fields.Flag("done", required: true)!.Value;
        var files = fields.Maps("files").Select(file =>
        {
            var touched = new TouchedFile(file.Text("path", required: true)!, file.Flag("existed", required: true)!.Value, file.Text("outside"));
            if (touched.Outside is not (null or "changed" or "deleted" or "created"))
                throw new FaultException($"The file {touched.Path} has outside: {touched.Outside}, where changed, deleted or created belongs.");
            file.Done();
            return touched;
        }).ToList();
        fields.Done();

        var match = EntryFile().Match(Path.GetFileName(entryPath));
        if (!match.Success)
            throw new FaultException("The entry's file name is no change's time.");
        // A name such as 25-61-00-000.md has the form of a change's time but is none, and would end the start if it threw anything else.
        if (!int.TryParse(match.Groups["suffix"].Success ? match.Groups["suffix"].Value : "1", NumberStyles.None, CultureInfo.InvariantCulture, out int suffix)
            || !DateTime.TryParseExact($"{day} {match.Groups["time"].Value}", "yyyy-MM-dd HH-mm-ss-fff", CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at))
        {
            throw new FaultException("The entry's file name is no change's time.");
        }
        string name = Clock.Exact(at) + (suffix > 1 ? $"-{suffix}" : "");
        return new JournalChange(name, at, suffix, entryPath, changed, done, files);
    }

    /// <summary>
    /// The previous content of every file the change touched that existed before it, byte for
    /// byte: from its block in the entry's body, or from the change's folder where it is no UTF-8
    /// text ending in a line break.
    /// </summary>
    public static Dictionary<string, byte[]> PreviousContents(JournalChange change) =>
        Contents(change, change.Files.Where(file => file.Existed), "", "", "previous content");

    /// <summary>
    /// The content found of every file the change found changed or created outside the server,
    /// byte for byte: from its block under the heading outside: and its path, or from the folder
    /// outside of the change's folder.
    /// </summary>
    public static Dictionary<string, byte[]> FoundContents(JournalChange change) =>
        Contents(change, change.Files.Where(file => file.Outside is "changed" or "created"), OutsideHeading, OutsideFolder, "content found outside");

    static Dictionary<string, byte[]> Contents(JournalChange change, IEnumerable<TouchedFile> files, string heading, string folder, string what)
    {
        var contents = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var wanted = files.ToList();
        if (wanted.Count == 0)
            return contents;
        var (_, body, bodyLine) = EntryReader.Split(File.ReadAllText(change.EntryPath, StrictUtf8));
        var blocks = PreviousContents(body, bodyLine);
        string changeFolder = Path.Combine(Path.ChangeExtension(change.EntryPath, null), folder);
        foreach (var file in wanted)
        {
            string kept = Path.Combine(changeFolder, file.Path);
            contents[file.Path] = blocks.TryGetValue(heading + file.Path, out string? text) ? Encoding.UTF8.GetBytes(text)
                : File.Exists(kept) ? File.ReadAllBytes(kept)
                : throw new FaultException($"It holds no {what} of {file.Path}.");
        }
        return contents;
    }

    /// <summary>The settings file, which a change can touch, but which only the web view changes.</summary>
    public static bool IsSettings(string path) => path == Settings.FileName;

    /// <summary>Whether a path names a file a change can touch: the settings or the file of an entry, a copy's content included.</summary>
    public static bool IsChangeable(string path) => ChangeablePath().IsMatch(path);
}
