using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>
/// What every tool shares: the refusal while the server cannot use its data folder, the store's
/// lock for reading and for writing, the answer and the refusal themselves, who makes a change,
/// the check of a sealed value, and how an entry is shown, with titles in place of identifiers,
/// one line for each entry and a note on a statement that is not established.
/// </summary>
internal static partial class Tools
{
    // A description longer than this is cut in a list, where the entry's own read shows it whole.
    const int DescriptionInList = 300;

    /// <summary>
    /// The refusal while the server cannot use its data folder, or null once it can. A folder that
    /// was missing or could not be read is read here, at the next call after it is back.
    /// </summary>
    public static CallToolResult? Unavailable(DataFolder data) => data.TryLoad() switch
    {
        (DataFolderState.Loaded, _) => null,
        (DataFolderState.NotChosen, _) => Refuse($"McDarg has no data folder yet. Ask the user to choose one in the web view at {data.ViewAddress}, then repeat the call."),
        (DataFolderState.Missing, var reason) => Refuse($"{reason} McDarg starts reading it again at the next call. Ask the user to make it available, such as by connecting its drive, then repeat the call."),
        (DataFolderState.Locked, var reason) => Refuse($"{reason} Ask the user to end the other McDarg, then repeat the call."),
        (DataFolderState.Reading, var reason) => Refuse($"{reason} Repeat the call in about a minute."),
        (_, var reason) => Refuse($"{reason} Ask the user to check the folder, then repeat the call."),
    };

    /// <summary>Runs a reading tool's work while no change is under way.</summary>
    public static CallToolResult Reading(DataFolder data, Viewer viewer, Func<Store, CallToolResult> read)
    {
        if (Unavailable(data) is { } refusal)
            return refusal;
        var store = data.Store!;
        store.Gate.EnterReadLock();
        try
        {
            return viewer.In(store) is { } access ? read(store.As(access)) : Refuse(viewer.Unknown);
        }
        finally
        {
            store.Gate.ExitReadLock();
        }
    }

    /// <summary>
    /// Runs a writing tool's work alone: changes run one after another, and readers wait until a
    /// change of several files is complete. Every change names the model that makes it. The
    /// answer ends with each file the change found changed outside the server.
    /// </summary>
    public static CallToolResult Writing(DataFolder data, Viewer viewer, string? model, Func<Store, string, CallToolResult> write)
    {
        if (Unavailable(data) is { } refusal)
            return refusal;
        if (string.IsNullOrWhiteSpace(model))
            return Refuse("model is missing. Every change names your exact model name as your program states it, such as claude-opus-5-5.");
        if (model != model.Trim() || model.Any(char.IsControl))
            return Refuse($"model is \"{model}\", where your exact model name on one line belongs, such as claude-opus-5-5.");
        var store = data.Store!;
        store.Gate.EnterWriteLock();
        try
        {
            if (viewer.In(store) is not { } access)
                return Refuse(viewer.Unknown);
            store = store.As(access);
            store.FoundOutside.Clear();
            var current = store.Real.Texts.Values.Where(reading => store.Real.Staleness(reading).Count == 0).Select(reading => reading.Id).ToList();
            var sections = store.Sections.ToDictionary(pair => pair.Key, pair => SignatureOf(store, pair.Value.Section), StringComparer.Ordinal);
            var result = write(store, model);
            if (result.IsError != true && StaleLine(store, current) + UntextedLine(store, sections) is { Length: > 0 } texts)
            {
                // An answer that closes with the change's name, as delete's and take_back's do, keeps it last.
                var block = (TextContentBlock)result.Content[0];
                int last = block.Text.LastIndexOf("\nChange ", StringComparison.Ordinal);
                block.Text = last >= 0 && !block.Text.AsSpan(last + 1).Contains('\n')
                    ? block.Text.Insert(last, texts)
                    : block.Text + texts;
            }
            if (store.FoundOutside.Count > 0)
                result.Content.Add(new TextContentBlock
                {
                    Text = string.Join("\n", store.FoundOutside.Select(found => found.Line)
                        .Append("Tell the user; where a content found holds something worth keeping, write it anew with your own judgment.")),
                });
            return result;
        }
        catch (Exception e) when (e is ChangeFailedException or ProtectedException)
        {
            return Refuse(e.Message);
        }
        finally
        {
            store.Gate.ExitWriteLock();
        }
    }

