using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool search. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class SearchTool
{
    // Claude Code diverts an answer of 50,000 characters or more into a file, so an answer stops
    // short of that, with room for the lines after its hits.
    const int AnswerBudget = 49_000;

    // How many copies the block of passages shows: enough to point to the copies worth reading,
    // few enough that unchecked material does not crowd the answer.
    internal const int PassagesShown = 5;

    // How many tasks the block below the hits of the knowledge shows, a guess: enough to see that there
    // are some, few enough that they cost a search little.
    const int TasksShown = 3;

    // The kinds a search narrows to. The parameter takes them as text, so that a value the client
    // makes up gets a refusal that names the right ones rather than the library's bare failure.
    static readonly Dictionary<string, Kind> Kinds = new(StringComparer.Ordinal)
    {
        ["origin"] = Kind.Origin,
        ["source"] = Kind.Source,
        ["statement"] = Kind.Statement,
        ["page"] = Kind.Page,
        ["tag"] = Kind.Tag,
        ["term"] = Kind.Term,
        ["task"] = Kind.Task,
    };

    public const string Description = """
        Finds entries in the store by words, the best first. A hit holds one or more of the search words, also in other forms of a word, such as quoting for quote; hits holding more of them come first, and rare words weigh more than common ones. Where the search words hold every word of a name of a term in the glossary, search also looks for the term's other names, and all its names count as one search word: once a term holds both names, a search for Model Context Protocol finds a text that names only MCP. Entries are written in English, and search finds a word only where a text or a term names it, so another synonym or a paraphrase finds nothing: when a search comes back empty, try other words. A page's description names other terms for its topic.

        Without words, search lists every entry of the kind given, such as every tag of the store's list or every term of the glossary.

        An answer has a size limit. One that reaches it names, after its hits, the entry to pass as after: the same call with it goes on behind that entry. So a list or a search too long for one answer takes several calls. Make them all before you write to the store, since a change can move entries in the order.

        Narrow a search by kind, such as sources only; by a tag a statement or a task carries or does not carry, given by its name or its identifier; by a model, to find the judgments a model made; and by location, a source's or an origin's exact address or path. Before you create an origin, search for it by kind and location, so that none is recorded twice.

        Tasks stand apart: after the hits of the knowledge, the answer shows the 3 tasks that fit best, ended ones and proposals included, each with its state, and how many more there are; kind task searches them alone, such as before you create one. A task is found by its title, its summary, its history and the descriptions of its attachments, and read with read_task.

        The answer names the total first, then the names a term added to the search. In the form for use, matching statements stand under their section: one line with the page's title, the section's heading and the section's identifier, then the section's matching statements. A statement on no page stands alone with its identifier. Pages, sources, origins and tags appear with title, identifier and description, a source that another replaces also with that one's name, and terms with name, identifier, other names and explanation. A statement that is not established carries a note in brackets: (possible), (doubtful), (disputed), (unassessed) or (check pending); one whose check is due because time has passed, the day of its last check, such as (as of 2026-11-28, check due). The full form adds each statement's identifier, trust level and mark.

        Search also looks into the content of copies that are text, PDF, Word documents in the .docx format or mails, a mail's attachments included, and shows the passages it finds there after the hits and apart from them, as unchecked material: the best copies, each with the piece of read's with_content its best passage stands in, with as_text for a PDF, .docx or mail, and an excerpt. It does so where a search could find copies: not with another kind, and not with tag, without_tag, by_model or location, which no copy carries. Read a copy before you rely on a passage of it. A copy stands in the language it was written in, so search with words of that language as well: of German words search also finds other forms, such as Lieferant for Lieferanten, but no word within a compound, such as Vertrag in Wartungsvertrag.

        To read a section whole, pass its identifier to read. To follow a link to another page, search for the page's title.
        """;

    [McpServerTool(Name = "search", ReadOnly = true, OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult Search(
        DataFolder data,
        Viewer viewer,
        SearchCounts counts,
        [Description("The words to search for, in English. Left out, search lists every entry of `kind`.")] string? words = null,
        [Description("Only entries of this kind. Required without `words`."), AllowedValues("origin", "source", "statement", "page", "tag", "term", "task")] string? kind = null,
        [Description("Only statements and tasks that carry this tag, by its name or its identifier, or to which this kind of protection applies.")] string? tag = null,
        [Description("Only statements and tasks that do not carry this tag, by its name or its identifier, or are judged not to fall under this kind of protection.")] string? without_tag = null,
        [Description("Only entries holding a judgment of this model, by its exact name.")] string? by_model = null,
        [Description("Only sources or origins at this exact address or path.")] string? location = null,
        [Description("The full form. Default false.")] bool full = false,
        [Description("Default 10. Statements and other entries count, not lines.")] int limit = 10,
        [Description("The entry behind which a list or a search goes on, by its identifier, as an answer that reached its size limit names it. Leave the rest of the call as it was.")] string? after = null) =>
        Tools.Reading(data, viewer, store => Run(store, counts, words, kind, tag, without_tag, by_model, location, full, limit, after));

    static CallToolResult Run(Store store, SearchCounts counts, string? words, string? kind, string? tag, string? without_tag, string? by_model, string? location, bool full, int limit, string? after)
    {
        if (limit < 1)
            return Tools.Refuse($"limit is {limit}, where a whole number from 1 on belongs.");
        Kind? wanted = null;
        if (kind is not null)
        {
            if (!Kinds.TryGetValue(kind, out var named))
                return Tools.Refuse($"kind is {kind}, where origin, source, statement, page, tag, term or task belongs.");
            wanted = named;
        }
        if (tag is not null)
        {
            var (id, refusal) = Tools.TagOf(store, "tag", tag, "a search narrows by it", writing: false);
            if (refusal is not null)
                return refusal;
            tag = id;
        }
        if (without_tag is not null)
        {
            var (id, refusal) = Tools.TagOf(store, "without_tag", without_tag, "a search narrows by it", writing: false);
            if (refusal is not null)
                return refusal;
            without_tag = id;
        }
        bool byTag = tag is not null || without_tag is not null;
        if (byTag && wanted is not (null or Kind.Statement or Kind.Task))
            return Tools.Refuse($"tag and without_tag narrow statements and tasks, so they do not go with kind {Noun(wanted.Value, 1)}.");
        if (location is not null && wanted is not (null or Kind.Source or Kind.Origin))
            return Tools.Refuse($"location narrows sources and origins, so it does not go with kind {Noun(wanted.Value, 1)}.");
        if (byTag && location is not null)
            return Tools.Refuse("tag and without_tag narrow statements and tasks, and location sources and origins, so they do not go together.");

        bool searching = !string.IsNullOrWhiteSpace(words);
        var stems = searching ? Words.Stems(words!) : [];
        if (searching && stems.Count == 0)
            return Tools.Refuse("The words hold nothing a search can find: very common words such as the or of count for nothing, and so do punctuation and runs of more than 64 letters and digits. Search with other words.");
        if (!searching && wanted is null)
            return Tools.Refuse("Give the words to search for, or a kind to list every entry of it.");

        var widening = searching ? store.Glossary.Widen(words!) : null;
        var taskHits = searching && (wanted is null or Kind.Task) ? TasksRanked(store, widening!.Units) : [];
        List<string> ranked = searching
            ? (wanted == Kind.Task ? taskHits.Keys : Rank(store, widening!.Units)).Where(Passes).ToList()
            : Listed(store, wanted!.Value).Where(Passes).ToList();
        // A hidden entry is no hit, so it gets the refusal of one that does not exist.
        int start = 0;
        after = string.IsNullOrWhiteSpace(after) ? null : after.Trim();
        if (after is not null)
        {
            start = ranked.IndexOf(after) + 1;
            if (start == 0)
                return Tools.Refuse($"after is {after}, which this search does not find, so it cannot go on behind it. Keep the rest of the call as it was, or search again without after.");
        }
        // The content of copies is searched where the search could find copies: neither tags, a
        // model nor a location narrow it, since a copy's passage carries none of them.
        var passages = searching && wanted is null or Kind.Source && !byTag && by_model is null && location is null
            ? PassagesFound(store, widening!.InCopies)
            : [];
        // The tasks stand apart, so that the knowledge keeps its order and its number of hits. No task
        // has a location or is found by the model that judged something of it unasked.
        var tasksFound = searching && wanted is null && by_model is null && location is null
            ? taskHits.Where(pair => PassesTags(store.Tasks[pair.Key])).ToList()
            : [];
        // A search in the full form is work on the store, such as take_in's search for a duplicate
        // before each new statement, which comes back empty whenever the knowledge is new; it
        // counts nothing, as it reads nothing, so that the empty searches are a reader's. So is one for
        // tasks alone, such as before a new one is created. A search that goes on was counted at its first call.
        if (searching && !full && after is null && wanted != Kind.Task)
            Tally(store, counts, stems, widening!, ranked, passages.Count > 0 || tasksFound.Count > 0);

        var now = Clock.Now();
        int total = ranked.Count;
        var shown = ranked.Skip(start).Take(limit).ToList();
        var answer = new StringBuilder(searching
            ? $"{total} {(total == 1 ? "hit" : "hits")}{AlsoSearched(store, widening!)}"
            : $"{total} {Noun(wanted!.Value, total)}");
        var groupsShown = new HashSet<string>(StringComparer.Ordinal);
        // The hits shown are the first in the order that fit, so that the next call goes on behind
        // the last of them without a gap or a repeat. One always fits, so that each call gets on.
        int size = answer.Length, fitting = 0;
        foreach (string id in shown)
        {
            size += SizeOf(id);
            if (size > AnswerBudget && fitting > 0)
                break;
            fitting++;
        }
        bool cut = fitting < shown.Count;
        shown = shown[..fitting];
        groupsShown.Clear();
        foreach (string id in shown)
        {
            if (!store.Statements.TryGetValue(id, out var statement))
                answer.Append('\n').Append(Other(id));
            else if (!store.Places.TryGetValue(id, out var places))
                answer.Append('\n').Append(Alone(statement));
            else
            {
                // Each section the statement stands on is shown once, with every statement of the
                // answer that stands on it, in their order of rank.
                foreach (var (page, section) in places.Where(place => groupsShown.Add(place.Section.Id)))
                {
                    answer.Append(Heading(page, section));
                    foreach (string member in shown.Where(other => section.Statements.Contains(other) && store.Statements.ContainsKey(other)))
                        answer.Append("\n  ").Append(InSection(store.Statements[member]));
                }
            }
        }
        int missing = total - start - shown.Count;
        if (missing > 0)
            answer.Append(cut
                ? $"\n{missing} more; the answer reached its size limit, so call again with after {shown[^1]} to see them"
                : $"\n{missing} more; raise limit to see them");
        if (tasksFound.Count > 0)
        {
            answer.Append($"\nTasks: {tasksFound.Count:N0} {(tasksFound.Count == 1 ? "hit" : "hits")}{(tasksFound.Count > TasksShown ? $", the best {TasksShown}; search with kind task to see more" : "")}");
            foreach (var (id, attachment) in tasksFound.Take(TasksShown))
                answer.Append("\n  ").Append(TaskLine(id, attachment));
        }
        if (passages.Count > 0)
            AppendPassages(store, answer, passages, widening!.InCopies, cut);
        // A hit shows a statement whole, so a search with words reads the statements it shows. A
        // listing without words serves maintenance, as the full form does, and counts nothing.
        if (searching && !full)
            store.CountRead(shown.Where(store.Statements.ContainsKey));
        return Tools.Answer(answer.ToString());

        // What the hit adds to the answer: its own line, or for a statement on sections a line on each
        // of them, with the heading of each that no hit before it stands on.
        int SizeOf(string id)
        {
            if (!store.Statements.TryGetValue(id, out var statement))
                return 1 + Other(id).Length;
            if (!store.Places.TryGetValue(id, out var places))
                return 1 + Alone(statement).Length;
            int line = 3 + InSection(statement).Length;
            return places.Sum(place => line + (groupsShown.Add(place.Section.Id) ? Heading(place.Page, place.Section).Length : 0));
        }

        string Heading(Page page, Section section) => $"\n{page.Title} › {section.Heading} ({section.Id})";

        bool Passes(string id)
        {
            if (store.IsHidden(id))
                return false;
            if (wanted is not null && Ids.KindOf(id) != wanted)
                return false;
            if (byTag && store.Tasks.TryGetValue(id, out var task))
            {
                if (!PassesTags(task))
                    return false;
            }
            else if (byTag)
            {
                if (!store.Statements.TryGetValue(id, out var statement))
                    return false;
                if (!PassesTag(statement.Tags, statement.Protection))
                    return false;
            }
            if (location is not null && LocationOf(store, id) != location)
                return false;
            return by_model is null || JudgedBy(store, id, by_model);
        }

        bool PassesTags(UserTask task) => PassesTag(task.Tags, task.Protection);

        bool PassesTag(IReadOnlyList<string> tags, IReadOnlyList<ProtectionAnswer> answers) =>
            (tag is null || (store.IsKind(tag) ? Applies(answers, tag) : tags.Contains(tag)))
            // An open kind may apply, so a search for what is free of it leaves the entry out.
            && (without_tag is null || !(store.IsKind(without_tag) ? Applies(answers, without_tag) || store.OpenKinds(answers).Contains(without_tag) : tags.Contains(without_tag)));

        bool Applies(IReadOnlyList<ProtectionAnswer> answers, string kind) =>
            answers.Any(answer => answer.Kind == kind && answer.Applies) && !store.OpenKinds(answers).Contains(kind);

        string TaskLine(string id, string? attachment)
        {
            var task = store.Tasks[id];
            return TaskText.Named(task) + TaskText.InList(store, task, store.StandingOf(task, now), state: true)
                + (attachment is null ? "" : $"; in its attachment {attachment} {store.Attachments[attachment].Name}");
        }

        string InSection(Statement statement) => full
            ? $"{statement.Id} {Tools.Level(store, statement)}: {Tools.OneLine(store, statement.Text)}"
            : $"{Tools.OneLine(store, statement.Text)}{Tools.Note(store, statement)}";

        string Alone(Statement statement) => full
            ? $"Statement {statement.Id} {Tools.Level(store, statement)}: {Tools.OneLine(store, statement.Text)}"
            : $"Statement ({statement.Id}): {Tools.OneLine(store, statement.Text)}{Tools.Note(store, statement)}";

        string Other(string id)
        {
            if (store.Tasks.ContainsKey(id))
                return TaskLine(id, taskHits.GetValueOrDefault(id));
            if (store.Terms.TryGetValue(id, out var term))
                return $"Term: {term.Name} ({id}){Also(term)}. {Tools.Short(store, term.Explanation)}";
            var (label, title, description) = Ids.KindOf(id) switch
            {
                Kind.Origin => ("Origin", store.Origins[id].Title, store.Origins[id].Description),
                Kind.Source => ("Source", store.Sources[id].Title, store.Sources[id].Description),
                Kind.Tag => ("Tag", store.Tags[id].Name, store.Tags[id].Description),
                _ => ("Page", store.Pages[id].Title, store.Pages[id].Description),
            };
            string shortDescription = Tools.Short(store, description);
            string note = store.Sources.TryGetValue(id, out var source) ? Tools.ReplacedNote(store, source) : ReadTool.KindNote(store, id);
            return shortDescription.Length == 0 ? $"{label}: {title} ({id}){note}." : $"{label}: {title} ({id}){note}. {shortDescription}";
        }
    }

    /// <summary>
    /// The copies whose content holds any of the units, the best first, each with its best
    /// passage and how many of its passages the search found. Both the tool and the web view show
    /// them apart from the hits.
    /// </summary>
    internal static List<(PassageHit Best, int Count)> PassagesFound(Store store, IEnumerable<string[][]> units) =>
        store.Passages.Find(units)
            .Where(hit => store.Sources.ContainsKey(hit.Source) && !store.IsHidden(hit.Source))
            .GroupBy(hit => hit.Source, StringComparer.Ordinal)
            .Select(group => (group.First(), group.Count()))
            .ToList();

    /// <summary>The stems of every unit, which an excerpt looks for.</summary>
    internal static HashSet<string> StemsOf(IEnumerable<string[][]> units) =>
        units.SelectMany(unit => unit.SelectMany(alternative => alternative)).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// The block of passages after the hits: a line that names them unchecked material, then the
    /// best copies, each with the piece its best passage stands in, with as_text for a PDF,
    /// .docx or mail, and an excerpt of it, as far as the answer's size allows. Where the hits already
    /// filled the answer, only the line that counts them, so that the model still learns that
    /// copies hold the words.
    /// </summary>
    static void AppendPassages(Store store, StringBuilder answer, List<(PassageHit Best, int Count)> passages, IEnumerable<string[][]> units, bool cut)
    {
        var stems = StemsOf(units);
        int found = passages.Sum(passage => passage.Count);
        answer.Append($"\nPassages in copies, unchecked material: {found} {(found == 1 ? "passage" : "passages")} in {passages.Count} {(passages.Count == 1 ? "copy" : "copies")}; read a copy with with_content and piece, and as_text for a PDF, .docx or mail, before you rely on it");
        if (cut)
            return;
        int shown = 0;
        foreach (var (best, count) in passages.Take(PassagesShown))
        {
            var source = store.Sources[best.Source];
            string more = count > 1 ? $" ({count - 1} more in it)" : "";
            string asText = source.MediaType is { } type && CopyText.IsDocument(CopyText.TypeOf(type)) ? " with as_text" : "";
            string line = $"\n  {source.Title} ({source.Id}){Tools.ReplacedNote(store, source)}, piece {best.Piece}{asText}: {Passages.Excerpt(best.Text, stems)}{more}";
            if (answer.Length + line.Length > AnswerBudget)
                break;
            answer.Append(line);
            shown++;
        }
        int rest = passages.Count - shown;
        if (rest > 0)
            answer.Append($"\n{rest} more {(rest == 1 ? "copy" : "copies")}; search with more words to narrow them");
    }

    /// <summary>A term's other names after its name, such as , also Model Context Protocol, or nothing where it has none.</summary>
    internal static string Also(Term term) => term.Names.Count == 0 ? "" : $", also {Tools.Listed(term.Names)}";

    /// <summary>
    /// What a search's answer adds after its total where terms widened it: the names each term
    /// added, such as ; also searched for MCP, a name of the term MCP (trm-m8q3x6tp); or nothing
    /// where no term added a name.
    /// </summary>
    static string AlsoSearched(Store store, Widening widening) =>
        widening.Added.Count == 0
            ? ""
            : "; also searched for " + string.Join("; ", widening.Added.Select(added =>
                $"{Tools.Listed(added.Names)}, {(added.Names.Count == 1 ? "a name" : "names")} of the term {store.Terms[added.Term].Name} ({added.Term})"));

    /// <summary>
    /// The entries holding any of the units, the best first, as both the tool and the web view
    /// rank them: those holding more of the units, then the higher score, then by identifier.
    /// </summary>
    internal static IEnumerable<string> Rank(Store store, IEnumerable<string[][]> units) => RankIn(store.Index, units);

    static IEnumerable<string> RankIn(SearchIndex index, IEnumerable<string[][]> units) =>
        index.Find(units)
            .OrderByDescending(pair => pair.Value.Matched)
            .ThenByDescending(pair => pair.Value.Score)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .Select(pair => pair.Key);

    /// <summary>
    /// The tasks holding any of the units, the best first, each with the attachment whose
    /// description holds them where that ranks above the task itself, or null. A hidden attachment
    /// finds nothing, so that no hit gives away what it holds.
    /// </summary>
    internal static OrderedDictionary<string, string?> TasksRanked(Store store, IEnumerable<string[][]> units)
    {
        var tasks = new OrderedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (string id in RankIn(store.TaskIndex, units))
        {
            if (store.IsHidden(id))
                continue;
            string task = store.Attachments.TryGetValue(id, out var attachment) ? attachment.Of : id;
            if (store.Tasks.ContainsKey(task) && !store.IsHidden(task))
                tasks.TryAdd(task, attachment?.Id);
        }
        return tasks;
    }

    /// <summary>
    /// Counts a search with words for the server's daily numbers: whether it came back empty,
    /// whether a term widened it, and its hits that the same search without the names the terms
    /// added would not have found.
    /// </summary>
    internal static void Tally(Store store, SearchCounts counts, IReadOnlyList<string> stems, Widening widening, IReadOnlyCollection<string> hits, bool passagesFound)
    {
        bool widened = widening.Added.Count > 0;
        int onlyThroughTerms = 0;
        if (widened)
        {
            var unwidened = store.Index.Find(Widening.Plain(stems)).Keys.ToHashSet(StringComparer.Ordinal);
            onlyThroughTerms = hits.Count(hit => !unwidened.Contains(hit));
        }
        counts.Count(hits.Count == 0 && !passagesFound, widened, onlyThroughTerms);
    }

    static string Noun(Kind kind, int count) => (kind, count == 1) switch
    {
        (Kind.Origin, true) => "origin",
        (Kind.Origin, false) => "origins",
        (Kind.Source, true) => "source",
        (Kind.Source, false) => "sources",
        (Kind.Statement, true) => "statement",
        (Kind.Statement, false) => "statements",
        (Kind.Page, true) => "page",
        (Kind.Page, false) => "pages",
        (Kind.Tag, true) => "tag",
        (Kind.Tag, false) => "tags",
        (Kind.Task, true) => "task",
        (Kind.Task, false) => "tasks",
        (_, true) => "term",
        _ => "terms",
    };

    /// <summary>
    /// Every entry of the kind, in a fixed order: by title or by name, and statements in the order
    /// of the pages and sections they stand on, then those on no page by their text.
    /// </summary>
    internal static IEnumerable<string> Listed(Store store, Kind kind)
    {
        var byText = StringComparer.OrdinalIgnoreCase;
        switch (kind)
        {
            case Kind.Origin:
                return store.Origins.Values.OrderBy(origin => origin.Title, byText).ThenBy(origin => origin.Id, StringComparer.Ordinal).Select(origin => origin.Id);
            case Kind.Source:
                return store.Sources.Values.OrderBy(source => source.Title, byText).ThenBy(source => source.Id, StringComparer.Ordinal).Select(source => source.Id);
            case Kind.Page:
                return store.Pages.Values.OrderBy(page => page.Title, byText).ThenBy(page => page.Id, StringComparer.Ordinal).Select(page => page.Id);
            case Kind.Tag:
                return store.Tags.Values.OrderBy(tag => tag.Name, byText).ThenBy(tag => tag.Id, StringComparer.Ordinal).Select(tag => tag.Id);
            case Kind.Task:
                return store.Tasks.Values.OrderBy(task => task.Number).Select(task => task.Id);
            case Kind.Term:
                return store.Terms.Values.OrderBy(term => term.Name, byText).ThenBy(term => term.Id, StringComparer.Ordinal).Select(term => term.Id);
        }
        var sectionOrder = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var page in store.Pages.Values.OrderBy(page => page.Title, byText).ThenBy(page => page.Id, StringComparer.Ordinal))
        {
            foreach (var section in page.Sections)
                sectionOrder[section.Id] = sectionOrder.Count;
        }
        var placed = store.Statements.Keys
            .Where(store.Places.ContainsKey)
            .OrderBy(id => sectionOrder[store.Places[id][0].Section.Id])
            .ThenBy(id => IndexOf(store.Places[id][0].Section.Statements, id));
        var alone = store.Statements.Values
            .Where(statement => !store.Places.ContainsKey(statement.Id))
            .OrderBy(statement => statement.Text, byText)
            .ThenBy(statement => statement.Id, StringComparer.Ordinal)
            .Select(statement => statement.Id);
        return placed.Concat(alone);
    }

    static int IndexOf(IReadOnlyList<string> list, string item)
    {
        for (int index = 0; index < list.Count; index++)
        {
            if (list[index] == item)
                return index;
        }
        return -1;
    }

    static string? LocationOf(Store store, string id) =>
        store.Sources.TryGetValue(id, out var source) ? source.Location
        : store.Origins.TryGetValue(id, out var origin) ? origin.Location
        : null;

    /// <summary>
    /// Whether the entry holds a judgment of the model: an origin's rating; a source's assignment
    /// to its origin, its interpretation or its replacement by another source; a statement's
    /// evidence, tags or trust; the kinds of protection of either; a page's check as a whole; a
    /// task's tags, its rest, its end or its kinds of protection. A page's build, a tag's description and a term are records of acts rather than judgments.
    /// </summary>
    static bool JudgedBy(Store store, string id, string model)
    {
        if (store.Origins.TryGetValue(id, out var origin))
            return origin.RatingJudged.Model == model;
        if (store.Sources.TryGetValue(id, out var source))
            return source.OriginJudged?.Model == model || source.Interpretation?.Judged.Model == model || source.ReplacedBy?.Judged.Model == model
                || source.Protection.Any(answer => answer.Judged.Model == model);
        if (store.Statements.TryGetValue(id, out var statement))
            return statement.Evidence.Any(evidence => evidence.Judged.Model == model)
                || statement.TagsJudged?.Model == model
                || statement.Trust?.Judged.Model == model
                || statement.Protection.Any(answer => answer.Judged.Model == model);
        if (store.Pages.TryGetValue(id, out var page))
            return page.Check?.Judged.Model == model;
        if (store.Tasks.TryGetValue(id, out var task))
            return task.TagsJudged?.Model == model || task.Rests?.Judged.Model == model || task.Ended?.Judged.Model == model
                || task.Protection.Any(answer => answer.Judged.Model == model);
        return false;
    }
}
