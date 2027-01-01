using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace McDarg;

/// <summary>
/// Something the server reports on the list of waiting work, such as a faulty file; for a file a
/// change found changed outside the server, <paramref name="Change"/> names that change.
/// </summary>
internal sealed record Report(string Subject, string Text, string? Change = null);

/// <summary>
/// A file that a change found changed outside the server: <paramref name="What"/> is changed,
/// deleted or created, and <paramref name="Change"/> names the change, whose journal entry keeps
/// the content found. The change went on from the server's own state.
/// </summary>
internal sealed record FoundOutside(string Path, string What, string Change)
{
    string Rest => What == "deleted"
        ? "which went on from McDarg's own state."
        : $"which went on from McDarg's own state; journal with change {Change} shows the content found.";

    /// <summary>The line a tool's answer gives.</summary>
    public string Line => $"{Path} was {What} outside McDarg before the change {Change}, {Rest}";

    /// <summary>The report on the list of waiting work, which stays until the server stops.</summary>
    public Report Report => new(Path, $"It was {What} outside McDarg before the change {Change}, {Rest}", Change);
}

/// <summary>
/// What the server read from its data folder: every entry that passed its checks, the settings,
/// and the reports of what did not pass. The server is the folder's only writer: a change holds
/// <see cref="Gate"/> for writing until every file of it is written and taken into memory, and
/// the tools that read hold it for reading.
/// </summary>
internal sealed partial class Store
{
    const int FaultsInLog = 100;

    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    const string NotTrimmed = "The journal is not trimmed while settings.yaml is faulty, since its space limit is not known.";

    const string ObservationSubject = "the observation at start";

    /// <summary>What the observation at start measured, which its reports compare with the thresholds in force.</summary>
    (int Entries, double Seconds, double Percent) observed;

    public Store() => (Faulty, Sources, Statements, Texts, TextOf, Tasks, Attachments, Areas) = (faulty, sources, statements, texts, textOf, tasks, attachments, areas);

    /// <summary>The settings in force, which the web view changes while the server runs.</summary>
    public required Settings Settings { get; set; }

    public required string Folder { get; init; }

    /// <summary>The server's address up to its port, such as http://127.0.0.1:48800, for the pages that name the addresses of applications.</summary>
    public string Address { get; init; } = "";

    public ReaderWriterLockSlim Gate { get; private init; } = new(LockRecursionPolicy.NoRecursion);

    /// <summary>The journal's entries read so far, which journal and take_back then need not open again.</summary>
    public JournalCache JournalCache { get; private init; } = new();

    /// <summary>The entries whose files are present but failed their checks, each with the reason.</summary>
    public IReadOnlyDictionary<string, string> Faulty { get; }

    readonly Dictionary<string, string> faulty = new(StringComparer.Ordinal);