    /// <summary>
    /// The line naming the reading texts that were current before a change and are stale after it,
    /// up to 20 and the rest as a count, or nothing.
    /// </summary>
    static string StaleLine(Store store, List<string> current)
    {
        // The line names a text by its section or page alone, so it also names one the address hides.
        var texts = store.Real.Texts;
        var stale = current.Where(id => texts.TryGetValue(id, out var reading) && store.Real.Staleness(reading).Count > 0)
            .Select(id => texts[id])
            .ToList();
        if (stale.Count == 0)
            return "";
        const int Named = 20;
        string more = stale.Count > Named ? $"; and {stale.Count - Named:N0} more, which waiting_work with text lists" : "";
        return $"\n{Count(stale.Count, "reading text")} made stale, to be written anew and checked with write_text{(stale.Any(reading => store.IsHidden(reading.Id)) ? " in an application that sees everything" : "")}: "
            + string.Join("; ", stale.Take(Named).Select(reading => $"{reading.Id} of {WriteTextTool.Subject(store, reading.Of)}")) + more;
    }

    /// <summary>A section's statements as a reading text would rest on them: each with its version and level, in their order.</summary>
    static string SignatureOf(Store store, Section section) =>
        string.Join(",", section.Statements.Select(id => store.BasisNow(id) is { } now ? $"{now.Id}:{now.Version}:{now.Level}" : id));

    /// <summary>
    /// The line naming the sections without a reading text that a change touched, old or new, and
    /// the pages without an overview that hold a touched section, each page before its sections,
    /// up to 20 and the rest as a count, or nothing. A section is touched where a statement joined
    /// or left it or one of its statements changed its text or trust level, as the signatures
    /// before the change and after it show; one without statements has nothing a text could rest
    /// on. They get their texts at once where the session has helpers, and maintenance keeps
    /// listing them otherwise.
    /// </summary>
    static string UntextedLine(Store store, Dictionary<string, string> before)
    {
        var subjects = new List<string>();
        foreach (var page in store.Pages.Values.OrderBy(page => page.Title, StringComparer.Ordinal).ThenBy(page => page.Id, StringComparer.Ordinal))
        {
            var touched = page.Sections
                .Where(section => store.Sections.ContainsKey(section.Id) && section.Statements.Count > 0
                    && !(before.TryGetValue(section.Id, out var signature) && signature == SignatureOf(store, section)))
                .ToList();
            if (touched.Count == 0)
                continue;
            // A text hidden from this address exists all the same.
            if (!store.Real.TextOf.ContainsKey(page.Id))
                subjects.Add(page.Id);
            subjects.AddRange(touched.Where(section => !store.Real.TextOf.ContainsKey(section.Id)).Select(section => section.Id));
        }
        if (subjects.Count == 0)
            return "";
        const int Named = 20;
        string more = subjects.Count > Named ? $"; and {subjects.Count - Named:N0} more, which waiting_work with text lists" : "";
        string named = subjects.Count == 1 ? "1 section or page this change touched has" : $"{subjects.Count:N0} sections and pages this change touched have";
        return $"\n{named} no reading text yet, to be written and checked with write_text: "
            + string.Join("; ", subjects.Take(Named).Select(subject => WriteTextTool.Subject(store, subject) + (Ids.KindOf(subject) == Kind.Page ? ", its overview" : ""))) + more;
    }

    public static CallToolResult Answer(string text) => new() { Content = [new TextContentBlock { Text = text }] };

    public static CallToolResult Refuse(string text) => new() { IsError = true, Content = [new TextContentBlock { Text = text }] };

