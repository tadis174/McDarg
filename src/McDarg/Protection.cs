using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace McDarg;

/// <summary>
/// Whether a kind of protection applies to an entry, as a model judged it. <see cref="Outdated"/>
/// says that the entry's text changed since, so that the kind is open again and the answer stays
/// as a hint only.
/// </summary>
internal sealed record ProtectionAnswer(string Kind, bool Applies, bool Outdated, Stamp Judged);

/// <summary>
/// What an address shows: everything where <see cref="Admitted"/> is null, or else the entries
/// for which every kind of protection it does not admit is judged and does not apply.
/// </summary>
internal sealed record Access(IReadOnlySet<string>? Admitted)
{
    public bool Restricted => Admitted is not null;
}

/// <summary>
/// The application a request comes from, by the address it uses: none for /mcp, a name for
/// /mcp/&lt;name&gt;. Every request sets it before a tool runs; a tool that finds it unset fails, so
/// that no way of calling one shows everything by accident.
/// </summary>
internal sealed class Viewer
{
    bool known;
    string? application;

    public void Set(string? name) => (known, application) = (true, name);

    /// <summary>What the request may see by the settings in force, or null for an application they do not name.</summary>
    public Access? In(Store store)
    {
        if (!known)
            throw new InvalidOperationException("The request's address is not known, so nothing is shown.");
        if (application is null)
            return new Access(store.McpShows?.ToHashSet(StringComparer.Ordinal));
        return store.Settings.Applications.TryGetValue(application, out var kinds)
            ? new Access(kinds.ToHashSet(StringComparer.Ordinal))
            : null;
    }

    /// <summary>The refusal for an address whose application the settings do not name.</summary>
    public string Unknown => $"McDarg knows no application {application}. The user adds it in the web view's settings, or gives your program its right address.";
}

/// <summary>A change that would touch an entry the request's address does not show, or a kind of protection it does not admit.</summary>
internal sealed class ProtectedException(string message) : Exception(message);

/// <summary>
/// Entries as a restricted address sees them: a visible one as it is, a hidden one as a stand-in
/// without title or content, or, where <paramref name="stand"/> gives null, not at all. It looks
/// into the store at each call, so that it also shows what a change just wrote.
/// </summary>
internal sealed class Masked<T>(IReadOnlyDictionary<string, T> all, Func<T, T?> stand) : IReadOnlyDictionary<string, T> where T : class
{
    public bool TryGetValue(string key, [MaybeNullWhen(false)] out T value)
    {
        value = all.TryGetValue(key, out var held) ? stand(held) : null;
        return value is not null;
    }