    /// <summary>
    /// The file of each faulty entry as the server read it, its own version of a file it never
    /// took in, which a change that finds the file changed outside keeps as the previous content.
    /// </summary>
    public Dictionary<string, byte[]> FaultyContents { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>The sections that the file of each faulty page names, which count as present while it is.</summary>
    public Dictionary<string, List<string>> FaultySections { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>The name of each faulty tag whose file could be read, which no other tag may take while it is faulty.</summary>
    public Dictionary<string, string> FaultyTagNames { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>The names of each faulty term whose file could be read, whose search words no other term's name may come to while it is faulty.</summary>
    public Dictionary<string, IReadOnlyList<string>> FaultyTermNames { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The journal entry of a change that failed and could not be taken back at once, or null.
    /// While it is set, every change first tries to take it back, since the start takes back an
    /// unfinished entry and would otherwise undo the later changes of the same files.
    /// </summary>
    public string? Unfinished { get; set; }

    /// <summary>The backups being packed, each of which gets the files a change touches before the change.</summary>
    public ConcurrentDictionary<Backup, bool> Backups { get; } = new();

    /// <summary>Hands the running backups the file at <paramref name="path"/> in the data folder, before a change replaces or deletes it.</summary>
    public void KeepForBackups(string path)
    {
        foreach (var backup in Backups.Keys)
            backup.Keep(path);
    }

    // Whether the journal was to be trimmed while a backup ran.
    bool trimWaits;

    /// <summary>
    /// Trims the journal where that waited for a backup and none runs any more, under the lock for
    /// writing. A change not taken back yet still needs its entry, so the next change, which takes
    /// it back first, trims then.
    /// </summary>
    public void TrimAfterBackups()
    {
        if (!trimWaits || !Backups.IsEmpty || Unfinished is not null)
            return;
        trimWaits = false;
        Grew(0);
    }

    /// <summary>The SHA-256 of each entry's file as last read or written, faulty ones included, and of each task's history under the history's path.</summary>
    public Dictionary<string, byte[]> Hashes { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>The SHA-256 of settings.yaml as last read or written, or null where it could not be read.</summary>
    public byte[]? SettingsHash { get; set; }

    /// <summary>The files that the changes of the call under way found changed outside the server, which its answer names.</summary>
    public List<FoundOutside> FoundOutside { get; private init; } = [];

    /// <summary>When the server last changed each entry it changed since its start.</summary>
    public Dictionary<string, DateTime> ChangedAt { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>For each identifier, the entries in use whose fields or text name it.</summary>
    public Dictionary<string, HashSet<string>> Referrers { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>The space the data folder takes, estimated from the first change on, in bytes.</summary>
    public long? SpaceTaken { get; set; }

    /// <summary>Whether settings.yaml was faulty at start, which leaves the space limit unknown until the web view writes it anew.</summary>
    public bool SettingsFaulty { get; private set; }

    /// <summary>A faulty settings.yaml as the server read it at start, while it stays so, or null.</summary>
    public byte[]? FaultySettings { get; private set; }

    /// <summary>
    /// Writes the settings the user changed in the web view as one change, which the journal
    /// records with the web view as its originator, and puts them in force at once: the journal
    /// is trimmed to the new space limit, and the reports of crossed thresholds are checked
    /// against the new thresholds; a faulty settings.yaml is whole again. Runs under the lock for
    /// writing, as every change does.
    /// </summary>
    public void PutSettings(Settings settings)
    {
        var change = new Change(this, new Stamp(Stamp.WebView, null, Clock.Now()));
        change.WriteFile(Settings.FileName, Encoding.UTF8.GetBytes(Settings.Text(settings)));
        change.Commit();
        Settings = settings;
        if (SettingsFaulty)
        {
            SettingsFaulty = false;
            FaultySettings = null;
            Reports.RemoveAll(report => (report.Subject == Settings.FileName && report.Change is null) || report.Text == NotTrimmed);
        }
        // The change's own trimming ran under the previous settings, or not at all while the file
        // was faulty, and the reports of crossed thresholds name the previous thresholds.
        Grew(0);
        Journal.CheckReach(Folder, Settings, Reports);
        ReportObservation();
    }

    /// <summary>The server's log, for what a change does beside its answer, such as trimming the journal.</summary>
    public ServerLog? Log { get; init; }

    /// <summary>
    /// Counts the space a change added and trims the journal once the data folder takes more than
    /// the settings allow, as after every change. The first change measures the folder once.
    /// </summary>
    public void Grew(long bytes)
    {
        // A faulty settings.yaml leaves the user's own limit unknown, as at start.
        if (SettingsFaulty)
            return;
        try
        {
            SpaceTaken = SpaceTaken is { } taken ? taken + bytes : Journal.SpaceOf(Folder);
            if (Journal.Limit(Folder, Settings) is not { } limit || SpaceTaken <= limit)
                return;
            // A running backup still packs the journal's oldest days.
            if (!Backups.IsEmpty)
            {
                trimWaits = true;
                return;
            }
            Reports.RemoveAll(report => report.Subject == Journal.FolderName);
            if (Journal.Trim(Folder, Settings, new HashSet<string>(StringComparer.Ordinal), Reports) is { } trimmed)
                Log?.Write(trimmed);
            SpaceTaken = Journal.SpaceOf(Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log?.Write($"The journal could not be trimmed: {e.Message}");
        }
    }

    public Dictionary<string, Origin> Origins { get; private init; } = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, Source> Sources { get; }

    readonly Dictionary<string, Source> sources = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, Statement> Statements { get; }

    readonly Dictionary<string, Statement> statements = new(StringComparer.Ordinal);

    public Dictionary<string, Tag> Tags { get; private init; } = new(StringComparer.Ordinal);

    public Dictionary<string, Term> Terms { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>The names of the terms in use, as the search compares them.</summary>
    public Glossary Glossary { get; private init; } = new();

    public Dictionary<string, Page> Pages { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>Each section of a page that passed its checks, by its identifier, with its page.</summary>
    public Dictionary<string, (Page Page, Section Section)> Sections { get; private init; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The sections each statement stands on, with their pages, ordered by the pages' titles and
    /// by the order of the sections on a page.
    /// </summary>
    public Dictionary<string, List<(Page Page, Section Section)>> Places { get; private init; } = new(StringComparer.Ordinal);

    public List<Report> Reports { get; private init; } = [];

    public SearchIndex Index { get; private init; } = new();

    public IReadOnlyDictionary<string, UserTask> Tasks { get; }

    readonly Dictionary<string, UserTask> tasks = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, Attachment> Attachments { get; }

    readonly Dictionary<string, Attachment> attachments = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, Area> Areas { get; }

    readonly Dictionary<string, Area> areas = new(StringComparer.Ordinal);

    /// <summary>The search index of the tasks and their attachments, apart from that of the knowledge.</summary>
    public SearchIndex TaskIndex { get; private init; } = new();

    /// <summary>The highest number given to a task so far.</summary>
    public int LastNumber { get; set; }

    /// <summary>The attachments of a task, in the order in which they were added.</summary>
    public List<Attachment> AttachmentsOf(string task) => ReferrersOf(task)
        .Select(id => Attachments.GetValueOrDefault(id)).OfType<Attachment>()
        .OrderBy(attachment => attachment.Added.At).ThenBy(attachment => attachment.Id, StringComparer.Ordinal)
        .ToList();

    /// <summary>Where a task stands at the time. The tasks it waits for count as they are, also those the address hides.</summary>
    public TaskStanding StandingOf(UserTask task, DateTime now) => TaskStates.Of(task, now, id => Real.Tasks.GetValueOrDefault(id));

    /// <summary>The search index of the copies' content, apart from the entries' index.</summary>
    public Passages Passages { get; private init; } = new();

    /// <summary>The reads of each statement and topic page since its last check.</summary>
    public Reads Reads { get; private set; } = new();

    /// <summary>The history of the figures that the web view's header shows.</summary>
    public History History { get; private set; } = new();

    /// <summary>
    /// When an entry was last checked, which its reads count from: a statement's latest
    /// assessment, also one that gave its level again, and a page's recorded check. Null for an
    /// entry not checked yet and for one of another kind.
    /// </summary>
    public DateTime? CheckOf(string id) =>
        Statements.TryGetValue(id, out var statement) ? statement.Trust?.Judged.At
        : Pages.TryGetValue(id, out var page) ? page.Check?.Judged.At
        : null;

    /// <summary>
    /// Since when the check of an entry whose subject ages at <paramref name="ages"/> is due: its
    /// last check at <paramref name="checkedAt"/> and the days the settings give its pace, where more
    /// than that many days lie between them and <paramref name="now"/>. Null where the check is not
    /// due, and for an entry without a pace or not checked yet, which time never makes due.
    /// </summary>
    public DateTime? DueSince(string? ages, DateTime? checkedAt, DateTime now)
    {
        if (ages is null || checkedAt is not { } at)
            return null;
        int days = ages == "fast" ? Settings.AgesFast : Settings.AgesSlow;
        return (now - at).TotalDays > days ? at.AddDays(days) : null;
    }

    /// <summary>Since when a statement's check is due, counted from its assessment, or null.</summary>
    public DateTime? DueSince(Statement statement, DateTime now) => DueSince(statement.Trust?.Ages, statement.Trust?.Judged.At, now);

    /// <summary>Since when a page's check is due, counted from its check as a whole, or null.</summary>
    public DateTime? DueSince(Page page, DateTime now) => DueSince(page.Check?.Ages, page.Check?.Judged.At, now);

    /// <summary>The reads of a statement or page since its last check.</summary>
    public int ReadsOf(string id) => Reads.Of(id, CheckOf(id));

    /// <summary>
    /// Counts a read of each statement and page among <paramref name="shown"/>, each once, which an
    /// answer or a page of the web view showed for use. Runs under the lock for reading.
    /// </summary>
    public void CountRead(IEnumerable<string> shown)
    {
        var now = Clock.Now();
        foreach (string id in shown.Distinct(StringComparer.Ordinal).Where(id => !IsHidden(id)))
        {
            if (Statements.ContainsKey(id) || Pages.ContainsKey(id))
                Reads.Add(id, CheckOf(id), now);
        }
    }

    /// <summary>The reading texts, by their identifiers.</summary>
    public IReadOnlyDictionary<string, ReadingText> Texts { get; }

    readonly Dictionary<string, ReadingText> texts = new(StringComparer.Ordinal);

    /// <summary>The reading text of each section or page that has one, by the identifier of the section or the page.</summary>
    public IReadOnlyDictionary<string, string> TextOf { get; }

    readonly Dictionary<string, string> textOf = new(StringComparer.Ordinal);

    public int Count => Origins.Count + Sources.Count + Statements.Count + Tags.Count + Terms.Count + Pages.Count + Texts.Count
        + Tasks.Count + Attachments.Count + Areas.Count;

    [GeneratedRegex(@"^## .* \{#(?<id>sec-[0-9a-hjkmnp-tv-z]{8})\}\r?$", RegexOptions.Multiline)]
    private static partial Regex SectionInFile();

    /// <summary>
    /// Takes back a change a crash interrupted, reads or writes the settings, trims the journal,
    /// reads every entry, the reads since each entry's check and the history of the header's
    /// figures, writing what it did into the log.
    /// </summary>
    public static Store Load(string folder, ServerLog log, string address)
    {
        var clock = Stopwatch.StartNew();
        var reports = new List<Report>();
        Journal.RemoveLeftovers(folder, reports);
        var (takenBack, unfinished) = Journal.Recover(folder, reports);
        foreach (string entry in takenBack)
            log.Write($"Took back the change {entry}, which a crash had interrupted.");

        var (settings, faulty, settingsHash, faultySettings) = ReadSettings(folder, log, reports);
        // A faulty file leaves the user's space limit unknown, and trimming at the starting limit
        // could delete history that the user's own limit keeps.
        if (faulty)
        {
            if (Journal.HasDays(folder))
                reports.Add(new Report(Journal.FolderName, NotTrimmed));
        }
        else if (Journal.Trim(folder, settings, unfinished, reports) is { } trimmed)
            log.Write(trimmed);

        var store = new Store { Settings = settings, Folder = folder, Address = address, Log = log, SettingsFaulty = faulty, SettingsHash = settingsHash, FaultySettings = faultySettings };
        store.Reports.AddRange(reports);
        int ignored = store.ReadEntries(folder);
        store.Reads = Reads.Load(folder, log);
        store.History = History.Load(folder, log);

        log.Write($"Read the data folder {folder} in {clock.Elapsed.TotalSeconds:0.0} s; entries in use: {store.Count}.");
        store.BuildIndex(log, clock);
        foreach (var report in store.Reports.Take(FaultsInLog))
            log.Write($"Reported on {report.Subject}: {report.Text}");
        if (store.Reports.Count > FaultsInLog)
            log.Write($"{store.Reports.Count - FaultsInLog} more reports wait on the list of waiting work.");
        if (ignored > 0)
            log.Write($"Files whose names are no entry's, left alone: {ignored}.");
        store.ReadJournalInBackground();
        return store;
    }

    /// <summary>
    /// Reads every entry of the journal into its cache in the background, so that the start does
    /// not wait for it and a later journal or take_back opens only the entries written since. A call
    /// before it is through reads the entries it still lacks itself. A thread of its own rather than
    /// a task, so that a failure no reason covers ends the server through its handler of unhandled
    /// exceptions, which writes it into the log, rather than vanishing with an unobserved task.
    /// </summary>
    void ReadJournalInBackground() => new Thread(() =>
    {
        var clock = Stopwatch.StartNew();
        long before = GC.GetTotalMemory(forceFullCollection: true);
        try
        {
            int count = Journal.Changes(Folder, JournalCache, gate: Gate).Count();
            // Other calls may allocate meanwhile, so the memory is a close guess rather than an exact figure.
            double megabytes = (GC.GetTotalMemory(forceFullCollection: true) - before) / 1048576.0;
            Log?.Write($"Read the journal's {Tools.Count(count, "change")} in the background in {clock.Elapsed.TotalSeconds:0.0} s; they take about {megabytes:0.0} MB.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log?.Write($"The journal could not be read in the background, so journal and take_back read its entries as they need them: {e.Message}");
        }
    }) { IsBackground = true, Name = "Reading the journal" }.Start();

    /// <summary>
    /// Builds the search index from every entry in use, and the index of the copies' passages, and
    /// observes the start: the entries, the time from the start of reading until both are built,
    /// and the memory both take. A number above its threshold in the settings goes on the list of
    /// waiting work.
    /// </summary>
    void BuildIndex(ServerLog log, Stopwatch sinceReading)
    {
        long before = GC.GetTotalMemory(forceFullCollection: true);
        var clock = Stopwatch.StartNew();
        foreach (var (id, entry) in Origins.Select(pair => (pair.Key, (object)pair.Value))
            .Concat(Sources.Select(pair => (pair.Key, (object)pair.Value)))
            .Concat(Statements.Select(pair => (pair.Key, (object)pair.Value)))
            .Concat(Tags.Select(pair => (pair.Key, (object)pair.Value)))
            .Concat(Terms.Select(pair => (pair.Key, (object)pair.Value)))
            .Concat(Pages.Select(pair => (pair.Key, (object)pair.Value))))
        {
            Index.Set(id, SearchIndex.TextOf(entry));
        }
        foreach (object entry in Tasks.Values.Concat<object>(Attachments.Values))
            TaskIndex.Set(IdOf(entry), SearchIndex.TextOf(entry));
        foreach (var source in Sources.Values)
            Passages.Set(Folder, source);
        clock.Stop();
        double seconds = sinceReading.Elapsed.TotalSeconds;
        long bytes = Math.Max(0, GC.GetTotalMemory(forceFullCollection: true) - before);
        long memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        double percent = memory > 0 ? 100.0 * bytes / memory : 0;
        log.Write($"Built the search index in {clock.Elapsed.TotalSeconds:0.0} s; it takes {bytes / 1e6:0.0} MB, {percent:0.00} % of the memory.");
        observed = (Count, seconds, percent);
        ReportObservation();
    }

    /// <summary>
    /// Puts each number of the observation at start that is above its threshold in the settings on
    /// the list of waiting work, in place of the reports of an earlier check, so that a threshold
    /// changed in the web view applies at once.
    /// </summary>
    void ReportObservation()
    {
        Reports.RemoveAll(report => report.Subject == ObservationSubject);
        var (entries, seconds, percent) = observed;
        if (entries > Settings.ObservationEntries)
            Reports.Add(new Report(ObservationSubject, $"The store holds {entries} entries, more than the {Settings.ObservationEntries} that settings.yaml sets as the threshold."));
        if (seconds > Settings.ObservationStartSeconds)
            Reports.Add(new Report(ObservationSubject, $"Reading the data folder and building the search index took {seconds:0.0} s, longer than the {Settings.ObservationStartSeconds} s that settings.yaml sets as the threshold."));
        if (percent > Settings.ObservationMemoryPercent)
            Reports.Add(new Report(ObservationSubject, $"The search index takes {percent:0.00} % of the memory, more than the {Settings.ObservationMemoryPercent} % that settings.yaml sets as the threshold."));
    }

    /// <summary>
    /// The settings; whether settings.yaml was faulty, so that the starting values stand in; the
    /// SHA-256 of the file as read or written, null where it could not be read; and a faulty
    /// file's content.
    /// </summary>
    static (Settings Settings, bool Faulty, byte[]? Hash, byte[]? FaultyContent) ReadSettings(string folder, ServerLog log, List<Report> reports)
    {
        string path = Path.Combine(folder, Settings.FileName);
        if (!File.Exists(path))
        {
            byte[] starting = Encoding.UTF8.GetBytes(Settings.StartingText);
            SafeFile.Write(path, starting);
            log.Write($"Wrote {Settings.FileName} with the starting values.");
            return (Settings.Starting, false, SHA256.HashData(starting), null);
        }
        byte[]? bytes = null;
        try
        {
            bytes = File.ReadAllBytes(path);
            return (Settings.Parse(Decode(bytes)), false, SHA256.HashData(bytes), null);
        }
        catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            // What each address may show never falls back to everything because of a fault in the file.
            var fallback = Settings.WithAccessOf(bytes is null || e is DecoderFallbackException ? null : Decode(bytes));
            string unread = !fallback.AccessUnread ? ""
                : fallback.Applications.Count > 0 ? " What /mcp may show cannot be read, so where the store has kinds of protection, it shows only what is free, until the user saves the settings in the web view."
                : " What the addresses may show cannot be read, so where the store has kinds of protection, /mcp shows only what is free and no application's address answers, until the user saves the settings in the web view.";
            reports.Add(new Report(Settings.FileName, $"{e.Message} The starting values apply.{unread}"));
            return (fallback, true, bytes is null ? null : SHA256.HashData(bytes), bytes);
        }
    }

    /// <summary>
    /// Reads every entry's file. An identifier counts as naming an existing entry while the file it
    /// names is present, faulty or not, so that a faulty file stays out alone and takes no entry
    /// that refers to it along. Returns how many files it ignored, whose names are no entry's.
    /// </summary>
    int ReadEntries(string folder)
    {
        int ignored = 0;
        var files = new Dictionary<string, (Kind Kind, string Path)>(StringComparer.Ordinal);
        var contents = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var histories = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var kind in Ids.KindsWithFiles)
        {
            string kindFolder = Path.Combine(folder, Ids.Folder(kind));
            if (!Directory.Exists(kindFolder))
                continue;
            foreach (string path in Directory.EnumerateFiles(kindFolder))
            {
                string name = Path.GetFileName(path);
                string stem = name[..(name.IndexOf('.') is var dot and >= 0 ? dot : name.Length)];
                if (Ids.KindOf(stem) != kind)
                    ignored++;
                else if (name == stem + ".md")
                    files[stem] = (kind, path);
                else if (kind == Kind.Task && name == stem + Ids.HistorySuffix)
                    histories[stem] = path;
                else if (kind is Kind.Source or Kind.Attachment || (kind == Kind.Text && DiagramNames(stem).Contains(name)))
                    (contents.TryGetValue(stem, out var list) ? list : contents[stem] = []).Add(name);
                else
                    ignored++;
            }
        }

        var present = files.Keys.ToHashSet(StringComparer.Ordinal);
        var parsed = new Dictionary<string, object>(StringComparer.Ordinal);
        var sectionsInFiles = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var (id, (kind, path)) in files)
        {
            byte[]? bytes = null;
            try
            {
                bytes = File.ReadAllBytes(path);
                Hashes[id] = SHA256.HashData(bytes);
                string text = Decode(bytes);
                if (kind == Kind.Page)
                {
                    var sections = SectionInFile().Matches(text).Select(section => section.Groups["id"].Value).ToList();
                    sectionsInFiles[id] = sections;
                    present.UnionWith(sections);
                }
                parsed[id] = kind switch
                {
                    Kind.Origin => EntryReader.Origin(id, text),
                    Kind.Source => EntryReader.Source(id, text),
                    Kind.Statement => EntryReader.Statement(id, text),
                    Kind.Tag => EntryReader.Tag(id, text),
                    Kind.Term => EntryReader.Term(id, text),
                    Kind.Text => EntryReader.Text(id, text),
                    Kind.Area => EntryReader.Area(id, text),
                    Kind.Task => EntryReader.Task(id, text, histories.TryGetValue(id, out string? history) ? HistoryIn(id, history) : null),
                    Kind.Attachment => EntryReader.Attachment(id, text),
                    _ => EntryReader.Page(id, text),
                };
            }
            catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                Fault(id, e is DecoderFallbackException ? "The file is not valid UTF-8." : e.Message, bytes);
            }
        }

        foreach (var (id, names) in contents)
        {
            if (!files.ContainsKey(id))
            {
                foreach (string name in names)
                {
                    Reports.Add(Ids.KindOf(id) switch
                    {
                        Kind.Text => new Report($"{Ids.Folder(Kind.Text)}/{name}", "A diagram lies here without its reading text."),
                        Kind.Attachment => new Report($"{Ids.Folder(Kind.Attachment)}/{name}", "The content of an attachment lies here without the attachment's description."),
                        _ => new Report($"{Ids.Folder(Kind.Source)}/{name}", "The content of a copy lies here without the copy's description."),
                    });
                }
            }
            else if (parsed.GetValueOrDefault(id) is Source source)
            {
                if (!source.IsCopy)
                    Fault(id, $"A reference has no content, but {names[0]} lies beside it.");
                else if (names.Count > 1)
                    Fault(id, $"The copy has {names.Count} files of content beside it: {string.Join(", ", names)}.");
                else
                    parsed[id] = source with { ContentFile = names[0] };
            }
            else if (parsed.GetValueOrDefault(id) is Attachment attachment)
            {
                if (names.Count > 1)
                    Fault(id, $"The attachment has {names.Count} files of content beside it: {string.Join(", ", names)}.");
                else
                    parsed[id] = attachment with { ContentFile = names[0] };
            }
        }
        foreach (var (id, _) in histories.Where(history => !files.ContainsKey(history.Key)))
            Reports.Add(new Report(Ids.HistoryFileOf(id), "The history of a task lies here without the task."));

        foreach (var (id, entry) in parsed.ToList())
        {
            string? missing = References(entry).FirstOrDefault(reference => !present.Contains(reference));
            if (missing is not null)
                Fault(id, $"It names {missing}, which does not exist.");
        }

        var duplicateNames = parsed.Values.OfType<Tag>().GroupBy(tag => tag.Name, StringComparer.Ordinal).Where(group => group.Count() > 1);
        foreach (var group in duplicateNames)
        {
            foreach (var tag in group)
                Fault(tag.Id, $"The name {group.Key} belongs to more than one tag: {string.Join(", ", group.Select(other => other.Id).Order(StringComparer.Ordinal))}.");
        }
        // Of two areas of one name and two tasks of one number, the one whose identifier sorts later
        // fails, so that the earlier one stays in use.
        foreach (var group in parsed.Values.OfType<Area>().GroupBy(area => area.Name, StringComparer.OrdinalIgnoreCase).Where(group => group.Count() > 1).ToList())
        {
            var ordered = group.OrderBy(area => area.Id, StringComparer.Ordinal).ToList();
            foreach (var later in ordered.Skip(1))
                Fault(later.Id, $"Its name {later.Name} belongs to {ordered[0].Id} already, whose identifier sorts first.");
        }
        foreach (var group in parsed.Values.OfType<UserTask>().GroupBy(task => task.Number).Where(group => group.Count() > 1).ToList())
        {
            var ordered = group.OrderBy(task => task.Id, StringComparer.Ordinal).ToList();
            foreach (var later in ordered.Skip(1))
                Fault(later.Id, $"Its number {later.Number} belongs to {ordered[0].Id} already, whose identifier sorts first.");
        }
        // Of two terms whose names come to the same search words, the one whose identifier sorts
        // later fails, so that the earlier one stays in use.
        var firstWithKey = new Dictionary<string, (string Term, string Name)>(StringComparer.Ordinal);
        foreach (var term in parsed.Values.OfType<Term>().OrderBy(term => term.Id, StringComparer.Ordinal).ToList())
        {
            string? collision = null;
            foreach (string name in term.AllNames)
            {
                string key = Glossary.Key(name);
                if (firstWithKey.TryGetValue(key, out var first))
                    collision ??= $"Its name {name} comes to the same search words as {first.Name}, a name of {first.Term}, whose identifier sorts first.";
                else
                    firstWithKey[key] = (term.Id, name);
            }
            if (collision is not null)
                Fault(term.Id, collision);
        }
        // Of two reading texts of the same section or page, the one whose identifier sorts later
        // fails, so that the earlier one stays in use.
        foreach (var group in parsed.Values.OfType<ReadingText>().GroupBy(reading => reading.Of, StringComparer.Ordinal).Where(group => group.Count() > 1).ToList())
        {
            var ordered = group.OrderBy(reading => reading.Id, StringComparer.Ordinal).ToList();
            foreach (var later in ordered.Skip(1))
                Fault(later.Id, $"{group.Key} has a reading text already: {ordered[0].Id}, whose identifier sorts first.");
        }
        var duplicateSections = parsed.Values.OfType<Page>()
            .SelectMany(page => page.Sections.Select(section => (Page: page, section.Id)))
            .GroupBy(pair => pair.Id, StringComparer.Ordinal)
            .Where(group => group.Count() > 1);
        foreach (var group in duplicateSections)
        {
            foreach (var (page, _) in group)
                Fault(page.Id, $"The section {group.Key} stands on more than one page: {string.Join(", ", group.Select(pair => pair.Page.Id).Order(StringComparer.Ordinal))}.");
        }

        foreach (var (id, cycle) in SupportingCycles(parsed.Values.OfType<Statement>()))
            Fault(id, $"Its supporting evidence closes a cycle through {string.Join(", ", cycle)}.");

        foreach (var entry in parsed.Values)
        {
            switch (entry)
            {
                case Origin origin: Origins[origin.Id] = origin; break;
                case Source source: sources[source.Id] = source; break;
                case Statement statement: statements[statement.Id] = statement; break;
                case Tag tag: Tags[tag.Id] = tag; break;
                case Term term:
                    Terms[term.Id] = term;
                    Glossary.Set(term);
                    break;
                case Page page:
                    Pages[page.Id] = page;
                    foreach (var section in page.Sections)
                        Sections[section.Id] = (page, section);
                    break;
                case ReadingText reading:
                    texts[reading.Id] = reading;
                    textOf[reading.Of] = reading.Id;
                    break;
                case UserTask task: tasks[task.Id] = task; break;
                case Attachment attachment: attachments[attachment.Id] = attachment; break;
                case Area area: areas[area.Id] = area; break;
            }
        }

        foreach (var page in Pages.Values.OrderBy(page => page.Title, StringComparer.OrdinalIgnoreCase).ThenBy(page => page.Id, StringComparer.Ordinal))
        {
            foreach (var section in page.Sections)
            {
                foreach (string statement in section.Statements.Distinct(StringComparer.Ordinal).Where(Statements.ContainsKey))
                    (Places.TryGetValue(statement, out var places) ? places : Places[statement] = []).Add((page, section));
            }
        }
        foreach (var entry in parsed.Values)
            AddReferences(entry);
        foreach (string id in Faulty.Keys)
        {
            if (sectionsInFiles.TryGetValue(id, out var sections))
                FaultySections[id] = sections;
        }
        LastNumber = TaskNumbers.Load(folder, Tasks.Values, FaultyContents);
        return ignored;

        string HistoryIn(string id, string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            Hashes[Ids.HistoryFileOf(id)] = SHA256.HashData(bytes);
            return Decode(bytes);
        }

        void Fault(string id, string reason, byte[]? read = null)
        {
            if (parsed.GetValueOrDefault(id) is Tag tag)
                FaultyTagNames[id] = tag.Name;
            if (parsed.GetValueOrDefault(id) is Term term)
                FaultyTermNames[id] = term.AllNames;
            parsed.Remove(id);
            faulty[id] = reason;
            Reports.Add(new Report(Ids.FileOf(id), reason));
            // A file that passed its own checks and failed those across files is read once more,
            // its hash with it, since only the few faulty files are kept. Where that read fails, the
            // server holds no version of the file, and drops its hash, so that a change does not
            // compare the file, as with one it could not read at all.
            if (read is null && files.TryGetValue(id, out var file))
            {
                try
                {
                    read = File.ReadAllBytes(file.Path);
                    Hashes[id] = SHA256.HashData(read);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    Hashes.Remove(id);
                }
            }
            if (read is not null)
                FaultyContents[id] = read;
        }
    }

    /// <summary>A file's text; a byte order mark, which the format does not write, is passed over.</summary>
    static string Decode(byte[] bytes) =>
        bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? StrictUtf8.GetString(bytes, 3, bytes.Length - 3) : StrictUtf8.GetString(bytes);

    public static string IdOf(object entry) => entry switch
    {
        Origin origin => origin.Id,
        Source source => source.Id,
        Statement statement => statement.Id,
        Tag tag => tag.Id,
        Term term => term.Id,
        Page page => page.Id,
        ReadingText reading => reading.Id,
        UserTask task => task.Id,
        Attachment attachment => attachment.Id,
        Area area => area.Id,
        _ => throw new ArgumentException($"{entry.GetType().Name} is no entry.", nameof(entry)),
    };

    /// <summary>The entry in use with the identifier, or null.</summary>
    public object? Entry(string id) =>
        Origins.TryGetValue(id, out var origin) ? origin
        : Sources.TryGetValue(id, out var source) ? source
        : Statements.TryGetValue(id, out var statement) ? statement
        : Tags.TryGetValue(id, out var tag) ? tag
        : Terms.TryGetValue(id, out var term) ? term
        : Pages.TryGetValue(id, out var page) ? page
        : Texts.TryGetValue(id, out var reading) ? reading
        : Tasks.TryGetValue(id, out var task) ? task
        : Attachments.TryGetValue(id, out var attachment) ? attachment
        : Areas.TryGetValue(id, out var area) ? area
        : null;

    /// <summary>
    /// Whether an identifier names an existing entry: one in use, a faulty one whose file is
    /// present, or a section of a page in use or named by a faulty page's file.
    /// </summary>
    public bool Exists(string id) =>
        Entry(id) is not null || Faulty.ContainsKey(id) || Sections.ContainsKey(id)
        || FaultySections.Values.Any(sections => sections.Contains(id));

    /// <summary>The entries in use that name the identifier.</summary>
    public IReadOnlyCollection<string> ReferrersOf(string id) =>
        Referrers.TryGetValue(id, out var referrers) ? referrers : [];

    /// <summary>The sources in use that the source <paramref name="id"/> replaces, by their titles.</summary>
    public List<Source> SourcesReplacedBy(string id) => ReferrersOf(id)
        .Select(referrer => Sources.GetValueOrDefault(referrer)).OfType<Source>()
        .Where(source => source.ReplacedBy?.Id == id)
        .OrderBy(source => source.Title, StringComparer.OrdinalIgnoreCase).ThenBy(source => source.Id, StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Whether the source <paramref name="other"/> replaces the source <paramref name="id"/>,
    /// directly or over the sources between them, so that <paramref name="id"/> cannot replace it
    /// in turn.
    /// </summary>
    public bool IsReplacedInTurn(string id, string other) => IsReplacedInTurn(id, other, source => Sources.GetValueOrDefault(source));

    /// <summary>The same over the sources that <paramref name="source"/> gives, such as those a change would leave.</summary>
    public static bool IsReplacedInTurn(string id, string other, Func<string, Source?> source)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (string? next = id; next is not null && seen.Add(next); next = source(next)?.ReplacedBy?.Id)
        {
            if (next == other)
                return true;
        }
        return false;
    }

    /// <summary>A source's or a statement's version, or null for an entry of another kind or none in use.</summary>
    public int? VersionOf(string id) =>
        Sources.TryGetValue(id, out var source) ? source.Read.Version
        : Statements.TryGetValue(id, out var statement) ? statement.Version
        : null;

    /// <summary>
    /// The state a sealed value covers: the entry's file as last read or written, and for a
    /// statement the versions of the entries it rests on, so that an assessment records the
    /// versions the model saw. Null where the file could not be read.
    /// </summary>
    public byte[]? StateOf(string id)
    {
        // A sealed value fits at every address, whatever each of them shows.
        if (real is not null)
            return real.StateOf(id);
        if (!Hashes.TryGetValue(id, out var hash))
            return null;
        // A task's value covers its history, so that no entry of another model joins it unseen.
        if (Ids.KindOf(id) == Kind.Task)
            return Hashes.TryGetValue(Ids.HistoryFileOf(id), out var history) ? [.. hash, .. history] : hash;
        // A reading text's value covers the statements it names as they stand, so that a check
        // records no statement that changed after the checker read it.
        if (Texts.TryGetValue(id, out var reading))
            return [.. hash, .. Encoding.UTF8.GetBytes(string.Join(",", reading.RestsOn.Select(basis => BasisNow(basis.Id) is { } now ? $"{now.Id}:{now.Version}:{now.Level}" : basis.Id)))];
        if (!Statements.TryGetValue(id, out var statement) || statement.Evidence.Count == 0)
            return hash;
        string inputs = string.Join(",", statement.Evidence.Select(evidence => $"{evidence.Id}:{VersionOf(evidence.Id)}"));
        return [.. hash, .. Encoding.UTF8.GetBytes(inputs)];
    }

    /// <summary>
    /// Takes an entry that a change wrote into memory, in place of what the store held under its
    /// identifier, faulty or not: the entry itself, the sections of a page, the places of the
    /// statements a page holds, the references, the search index and the file's hash, with that of
    /// a task's history, <paramref name="history"/>, where it has one.
    /// </summary>
    public void Apply(object entry, byte[] hash, byte[]? history, DateTime at)
    {
        string id = IdOf(entry);
        if (Ids.KindOf(id) == Kind.Tag)
            kinds = null;
        var before = Entry(id);
        if (before is not null)
            RemoveReferences(before);
        if (faulty.Remove(id))
            Reports.RemoveAll(report => report.Subject == Ids.FileOf(id) && report.Change is null);
        FaultyContents.Remove(id);
        FaultySections.Remove(id);
        FaultyTagNames.Remove(id);
        FaultyTermNames.Remove(id);

        // A statement's own places are refreshed as well, since a page of the same change that
        // places it may be taken in before it.
        var placed = new HashSet<string>(StringComparer.Ordinal);
        if (entry is Statement)
            placed.Add(id);
        if (before is Page old)
        {
            foreach (var section in old.Sections)
            {
                // A section that the same change moved to another page belongs to that page already.
                if (Sections.TryGetValue(section.Id, out var place) && place.Page.Id == id)
                    Sections.Remove(section.Id);
                placed.UnionWith(section.Statements);
            }
        }
        switch (entry)
        {
            case Origin origin: Origins[id] = origin; break;
            case Source source: sources[id] = source; break;
            case Statement statement: statements[id] = statement; break;
            case Tag tag: Tags[id] = tag; break;
            case Term term:
                Terms[id] = term;
                Glossary.Set(term);
                break;
            case Page page:
                Pages[id] = page;
                foreach (var section in page.Sections)
                {
                    Sections[section.Id] = (page, section);
                    placed.UnionWith(section.Statements);
                }
                break;
            case ReadingText reading:
                if (before is ReadingText earlier && TextOf.GetValueOrDefault(earlier.Of) == id)
                    textOf.Remove(earlier.Of);
                texts[id] = reading;
                textOf[reading.Of] = id;
                break;
            case UserTask task:
                tasks[id] = task;
                // A task restored may bear a number that was not known while its file was damaged.
                LastNumber = Math.Max(LastNumber, task.Number);
                break;
            case Attachment attachment: attachments[id] = attachment; break;
            case Area area: areas[id] = area; break;
        }
        AddReferences(entry);
        RefreshPlaces(placed);
        Hashes[id] = hash;
        if (history is not null)
            Hashes[Ids.HistoryFileOf(id)] = history;
        else if (entry is UserTask)
            Hashes.Remove(Ids.HistoryFileOf(id));
        ChangedAt[id] = at;
        // Tasks have an index of their own, so that the knowledge keeps its ranking.
        if (entry is UserTask or Attachment)
            TaskIndex.Set(id, SearchIndex.TextOf(entry));
        // A reading text restates its statements, which search finds already, and tasks lists the areas.
        else if (entry is not (ReadingText or Area))
            Index.Set(id, SearchIndex.TextOf(entry));
        if (entry is Source written)
            Passages.Set(Folder, written);
        else
            Passages.Remove(id);
    }

    /// <summary>
    /// Takes an entry that a change deleted out of memory, in use or faulty: the entry itself, the
    /// sections of a page that are still its own, the places of the statements it held, its
    /// references, its reports, its search index entry and its file's hash.
    /// </summary>
    public void Remove(string id, DateTime at)
    {
        if (Ids.KindOf(id) == Kind.Tag)
            kinds = null;
        var placed = new HashSet<string>(StringComparer.Ordinal);
        if (Entry(id) is { } before)
        {
            RemoveReferences(before);
            switch (before)
            {
                case Origin: Origins.Remove(id); break;
                case Source: sources.Remove(id); break;
                case Statement: statements.Remove(id); placed.Add(id); break;
                case Tag: Tags.Remove(id); break;
                case Term:
                    Terms.Remove(id);
                    Glossary.Remove(id);
                    break;
                case Page page:
                    Pages.Remove(id);
                    foreach (var section in page.Sections)
                    {
                        // A section that the same change moved to another page belongs to that page already.
                        if (Sections.TryGetValue(section.Id, out var place) && place.Page.Id == id)
                            Sections.Remove(section.Id);
                        placed.UnionWith(section.Statements);
                    }
                    break;
                case ReadingText reading:
                    texts.Remove(id);
                    if (TextOf.GetValueOrDefault(reading.Of) == id)
                        textOf.Remove(reading.Of);
                    break;
                case UserTask: tasks.Remove(id); break;
                case Attachment: attachments.Remove(id); break;
                case Area: areas.Remove(id); break;
            }
        }
        if (faulty.Remove(id))
            Reports.RemoveAll(report => report.Subject == Ids.FileOf(id) && report.Change is null);
        FaultyContents.Remove(id);
        FaultySections.Remove(id);
        FaultyTagNames.Remove(id);
        FaultyTermNames.Remove(id);
        Hashes.Remove(id);
        if (Ids.KindOf(id) == Kind.Task)
            Hashes.Remove(Ids.HistoryFileOf(id));
        ChangedAt[id] = at;
        Index.Remove(id);
        TaskIndex.Remove(id);
        Passages.Remove(id);
        RefreshPlaces(placed);
    }

    /// <summary>The sections the statements stand on, ordered by the pages' titles and by the order of the sections on a page.</summary>
    void RefreshPlaces(IEnumerable<string> statements)
    {
        foreach (string statement in statements)
        {
            var places = ReferrersOf(statement)
                .Where(Pages.ContainsKey)
                .Select(id => Pages[id])
                .OrderBy(page => page.Title, StringComparer.OrdinalIgnoreCase)
                .ThenBy(page => page.Id, StringComparer.Ordinal)
                .SelectMany(page => page.Sections.Where(section => section.Statements.Contains(statement)).Select(section => (page, section)))
                .ToList();
            if (places.Count > 0 && Statements.ContainsKey(statement))
                Places[statement] = places;
            else
                Places.Remove(statement);
        }
    }

    void AddReferences(object entry)
    {
        string id = IdOf(entry);
        foreach (string target in References(entry).Concat(Protecting(entry)))
            (Referrers.TryGetValue(target, out var referrers) ? referrers : Referrers[target] = new(StringComparer.Ordinal)).Add(id);
    }

    void RemoveReferences(object entry)
    {
        string id = IdOf(entry);
        foreach (string target in References(entry).Concat(Protecting(entry)))
        {
            if (Referrers.TryGetValue(target, out var referrers) && referrers.Remove(id) && referrers.Count == 0)
                Referrers.Remove(target);
        }
    }

    /// <summary>
    /// The identifiers an entry names: a source's origin, the source above it and the one that
    /// replaces it, a statement's evidence and tags, a page's statements and links, and the
    /// section or page a reading text belongs to, a task's area and tags, what it refers to and the
    /// tasks it waits for, and the task of an attachment. The statements a reading text names are left
    /// out, since a change of them makes the text stale rather than faulty, and a reading text
    /// keeps no statement from being deleted.
    /// </summary>
    public static IEnumerable<string> References(object entry) => entry switch
    {
        Source source => new[] { source.OriginId, source.PartOf, source.ReplacedBy?.Id }.OfType<string>(),
        Statement statement => statement.Evidence.Select(evidence => evidence.Id).Concat(statement.Tags),
        Page page => page.Sections.SelectMany(section => section.Statements).Concat(page.Links),
        ReadingText reading => [reading.Of],
        UserTask task => task.Tags.Concat(task.RefersTo).Concat(task.Rests?.Tasks ?? []).Concat(task.AreaId is { } area ? [area] : []),
        Attachment attachment => [attachment.Of],
        _ => [],
    };

    /// <summary>
    /// The kinds of protection that apply to an entry. They count as references of it, so that a
    /// kind's entries are found, but not among those that make a file faulty where they name
    /// nothing, since a kind lost must not take every entry it protects out of use.
    /// </summary>
    static IEnumerable<string> Protecting(object entry) => ProtectionOf(entry).Where(answer => answer.Applies).Select(answer => answer.Kind);

    /// <summary>A statement as a reading text names it now, with its version and level, or null for one not in use.</summary>
    public Basis? BasisNow(string id) =>
        Statements.TryGetValue(id, out var statement) ? new Basis(id, statement.Version, statement.Trust?.Level ?? "unassessed") : null;

    /// <summary>
    /// What makes a reading text stale, each on its own: a statement it names that changed its
    /// text, its trust level or left the store, and for a section's text a change of the section's
    /// list of statements. Empty where the text is current. A pending check alone changes nothing.
    /// </summary>
    public List<string> Staleness(ReadingText reading)
    {
        var reasons = new List<string>();
        foreach (var basis in reading.RestsOn)
        {
            if (BasisNow(basis.Id) is not { } now)
                reasons.Add($"{basis.Id} is no longer in the store");
            else if (now.Version != basis.Version)
                reasons.Add($"{basis.Id} now v{now.Version}, written on v{basis.Version}");
            else if (now.Level != basis.Level)
                reasons.Add($"{basis.Id} now {now.Level}, written on {basis.Level}");
        }
        if (reading.Statements is { } listed && Sections.TryGetValue(reading.Of, out var place)
            && !place.Section.Statements.SequenceEqual(listed, StringComparer.Ordinal))
        {
            reasons.Add("the section's statements changed");
        }
        return reasons;
    }

    /// <summary>The reading text that shows for a section or page: one that is checked and current, or null.</summary>
    public ReadingText? ShownText(string subject) =>
        TextOf.TryGetValue(subject, out var id) && Texts.TryGetValue(id, out var reading) && reading.Check is not null && Staleness(reading).Count == 0
            ? reading
            : null;

    /// <summary>The translation of a reading text into the language, or null where it has none.</summary>
    public static Translation? TranslationOf(ReadingText reading, Language language) =>
        reading.Translation is { } translation && translation.Language == language.Code ? translation : null;

    /// <summary>
    /// Whether a reading text that shows waits for its translation into the settings' reading
    /// language; never where that is English, the language every text is written in.
    /// </summary>
    public bool WaitsForTranslation(ReadingText reading) =>
        Settings.ReadingLanguage != Languages.English && TranslationOf(reading, Settings.ReadingLanguage) is null
        && reading.Check is not null && Staleness(reading).Count == 0;

    /// <summary>
    /// What of a page's title, a section's heading and the text under it, or a term waits for its
    /// version in the settings' reading language, as a list names it, or null where nothing does.
    /// </summary>
    public string? HeadingWaits(string subject)
    {
        var language = Settings.ReadingLanguage;
        return Pages.TryGetValue(subject, out var page) ? (page.TitleIsIn(language) ? null : "the title")
            : Terms.TryGetValue(subject, out var term) ? (term.IsIn(language) ? null : "the name and the explanation")
            : !Sections.TryGetValue(subject, out var place) || place.Section.IsIn(language) ? null
            : place.Section.Text.Length == 0 ? "the heading" : "the heading and the text under it";
    }

    /// <summary>
    /// The path of a reading text's diagram within the data folder, such as texts/txt-4k8m2q7w.svg,
    /// or of the one with labels in another language, such as texts/txt-4k8m2q7w.de.svg.
    /// </summary>
    public static string DiagramOf(string id, Language? language = null) =>
        $"{Ids.Folder(Kind.Text)}/{id}{(language is null || language == Languages.English ? "" : $".{language.Code}")}.svg";

    /// <summary>Whether a reading text has a diagram beside its file, or one with labels in the language.</summary>
    public bool HasDiagram(string id, Language? language = null) => File.Exists(Path.Combine(Folder, DiagramOf(id, language)));

    // The names of the files that can hold a reading text's diagram, in English or translated.
    static IEnumerable<string> DiagramNames(string id) => Languages.All.Select(language => Path.GetFileName(DiagramOf(id, language)));

    /// <summary>
    /// The statements whose supporting evidence closes a cycle, each with the cycle's statements:
    /// every statement of a strongly connected group of the graph of support, found with Tarjan's
    /// algorithm without recursion, so that a long chain of statements cannot exhaust the stack.
    /// </summary>
    public static IEnumerable<(string Id, List<string> Cycle)> SupportingCycles(IEnumerable<Statement> statements)
    {
        var byId = statements.ToDictionary(statement => statement.Id, StringComparer.Ordinal);
        var supports = byId.ToDictionary(
            pair => pair.Key,
            pair => pair.Value.Evidence
                .Where(evidence => evidence.Relation == "supports" && byId.ContainsKey(evidence.Id))
                .Select(evidence => evidence.Id)
                .ToList(),
            StringComparer.Ordinal);

        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        var lowest = new Dictionary<string, int>(StringComparer.Ordinal);
        var onStack = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        var cycles = new List<(string, List<string>)>();
        foreach (string start in supports.Keys)
        {
            if (order.ContainsKey(start))
                continue;
            var work = new Stack<(string Id, int Next)>();
            work.Push((start, 0));
            order[start] = lowest[start] = order.Count;
            stack.Push(start);
            onStack.Add(start);
            while (work.Count > 0)
            {
                var (id, next) = work.Pop();
                if (next < supports[id].Count)
                {
                    work.Push((id, next + 1));
                    string target = supports[id][next];
                    if (!order.ContainsKey(target))
                    {
                        order[target] = lowest[target] = order.Count;
                        stack.Push(target);
                        onStack.Add(target);
                        work.Push((target, 0));
                    }
                    else if (onStack.Contains(target))
                        lowest[id] = Math.Min(lowest[id], order[target]);
                    continue;
                }
                if (work.Count > 0)
                    lowest[work.Peek().Id] = Math.Min(lowest[work.Peek().Id], lowest[id]);
                if (lowest[id] != order[id])
                    continue;
                var group = new List<string>();
                string member;
                do
                {
                    member = stack.Pop();
                    onStack.Remove(member);
                    group.Add(member);
                }
                while (member != id);
                if (group.Count > 1 || supports[id].Contains(id))
                {
                    group.Sort(StringComparer.Ordinal);
                    cycles.AddRange(group.Select(statement => (statement, group)));
                }
            }
        }
        return cycles;
    }
}