    /// <summary>
    /// Who makes a change: the client program and its version as the request names them, or
    /// unknown, which a client of an MCP revision with the initialize handshake also gets, since
    /// it names itself in initialize alone and the server keeps no session; the model; the time.
    /// </summary>
    public static Stamp StampOf(McpServer server, string model)
    {
        var client = server.ClientInfo;
        string by = client is { Name: { Length: > 0 } name }
            ? string.IsNullOrWhiteSpace(client.Version) ? name : $"{name}/{client.Version}"
            : "unknown";
        // A program that names itself web-view would read as a change the user made in the web view.
        if (by == Stamp.WebView)
            by += "/unknown";
        return new Stamp(by, model, Clock.Now());
    }

    /// <summary>
    /// The refusal for a sealed value that does not fit the entry as it stands, or null where it
    /// fits. The refusal says why where the server can tell: the entry changed after the read, a
    /// restart ended the value, or it belongs to another entry or is miscopied.
    /// </summary>
    public static CallToolResult? Unsealed(Store store, Seals seals, string id, string? value, string field = "sealed")
    {
        string how = Ids.KindOf(id) == Kind.Task && !store.Faulty.ContainsKey(id) ? "read_task" : "read and full set";
        string again = $"Read {id} again with {how}, and repeat the change.";
        if (string.IsNullOrWhiteSpace(value))
            return Refuse($"{field} is missing. A change of {id} passes the sealed value that {(how == "read_task" ? "read_task gave with it" : "read gave with it in the full form")}. {again}");
        if (Seals.TimeOf(value) is not { } read)
            return Refuse($"{field} is {value}, which is no sealed value: a sealed value is 17 letters and digits, as {(how == "read_task" ? how : "read with full set")} gives it. {again}");
        if (store.StateOf(id) is { } state && seals.Fits(value, id, state))
            return null;
        if (read < seals.Started)
            return Refuse($"The sealed value of {id} is from before McDarg restarted, which ends every sealed value. Read it again with {how}, and repeat the change.");
        if (store.ChangedAt.TryGetValue(id, out var changed) && changed > read)
            return Refuse($"{id} changed after you read it at {Clock.Minute(read)}. Read it again with {how}, and repeat the change.");
        var inputs = store.Statements.TryGetValue(id, out var statement) ? statement.Evidence.Select(evidence => evidence.Id)
            : store.Texts.TryGetValue(id, out var reading) ? reading.RestsOn.Select(basis => basis.Id)
            : [];
        if (inputs.Any(input => store.ChangedAt.TryGetValue(input, out var inputChanged) && inputChanged > read))
        {
            return Refuse($"What {id} rests on changed after you read it at {Clock.Minute(read)}. {again}");
        }
        return Refuse($"The sealed value does not fit {id}: it belongs to another entry or is miscopied. {again}");
    }

    /// <summary>The sealed value of an entry for a client that reads it now.</summary>
    public static string SealOf(Store store, Seals seals, string id) => seals.Seal(id, store.StateOf(id)!, Clock.Now());

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    /// <summary>The text on one line, with links shown by the titles of what they name.</summary>
    public static string OneLine(Store store, string text) =>
        Whitespace().Replace(Titled(store, text), " ").Trim();

    /// <summary>A source as an answer names it: its identifier and its title, or that it is faulty.</summary>
    public static string SourceNamed(Store store, string id) =>
        store.Sources.TryGetValue(id, out var source) ? $"{id} {source.Title}" : $"{id}, which is faulty";

    /// <summary>
    /// What follows a source's name where another takes its place, such as , replaced by
    /// Corrected minutes (src-w4m9k2q7), so that a reader turns to that one; or nothing.
    /// </summary>
    public static string ReplacedNote(Store store, Source source) => source.ReplacedBy is not { } replacement ? ""
        : store.Sources.TryGetValue(replacement.Id, out var named) ? $", replaced by {named.Title} ({replacement.Id})"
        : $", replaced by {replacement.Id}, which is faulty";

    /// <summary>A description on one line, cut at a word where it is long.</summary>
    public static string Short(Store store, string description)
    {
        string line = OneLine(store, description);
        if (line.Length <= DescriptionInList)
            return line;
        int cut = line.LastIndexOf(' ', DescriptionInList);
        return line[..(cut > 0 ? cut : DescriptionInList)] + " …";
    }

