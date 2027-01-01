using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>
/// Writes the file of an entry as docs/format.md describes it: a front matter block in YAML
/// between two lines ---, then a body, with lines that end in LF. Text that YAML could read as
/// something else, such as a tag named no or 2024, stands in double quotes. Every file is read
/// back before it is written, so that the server never writes a file it would refuse at its next
/// start.
/// </summary>
internal static partial class EntryWriter
{
    /// <summary>The text of the entry's file, read back once to make sure it says what the entry holds.</summary>
    public static string Text(object entry)
    {
        string text = Compose(entry);
        object back = entry switch
        {
            Origin origin => EntryReader.Origin(origin.Id, text),
            Source source => EntryReader.Source(source.Id, text),
            Statement statement => EntryReader.Statement(statement.Id, text),
            Tag tag => EntryReader.Tag(tag.Id, text),
            Term term => EntryReader.Term(term.Id, text),
            Page page => EntryReader.Page(page.Id, text),
            ReadingText reading => EntryReader.Text(reading.Id, text),
            UserTask task => EntryReader.Task(task.Id, text),
            Attachment attachment => EntryReader.Attachment(attachment.Id, text),
            Area area => EntryReader.Area(area.Id, text),
            _ => throw new ArgumentException($"{entry.GetType().Name} is no entry with a file of its own.", nameof(entry)),
        };
        if (Compose(back) != text)
            throw new InvalidOperationException($"The file of {IdOf(entry)} would not read back as written:\n{text}");
        return text;
    }

