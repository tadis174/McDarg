using System.Globalization;
using System.Text;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>
/// One reading of the figures the web view's header shows, in bytes and days: the space the data
/// folder takes and the journal's part of it, the size of its drive and the space free there, the
/// memory the server holds and the machine's physical memory, the days the journal reaches back,
/// whether the journal has deleted days, the statements that wait for a check and all
/// statements, and the tasks by their state, each of which a reading taken before they were counted lacks.
/// </summary>
internal readonly record struct Sample(DateTime At, long Taken, long Journal, long Drive, long Free, long Memory, long Physical, int Reach, bool Trimmed, int? Waiting = null, int? Statements = null, TaskCounts? Tasks = null);

/// <summary>How many tasks are up, rest and have ended, and how many proposals wait for the user's decision.</summary>
internal readonly record struct TaskCounts(int Up, int Resting, int Ended, int Proposals);

/// <summary>
/// The history of the header's figures, which the server keeps in memory and in history.yaml at the
/// top of the data folder: one reading at each start and one at each full hour while the server
/// runs, kept for a year, so that the status page shows how the figures moved. Hours in which the
/// server did not run hold no reading. The file stays outside the journal, since a reading changes
/// nothing the store knows.
/// </summary>
internal sealed class History
{
    public const string FileName = "history.yaml";

    const string Comment = "# The figures of the web view's header, read at each start and at each full hour, kept for a year; sizes in bytes.";

    static readonly TimeSpan Kept = TimeSpan.FromDays(365);

    readonly Lock gate = new();

    readonly List<Sample> samples = [];

    // Whether this store took its reading at the start yet.
    bool sampled;

    // Whether the last write failed, so that a failure that lasts goes into the log once.
    bool failing;

    /// <summary>The readings kept, the oldest first.</summary>
    public IReadOnlyList<Sample> Samples
    {
        get
        {
            lock (gate)
                return samples.ToList();
        }
    }

    /// <summary>
    /// Whether a reading is due at <paramref name="now"/>: the first since the store was read, or
    /// the first of an hour that holds none yet.
    /// </summary>
    public bool Due(DateTime now)
    {
        lock (gate)
            return !sampled || samples.Count == 0 || samples[^1].At < new DateTime(now.Year, now.Month, now.Day, now.Hour, 0, 0, DateTimeKind.Utc);
    }

    /// <summary>
    /// Adds a reading, cut to the minute, and forgets those older than a year. A reading replaces
    /// every one at its minute or later, so that two starts in one minute keep one line and a clock
    /// set back, such as after a start with a clock that ran ahead, keeps the readings in order,
    /// which the next start's reading of the file requires.
    /// </summary>
    public void Add(Sample sample)
    {
        var at = new DateTime(sample.At.Ticks - sample.At.Ticks % TimeSpan.TicksPerMinute, DateTimeKind.Utc);
        lock (gate)
        {
            sampled = true;
            samples.RemoveAll(kept => kept.At >= at);
            samples.Add(sample with { At = at });
            samples.RemoveAll(kept => kept.At < at - Kept);
        }
    }

