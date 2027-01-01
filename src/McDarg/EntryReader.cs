using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>A file that fails a check; the message says what is wrong, with its line where it has one.</summary>
internal sealed class FaultException(string message) : Exception(message);

/// <summary>
/// Reads the file of an entry: a front matter block in YAML between two lines ---, then a body.
/// It checks what a single file can show: the fields of the entry's kind, the values of fixed
/// lists and the form of every identifier. Whether an identifier names an entry that exists, and
/// whether supporting evidence closes a cycle, the data folder checks across all files.
/// </summary>
internal static partial class EntryReader
{
    static readonly string[] Ratings = ["reliable", "untested", "not-reliable"];
    static readonly string[] SourceKinds = ["copy", "reference"];
    static readonly string[] Derivations = ["stated", "derived", "assumed"];
    static readonly string[] Relations = ["supports", "contradicts"];
    static readonly string[] TrustLevels = ["confirmed", "probable", "possible", "doubtful", "disputed"];

    /// <summary>The paces at which the subject of a statement or a page ages.</summary>
    public static readonly string[] Paces = ["fast", "slow"];

    public static Origin Origin(string id, string text)
    {
        var (fields, body, _) = Split(text);
        string title = fields.Text("title", required: true)!;
        string? location = fields.Text("location");
        var rating = fields.Map("rating", required: true)!;
        string level = rating.OneOf("level", Ratings, required: true)!;
        var since = rating.Time("since", required: true)!.Value;
        var judged = rating.Stamp("judged", required: true)!;
        rating.Done();
        fields.Done();
        return new Origin(id, title, location, level, since, judged, body.Trim());
    }

    public static Source Source(string id, string text)
    {
        var (fields, body, _) = Split(text);
        string title = fields.Text("title", required: true)!;
        bool isCopy = fields.OneOf("kind", SourceKinds, required: true) == "copy";
        string? location = fields.Text("location");
        string? mediaType = fields.Text("media-type");
        string? partOf = fields.Id("part-of", [Kind.Source]);
        string? pathWithin = fields.Text("path");
        var origin = fields.Map("origin");
        string? originId = origin?.Id("id", [Kind.Origin], required: true);
        var originJudged = origin?.Stamp("judged", required: true);
        origin?.Done();
        bool hardToReread = fields.Flag("hard-to-reread") ?? false;
        bool onlyToSearch = fields.Flag("only-to-search") ?? false;
        var read = fields.Map("read", required: true)!;
        var lastRead = new SourceRead(read.Version("version", required: true)!.Value, read.Fingerprint("fingerprint"), read.Time("at", required: true)!.Value);
        read.Done();
        var interpreted = fields.Map("interpretation");
        var interpretation = interpreted is null
            ? null
            : new Interpretation(interpreted.Version("version", required: true)!.Value, interpreted.Stamp("judged", required: true)!);
        interpreted?.Done();
        var missingSince = fields.Time("missing-since");
        var partsOpenSince = fields.Time("parts-open-since");
        var replaced = fields.Map("replaced-by");
        var replacedBy = replaced is null
            ? null
            : new Replacement(replaced.Id("id", [Kind.Source], required: true)!, replaced.Stamp("judged", required: true)!);
        replaced?.Done();
        var protection = Protection(fields);
        fields.Done();

        if (isCopy)
        {
            if (location is not null)
                throw new FaultException("A copy has no location; location belongs to a reference.");
            if (mediaType is null)
                throw new FaultException("A copy names its media-type, which this one lacks.");
            if (missingSince is not null)
                throw new FaultException("A copy cannot go missing; missing-since belongs to a reference.");
            if (partsOpenSince is not null)
                throw new FaultException("A copy never changes, so none of its parts is to be compared; parts-open-since belongs to a reference.");
            if (hardToReread)
                throw new FaultException("A copy waits for its first interpretation without it; hard-to-reread belongs to a reference.");
            if (lastRead.Version != 1)
                throw new FaultException($"A copy never changes, so its read has version 1, not {lastRead.Version}.");
        }
        else
        {
            if (location is null)
                throw new FaultException("A reference names its location, which this one lacks.");
            if (partOf is not null)
                throw new FaultException("A reference belongs to no other source; part-of belongs to a copy.");
            if (onlyToSearch)
                throw new FaultException("Search never looks into a reference's content; only-to-search belongs to a copy.");
        }
        if ((partOf is null) != (pathWithin is null))
            throw new FaultException("part-of and path stand together or not at all.");
        if (replacedBy?.Id == id)
            throw new FaultException("A source cannot be replaced by itself.");

        return new Source(id, title, isCopy, location, mediaType, partOf, pathWithin, originId, originJudged,
            hardToReread, onlyToSearch, lastRead, interpretation, missingSince, replacedBy, body.Trim()) { PartsOpenSince = partsOpenSince, Protection = protection };
    }