    static string IdOf(object entry) => entry switch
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
        _ => "?",
    };

    static string Compose(object entry) => entry switch
    {
        Origin origin => Origin(origin),
        Source source => Source(source),
        Statement statement => Statement(statement),
        Tag tag => Tag(tag),
        Term term => Term(term),
        ReadingText reading => Text(reading),
        UserTask task => Task(task),
        Attachment attachment => Attachment(attachment),
        Area area => Area(area),
        _ => Page((Page)entry),
    };

    static string Text(ReadingText reading)
    {
        var front = new StringBuilder("---\n");
        front.Append("of: ").Append(reading.Of).Append('\n')
            .Append("written: ").Append(Stamp(reading.Written)).Append('\n')
            .Append("rests-on:\n");
        foreach (var basis in reading.RestsOn)
            front.Append("  - {id: ").Append(basis.Id).Append(", version: ").Append(basis.Version).Append(", level: ").Append(basis.Level).Append("}\n");
        if (reading.Statements is { } statements)
            front.Append("section:\n").Append("  statements: [").AppendJoin(", ", statements).Append("]\n");
        if (reading.Check is { } check)
        {
            front.Append("check:\n")
                .Append("  corrections: ").Append(check.Corrections).Append('\n')
                .Append("  judged: ").Append(Stamp(check.Judged)).Append('\n');
        }
        if (reading.Translation is not { } translation)
            return Close(front, reading.Body);
        front.Append("translation:\n")
            .Append("  language: ").Append(translation.Language).Append('\n')
            .Append("  written: ").Append(Stamp(translation.Written)).Append('\n');
        return Close(front, $"{reading.Body}\n\n{EntryReader.TranslationLine}\n\n{translation.Body}");
    }

    static string Origin(Origin origin)
    {
        var front = new StringBuilder("---\n");
        Field(front, "title", origin.Title);
        Field(front, "location", origin.Location);
        front.Append("rating:\n")
            .Append("  level: ").Append(origin.Rating).Append('\n')
            .Append("  since: ").Append(Clock.Exact(origin.RatingSince)).Append('\n')
            .Append("  judged: ").Append(Stamp(origin.RatingJudged)).Append('\n');
        return Close(front, origin.Description);
    }

    static string Source(Source source)
    {
        var front = new StringBuilder("---\n");
        Field(front, "title", source.Title);
        front.Append("kind: ").Append(source.IsCopy ? "copy" : "reference").Append('\n');
        Field(front, "location", source.Location);
        Field(front, "media-type", source.MediaType);
        if (source.PartOf is not null)
            front.Append("part-of: ").Append(source.PartOf).Append('\n');
        Field(front, "path", source.PathWithin);
        if (source.OriginId is not null)
        {
            front.Append("origin:\n")
                .Append("  id: ").Append(source.OriginId).Append('\n')
                .Append("  judged: ").Append(Stamp(source.OriginJudged!)).Append('\n');
        }
        if (source.HardToReread)
            front.Append("hard-to-reread: true\n");
        if (source.OnlyToSearch)
            front.Append("only-to-search: true\n");
        front.Append("read:\n").Append("  version: ").Append(source.Read.Version).Append('\n');
        if (source.Read.Fingerprint is not null)
            front.Append("  fingerprint: ").Append(source.Read.Fingerprint).Append('\n');
        front.Append("  at: ").Append(Clock.Exact(source.Read.At)).Append('\n');
        if (source.Interpretation is { } interpretation)
        {
            front.Append("interpretation:\n")
                .Append("  version: ").Append(interpretation.Version).Append('\n')
                .Append("  judged: ").Append(Stamp(interpretation.Judged)).Append('\n');
        }
        if (source.MissingSince is { } missing)
            front.Append("missing-since: ").Append(Clock.Exact(missing)).Append('\n');
        if (source.PartsOpenSince is { } open)
            front.Append("parts-open-since: ").Append(Clock.Exact(open)).Append('\n');
        if (source.ReplacedBy is { } replacement)
        {
            front.Append("replaced-by:\n")
                .Append("  id: ").Append(replacement.Id).Append('\n')
                .Append("  judged: ").Append(Stamp(replacement.Judged)).Append('\n');
        }
        Protection(front, source.Protection);
        return Close(front, source.Description);
    }

    static void Protection(StringBuilder front, IReadOnlyList<ProtectionAnswer> answers)
    {
        if (answers.Count == 0)
            return;
        front.Append("protection:\n");
        foreach (var answer in answers)
        {
            front.Append("  - id: ").Append(answer.Kind).Append('\n')
                .Append("    applies: ").Append(answer.Applies ? "true" : "false").Append('\n');
            if (answer.Outdated)
                front.Append("    outdated: true\n");
            front.Append("    judged: ").Append(Stamp(answer.Judged)).Append('\n');
        }
    }

    static string Statement(Statement statement)
    {
        var front = new StringBuilder("---\n");
        front.Append("version: ").Append(statement.Version).Append('\n')
            .Append("written: ").Append(Stamp(statement.Written)).Append('\n');
        if (statement.Evidence.Count > 0)
        {
            front.Append("evidence:\n");
            foreach (var evidence in statement.Evidence)
            {
                front.Append("  - id: ").Append(evidence.Id).Append('\n')
                    .Append("    version: ").Append(evidence.Version).Append('\n');
                if (evidence.AsOf is { } asOf)
                    front.Append("    as-of: ").Append(Clock.Exact(asOf)).Append('\n');
                front.Append("    derivation: ").Append(evidence.Derivation).Append('\n')
                    .Append("    relation: ").Append(evidence.Relation).Append('\n')
                    .Append("    judged: ").Append(Stamp(evidence.Judged)).Append('\n');
            }
        }
        if (statement.Tags.Count > 0)
        {
            front.Append("tags:\n")
                .Append("  ids: [").AppendJoin(", ", statement.Tags).Append("]\n")
                .Append("  judged: ").Append(Stamp(statement.TagsJudged!)).Append('\n');
        }
        Protection(front, statement.Protection);
        if (statement.Trust is { } trust)
        {
            front.Append("trust:\n")
                .Append("  level: ").Append(trust.Level).Append('\n')
                .Append("  since: ").Append(Clock.Exact(trust.Since)).Append('\n');
            if (trust.Ages is { } ages)
                front.Append("  ages: ").Append(ages).Append('\n');
            front.Append("  judged: ").Append(Stamp(trust.Judged)).Append('\n');
        }
        return Close(front, statement.Text);
    }

    static string Tag(Tag tag)
    {
        var front = new StringBuilder("---\n");
        Field(front, "name", tag.Name);
        front.Append("described: ").Append(Stamp(tag.Described)).Append('\n');
        if (tag.Protects is { } protects)
            front.Append("protects: ").Append(Stamp(protects)).Append('\n');
        return Close(front, tag.Description);
    }

    static string Term(Term term)
    {
        var front = new StringBuilder("---\n");
        Field(front, "name", term.Name);
        if (term.Names.Count > 0)
            front.Append("names: [").AppendJoin(", ", term.Names.Select(name => Scalar(name, flow: true))).Append("]\n");
        front.Append("described: ").Append(Stamp(term.Described)).Append('\n');
        if (term.Translated is not { } translated)
            return Close(front, term.Explanation);
        front.Append("translation:\n")
            .Append("  language: ").Append(translated.Language).Append('\n')
            .Append("  name: ").Append(Scalar(translated.Name, flow: false)).Append('\n')
            .Append("  written: ").Append(Stamp(translated.Written)).Append('\n');
        return Close(front, $"{term.Explanation}\n\n{EntryReader.TranslationLine}\n\n{translated.Explanation}");
    }

    static string Page(Page page)
    {
        var front = new StringBuilder("---\n");
        Field(front, "title", page.Title);
        Field(front, "description", page.Description);
        front.Append("built: ").Append(Stamp(page.Built)).Append('\n');
        if (page.Check is { } check)
        {
            front.Append("check:\n");
            if (check.Ages is { } ages)
                front.Append("  ages: ").Append(ages).Append('\n');
            front.Append("  judged: ").Append(Stamp(check.Judged)).Append('\n');
        }
        if (page.Translated is { } translated)
        {
            front.Append("translation:\n").Append("  language: ").Append(translated.Language).Append('\n');
            if (translated.Title is { } title)
                front.Append("  title: ").Append(Scalar(title, flow: false)).Append('\n');
            front.Append("  written: ").Append(Stamp(translated.Written)).Append('\n');
        }
        var body = new StringBuilder(page.Introduction);
        foreach (var section in page.Sections)
        {
            if (body.Length > 0)
                body.Append("\n\n");
            body.Append("## ").Append(section.Heading).Append(" {#").Append(section.Id).Append('}');
            if (section.Text.Length > 0)
                body.Append("\n\n").Append(section.Text);
            if (section.Statements.Count > 0)
                body.Append("\n\n").AppendJoin('\n', section.Statements.Select(statement => $"- {statement}"));
        }
        if (page.Sections.Any(section => section.Translated is not null))
            body.Append("\n\n").Append(EntryReader.TranslationLine);
        foreach (var section in page.Sections)
        {
            if (section.Translated is not { } own)
                continue;
            body.Append("\n\n### ").Append(own.Heading).Append(" {#").Append(section.Id).Append('}');
            if (own.Text.Length > 0)
                body.Append("\n\n").Append(own.Text);
        }
        return Close(front, body.ToString());
    }

    static string Close(StringBuilder front, string body)
    {
        front.Append("---\n");
        if (body.Length > 0)
            front.Append(body).Append('\n');
        return front.ToString();
    }

    static void Field(StringBuilder front, string name, string? value)
    {
        if (value is not null)
            front.Append(name).Append(": ").Append(Scalar(value, flow: false)).Append('\n');
    }

    /// <summary>The record of who did something and when, such as {by: claude-code/2.1.331, model: claude-opus-5-5, at: …}.</summary>
    internal static string Stamp(Stamp stamp) => stamp.Model is null
        ? $"{{by: {Scalar(stamp.By, flow: true)}, at: {Clock.Exact(stamp.At)}}}"
        : $"{{by: {Scalar(stamp.By, flow: true)}, model: {Scalar(stamp.Model, flow: true)}, at: {Clock.Exact(stamp.At)}}}";

    // What YAML could read as a boolean, a null, a number or a date: such text is quoted.
    [GeneratedRegex(@"^(?:true|false|yes|no|on|off|y|n|null|~|[-+.]?[0-9].*|\.(?:inf|nan))$", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex ReadAsOther();

    /// <summary>
    /// A text as YAML writes it: plain where it reads back as the same text in every YAML reader,
    /// and in double quotes otherwise. In flow style, such as a record of who did something or a
    /// term's names, a comma or a bracket would end the value, so there it is quoted as well.
    /// </summary>
    internal static string Scalar(string value, bool flow)
    {
        bool plain = value.Length > 0
            && value == value.Trim()
            && !ReadAsOther().IsMatch(value)
            && !"-?:,[]{}#&*!|>'\"%@`".Contains(value[0])
            && !value.Contains(": ", StringComparison.Ordinal)
            && !value.Contains(" #", StringComparison.Ordinal)
            && !value.EndsWith(':')
            && !value.Any(character => char.IsControl(character) || character is '\u0085' or (char)0x2028 or (char)0x2029 or (char)0xFEFF)
            && !(flow && value.IndexOfAny(['{', '}', '[', ']', ',']) >= 0);
        if (plain && ReadsBack(value, value, flow))
            return value;
        string quoted = Quoted(value);
        return ReadsBack(quoted, value, flow)
            ? quoted
            : throw new InvalidOperationException($"The text {quoted} does not read back from YAML as written.");
    }

    static string Quoted(string value)
    {
        var quoted = new StringBuilder("\"");
        foreach (char character in value)
        {
            switch (character)
            {
                case '"': quoted.Append("\\\""); break;
                case '\\': quoted.Append("\\\\"); break;
                case '\n': quoted.Append("\\n"); break;
                case '\r': quoted.Append("\\r"); break;
                case '\t': quoted.Append("\\t"); break;
                default:
                    if (char.IsControl(character) || character is '\u0085' or (char)0x2028 or (char)0x2029 or (char)0xFEFF)
                        quoted.Append($"\\u{(int)character:x4}");
                    else
                        quoted.Append(character);
                    break;
            }
        }
        return quoted.Append('"').ToString();
    }

    /// <summary>Whether the text reads back as the value, in flow style both in a mapping and in a list.</summary>
    static bool ReadsBack(string written, string value, bool flow) => flow
        ? ReadsBackFrom($"{{k: {written}}}", value, inList: false) && ReadsBackFrom($"k: [{written}]", value, inList: true)
        : ReadsBackFrom($"k: {written}", value, inList: false);

    static bool ReadsBackFrom(string yamlText, string value, bool inList)
    {
        IList<YamlDocument> documents;
        try
        {
            documents = YamlText.Read(yamlText);
        }
        catch (FaultException)
        {
            return false;
        }
        if (documents.Count != 1 || documents[0].RootNode is not YamlMappingNode { Children.Count: 1 } map)
            return false;
        YamlNode? node = map.Children.Values.Single();
        if (inList)
            node = node is YamlSequenceNode { Children.Count: 1 } list ? list.Children[0] : null;
        return node is YamlScalarNode { Value: { } read } && read == value;
    }
}
