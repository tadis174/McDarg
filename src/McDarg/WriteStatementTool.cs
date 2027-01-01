using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>An entry of write_statement's evidence, as a client passes it.</summary>
internal sealed record EvidenceItem(
    [property: JsonPropertyName("id")] string? Id,
    [property: JsonPropertyName("sealed")] string? Sealed,
    [property: JsonPropertyName("derivation"), AllowedValues("stated", "derived", "assumed")] string? Derivation,
    [property: JsonPropertyName("relation"), AllowedValues("supports", "contradicts")] string? Relation);

/// <summary>Where write_statement places a statement: a section, and optionally the statement it follows.</summary>
internal sealed record PlaceItem(
    [property: JsonPropertyName("section")] string Section,
    [property: JsonPropertyName("after")] string? After = null);

/// <summary>The tool write_statement. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class WriteStatementTool
{
    static readonly string[] Derivations = ["stated", "derived", "assumed"];
    static readonly string[] Relations = ["supports", "contradicts"];
    static readonly string[] Levels = ["confirmed", "probable", "possible", "doubtful", "disputed"];
    static readonly string[] Paces = ["fast", "slow", "none"];

    public const string Description = """
        Creates a statement or changes one: its text, what it rests on, its tags and the assessment of its trust. To create one, leave out id; to change one, pass its id and the sealed value from reading it in the full form. Every call names your exact model name.

        A statement is one claim in English that stands on its own and states what holds now, in one to three short, plain sentences: the claim and, where it needs them, its condition and its reason. Several facts are several statements, never one sentence that joins them: write 'The cache holds 100 entries; a restart empties it, since it lives in memory' as 'The cache holds 100 entries.' and 'A restart empties the cache. It lives in memory only.' What follows only from several statements, such as the rule they add up to or what to do about it, is a statement of its own that rests on them, each as derived. A date or a version stands in it only where it is part of the claim; the time of your assessment is kept beside it. Search first, so that you extend a statement the store holds rather than writing it twice.

        evidence lists what the statement rests on and what contradicts it, sources and other statements, each with the sealed value from your last read or write of it; the server refuses an entry that changed since. For each, derivation says how the statement follows from it: stated, it says so in substance; derived, the statement is concluded from it; assumed, it is taken as likely without being said. relation is supports or contradicts. A supporting entry must not close a cycle, while two statements may contradict each other. Passing evidence replaces the whole list.

        tags lists the statement's tags, each by its name or its identifier, all from the store's list, which search with kind tag shows; a new tag is created with write_tag first. protection names the kinds of protection that apply, by the text itself: an insight drawn from a customer's mail falls under none for its source alone, while a statement repeating its details does.

        trust is your assessment: confirmed, probable, possible, doubtful or disputed. As guidance: a source supports a statement strongly when its origin is reliable and the statement is stated there; medium when its origin is reliable and the statement is derived, or its origin is untested and the statement is stated; weakly in every other case. A statement is confirmed when at least two independent origins give it at least medium support; probable with one strong support; possible with one medium support; doubtful with weak support only; disputed when a source contradicts it whose origin is at least as reliable as its most reliable supporting origin. Depart from the guidance where the content calls for it, such as a source that supports only the edge of a statement or a contradiction that concerns a detail.

        With trust, ages says how fast the statement's subject ages: fast, such as the newest version of a program; slow, such as a program's behavior; none, such as a past event. Left out, the statement keeps its pace. Once the days the settings give its pace have passed since the assessment, the statement waits on the list of work.

        A change of the text or of evidence without trust keeps the old assessment and marks the statement for a check; give trust in the same call where you have assessed it anew. To clear a mark after checking, give the assessment again; that is the statement's check, from which its reads and its pace count anew. Where a changed source no longer holds what the statement rests on, do not pass that entry again: correct the statement, rest it on where the claim now stands, or else leave out trust to keep the mark and tell the user. Where a statement you check rests on a reference to a large file as a whole and is about parts of it, put those parts' references in its evidence in place of that reference alone, in the call that gives trust, as write_source says of a large file.

        place puts the statement on a page, in a section, last or after a statement of it; to put it first, order the section with write_page.
        """;

    [McpServerTool(Name = "write_statement", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WriteStatement(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The statement to change; left out to create one.")] string? id = null,
        [Description("The statement's sealed value; with `id` only.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("The statement's text. Required to create.")] string? text = null,
        [Description("What the statement rests on and what contradicts it; replaces the list. `derivation` is `stated`, `derived` or `assumed`, `relation` is `supports` or `contradicts`.")] List<EvidenceItem>? evidence = null,
        [Description("The statement's tags, each by its name or its identifier; replaces the list.")] List<string>? tags = null,
        [Description("The kinds of protection that apply to the text, by their descriptions; empty where none does. Every other kind counts as not applying. Left out, a new or changed text is not classified.")] List<string>? protection = null,
        [Description("The assessment."), AllowedValues("confirmed", "probable", "possible", "doubtful", "disputed")] string? trust = null,
        [Description("How fast the statement's subject ages; with `trust` only. Left out, the pace stays."), AllowedValues("fast", "slow", "none")] string? ages = null,
        [Description("A section to place the statement in, and optionally the statement after which it stands; without `after` it stands last.")] PlaceItem? place = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            Statement? old = null;
            bool anew = false;
            DateTime? statementRead = null;
            if (id is not null)
            {
                var (entry, faulty, refusal) = Tools.Target(store, seals, id, @sealed, Kind.Statement);
                if (refusal is not null)
                    return refusal;
                (old, anew) = ((Statement?)entry, faulty);
                statementRead = Seals.TimeOf(@sealed!);
            }
            else if (@sealed is not null)
                return Tools.Refuse("sealed goes with id, to change an existing statement; leave both out to create one.");
            if (ages is not null && trust is null)
                return Tools.Refuse("ages goes with trust, since the pace is judged with the assessment. Give trust as well, or leave ages out.");
            if (old is not null && text is null && evidence is null && tags is null && protection is null && trust is null && place is null)
                return Tools.Refuse("The call changes nothing: give text, evidence, tags, protection, trust or place.");

            string? newText = text is null ? null : Tools.Clean(text);
            if (old is null && newText is null)
                return Tools.Refuse("text is missing, which a new statement requires.");
            if (newText is not null && Tools.OneLineOnly("text", newText) is { } badText)
                return badText;
            if (trust is not null && !Levels.Contains(trust))
                return Tools.Refuse($"trust is {trust}, where confirmed, probable, possible, doubtful or disputed belongs.");
            if (ages is not null && !Paces.Contains(ages))
                return Tools.Refuse($"ages is {ages}, where fast, slow or none belongs.");

            // An application cannot check a statement against what it does not see.
            var unseen = old?.Evidence.Where(item => store.IsHidden(item.Id)).ToList() ?? [];
            if (trust is not null && unseen.Count > 0)
                return Tools.Refuse($"{id} rests on {string.Join(", ", unseen.Select(item => item.Id))}, protected and not shown to this application, so it cannot assess the statement. Leave out trust, and have it checked in an application that sees them.");

            var stamp = Tools.StampOf(server, model);
            string statementId = id ?? Ids.New(Kind.Statement, store.Exists);

            List<Evidence>? newEvidence = null;
            if (evidence is not null)
            {
                newEvidence = [];
                foreach (var (item, index) in evidence.Select((item, index) => (item, index + 1)))
                {
                    string at = $"evidence[{index}]";
                    if (item is null || string.IsNullOrWhiteSpace(item.Id))
                        return Tools.Refuse($"{at}.id is missing: the source or statement the statement rests on, or that contradicts it.");
                    if (item.Id == statementId)
                        return Tools.Refuse("A statement cannot rest on itself.");
                    if (newEvidence.Any(other => other.Id == item.Id))
                        return Tools.Refuse($"{item.Id} stands twice in evidence; name each source or statement once.");
                    if (store.IsHidden(item.Id))
                        return Tools.Refuse($"{item.Id} is protected and not shown to this application, so it cannot name it in evidence. Evidence of the statement that it does not see stays by itself.");
                    if (!store.Sources.ContainsKey(item.Id) && !store.Statements.ContainsKey(item.Id))
                        return store.Faulty.ContainsKey(item.Id)
                            ? Tools.Refuse($"{item.Id} is faulty; repair it before a statement rests on it.")
                            : Tools.NoEntry($"{at}.id", item.Id, "a source or a statement");
                    if (Tools.Unsealed(store, seals, item.Id, item.Sealed, $"{at}.sealed") is { } unsealed)
                        return unsealed;
                    if (item.Derivation is null || !Derivations.Contains(item.Derivation))
                        return Tools.Refuse($"{at}.derivation is {item.Derivation ?? "missing"}, where stated, derived or assumed belongs.");
                    if (item.Relation is null || !Relations.Contains(item.Relation))
                        return Tools.Refuse($"{at}.relation is {item.Relation ?? "missing"}, where supports or contradicts belongs.");
                    // The assessment counts an input's changes from the time the model received it,
                    // so a call without trust leaves an input that stood in the evidence before with
                    // the time it held, and only a new input takes the time of its sealed value.
                    var received = trust is null && old?.Evidence.FirstOrDefault(before => before.Id == item.Id)?.AsOf is { } kept
                        ? kept
                        : Seals.TimeOf(item.Sealed!)!.Value;
                    newEvidence.Add(new Evidence(item.Id, store.VersionOf(item.Id)!.Value, received, item.Derivation, item.Relation, stamp));
                }
                newEvidence.AddRange(unseen);
                if (Cycle(store, statementId, newEvidence) is { } closing)
                    return Tools.Refuse($"{closing} rests on {statementId} through its supporting evidence, so {statementId} cannot rest on it in turn; it may contradict it.");
            }

            List<string>? newTags = null;
            if (tags is not null)
            {
                newTags = [];
                foreach (var (tag, index) in tags.Select((tag, index) => (tag, index + 1)))
                {
                    if (string.IsNullOrWhiteSpace(tag))
                        return Tools.Refuse($"tags[{index}] is missing: a tag's name or identifier.");
                    var (tagId, refusal) = Tools.TagOf(store, "tags", tag, "a statement carries it", writing: true);
                    if (refusal is not null)
                        return refusal;
                    if (!newTags.Contains(tagId!))
                        newTags.Add(tagId!);
                }
            }

            var (applying, unknownKind) = Tools.KindsNamed(store, "protection", protection ?? []);
            if (unknownKind is not null)
                return unknownKind;

            (Page Page, Section Section)? target = null;
            if (place is not null)
            {
                if (string.IsNullOrWhiteSpace(place.Section))
                    return Tools.Refuse("place.section is missing: the section to place the statement in.");
                if (!store.Sections.TryGetValue(place.Section, out var found))
                    return Tools.NoEntry("place.section", place.Section, "a section");
                if (place.After is not null && (place.After == statementId || !found.Section.Statements.Contains(place.After)))
                    return Tools.Refuse($"place.after is {place.After}, which is no other statement of {place.Section}; leave it out to place the statement last.");
                target = found;
            }

            string finalText = newText ?? old!.Text;
            bool textChanged = old is not null && finalText != old.Text;
            var finalEvidence = (IReadOnlyList<Evidence>?)newEvidence ?? old?.Evidence ?? [];
            bool evidenceChanged = old is not null && newEvidence is not null && !SameEvidence(newEvidence, old.Evidence);
            Trust? finalTrust = old?.Trust;
            if (trust is not null)
            {
                // With evidence, each input takes the time of the sealed value passed with it. An
                // assessment given with the statement's own sealed value alone records that read as
                // the time of every input, with the versions that read saw. Its pace stays where the
                // call leaves ages out.
                string? pace = ages switch { null => old?.Trust?.Ages, "none" => null, _ => ages };
                finalTrust = new Trust(trust, old?.Trust is { } before && before.Level == trust ? before.Since : stamp.At, stamp, pace);
                if (newEvidence is null)
                    finalEvidence = finalEvidence.Select(item => item with { Version = store.VersionOf(item.Id) ?? item.Version, AsOf = statementRead }).ToList();
            }
            var finalTags = (IReadOnlyList<string>?)newTags ?? old?.Tags ?? [];
            var statement = new Statement(
                statementId,
                old is null ? anew ? Tools.FirstVersion(store, statementId) : 1 : textChanged ? old.Version + 1 : old.Version,
                old is null || textChanged || evidenceChanged ? stamp : old.Written,
                finalEvidence,
                finalTags,
                newTags is null ? old?.TagsJudged : finalTags.Count > 0 ? stamp : null,
                finalTrust,
                finalText)
            {
                Protection = protection is not null ? Tools.Classified(store, textChanged ? Tools.Outdated(old!.Protection) : old?.Protection ?? [], applying, stamp)
                    : textChanged ? Tools.Outdated(old!.Protection)
                    : old?.Protection ?? [],
            };

            var change = new Change(store, stamp);
            change.Put(statement);
            Page? placed = null;
            if (target is { } where)
            {
                var statements = where.Section.Statements.Where(other => other != statementId).ToList();
                statements.Insert(place!.After is null ? statements.Count : statements.IndexOf(place.After) + 1, statementId);
                var section = where.Section with { Statements = statements };
                placed = where.Page with { Sections = where.Page.Sections.Select(other => other.Id == section.Id ? section : other).ToList(), Built = stamp };
                change.Put(placed);
            }
            change.Commit();

            string done = old is not null ? "changed" : anew ? "written anew" : "created";
            var answer = new System.Text.StringBuilder($"{statementId} {done}, version {statement.Version}, sealed {Tools.SealOf(store, seals, statementId)}");
            if (placed is not null)
            {
                string after = place!.After is null ? "" : $", after {place.After}";
                answer.Append($"\nPlaced in {placed.Title} › {target!.Value.Section.Heading} ({target.Value.Section.Id}){after}; {placed.Id} sealed {Tools.SealOf(store, seals, placed.Id)}");
            }
            if (statement.Trust is not null && trust is null && (textChanged || evidenceChanged))
                answer.Append("\nMarked for a check, since its text or evidence changed without a new assessment.");
            if (old is null || textChanged || protection is not null)
                answer.Append(Tools.OpenLine(store, statement.Protection));
            bool levelChanged = trust is not null && old?.Trust?.Level != trust;
            if (textChanged || levelChanged || anew)
                answer.Append(Tools.MarkedLine(store, Tools.RestingOn(store, statementId), " resting on it"));
            return Tools.Answer(answer.ToString());
        });

    static bool SameEvidence(IReadOnlyList<Evidence> one, IReadOnlyList<Evidence> other) =>
        one.Count == other.Count && one.Zip(other).All(pair =>
            pair.First.Id == pair.Second.Id && pair.First.Version == pair.Second.Version
            && pair.First.Derivation == pair.Second.Derivation && pair.First.Relation == pair.Second.Relation);

    /// <summary>
    /// The statement among the supporting evidence from which supporting evidence leads back to
    /// the statement, which would close a cycle; or null.
    /// </summary>
    static string? Cycle(Store store, string statementId, IEnumerable<Evidence> evidence)
    {
        foreach (var start in evidence.Where(item => item.Relation == "supports" && store.Statements.ContainsKey(item.Id)))
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var open = new Stack<string>([start.Id]);
            while (open.Count > 0)
            {
                string current = open.Pop();
                if (current == statementId)
                    return start.Id;
                if (!seen.Add(current) || !store.Statements.TryGetValue(current, out var statement))
                    continue;
                foreach (var item in statement.Evidence.Where(item => item.Relation == "supports"))
                    open.Push(item.Id);
            }
        }
        return null;
    }
}
