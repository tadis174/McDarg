using System.Collections.Concurrent;
using System.Text;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>
/// The reads of each statement and topic page since its last check, which the server counts in
/// memory and keeps in reads.yaml at the top of the data folder. Each count holds the time of the
/// check it runs from, a statement's latest assessment or a page's recorded check, so that a later
/// check starts it anew without a write of its own: a read of an entry checked since begins the
/// count at one again, and an entry checked since its count was written counts nothing. The time of
/// an entry's last read outlasts its checks, since it shows what nobody uses any more. The file
/// stays outside the journal, since a read changes nothing the store knows, and is written at most
/// once a minute while a count changed, so that a crash loses at most the reads of that minute.
/// </summary>
internal sealed class Reads
{
    public const string FileName = "reads.yaml";

    const string Comment = "# The reads of each statement and topic page since its last check and the time of its last read, which McDarg keeps and writes here at most once a minute.";

    /// <summary>
    /// An entry's reads since the check at <see cref="Checked"/>, null for an entry never checked,
    /// and the time of its last read, null where the file holds a count without one.
    /// </summary>
    readonly record struct Count(int Reads, DateTime? Checked, DateTime? LastRead);

    readonly ConcurrentDictionary<string, Count> counts = new(StringComparer.Ordinal);

    // 1 while a count changed that the file does not hold yet.
    int unsaved;

    // Whether the last write failed. A failure that lasts goes into the log once, not every
    // minute, where it would push the lines of the start and of a crash out of the log within
    // days; comparing messages would not do, since each names a temporary file of its own.
    bool failing;

    /// <summary>Counts a read at <paramref name="now"/> of an entry whose last check was at <paramref name="checkedAt"/>.</summary>
    public void Add(string id, DateTime? checkedAt, DateTime now)
    {
        counts.AddOrUpdate(id,
            static (_, read) => new Count(1, read.Checked, read.Now),
            static (_, count, read) => new Count(count.Checked == read.Checked ? count.Reads + 1 : 1, read.Checked, read.Now),
            (Checked: checkedAt, Now: now));
        Volatile.Write(ref unsaved, 1);
    }

    /// <summary>The reads of an entry since its last check, at <paramref name="checkedAt"/>.</summary>
    public int Of(string id, DateTime? checkedAt) =>
        counts.TryGetValue(id, out var count) && count.Checked == checkedAt ? count.Reads : 0;

    /// <summary>When an entry was last read, whether before or after its last check, or null where the server holds no time.</summary>
    public DateTime? LastOf(string id) => counts.TryGetValue(id, out var count) ? count.LastRead : null;

    /// <summary>
    /// Reads reads.yaml from the data folder. A missing file holds no reads; a faulty one is
    /// written into the log and leaves the counts to start anew, since nothing but the counts and
    /// the times of the last reads is lost, and the next write replaces it.
    /// </summary>
    public static Reads Load(string folder, ServerLog log)
    {
        var reads = new Reads();
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
            return reads;
        try
        {
            var documents = YamlText.Read(File.ReadAllText(path, new UTF8Encoding(false, throwOnInvalidBytes: true)));
            if (documents.Count == 0)
                return reads;
            if (documents[0].RootNode is not YamlMappingNode root)
                throw new FaultException("The file holds no entries.");
            foreach (var (key, value) in root.Children)
            {
                if (key is not YamlScalarNode { Value: { } id } || Ids.KindOf(id) is not (Kind.Statement or Kind.Page))
                    throw new FaultException($"Line {key.Start.Line}: {(key as YamlScalarNode)?.Value ?? "a group"} is no statement's or page's identifier.");
                if (value is not YamlMappingNode map)
                    throw new FaultException($"Line {value.Start.Line}: {id} is not a group of fields.");
                var fields = new Fields(map, id, lineOffset: 0);
                var lastRead = fields.Time("last-read");
                // An entry not read since its last check holds the time of its last read alone.
                int count = fields.Version("reads", required: lastRead is null) ?? 0;
                var checkedAt = fields.Time("checked");
                fields.Done();
                reads.counts[id] = new Count(count, checkedAt, lastRead);
            }
        }
        catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            reads.counts.Clear();
            string reason = e is DecoderFallbackException ? "The file is not valid UTF-8." : e.Message;
            log.Write($"{FileName} could not be read, so the reads since each entry's check count anew: {reason}");
        }
        return reads;
    }

    /// <summary>
    /// Writes reads.yaml where a count changed since the last write, as a new file that replaces
    /// the old one. It holds the counts of the entries in use whose check is still the one their
    /// count runs from, and of the others the time of their last read. A write that fails is
    /// tried again at the next one. Only the server's writer calls it, one call after another.
    /// </summary>
    public void WriteIfChanged(Store store)
    {
        if (Interlocked.Exchange(ref unsaved, 0) == 0)
            return;
        string text;
        store.Gate.EnterReadLock();
        try
        {
            text = Text(store);
        }
        finally
        {
            store.Gate.ExitReadLock();
        }
        try
        {
            SafeFile.Write(Path.Combine(store.Folder, FileName), Encoding.UTF8.GetBytes(text));
            if (failing)
                store.Log?.Write($"{FileName} is written again.");
            failing = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Volatile.Write(ref unsaved, 1);
            if (!failing)
                store.Log?.Write($"{FileName} could not be written, so the reads since each entry's check wait in memory while the server tries again each minute: {e.Message}");
            failing = true;
        }
    }

    /// <summary>
    /// The text of reads.yaml, the entries in the order of their identifiers, for the file and for a
    /// backup; it forgets the entries that hold neither a count that still counts nor the time of
    /// a read. Runs under the store's lock for reading.
    /// </summary>
    public string Text(Store store)
    {
        var text = new StringBuilder(Comment).Append('\n');
        foreach (var (id, count) in counts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            bool inUse = store.Statements.ContainsKey(id) || store.Pages.ContainsKey(id);
            bool counting = count.Reads > 0 && store.CheckOf(id) == count.Checked;
            if (!inUse || !(counting || count.LastRead is not null))
            {
                counts.TryRemove(new KeyValuePair<string, Count>(id, count));
                continue;
            }
            text.Append(id).Append(":\n");
            if (counting)
            {
                text.Append("  reads: ").Append(count.Reads).Append('\n');
                if (count.Checked is { } checkedAt)
                    text.Append("  checked: ").Append(Clock.Exact(checkedAt)).Append('\n');
            }
            if (count.LastRead is { } lastRead)
                text.Append("  last-read: ").Append(Clock.Exact(lastRead)).Append('\n');
        }
        return text.ToString();
    }
}

/// <summary>
/// Writes the reads since each entry's check at most once a minute while a count changed, and
/// once more when the server stops, so that a crash, or an end such as the installer's at an
/// update, loses at most the reads of the last minute.
/// </summary>
internal sealed class ReadsWriter(DataFolder data) : BackgroundService
{
    static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                Write();
        }
        catch (OperationCanceledException)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        Write();
    }

    void Write()
    {
        if (data.Store is { } store)
            store.Reads.WriteIfChanged(store);
    }
}