    /// <summary>The text with each link shown by the title of the page, or the page and heading of the section, it names.</summary>
    public static string Titled(Store store, string text) => EntryReader.Link().Replace(text, link =>
    {
        string id = link.Groups["id"].Value;
        if (store.Pages.TryGetValue(id, out var page))
            return $"\"{page.Title}\"";
        if (store.Sections.TryGetValue(id, out var place))
            return $"\"{place.Page.Title} › {place.Section.Heading}\"";
        return link.Value;
    });

    /// <summary>
    /// The note in brackets on a statement that is not established or may be outdated, with a
    /// space before it, or nothing: its level below probable, unassessed, check pending while it
    /// carries a mark, and the day of its last check once that check is due because time has
    /// passed, such as as of 2026-11-28, check due, or check pending where it is marked as well.
    /// </summary>
    public static string Note(Store store, Statement statement)
    {
        if (store.IsHidden(statement.Id))
            return "";
        var parts = new List<string>();
        string? level = statement.Trust?.Level switch
        {
            null => "unassessed",
            "confirmed" or "probable" => null,
            var below => below,
        };
        if (level is not null)
            parts.Add(level);
        bool marked = Marks.Of(store, statement).Count > 0;
        if (store.DueSince(statement, Clock.Now()) is not null)
            parts.Add($"as of {Clock.Day(statement.Trust!.Judged.At)}, check {(marked ? "pending" : "due")}");
        else if (marked)
            parts.Add("check pending");
        return parts.Count == 0 ? "" : $" ({string.Join(", ", parts)})";
    }

    /// <summary>
    /// Names as a list in a sentence, such as A, B and C. A name that holds a comma, a semicolon
    /// or the word and stands in double quotes, so that the list reads one way only, such as
    /// "Create, Read, Update and Delete" and CRUD operations.
    /// </summary>
    public static string Listed(IReadOnlyList<string> items, string and = "and")
    {
        var shown = items.Select(item => item.Contains(',') || item.Contains(';') || AndWord().IsMatch(item) ? $"\"{item}\"" : item).ToList();
        return shown.Count switch
        {
            0 => "",
            1 => shown[0],
            _ => $"{string.Join(", ", shown.Take(shown.Count - 1))} {and} {shown[^1]}",
        };
    }

    [GeneratedRegex(@"\band\b", RegexOptions.IgnoreCase)]
    private static partial Regex AndWord();

    /// <summary>The statement's trust level, or unassessed, as the full form names it, with marked where it carries a mark.</summary>
    public static string Level(Store store, Statement statement) =>
        (statement.Trust?.Level ?? "unassessed") + (Marks.Of(store, statement).Count > 0 ? ", marked" : "");

    /// <summary>The model and time of a judgment or an act, as the full form shows them.</summary>
    public static string Judged(Stamp stamp) => $"({stamp.Model ?? stamp.By}, {Clock.Minute(stamp.At)})";