    /// <summary>The answers for the kinds of protection, each kind once.</summary>
    static List<ProtectionAnswer> Protection(Fields fields)
    {
        var answers = fields.Maps("protection").Select(entry =>
        {
            var answer = new ProtectionAnswer(
                entry.Id("id", [Kind.Tag], required: true)!,
                entry.Flag("applies", required: true)!.Value,
                entry.Flag("outdated") ?? false,
                entry.Stamp("judged", required: true)!);
            entry.Done();
            return answer;
        }).ToList();
        if (answers.GroupBy(answer => answer.Kind, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
            throw new FaultException($"protection names {twice.Key} twice, where each kind stands once.");
        return answers;
    }

    public static Statement Statement(string id, string text)
    {
        var (fields, body, _) = Split(text);
        int version = fields.Version("version", required: true)!.Value;
        var written = fields.Stamp("written", required: true)!;
        var evidence = fields.Maps("evidence").Select(entry =>
        {
            var item = new Evidence(
                entry.Id("id", [Kind.Source, Kind.Statement], required: true)!,
                entry.Version("version", required: true)!.Value,
                entry.Time("as-of"),
                entry.OneOf("derivation", Derivations, required: true)!,
                entry.OneOf("relation", Relations, required: true)!,
                entry.Stamp("judged", required: true)!);
            entry.Done();
            return item;
        }).ToList();
        var tagFields = fields.Map("tags");
        var tags = tagFields?.IdList("ids", [Kind.Tag]) ?? [];
        var tagsJudged = tagFields?.Stamp("judged", required: true);
        tagFields?.Done();
        var protection = Protection(fields);
        var trustFields = fields.Map("trust");
        var trust = trustFields is null
            ? null
            : new Trust(
                trustFields.OneOf("level", TrustLevels, required: true)!,
                trustFields.Time("since", required: true)!.Value,
                trustFields.Stamp("judged", required: true)!,
                trustFields.OneOf("ages", Paces));
        // A file may hold a single inputs-as-of in its trust in place of a time for each input, as
        // docs/format.md says; each input without a time of its own then counts from that one.
        var inputsAsOf = trustFields?.Time("inputs-as-of");
        trustFields?.Done();
        fields.Done();
        if (trust is not null)
        {
            evidence = evidence.Select(item => item.AsOf is not null ? item
                : inputsAsOf is { } single ? item with { AsOf = single }
                : throw new FaultException($"as-of is missing in the evidence entry {item.Id}, which an assessed statement's evidence needs.")).ToList();
        }

        string statementText = body.Trim();
        if (statementText.Length == 0)
            throw new FaultException("The statement has no text below its front matter.");
        return new Statement(id, version, written, evidence, tags, tagsJudged, trust, statementText) { Protection = protection };
    }

    public static Tag Tag(string id, string text)
    {
        var (fields, body, _) = Split(text);
        string name = fields.Text("name", required: true)!;
        var described = fields.Stamp("described", required: true)!;
        var protects = fields.Stamp("protects");
        fields.Done();
        string description = body.Trim();
        if (description.Length == 0)
            throw new FaultException("The tag has no description below its front matter.");
        return new Tag(id, name, described, description, protects);
    }

    /// <summary>
    /// A term of the glossary. Its names must each hold a word that search compares and come to
    /// other words than each other; whether they come to other words than the names of other
    /// terms, the data folder checks across all files.
    /// </summary>
    public static Term Term(string id, string text)
    {
        var (fields, body, _) = Split(text);
        string name = fields.Text("name", required: true)!;
        var names = fields.TextList("names");
        var described = fields.Stamp("described", required: true)!;
        var translationFields = fields.Map("translation");
        string? language = translationFields?.OneOf("language", Languages.Translated, required: true);
        string? translatedName = translationFields?.Text("name", required: true);
        var translated = translationFields?.Stamp("written", required: true);
        translationFields?.Done();
        fields.Done();
        string[] parts = TranslationHeading().Split(body, 2);
        string explanation = parts[0].Trim();
        if (explanation.Length == 0)
            throw new FaultException("The term has no explanation below its front matter.");
        string? translatedExplanation = TranslatedBody(parts, language);
        if (Glossary.Problem([name, .. names]) is { } problem)
            throw new FaultException(problem);
        return new Term(id, name, names, described, explanation)
        {
            Translated = language is null ? null : new TermTranslation(language, translated!, translatedName!, translatedExplanation!),
        };
    }

    /// <summary>The levels a reading text records for a statement it names: a trust level, or unassessed.</summary>
    public static readonly string[] BasisLevels = [.. TrustLevels, "unassessed"];

    /// <summary>
    /// A reading text. Whether it names the statements its body and its diagram name, and whether
    /// its subject exists, the data folder checks across all files; a difference of a statement
    /// since only makes the text stale.
    /// </summary>
    public static ReadingText Text(string id, string text)
    {
        var (fields, body, _) = Split(text);
        string of = fields.Id("of", [Kind.Section, Kind.Page], required: true)!;
        var written = fields.Stamp("written", required: true)!;
        var restsOn = fields.Maps("rests-on").Select(entry =>
        {
            var basis = new Basis(
                entry.Id("id", [Kind.Statement], required: true)!,
                entry.Version("version", required: true)!.Value,
                entry.OneOf("level", BasisLevels, required: true)!);
            entry.Done();
            return basis;
        }).ToList();
        // A section's list stands in a group of its own, so that an empty list stays apart from none.
        var section = fields.Map("section");
        var statements = section?.IdList("statements", [Kind.Statement]);
        section?.Done();
        var checkFields = fields.Map("check");
        var check = checkFields is null
            ? null
            : new TextCheck(
                (int)(checkFields.Number("corrections", int.MaxValue, whole: true) ?? throw new FaultException("check.corrections is missing.")),
                checkFields.Stamp("judged", required: true)!);
        checkFields?.Done();
        var translationFields = fields.Map("translation");
        string? language = translationFields?.OneOf("language", Languages.Translated, required: true);
        var translated = translationFields?.Stamp("written", required: true);
        translationFields?.Done();
        fields.Done();
        if (restsOn.Count == 0)
            throw new FaultException("rests-on is missing or empty; a reading text names the statements it rests on.");
        if (restsOn.GroupBy(basis => basis.Id, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
            throw new FaultException($"rests-on names {twice.Key} twice.");
        if (Ids.KindOf(of) == Kind.Section && statements is null)
            throw new FaultException("A section's text records the section's statements in section.statements, which this one lacks.");
        if (Ids.KindOf(of) == Kind.Page && statements is not null)
            throw new FaultException("A page's overview records no list of a section's statements.");
        // No reading text holds a line that begins like a heading, so this one ends the English text.
        string[] parts = TranslationHeading().Split(body, 2);
        string bodyText = parts[0].Trim();
        if (bodyText.Length == 0)
            throw new FaultException("The reading text has no text below its front matter.");
        string? translatedText = TranslatedBody(parts, language);
        if (language is not null && check is null)
            throw new FaultException("The text has a translation but no check; only a checked text is translated.");
        return new ReadingText(id, of, written, restsOn, statements, check, bodyText,
            language is null ? null : new Translation(language, translated!, translatedText!));
    }

    /// <summary>
    /// The translation below the line of translation of a reading text's or a term's body, split
    /// there, or null where the front matter names no language of one; each asks for the other.
    /// </summary>
    static string? TranslatedBody(string[] parts, string? language)
    {
        string? translated = parts.Length > 1 ? parts[1].Trim() : null;
        if (language is null && translated is not null)
            throw new FaultException($"The body holds {TranslationLine}, but the front matter names no translation.");
        if (language is not null && string.IsNullOrEmpty(translated))
            throw new FaultException($"The front matter names a translation, but the body holds no text below {TranslationLine}.");
        return translated;
    }

    /// <summary>The line of a reading text's, a page's or a term's file below which its translation stands.</summary>
    public const string TranslationLine = "## Translation";

    [GeneratedRegex(@"^## Translation[ \t]*\r?$", RegexOptions.Multiline)]
    internal static partial Regex TranslationHeading();

    [GeneratedRegex(@"^## (?<heading>.+?) \{#(?<id>[^}]*)\}$")]
    private static partial Regex SectionHeading();

    /// <summary>The heading of a translated section, below the line that opens a page's translation.</summary>
    [GeneratedRegex(@"^### (?<heading>.+?) \{#(?<id>[^}]*)\}$")]
    internal static partial Regex TranslatedHeading();

    [GeneratedRegex(@"^- (?<id>stm-\S*)$")]
    private static partial Regex StatementLine();

    [GeneratedRegex(@"\[\[(?<id>[^\]]*)\]\]")]
    internal static partial Regex Link();

    public static Page Page(string id, string text)
    {
        var (fields, body, bodyLine) = Split(text);
        string title = fields.Text("title", required: true)!;
        string description = fields.Text("description", required: true)!;
        var built = fields.Stamp("built", required: true)!;
        var checkFields = fields.Map("check");
        var check = checkFields is null
            ? null
            : new PageCheck(checkFields.OneOf("ages", Paces), checkFields.Stamp("judged", required: true)!);
        checkFields?.Done();
        var translationFields = fields.Map("translation");
        var translated = translationFields is null
            ? null
            : new PageTranslation(
                translationFields.OneOf("language", Languages.Translated, required: true)!,
                translationFields.Stamp("written", required: true)!,
                translationFields.Text("title"));
        translationFields?.Done();
        fields.Done();

        var introduction = new List<string>();
        var sections = new List<Section>();
        var links = new List<string>();
        (string Id, string Heading, List<string> Text, List<string> Statements)? open = null;
        string[] lines = body.Split('\n');
        int? translatedFrom = null;
        for (int index = 0; index < lines.Length; index++)
        {
            string line = lines[index].TrimEnd('\r');
            int lineNumber = bodyLine + index;
            // A section's heading ends with its identifier, so this line is none and ends the English page.
            if (TranslationHeading().IsMatch(line))
            {
                translatedFrom = index;
                break;
            }
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                var heading = SectionHeading().Match(line);
                if (!heading.Success || Ids.KindOf(heading.Groups["id"].Value) != Kind.Section)
                    throw new FaultException($"Line {lineNumber}: a section's heading ends with its identifier, such as {{#sec-b8n3r7tz}}.");
                if (open is { } done)
                    sections.Add(new Section(done.Id, done.Heading, string.Join('\n', done.Text).Trim(), done.Statements));
                string sectionId = heading.Groups["id"].Value;
                if (sections.Any(section => section.Id == sectionId))
                    throw new FaultException($"Line {lineNumber}: the page holds the section {sectionId} twice.");
                open = (sectionId, heading.Groups["heading"].Value, [], []);
                continue;
            }
            foreach (Match link in Link().Matches(line))
            {
                string target = link.Groups["id"].Value;
                if (Ids.KindOf(target) is not (Kind.Page or Kind.Section))
                    throw new FaultException($"Line {lineNumber}: the link [[{target}]] names no page or section.");
                links.Add(target);
            }
            if (open is { } current && StatementLine().Match(line) is { Success: true } listed)
            {
                string statementId = listed.Groups["id"].Value;
                if (Ids.KindOf(statementId) != Kind.Statement)
                    throw new FaultException($"Line {lineNumber}: {statementId} is no statement's identifier.");
                current.Statements.Add(statementId);
            }
            else if (open is { } section)
                section.Text.Add(line);
            else
                introduction.Add(line);
        }
        if (open is { } last)
            sections.Add(new Section(last.Id, last.Heading, string.Join('\n', last.Text).Trim(), last.Statements));
        if (translatedFrom is { } from)
        {
            if (translated is null)
                throw new FaultException($"The body holds {TranslationLine}, but the front matter names no translation.");
            TranslateSections(sections, translated.Language, lines, from + 1, bodyLine);
        }
        if (translated is { Title: null } && sections.All(section => section.Translated is null))
            throw new FaultException("The front matter names a translation, but neither the title nor a section has one.");

        return new Page(id, title, description, built, string.Join('\n', introduction).Trim(), sections, links, check) { Translated = translated };
    }

    /// <summary>
    /// Gives the sections of a page their translations, which stand below its line of translation:
    /// for each a heading with the section's identifier and the text under it. A text and its
    /// translation link to the same pages and sections, so the links of the English one count for both.
    /// </summary>
    static void TranslateSections(List<Section> sections, string language, string[] lines, int from, int bodyLine)
    {
        (int At, string Heading, List<string> Text)? open = null;
        for (int index = from; index < lines.Length; index++)
        {
            string line = lines[index].TrimEnd('\r');
            int lineNumber = bodyLine + index;
            if (TranslatedHeading().Match(line) is { Success: true } heading)
            {
                Close();
                string id = heading.Groups["id"].Value;
                int at = sections.FindIndex(section => section.Id == id);
                if (at < 0)
                    throw new FaultException($"Line {lineNumber}: the translation names {id}, which is no section of the page.");
                if (sections[at].Translated is not null)
                    throw new FaultException($"Line {lineNumber}: the translation holds the section {id} twice.");
                open = (at, heading.Groups["heading"].Value, []);
            }
            // A section of the page's own added by hand below the translation would otherwise read as translated text and be lost unseen.
            else if (line.StartsWith("## ", StringComparison.Ordinal) || StatementLine().IsMatch(line))
                throw new FaultException($"Line {lineNumber}: {line} stands below {TranslationLine}, where only translations belong. The page's sections and their statements stand above that line.");
            else if (open is { } current)
                current.Text.Add(line);
            else if (line.Trim().Length > 0)
                throw new FaultException($"Line {lineNumber}: below {TranslationLine} stand the sections, each under a heading such as ### Anführungszeichen {{#sec-b8n3r7tz}}.");
        }
        Close();

        void Close()
        {
            if (open is not { } done)
                return;
            var section = sections[done.At];
            string text = string.Join('\n', done.Text).Trim();
            if (UnlikeTranslation(section.Text, text) is { } unlike)
                throw new FaultException($"The translation of {section.Id} {unlike}.");
            sections[done.At] = section with { Translated = new SectionTranslation(language, done.Heading, text) };
        }
    }

    /// <summary>
    /// Where the translation of a section's own text departs from it, or null: it has one where the
    /// section has a text and none where it has none, and links to the same pages and sections.
    /// </summary>
    internal static string? UnlikeTranslation(string text, string translation)
    {
        if (text.Length == 0 != (translation.Length == 0))
            return text.Length == 0 ? "holds a text, where the section has none of its own" : "lacks the text under the heading, which the section has";
        List<string> Links(string of) => Link().Matches(of).Select(link => link.Value).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var (own, translated) = (Links(text), Links(translation));
        return own.Except(translated, StringComparer.Ordinal).FirstOrDefault() is { } missing ? $"lacks the link {missing} of the section's text"
            : translated.Except(own, StringComparer.Ordinal).FirstOrDefault() is { } added ? $"holds the link {added}, which the section's text does not hold"
            : null;
    }

    /// <summary>
    /// Splits a file into the fields of its front matter and its body, with the body's first line
    /// number in the file.
    /// </summary>
    public static (Fields Fields, string Body, int BodyLine) Split(string text)
    {
        string[] lines = text.Split('\n');
        if (lines[0].TrimEnd('\r') != "---")
            throw new FaultException("The file does not open with a line ---, which begins the front matter.");
        int closing = Array.FindIndex(lines, 1, line => line.TrimEnd('\r') == "---");
        if (closing < 0)
            throw new FaultException("The front matter has no closing line ---.");

        var documents = YamlText.Read(string.Join('\n', lines[1..closing]), "front matter", lineOffset: 1);
        if (documents.Count != 1 || documents[0].RootNode is not YamlMappingNode root)
            throw new FaultException("The front matter holds no fields.");
        return (new Fields(root, null), string.Join('\n', lines[(closing + 1)..]), closing + 2);
    }
}

/// <summary>
/// The fields of a YAML mapping, read with the checks the data folder's format asks for. Each
/// read names the field it expects, and <see cref="Done"/> refuses any field left unread, which
/// the kind does not have.
/// </summary>
internal sealed partial class Fields
{
    readonly Dictionary<string, YamlNode> nodes = new(StringComparer.Ordinal);
    readonly HashSet<string> read = new(StringComparer.Ordinal);
    readonly string? parent;
    readonly int lineOffset;
    readonly YamlNode self;

    /// <param name="lineOffset">What turns a line of the YAML into a line of the file: 1 for a front
    /// matter, which begins on the file's second line, and 0 for a file of YAML alone.</param>
    public Fields(YamlMappingNode map, string? parent, int lineOffset = 1)
    {
        this.parent = parent;
        this.lineOffset = lineOffset;
        self = map;
        foreach (var (key, value) in map.Children)
        {
            if (key is not YamlScalarNode { Value: { } name })
                throw new FaultException($"Line {Line(key)}: a field's name is not plain text.");
            nodes[name] = value;
        }
    }

    public string? Text(string key, bool required = false)
    {
        var node = Get(key, required);
        if (node is null)
            return null;
        if (node is not YamlScalarNode scalar)
            throw Fault(node, $"{Name(key)} holds a list or a group, where text belongs.");
        if (string.IsNullOrWhiteSpace(scalar.Value))
            return required ? throw Fault(node, $"{Name(key)} has no value.") : null;
        return scalar.Value;
    }

    public string? OneOf(string key, string[] values, bool required = false)
    {
        string? value = Text(key, required);
        if (value is not null && !values.Contains(value))
            throw Fault(nodes[key], $"{Name(key)} is {value}, where {string.Join(", ", values)} belongs.");
        return value;
    }

    public int? Version(string key, bool required = false)
    {
        string? value = Text(key, required);
        if (value is null)
            return null;
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int version) && version >= 1
            ? version
            : throw Fault(nodes[key], $"{Name(key)} is {value}, where a whole number from 1 on belongs.");
    }

    public bool? Flag(string key, bool required = false) => Text(key, required) switch
    {
        null => null,
        "true" => true,
        "false" => false,
        var value => throw Fault(nodes[key], $"{Name(key)} is {value}, where true or false belongs."),
    };

    public double? Number(string key, double maximum, bool whole, double minimum = 0)
    {
        string? value = Text(key);
        if (value is null)
            return null;
        return double.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double number)
            && number >= minimum && number <= maximum && (!whole || number == Math.Floor(number))
            ? number
            : throw Fault(nodes[key], $"{Name(key)} is {value}, where {(whole ? "a whole number" : "a number")} from {minimum} to {maximum} belongs.");
    }

    public DateTime? Time(string key, bool required = false)
    {
        string? value = Text(key, required);
        if (value is null)
            return null;
        return DateTime.TryParseExact(value, "yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? time
            : throw Fault(nodes[key], $"{Name(key)} is {value}, where a time in UTC to the millisecond belongs, such as 2026-11-27T20:08:03.123Z.");
    }

    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")]
    private static partial Regex FingerprintPattern();

    public string? Fingerprint(string key)
    {
        string? value = Text(key);
        return value is null || FingerprintPattern().IsMatch(value)
            ? value
            : throw Fault(nodes[key], $"{Name(key)} is {value}, where sha256: and 64 lowercase hexadecimal digits belong.");
    }

    public string? Id(string key, Kind[] kinds, bool required = false)
    {
        string? value = Text(key, required);
        if (value is not null && !kinds.Contains(McDarg.Ids.KindOf(value) ?? (Kind)(-1)))
            throw Fault(nodes[key], $"{Name(key)} is {value}, where the identifier of {Describe(kinds)} belongs.");
        return value;
    }

    public IReadOnlyList<string> IdList(string key, Kind[] kinds)
    {
        var node = Get(key, required: true)!;
        if (node is not YamlSequenceNode list)
            throw Fault(node, $"{Name(key)} is not a list.");
        return list.Children.Select(item => item is YamlScalarNode { Value: { } value } && kinds.Contains(McDarg.Ids.KindOf(value) ?? (Kind)(-1))
            ? value
            : throw Fault(item, $"{Name(key)} holds {(item as YamlScalarNode)?.Value ?? "a group"}, where the identifier of {Describe(kinds)} belongs.")).ToList();
    }

    /// <summary>The names of the group's fields, for a group whose fields the user names.</summary>
    public IEnumerable<string> Names => nodes.Keys;

    /// <summary>A list of identifiers, or null where the field is left out or holds <paramref name="word"/> in its place.</summary>
    public IReadOnlyList<string>? IdListOr(string key, string word, Kind[] kinds) =>
        Get(key, required: false) is not { } node || (node is YamlScalarNode scalar && scalar.Value == word) ? null : IdList(key, kinds);

    /// <summary>A list of identifiers, empty where the field is left out.</summary>
    public IReadOnlyList<string> OptionalIdList(string key, Kind[] kinds) => Get(key, required: false) is null ? [] : IdList(key, kinds);

    /// <summary>A list of texts, each on one line; empty where the field is left out.</summary>
    public IReadOnlyList<string> TextList(string key)
    {
        var node = Get(key, required: false);
        if (node is null)
            return [];
        if (node is not YamlSequenceNode list)
            throw Fault(node, $"{Name(key)} is not a list.");
        return list.Children.Select(item => item is YamlScalarNode { Value: { } value } && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw Fault(item, $"{Name(key)} holds {(item is YamlScalarNode ? "an empty entry" : "a list or a group")}, where text belongs.")).ToList();
    }

    public Fields? Map(string key, bool required = false)
    {
        var node = Get(key, required);
        if (node is null)
            return null;
        return node is YamlMappingNode map
            ? new Fields(map, Name(key), lineOffset)
            : throw Fault(node, $"{Name(key)} is not a group of fields.");
    }

    public IReadOnlyList<Fields> Maps(string key)
    {
        var node = Get(key, required: false);
        if (node is null)
            return [];
        if (node is not YamlSequenceNode list)
            throw Fault(node, $"{Name(key)} is not a list.");
        return list.Children.Select((item, index) => item is YamlMappingNode map
            ? new Fields(map, $"{Name(key)}[{index + 1}]", lineOffset)
            : throw Fault(item, $"Entry {index + 1} of {Name(key)} is not a group of fields.")).ToList();
    }

    /// <summary>The record of who did something and when, such as {by: claude-code/2.1.331, model: claude-opus-5-5, at: …}.</summary>
    public Stamp? Stamp(string key, bool required = false)
    {
        var fields = Map(key, required);
        if (fields is null)
            return null;
        string by = fields.Text("by", required: true)!;
        string? model = fields.Text("model");
        var at = fields.Time("at", required: true)!.Value;
        fields.Done();
        bool withoutModel = by == McDarg.Stamp.WebView;
        if (withoutModel && model is not null)
            throw Fault(nodes[key], $"{Name(key)} names a model for a change in the web view, which has none.");
        if (!withoutModel && model is null)
            throw Fault(nodes[key], $"{Name(key)} names no model.");
        return new Stamp(by, model, at);
    }

    /// <summary>Passes over a field that sets nothing, whatever it holds, so that <see cref="Done"/> does not refuse it.</summary>
    public void PassOver(string key) => read.Add(key);

    /// <summary>Refuses a field that no read asked for, which the kind does not have.</summary>
    public void Done()
    {
        foreach (var (name, node) in nodes)
        {
            if (!read.Contains(name))
                throw Fault(node, $"{Name(name)} is no field of its kind.");
        }
    }

    YamlNode? Get(string key, bool required)
    {
        read.Add(key);
        if (nodes.TryGetValue(key, out var node))
            return node;
        return required ? throw Fault(self, $"{Name(key)} is missing.") : null;
    }

    string Name(string key) => parent is null ? key : $"{parent}.{key}";

    static string Describe(Kind[] kinds) => string.Join(" or ", kinds.Select(Ids.WithArticle));

    long Line(YamlNode node) => node.Start.Line + lineOffset;

    FaultException Fault(YamlNode node, string message) => new($"Line {Line(node)}: {message}");
}