    /// <summary>
    /// Reads history.yaml from the data folder. A missing file holds no readings; a faulty one is
    /// written into the log and leaves the history to start anew, since the next write replaces it.
    /// </summary>
    public static History Load(string folder, ServerLog log)
    {
        var history = new History();
        string path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
            return history;
        try
        {
            var documents = YamlText.Read(File.ReadAllText(path, new UTF8Encoding(false, throwOnInvalidBytes: true)));
            if (documents.Count == 0)
                return history;
            if (documents[0].RootNode is not YamlMappingNode root)
                throw new FaultException("The file holds no readings.");
            foreach (var (key, value) in root.Children)
            {
                if (key is not YamlScalarNode { Value: { } time }
                    || !DateTime.TryParseExact(time, "yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at))
                    throw new FaultException($"Line {key.Start.Line}: {(key as YamlScalarNode)?.Value ?? "a group"} is no time in UTC to the minute.");
                if (value is not YamlMappingNode map)
                    throw new FaultException($"Line {value.Start.Line}: the reading of {time} is not a group of fields.");
                var fields = map.Children.ToDictionary(
                    pair => (pair.Key as YamlScalarNode)?.Value ?? throw new FaultException($"Line {pair.Key.Start.Line}: a field of {time} has no name."),
                    pair => (pair.Value as YamlScalarNode)?.Value ?? throw new FaultException($"Line {pair.Value.Start.Line}: a field of {time} holds no value."),
                    StringComparer.Ordinal);
                long Number(string name) =>
                    fields.Remove(name, out var text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number)
                        ? number
                        : throw new FaultException($"Line {map.Start.Line}: {name} of {time} is missing or no whole number.");
                var sample = new Sample(at, Number("taken"), Number("journal"), Number("drive"), Number("free"), Number("memory"), Number("physical"), (int)Number("reach"), false);
                if (fields.Remove("trimmed", out var trimmed))
                {
                    if (trimmed != "true")
                        throw new FaultException($"Line {map.Start.Line}: trimmed of {time} is {trimmed}, where only true stands.");
                    sample = sample with { Trimmed = true };
                }
                // The counts of statements stand together or not at all: a reading taken before
                // they were counted lacks both.
                if (fields.ContainsKey("waiting") || fields.ContainsKey("statements"))
                    sample = sample with { Waiting = (int)Number("waiting"), Statements = (int)Number("statements") };
                // So do those of the tasks.
                if (new[] { "up", "resting", "ended", "proposals" }.Any(fields.ContainsKey))
                    sample = sample with { Tasks = new TaskCounts((int)Number("up"), (int)Number("resting"), (int)Number("ended"), (int)Number("proposals")) };
                if (fields.Count > 0)
                    throw new FaultException($"Line {map.Start.Line}: the reading of {time} holds the unknown field {fields.Keys.First()}.");
                if (history.samples.Count > 0 && history.samples[^1].At >= at)
                    throw new FaultException($"Line {key.Start.Line}: the reading of {time} does not follow the one before it.");
                history.samples.Add(sample);
            }
        }
        catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            history.samples.Clear();
            string reason = e is DecoderFallbackException ? "The file is not valid UTF-8." : e.Message;
            log.Write($"{FileName} could not be read, so the history of the header's figures starts anew: {reason}");
        }
        return history;
    }

    /// <summary>
    /// Writes history.yaml as a new file that replaces the old one. A write that fails goes into
    /// the log once, and the next reading writes the whole history again. Only the server's writer
    /// calls it, one call after another.
    /// </summary>
    public void Write(string folder, ServerLog? log)
    {
        try
        {
            SafeFile.Write(Path.Combine(folder, FileName), Encoding.UTF8.GetBytes(Text()));
            if (failing)
                log?.Write($"{FileName} is written again.");
            failing = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!failing)
                log?.Write($"{FileName} could not be written, so the history of the header's figures waits in memory while the server tries again at the next reading: {e.Message}");
            failing = true;
        }
    }

    /// <summary>The text of history.yaml, one line for each reading, the oldest first, for the file and for a backup.</summary>
    public string Text()
    {
        var text = new StringBuilder(Comment).Append('\n');
        foreach (var sample in Samples)
        {
            text.Append(CultureInfo.InvariantCulture,
                $"{Clock.Minute(sample.At)}: {{taken: {sample.Taken}, journal: {sample.Journal}, drive: {sample.Drive}, free: {sample.Free}, memory: {sample.Memory}, physical: {sample.Physical}, reach: {sample.Reach}");
            if (sample.Trimmed)
                text.Append(", trimmed: true");
            if (sample is { Waiting: { } waiting, Statements: { } statements })
                text.Append(CultureInfo.InvariantCulture, $", waiting: {waiting}, statements: {statements}");
            if (sample.Tasks is { } tasks)
                text.Append(CultureInfo.InvariantCulture, $", up: {tasks.Up}, resting: {tasks.Resting}, ended: {tasks.Ended}, proposals: {tasks.Proposals}");
            text.Append("}\n");
        }
        return text.ToString();
    }
}

/// <summary>
/// Takes a reading of the header's figures once the store is read and at each full hour after,
/// looking each minute whether one is due, and writes the history after each. The reading of the
/// start comes as the store is read, before the server uses it, so that the first page with the
/// store already shows it.
/// </summary>
internal sealed class HistoryWriter(DataFolder data) : BackgroundService
{
    static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        data.StoreRead += Take;
        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
                Look();
        }
        catch (OperationCanceledException)
        {
        }
    }

    void Look()
    {
        if (data.State == DataFolderState.Loaded && data.Store is { } store)
            Take(store);
    }

    void Take(Store store)
    {
        if (!store.History.Due(Clock.Now()))
            return;
        if (Status.Measure(store) is not { } sample)
            return;
        store.History.Add(sample);
        store.History.Write(store.Folder, store.Log);
    }
}
