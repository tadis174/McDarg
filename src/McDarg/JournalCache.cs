using System.Collections.Concurrent;

namespace McDarg;

/// <summary>
/// The front matter of each journal entry read so far, by day and file, with the size and last
/// write time its file had when it was read. An entry is read again once either differs: the
/// server is the only writer of the journal, and marking a change done rewrites its entry, which
/// moves the write time and shortens the text by a byte. The reads of the tools and the reading in
/// the background after the start fill it at the same time.
/// </summary>
internal sealed class JournalCache
{
    readonly ConcurrentDictionary<string, ConcurrentDictionary<string, (long Length, DateTime Written, JournalChange Change)>> days = new(StringComparer.Ordinal);

    /// <summary>The change read from the file, where its size and write time are those it had then.</summary>
    public JournalChange? Find(string day, FileInfo file)
    {
        if (!days.TryGetValue(day, out var held) || !held.TryGetValue(file.Name, out var entry))
            return null;
        try
        {
            return entry.Length == file.Length && entry.Written == file.LastWriteTimeUtc ? entry.Change : null;
        }
        catch (IOException)
        {
            // On Linux and macOS the size is read only now, and the file may be gone since the day was listed.
            return null;
        }
    }

    /// <summary>Holds the change read from the file, by its size and write time as they stood before the read.</summary>
    public void Hold(string day, FileInfo file, JournalChange change) =>
        days.GetOrAdd(day, _ => new(StringComparer.Ordinal))[file.Name] = (file.Length, file.LastWriteTimeUtc, change);

    /// <summary>Lets go of the days the journal no longer keeps, which the trimming deleted.</summary>
    public void KeepDays(IReadOnlyCollection<string> kept)
    {
        foreach (string day in days.Keys.Except(kept, StringComparer.Ordinal).ToList())
            days.TryRemove(day, out _);
    }
}