    public T this[string key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException(key);

    public bool ContainsKey(string key) => TryGetValue(key, out _);

    public IEnumerable<T> Values => this.Select(pair => pair.Value);

    public IEnumerable<string> Keys => this.Select(pair => pair.Key);

    public int Count => this.Count();

    public IEnumerator<KeyValuePair<string, T>> GetEnumerator()
    {
        foreach (var (key, held) in all)
        {
            if (stand(held) is { } value)
                yield return new(key, value);
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// The part of the store that applies the kinds of protection. A restricted address works on a view
/// of the store, in which a hidden entry has neither title nor content, so that no tool can show
/// what it holds.
/// </summary>
internal sealed partial class Store
{
    readonly Store? real;
    readonly Access? access;

    /// <summary>The store itself, also from a view of it.</summary>
    public Store Real => real ?? this;

    /// <summary>Whether this is the view of a restricted address.</summary>
    public bool Restricted => access is not null;

    /// <summary>The store as an address sees it: itself where the address shows everything, or else a view.</summary>
    public Store As(Access access) => access.Restricted ? new Store(Real, access) : Real;

    IReadOnlyList<(string Id, DateTime Since)>? kinds;

    /// <summary>
    /// The kinds of protection, each with the time from which answers count. A faulty tag that may
    /// be a kind counts as one that no entry has an answer for, so that its fault hides entries
    /// rather than showing them.
    /// </summary>
    IReadOnlyList<(string Id, DateTime Since)> Kinds => Real.kinds ??=
    [
        .. Real.Tags.Values.Where(tag => tag.Protects is not null).OrderBy(tag => tag.Name, StringComparer.Ordinal).Select(tag => (tag.Id, tag.Protects!.At)),
        .. Real.faulty.Keys.Where(id => Ids.KindOf(id) == Kind.Tag && Real.MayBeKind(id)).Select(id => (id, DateTime.MaxValue)),
    ];

    /// <summary>
    /// Whether a faulty tag may be a kind of protection: its file cannot be read as text or speaks
    /// of protects, an entry has an answer for it, or an address admits it.
    /// </summary>
    bool MayBeKind(string id)
    {
        try
        {
            if (!FaultyContents.TryGetValue(id, out var content) || StrictUtf8.GetString(content).Contains("protects", StringComparison.Ordinal))
                return true;
        }
        catch (System.Text.DecoderFallbackException)
        {
            return true;
        }
        return Protected().Any(entry => ProtectionOf(entry).Any(answer => answer.Kind == id))
            || (Settings.Mcp ?? []).Contains(id) || Settings.Applications.Values.Any(kinds => kinds.Contains(id));
    }

    /// <summary>The answers for the kinds of protection that an entry holds; none for an entry of a kind that holds none.</summary>
    public static IReadOnlyList<ProtectionAnswer> ProtectionOf(object? entry) => entry switch
    {
        Statement statement => statement.Protection,
        Source source => source.Protection,
        UserTask task => task.Protection,
        Attachment attachment => attachment.Protection,
        Area area => area.Protection,
        _ => [],
    };

    /// <summary>The entry with these answers in place of its own.</summary>
    public static object WithProtection(object entry, IReadOnlyList<ProtectionAnswer> answers) => entry switch
    {
        Statement statement => statement with { Protection = answers },
        Source source => source with { Protection = answers },
        UserTask task => task with { Protection = answers },
        Attachment attachment => attachment with { Protection = answers },
        Area area => area with { Protection = answers },
        _ => throw new ArgumentException($"{entry.GetType().Name} holds no answers for the kinds of protection.", nameof(entry)),
    };

    /// <summary>Whether the identifier names an entry of a kind that the kinds of protection classify.</summary>
    public static bool IsClassified(string id) => Ids.KindOf(id) is Kind.Statement or Kind.Source or Kind.Task or Kind.Attachment or Kind.Area;

    /// <summary>Every entry in use that the kinds of protection classify, a hidden one as its stand-in.</summary>
    public IEnumerable<object> Protected() =>
        Statements.Values.Concat<object>(Sources.Values).Concat(Tasks.Values).Concat(Attachments.Values).Concat(Areas.Values);

    /// <summary>Whether the store has a kind of protection, a faulty tag that may be one included.</summary>
    public bool HasKinds => Kinds.Count > 0;

    /// <summary>
    /// The kinds of protection that /mcp shows beside what is free, or null where it shows
    /// everything. Settings that cannot be read close the address only where the store has
    /// something to protect, so a save of the settings starts from this and not from the fallback,
    /// which would hide the whole of a store without kinds.
    /// </summary>
    public IReadOnlyList<string>? McpShows => Settings.AccessUnread && !HasKinds ? null : Settings.Mcp;

    /// <summary>Whether the tag is a kind of protection, or faulty and may be one.</summary>
    public bool IsKind(string id) => Kinds.Any(kind => kind.Id == id);

    /// <summary>The kinds of protection in use, by their names.</summary>
    public IReadOnlyList<Tag> KindsInUse => [.. Kinds.Where(kind => Tags.ContainsKey(kind.Id)).Select(kind => Tags[kind.Id])];

    /// <summary>The kinds of protection an entry has no answer for that still counts.</summary>
    public List<string> OpenKinds(IReadOnlyList<ProtectionAnswer> answers) =>
        Kinds.Where(kind => AnswerFor(kind, answers) is null).Select(kind => kind.Id).ToList();

    static ProtectionAnswer? AnswerFor((string Id, DateTime Since) kind, IReadOnlyList<ProtectionAnswer> answers) =>
        answers.FirstOrDefault(answer => answer.Kind == kind.Id && !answer.Outdated && answer.Judged.At >= kind.Since);

    /// <summary>
    /// Whether this address may show an entry with these answers. A kind the address does not
    /// admit has to be judged and not to apply; an entry never classified stays hidden.
    /// </summary>
    public bool Shows(IReadOnlyList<ProtectionAnswer> answers) => access is null
        || (answers.Count > 0 && Kinds.All(kind => access.Admitted!.Contains(kind.Id) || AnswerFor(kind, answers) is { Applies: false }));

    /// <summary>
    /// Whether this address may show a reading text, which restates its statements: only where it
    /// shows each of them and none changed since, as the text may restate what it said before.
    /// </summary>
    bool Shows(ReadingText reading) => access is null
        || reading.RestsOn.All(basis => Real.Statements.TryGetValue(basis.Id, out var statement) && statement.Version == basis.Version && Shows(statement.Protection));

    /// <summary>Whether this address hides the entry; a faulty one may hold anything, so a restricted address never shows it.</summary>
    public bool IsHidden(string id) => access is not null
        && (Real.faulty.ContainsKey(id)
            || (IsClassified(id) && Real.Entry(id) is { } entry && !Shows(ProtectionOf(entry)))
            || (Real.Texts.TryGetValue(id, out var reading) && !Shows(reading)));

    /// <summary>Why this address may not change the entry, or null where it may.</summary>
    public string? Locked(string id) =>
        IsHidden(id) ? $"{id} is protected and not shown to this application, so it cannot change it either."
        : access is not null && Real.Tags.TryGetValue(id, out var tag) && tag.Protects is not null && !access.Admitted!.Contains(id)
            ? $"{id} {tag.Name} is a kind of protection this application is not admitted to, so it cannot change it."
        : null;

    /// <summary>
    /// Whether this address may show a former version of an entry's file, as the journal keeps it.
    /// A statement, a source, a task, an attachment, an area and a reading text show by what the version itself holds; a file that
    /// cannot be read does not show, and neither does a version to which a kind applied that the
    /// store no longer holds, such as one merged into another.
    /// </summary>
    public bool ShowsFile(string id, byte[]? content)
    {
        if (access is null || content is null)
            return true;
        try
        {
            string text = StrictUtf8.GetString(content);
            return Ids.KindOf(id) switch
            {
                Kind.Statement => ShowsFormer(EntryReader.Statement(id, text).Protection),
                Kind.Source => ShowsFormer(EntryReader.Source(id, text).Protection),
                Kind.Task => ShowsFormer(EntryReader.Task(id, text).Protection),
                Kind.Attachment => ShowsFormer(EntryReader.Attachment(id, text).Protection),
                Kind.Area => ShowsFormer(EntryReader.Area(id, text).Protection),
                Kind.Text => Shows(EntryReader.Text(id, text)),
                Kind.Page => EntryReader.Page(id, text) is not null,
                Kind.Origin => EntryReader.Origin(id, text) is not null,
                Kind.Tag => EntryReader.Tag(id, text) is not null,
                Kind.Term => EntryReader.Term(id, text) is not null,
                _ => id == Settings.FileName,
            };
        }
        catch (Exception e) when (e is FaultException or System.Text.DecoderFallbackException)
        {
            return false;
        }
    }

    bool ShowsFormer(IReadOnlyList<ProtectionAnswer> answers) => Shows(answers) && !NamesGoneKind(answers);

    /// <summary>Whether a kind applies that is no tag of the store any more, so that nothing says what became of its protection.</summary>
    public bool NamesGoneKind(IReadOnlyList<ProtectionAnswer> answers) =>
        answers.Any(answer => answer.Applies && !Tags.ContainsKey(answer.Kind) && !Real.faulty.ContainsKey(answer.Kind));

    /// <summary>How many of the entries that the kinds of protection classify this address hides, faulty ones included.</summary>
    public int HiddenCount => access is null ? 0
        : Real.Protected().Select(IdOf).Concat(Real.faulty.Keys.Where(IsClassified)).Count(IsHidden);

    // A stand-in keeps what the server computes with, such as versions, times and the entries it
    // names, so that marks and the check of references come out alike at every address; its text
    // names the entry alone.
    Statement StandIn(Statement statement) => Shows(statement.Protection) ? statement
        : statement with { Text = $"{statement.Id}, protected and not shown to this application" };

    /// <summary>What stands for the title, the name or the text of an entry that the address hides.</summary>
    public const string HiddenTitle = "protected and not shown to this application";

    // What the state of other tasks turns on stays, such as the days and the end, and so do the
    // entries the task names, so that none of them is deleted while it refers to them.
    UserTask StandIn(UserTask task) => Shows(task.Protection) ? task
        : task with
        {
            Title = HiddenTitle,
            Summary = "",
            Names = [],
            Rests = task.Rests is { For: not null } rest ? rest with { For = HiddenTitle } : task.Rests,
            Translated = null,
            History = [],
        };

    Attachment StandIn(Attachment attachment) => Shows(attachment.Protection) ? attachment
        : attachment with { Name = HiddenTitle, MediaType = "", Fingerprint = "", Description = "", ContentFile = null };

    Area StandIn(Area area) => Shows(area.Protection) ? area : area with { Name = HiddenTitle, Description = "" };

    Source StandIn(Source source) => Shows(source.Protection) ? source
        : source with
        {
            Title = "protected and not shown to this application",
            Location = null,
            MediaType = null,
            PathWithin = null,
            Description = "",
            ContentFile = null,
            Read = source.Read with { Fingerprint = null },
        };

    [SetsRequiredMembers]
    Store(Store real, Access access)
    {
        (this.real, this.access) = (real, access);
        Settings = real.Settings;
        Folder = real.Folder;
        Log = real.Log;
        SettingsFaulty = real.SettingsFaulty;
        SettingsHash = real.SettingsHash;
        Gate = real.Gate;
        JournalCache = real.JournalCache;
        FaultySections = real.FaultySections;
        FaultyTagNames = real.FaultyTagNames;
        FaultyTermNames = real.FaultyTermNames;
        FaultyContents = real.FaultyContents;
        Hashes = real.Hashes;
        FoundOutside = real.FoundOutside;
        ChangedAt = real.ChangedAt;
        Referrers = real.Referrers;
        Origins = real.Origins;
        Tags = real.Tags;
        Terms = real.Terms;
        Glossary = real.Glossary;
        Pages = real.Pages;
        Sections = real.Sections;
        Places = real.Places;
        Index = real.Index;
        Passages = real.Passages;
        TaskIndex = real.TaskIndex;
        LastNumber = real.LastNumber;
        Reads = real.Reads;
        History = real.History;
        Faulty = new Masked<string>(real.faulty, _ => "it may hold protected content, so this application does not see it.");
        Statements = new Masked<Statement>(real.statements, StandIn);
        Sources = new Masked<Source>(real.sources, StandIn);
        Tasks = new Masked<UserTask>(real.tasks, StandIn);
        Attachments = new Masked<Attachment>(real.attachments, StandIn);
        Areas = new Masked<Area>(real.areas, StandIn);
        Texts = new Masked<ReadingText>(real.texts, reading => Shows(reading) ? reading : null);
        TextOf = new Masked<string>(real.textOf, id => IsHidden(id) ? null : id);
        // A faulty entry's report quotes its file.
        Reports = real.Reports.Where(report => report.Change is not null || !report.Subject.EndsWith(".md", StringComparison.Ordinal)).ToList();
    }
}