    /// <summary>A count with its noun, such as 1 statement or 3 statements.</summary>
    public static string Count(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? "" : "s")}";

    /// <summary>
    /// The refusal for an identifier that names no entry of the kinds a call takes; <paramref name="what"/>
    /// names them with their article, such as a section or a section of pg-h3v8n2qd.
    /// </summary>
    public static CallToolResult NoEntry(string field, string? value, string what) =>
        Ids.KindOf(value ?? "") is null
            ? Refuse($"{field} is {value}, where the identifier of {what} belongs, such as {Example(what)}.")
            : Refuse($"{value} is not {what}{(what.Contains(" of ", StringComparison.Ordinal) ? "" : " of the store")}. Search for it, or check the identifier.");

    /// <summary>
    /// The identifier of the tag that <paramref name="value"/> names by its identifier or by its name,
    /// or the refusal where it names none. A name is cleaned as write_tag cleans it and matches in any
    /// case, also a name a hand edit gave capitals, and names one tag, since the store faults every tag
    /// whose name another one shares; of such faulty tags the refusal names the first by identifier,
    /// as write_tag does. <paramref name="use"/> says what the call does with the tag, such as a
    /// statement carries it, for the refusal of a faulty tag; <paramref name="writing"/> adds how a new
    /// tag is created.
    /// </summary>
    public static (string? Id, CallToolResult? Refusal) TagOf(Store store, string field, string value, string use, bool writing)
    {
        string name = Clean(value);
        string? id = Ids.KindOf(value) == Kind.Tag
            ? value
            : store.Tags.Values.FirstOrDefault(tag => string.Equals(tag.Name, name, StringComparison.OrdinalIgnoreCase))?.Id
              ?? store.FaultyTagNames.Where(pair => string.Equals(pair.Value, name, StringComparison.OrdinalIgnoreCase))
                  .Select(pair => pair.Key).Order(StringComparer.Ordinal).FirstOrDefault();
        if (id is not null && store.Tags.TryGetValue(id, out var found))
        {
            return writing && found.Protects is not null
                ? (null, Refuse($"{field} holds {value}, which is a kind of protection and no tag for a topic. Name it in protection, where it applies."))
                : (id, null);
        }
        if (id is not null && store.Faulty.ContainsKey(id))
            return (null, Refuse($"{(id == value ? id : $"{value}, {id},")} is faulty; repair it before {use}."));
        string list = writing
            ? "Search with kind tag to see the tags, and create a new one with write_tag first."
            : "Search with kind tag to see the tags.";
        return (null, Refuse(id is not null
            ? $"{id} is no tag of the store. {list}"
            : $"{field} holds {value}, which is neither the name nor the identifier of a tag of the store. {list}"));
    }

    /// <summary>
    /// The kinds of protection that a call names, by name or identifier, each once; or the refusal
    /// for a name that is none.
    /// </summary>
    public static (List<string> Ids, CallToolResult? Refusal) KindsNamed(Store store, string field, IEnumerable<string> names)
    {
        var ids = new List<string>();
        foreach (string name in names)
        {
            var (id, refusal) = TagOf(store, field, name ?? "", "an entry is classified by it", writing: false);
            if (refusal is not null)
                return (ids, refusal);
            if (store.Tags[id!].Protects is null)
                return (ids, Refuse($"{field} holds {name}, which is a tag and no kind of protection. {KindsLine(store)}"));
            if (!ids.Contains(id!))
                ids.Add(id!);
        }
        return (ids, null);
    }

    static string KindsLine(Store store) => store.KindsInUse is { Count: > 0 } kinds
        ? $"The store's kinds: {Listed(kinds.Select(kind => kind.Name).ToList())}."
        : "The store has no kinds of protection.";

    /// <summary>
    /// The answers of an entry judged for every kind of the store now: those in
    /// <paramref name="applying"/> apply and the others do not. Answers for a tag that is no kind
    /// at present stay as they are and count for nothing.
    /// </summary>
    public static IReadOnlyList<ProtectionAnswer> Classified(Store store, IReadOnlyList<ProtectionAnswer> before, IReadOnlyCollection<string> applying, Stamp stamp)
    {
        var kinds = store.KindsInUse;
        return
        [
            .. kinds.Select(kind => new ProtectionAnswer(kind.Id, applying.Contains(kind.Id), false, stamp)),
            .. before.Where(answer => kinds.All(kind => kind.Id != answer.Kind)),
        ];
    }

    /// <summary>The answers of an entry whose text changed without a new judgment: each is outdated, which opens its kind again.</summary>
    public static IReadOnlyList<ProtectionAnswer> Outdated(IReadOnlyList<ProtectionAnswer> answers) =>
        answers.All(answer => answer.Outdated) ? answers : [.. answers.Select(answer => answer with { Outdated = true })];

    /// <summary>The line saying for which kinds of protection an entry just written waits for a judgment, or nothing.</summary>
    public static string OpenLine(Store store, IReadOnlyList<ProtectionAnswer> answers)
    {
        var open = OpenNames(store, answers);
        return open.Count == 0 ? "" : $"\nNot classified for {Listed(open)}, so applications not admitted to {(open.Count == 1 ? "it" : "them")} do not see it; pass protection, or use classify";
    }

    public static List<string> OpenNames(Store store, IReadOnlyList<ProtectionAnswer> answers) =>
        store.OpenKinds(answers).Select(kind => store.Tags.TryGetValue(kind, out var tag) ? tag.Name : $"{kind}, which is faulty").ToList();

    /// <summary>
    /// The full form's line on an entry's kinds of protection: which apply, which do not and which
    /// are open, an open one with its former answer; or nothing in a store without kinds.
    /// </summary>
    public static string ProtectionLine(Store store, IReadOnlyList<ProtectionAnswer> answers)
    {
        if (store.KindsInUse is not { Count: > 0 } kinds)
            return "";
        var open = store.OpenKinds(answers);
        return "\nProtection: " + string.Join("; ", kinds.Select(kind =>
        {
            var answer = answers.FirstOrDefault(answer => answer.Kind == kind.Id);
            string says = answer is null ? "" : answer.Applies ? "applies" : "does not apply";
            return open.Contains(kind.Id)
                ? $"{kind.Name} open{(answer is null ? "" : $", formerly {says} {Judged(answer.Judged)}")}"
                : $"{kind.Name} {says} {Judged(answer!.Judged)}";
        }));
    }

    static string Example(string what) => what switch
    {
        var noun when noun.Contains("origin") => "ori-k2m4x7pq",
        var noun when noun.Contains("source") && noun.Contains("statement") => "src-9w4k2m7q or stm-3fq8wz2k",
        var noun when noun.Contains("source") => "src-9w4k2m7q",
        var noun when noun.Contains("statement") => "stm-3fq8wz2k",
        var noun when noun.Contains("section") => "sec-b8n3r7tz",
        var noun when noun.Contains("page") => "pg-h3v8n2qd",
        var noun when noun.Contains("tag") => "tag-c4n7r2ve",
        var noun when noun.Contains("term") => "trm-m8q3x6tp",
        var noun when noun.Contains("text") => "txt-4k8m2q7w",
        var noun when noun.Contains("area") => "area-v6q2k8mt",
        _ => "stm-3fq8wz2k",
    };

    /// <summary>
    /// The entry a change names, with whether it is faulty, which the call then writes anew as if
    /// creating it; or the refusal where the identifier names no entry of the kind or the sealed
    /// value does not fit it.
    /// </summary>
    public static (object? Entry, bool Faulty, CallToolResult? Refusal) Target(Store store, Seals seals, string id, string? value, Kind kind)
    {
        string noun = Ids.Noun(kind);
        if (Ids.KindOf(id) != kind)
            return (null, false, NoEntry("id", id, Ids.WithArticle(kind)));
        if (store.Locked(id) is { } locked)
            return (null, false, Refuse(locked));
        if (store.Faulty.ContainsKey(id))
            return (null, true, Unsealed(store, seals, id, value));
        var entry = store.Entry(id);
        if (entry is null)
            return (null, false, Refuse($"{id} is no {noun} of the store. Search for it, or check the identifier."));
        return (entry, false, Unsealed(store, seals, id, value));
    }

    /// <summary>The line naming the statements among <paramref name="candidates"/> that carry a mark, or nothing.</summary>
    public static string MarkedLine(Store store, IEnumerable<string> candidates, string which)
    {
        var marked = candidates.Distinct(StringComparer.Ordinal)
            .Where(id => store.Statements.TryGetValue(id, out var statement) && Marks.Of(store, statement).Count > 0)
            .Order(StringComparer.Ordinal)
            .ToList();
        if (marked.Count == 0)
            return "";
        const int Named = 20;
        string more = marked.Count > Named ? $" and {marked.Count - Named:N0} more" : "";
        return $"\n{Count(marked.Count, "statement")}{which} marked for a check: {string.Join(", ", marked.Take(Named))}{more}";
    }

    /// <summary>
    /// The sealed values of the entries a change of delete or take_back wrote, on a line of their
    /// own: up to 20, each after its identifier, and the rest as a count, since such a change can
    /// write many entries and every answer stays below its size limit.
    /// </summary>
    public static string SealedLine(Store store, Seals seals, IEnumerable<string> written)
    {
        const int Named = 20;
        var ids = written.Distinct(StringComparer.Ordinal).Where(id => store.Entry(id) is not null).ToList();
        if (ids.Count == 0)
            return "";
        string more = ids.Count > Named ? $"; {ids.Count - Named:N0} more, which read with full set gives" : "";
        return "\n" + string.Join("; ", ids.Take(Named).Select(id => $"{id} sealed {SealOf(store, seals, id)}")) + more;
    }

    // Claude Code diverts an answer of 50,000 characters or more into a file.
    const int AnswerBudget = 49_000;

    /// <summary>An answer that would reach the size limit, cut at a line with a last line saying so.</summary>
    public static string Fitted(string text, string advice = "")
    {
        if (text.Length <= AnswerBudget)
            return text;
        int cut = text.LastIndexOf('\n', AnswerBudget - 300);
        return text[..(cut > 0 ? cut : AnswerBudget - 300)] + "\n… the answer reached its size limit and is cut here" + (advice.Length > 0 ? $"; {advice}." : ".");
    }

    /// <summary>The files of a copy's or an attachment's content that lie beside its description, by their names in its folder.</summary>
    public static List<string> ContentsOf(Store store, string id)
    {
        if (Ids.KindOf(id) is not (Kind.Source or Kind.Attachment) || Ids.KindOf(id) is not { } kind)
            return [];
        if (store.Sources.TryGetValue(id, out var source))
            return source.ContentFile is { } file ? [file] : [];
        if (store.Attachments.TryGetValue(id, out var attachment))
            return attachment.ContentFile is { } attached ? [attached] : [];
        try
        {
            string folder = Path.Combine(store.Folder, Ids.Folder(kind));
            return Directory.Exists(folder)
                ? Directory.EnumerateFiles(folder, $"{id}.*").Select(Path.GetFileName).OfType<string>().Where(name => name != $"{id}.md").Order(StringComparer.Ordinal).ToList()
                : [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// Whether the entry is a copy, which holds what cannot be fetched again, so that only delete
    /// removes it after the user agreed: a source in use that is one, or a faulty source with
    /// content beside it or whose file says kind: copy. A faulty file that cannot be read counts
    /// as a copy, which errs on the side of asking the user.
    /// </summary>
    public static bool IsCopy(Store store, string id)
    {
        if (store.Sources.TryGetValue(id, out var source))
            return source.IsCopy;
        if (Ids.KindOf(id) != Kind.Source || !store.Faulty.ContainsKey(id))
            return false;
        if (ContentsOf(store, id).Count > 0)
            return true;
        try
        {
            return File.ReadLines(Path.Combine(store.Folder, Ids.FileOf(id))).Any(line => line.Trim() == "kind: copy");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>The statements in use whose evidence names the entry.</summary>
    public static IEnumerable<string> RestingOn(Store store, string id) =>
        store.ReferrersOf(id).Where(referrer => store.Statements.TryGetValue(referrer, out var statement)
            && statement.Evidence.Any(evidence => evidence.Id == id));

    /// <summary>
    /// The version a faulty statement or reference written anew starts at: above every version of
    /// it that the statements resting on it checked, so that they are marked for a check; 1 where
    /// none rests on it.
    /// </summary>
    public static int FirstVersion(Store store, string id) =>
        1 + RestingOn(store, id)
            .Select(statement => store.Statements[statement].Evidence.Where(evidence => evidence.Id == id).Max(evidence => evidence.Version))
            .DefaultIfEmpty(0)
            .Max();

    /// <summary>A text the model gives, with its line breaks made LF and its ends trimmed.</summary>
    public static string Clean(string text) => text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();

    /// <summary>The refusal for a text that must stand on one line, or null.</summary>
    public static CallToolResult? OneLineOnly(string field, string text) =>
        text.Contains('\n')
            ? Refuse($"{field} holds a line break, where one line belongs.")
            : text.Length == 0 ? Refuse($"{field} is empty.") : null;
}
