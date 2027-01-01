using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool read. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class ReadTool
{
    // A long text copy is delivered in pieces of at most this many characters.
    internal const int PieceLength = 40_000;

    // Claude Code diverts an answer of 50,000 characters or more into a file.
    const int AnswerBudget = 49_000;

    // Claude Code fails an answer above 16 MiB, and a file grows by a third in base64.
    const long LargestDelivered = 12_500_000;

    public const string Description = """
        Reads one entry by its identifier; with the word settings in its place, the store's settings; or with a workflow's name, take_in, record, check_page or maintain, that workflow's steps, to follow when the user asks for it.

        By default it shows the form for use, which leaves out what only maintenance needs and names the entry's identifier once. A page shows its outline: its overview, once checked, with the notes of the statements it rests on, or else its introduction, each section's heading with the section's identifier and number of statements, and its last section, which says what the page covers and what is open, in full. A section shows its own text and its statements. A statement shows its text. A source, an origin or a tag shows its title and description, a source that another replaces also names that one, and a term shows its name, its other names and its explanation. An area shows its name and description, and an attachment its description; a task is read with read_task. A statement that is not established carries a note in brackets: (possible), (doubtful), (disputed), (unassessed) or (check pending); one whose check is due because time has passed, the day of its last check, such as (as of 2026-11-28, check due). A link to another page shows that page's title; follow it with search.

        With full set, read shows the full form, which every change needs: every field of the entry; each judgment with the model that made it and its time; what the server computes for the entry, such as whether the reading text of a page or a section shows, is stale or waits for its check, a statement's mark with what changed since its assessment, for example src-9w4k2m7q now v4, checked v3, or an origin's record of how many of its statements sources of other origins confirm and contradict, or how often a statement or a page was read for use since its last check, when last, and since when its check is due; and the entry's sealed value. Entries it holds or names appear briefly, with identifier, title or text, and note. Pass the sealed value back with any change of this entry.

        With with_content set, read delivers the content of a copy or of a task's attachment: text in the answer, a long text in pieces, of which piece chooses one; an image as an image; any other format, such as PDF, Word or a mail, as an embedded file with its media type, which your program may save as a file for you to read with your own tools. With as_text set as well, read delivers the text McDarg reads from a PDF, a Word document in the .docx format or a mail, in pieces as a text copy's, a PDF's pages each after a line such as [page 12], a mail's attachments each after a line that names it, with its text where McDarg can read it; a search's passage in such a copy names its piece of that text. A reference's content is not in the store: read it where its location says.

        Times stand in UTC, such as 2026-11-28T14:52Z.
        """;

    [McpServerTool(Name = "read", ReadOnly = true, OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult Read(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        [Description("The entry to read, the word settings or a workflow's name.")] string id,
        [Description("The full form. Default false.")] bool full = false,
        [Description("The content of a copy or an attachment rather than its description. Default false.")] bool with_content = false,
        [Description("Which piece of a long text, from 1. Default 1.")] int piece = 1,
        [Description("With `with_content`, the text read from a PDF, .docx or mail rather than the file. Default false.")] bool as_text = false) =>
        Tools.Reading(data, viewer, store =>
        {
            if (id == "settings")
                return Tools.Answer(Settings(store));
            if (Prompts.Steps(id) is { } steps)
                return Tools.Answer(steps);
            if (store.IsHidden(id))
                return Tools.Refuse($"{id} is protected and not shown to this application.");
            if (piece < 1)
                return Tools.Refuse($"piece is {piece}, where a whole number from 1 on belongs.");
            if (as_text && !with_content)
                return Tools.Refuse("as_text goes with with_content: it chooses the text read from a PDF, .docx or mail over the file.");
            if (store.Tasks.ContainsKey(id))
                return Tools.Refuse($"{id} is a task, which read_task reads.");
            if (with_content)
                return Content(store, id, piece, as_text);
            if (store.Faulty.TryGetValue(id, out string? reason))
                return Tools.Answer(full ? FaultyFull(store, seals, id, reason) : $"{id} is faulty: {reason} Read it with full set to see its file.");
            string? text = store.Entry(id) switch
            {
                Page page => full ? PageFull(store, seals, page) : PageForUse(store, page),
                Statement statement => full ? StatementFull(store, seals, statement) : $"Statement ({statement.Id}): {statement.Text}{Tools.Note(store, statement)}",
                Source source => full ? SourceFull(store, seals, source) : ForUse("Source", source.Title, source.Id, source.Description, Tools.ReplacedNote(store, source)),
                Origin origin => full ? OriginFull(store, seals, origin) : ForUse("Origin", origin.Title, origin.Id, origin.Description),
                Tag tag => full ? TagFull(store, seals, tag) : ForUse("Tag", tag.Name, tag.Id, tag.Description, KindNote(store, tag.Id)),
                Term term => full ? TermFull(store, seals, term) : $"Term: {term.Name} ({term.Id}){SearchTool.Also(term)}\n{term.Explanation}",
                Area area => full ? AreaFull(store, seals, area) : ForUse("Area", area.Name, area.Id, area.Description),
                Attachment attachment => full ? AttachmentFull(store, seals, attachment) : $"Attachment of {TaskText.Named(store, attachment.Of)}: {ReadTaskTool.Attached(store, attachment)}",
                ReadingText reading => full ? TextFull(store, seals, reading) : $"Reading text of {WriteTextTool.Subject(store, reading.Of)} ({reading.Id})\n{WriteTextTool.WithNotes(store, reading.Body)}",
                _ => store.Sections.TryGetValue(id, out var place)
                    ? full ? SectionFull(store, seals, place.Page, place.Section) : SectionForUse(store, place.Page, place.Section)
                    : null,
            };
            if (text is null)
                return Ids.KindOf(id) is null
                    ? Tools.Refuse($"id is {id}, where an entry's identifier belongs, such as stm-3fq8wz2k, the word settings, or a workflow's name: take_in, record, check_page or maintain.")
                    : Tools.Refuse($"{id} is no entry of the store. Search for it, or check the identifier.");
            // The full form serves maintenance, such as a check, and counts nothing.
            if (!full)
                store.CountRead(ShownForUse(store, id));
            return Tools.Answer(Fitted(text, store.Pages.ContainsKey(id)));
        });

    /// <summary>
    /// The statements and pages that the form for use shows and so reads: a statement; a section,
    /// with its page and its statements; a page's outline, with the statements of its last
    /// section, which the outline shows whole.
    /// </summary>
    static IEnumerable<string> ShownForUse(Store store, string id) => store.Entry(id) switch
    {
        Page page => page.Sections.Count > 0 ? [page.Id, .. page.Sections[^1].Statements] : [page.Id],
        Statement statement => [statement.Id],
        _ => store.Sections.TryGetValue(id, out var place) ? [place.Page.Id, .. place.Section.Statements] : [],
    };

    /// <summary>What follows a tag's name where it is a kind of protection, or nothing.</summary>
    internal static string KindNote(Store store, string id) =>
        store.Tags.TryGetValue(id, out var tag) && tag.Protects is not null ? ", a kind of protection" : "";

    /// <summary>
    /// The settings, with what each address shows once the user restricted one or gave an
    /// application its own; the lines stay out before.
    /// </summary>
    static string Settings(Store store)
    {
        var settings = store.Settings;
        string text = Numbers(settings);
        if (store.McpShows is null && settings.Applications.Count == 0)
            return text;
        string Named(IReadOnlyList<string> kinds) => kinds.Count == 0
            ? "what is free"
            : "what is free and " + Tools.Listed(kinds.Select(kind => store.Tags.TryGetValue(kind, out var tag) ? tag.Name : kind).ToList());
        return text + $"\naddresses: /mcp shows {(store.McpShows is { } shown ? Named(shown) : "everything")}"
            + string.Concat(settings.Applications.Select(application => $"; /mcp/{application.Key} shows {Named(application.Value)}"));
    }

    static string Numbers(Settings settings) => $"""
        Settings, changed in the web view:
        reading-language: {settings.ReadingLanguage.Code}, {settings.ReadingLanguage.Name}, the language titles, headings, checked reading texts and terms are translated into{(settings.ReadingLanguage == Languages.English ? "; they are written in it, so nothing is translated" : "")}
        space-percent: {settings.SpacePercent}, the space the data folder may take, in percent of its drive; the journal keeps as much history as fits below it
        journal-reach-days: {settings.JournalReachDays}, below this many days of history the server reports on the waiting work
        upload-mb: {settings.UploadMb}, the largest file a client may upload
        observation: entries {settings.ObservationEntries}, start-seconds {settings.ObservationStartSeconds}, memory-percent {settings.ObservationMemoryPercent}
        record: confirmations {settings.RecordConfirmations}, contradictions {settings.RecordContradictions}
        reads: statements {settings.ReadsStatements}, pages {settings.ReadsPages}
        ages: fast {settings.AgesFast}, slow {settings.AgesSlow}, the days after its last check at which an entry whose subject ages at that pace waits on the waiting work
        """;

    static string ForUse(string label, string title, string id, string description, string note = "") =>
        description.Length == 0 ? $"{label}: {title} ({id}){note}" : $"{label}: {title} ({id}){note}\n{description}";

    static string PageForUse(Store store, Page page)
    {
        var text = new StringBuilder($"{page.Title} ({page.Id})");
        // The checked overview opens the page in place of its introduction, which stays until then.
        if (store.ShownText(page.Id) is { } overview)
            text.Append('\n').Append(WriteTextTool.WithNotes(store, overview.Body));
        else if (page.Introduction.Length > 0)
            text.Append('\n').Append(Tools.Titled(store, page.Introduction));
        if (page.Sections.Count > 1)
        {
            text.Append("\nSections:");
            foreach (var section in page.Sections.SkipLast(1))
                text.Append($"\n- {section.Heading} ({section.Id}): {Tools.Count(section.Statements.Count, "statement")}");
        }
        if (page.Sections.Count > 0)
        {
            var last = page.Sections[^1];
            text.Append($"\n{last.Heading} ({last.Id}):");
            Statements(store, text, last, full: false);
        }
        return text.ToString();
    }

    static string SectionForUse(Store store, Page page, Section section)
    {
        var text = new StringBuilder($"{page.Title} › {section.Heading} ({section.Id})");
        Statements(store, text, section, full: false);
        return text.ToString();
    }

    /// <summary>A section's own text and its statements, one on each line.</summary>
    static void Statements(Store store, StringBuilder text, Section section, bool full)
    {
        if (section.Text.Length > 0)
            text.Append('\n').Append(full ? section.Text : Tools.Titled(store, section.Text));
        foreach (string id in section.Statements)
        {
            text.Append("\n- ");
            if (!store.Statements.TryGetValue(id, out var statement))
                text.Append($"{id} is faulty");
            else if (full)
                text.Append($"{id} {Tools.Level(store, statement)}: {Tools.OneLine(store, statement.Text)}");
            else
                text.Append($"{Tools.OneLine(store, statement.Text)}{Tools.Note(store, statement)}");
        }
    }

    static string StatementFull(Store store, Seals seals, Statement statement)
    {
        var text = new StringBuilder($"{statement.Id} version {statement.Version}, sealed {Tools.SealOf(store, seals, statement.Id)}\n{statement.Text}");
        text.Append($"\nWritten {Tools.Judged(statement.Written)}");
        if (statement.Evidence.Count > 0)
        {
            text.Append("\nEvidence:");
            foreach (var evidence in statement.Evidence)
                text.Append($"\n- {Named(store, evidence.Id)}, checked v{evidence.Version}{(evidence.AsOf is { } asOf ? $" as of {Clock.Minute(asOf)}" : "")}: {evidence.Derivation}, {evidence.Relation} {Tools.Judged(evidence.Judged)}");
        }
        if (statement.Tags.Count > 0)
            text.Append($"\nTags: {string.Join(", ", statement.Tags.Select(tag => store.Tags.TryGetValue(tag, out var named) ? $"{named.Name} ({tag})" : $"{tag} (faulty)"))} {Tools.Judged(statement.TagsJudged!)}");
        text.Append(statement.Trust is { } trust
            ? $"\nTrust: {trust.Level} since {Clock.Minute(trust.Since)}{Pace(trust.Ages)} {Tools.Judged(trust.Judged)}"
            : "\nTrust: unassessed");
        text.Append(Tools.ProtectionLine(store, statement.Protection));
        if (store.DueSince(statement, Clock.Now()) is { } due)
            text.Append($"\nCheck due since {Clock.Minute(due)}");
        text.Append(statement.Trust is null
            ? $"\nReads without an assessment: {store.ReadsOf(statement.Id):N0}"
            : $"\nReads since its last assessment: {store.ReadsOf(statement.Id):N0}");
        text.Append(LastRead(store, statement.Id));
        var marks = Marks.Of(store, statement);
        if (marks.Count > 0)
            text.Append($"\nMark: {string.Join("; ", marks.Select(mark => mark.Text))}");
        text.Append(store.Places.TryGetValue(statement.Id, out var places)
            ? $"\nOn pages: {string.Join("; ", places.Select(place => $"{place.Page.Title} › {place.Section.Heading} ({place.Section.Id})"))}"
            : "\nOn no page");
        return text.ToString();
    }

    /// <summary>An entry a statement rests on, briefly: a source by its title, a statement by its text and note.</summary>
    static string Named(Store store, string id) =>
        store.Sources.TryGetValue(id, out var source) ? $"{id} {source.Title}"
        : store.Statements.TryGetValue(id, out var statement) ? $"{id} \"{Tools.OneLine(store, statement.Text)}\"{Tools.Note(store, statement)}"
        : $"{id} (faulty)";

    static string SourceFull(Store store, Seals seals, Source source)
    {
        var text = new StringBuilder($"{source.Id} {source.Title}, sealed {Tools.SealOf(store, seals, source.Id)}");
        if (!source.IsCopy)
            text.Append($"\nReference at {source.Location}");
        else if (source.ContentFile is { } file && File.Exists(Path.Combine(store.Folder, Ids.Folder(Kind.Source), file)))
            text.Append($"\nCopy of {new FileInfo(Path.Combine(store.Folder, Ids.Folder(Kind.Source), file)).Length:N0} bytes");
        else
            text.Append("\nCopy without content of its own");
        if (source.MediaType is not null)
            text.Append($"\nMedia type: {source.MediaType}");
        if (source.PartOf is { } partOf)
            text.Append($"\nPart of: {(store.Sources.TryGetValue(partOf, out var whole) ? whole.Title : "faulty")} ({partOf}), path {source.PathWithin}");
        if (source.OriginId is { } originId)
        {
            string origin = store.Origins.TryGetValue(originId, out var named) ? $"{named.Title} ({originId}), rated {named.Rating}" : $"{originId} (faulty)";
            text.Append($"\nOrigin: {origin} {Tools.Judged(source.OriginJudged!)}");
        }
        text.Append($"\nRead: version {source.Read.Version}{(source.Read.Fingerprint is { } fingerprint ? $", {fingerprint}" : "")}, {Clock.Minute(source.Read.At)}");
        text.Append(source.Interpretation is { } interpretation
            ? $"\nInterpretation: version {interpretation.Version} {Tools.Judged(interpretation.Judged)}"
            : "\nNot interpreted yet");
        text.Append(Tools.ProtectionLine(store, source.Protection));
        if (source.HardToReread)
            text.Append("\nHard to read again, so it waits for an interpretation when it is new and after every change");
        if (source.OnlyToSearch)
            text.Append("\nKept only to be searched, so it does not wait for an interpretation");
        if (source.MissingSince is { } missing)
            text.Append($"\nMissing since {Clock.Minute(missing)}");
        if (source.PartsOpenSince is { } open)
            text.Append($"\nIts parts wait to be compared since {Clock.Minute(open)}, until check_references names the file in parts_compared");
        if (source.ReplacedBy is { } replacement)
            text.Append($"\nReplaced by {Tools.SourceNamed(store, replacement.Id)} {Tools.Judged(replacement.Judged)}");
        if (store.SourcesReplacedBy(source.Id) is { Count: > 0 } replaced)
            text.Append($"\nReplaces {string.Join("; ", replaced.Select(other => $"{other.Id} {other.Title}"))}");
        if (source.Description.Length > 0)
            text.Append($"\nDescription:\n{source.Description}");
        return text.ToString();
    }

    static string OriginFull(Store store, Seals seals, Origin origin)
    {
        var text = new StringBuilder($"{origin.Id} {origin.Title}, sealed {Tools.SealOf(store, seals, origin.Id)}");
        if (origin.Location is not null)
            text.Append($"\nLocation: {origin.Location}");
        text.Append($"\nRating: {origin.Rating} since {Clock.Minute(origin.RatingSince)} {Tools.Judged(origin.RatingJudged)}");
        var record = Marks.RecordOf(store, origin.Id);
        text.Append($"\nRecord: of {Tools.Count(record.Statements, "statement")} its sources state or contradict, sources of other origins confirm {record.Confirmations:N0} and contradict {record.Contradictions:N0}");
        if (origin.Description.Length > 0)
            text.Append($"\nDescription:\n{origin.Description}");
        return text.ToString();
    }

    static string TagFull(Store store, Seals seals, Tag tag) =>
        $"{tag.Id} {tag.Name}, sealed {Tools.SealOf(store, seals, tag.Id)}\nDescribed {Tools.Judged(tag.Described)}"
        + (tag.Protects is { } protects ? $"\nA kind of protection {Tools.Judged(protects)}; only what was classified since then counts for it" : "")
        + $"\n{tag.Description}";

    static string AreaFull(Store store, Seals seals, Area area) =>
        $"{area.Id} {area.Name}, sealed {Tools.SealOf(store, seals, area.Id)}\nDescribed {Tools.Judged(area.Described)}{Tools.ProtectionLine(store, area.Protection)}\n{area.Description}";

    static string AttachmentFull(Store store, Seals seals, Attachment attachment) =>
        $"{ReadTaskTool.Attached(store, attachment)}\nSealed {Tools.SealOf(store, seals, attachment.Id)}\nOf {TaskText.Named(store, attachment.Of)}\nAdded {Tools.Judged(attachment.Added)}, {attachment.Fingerprint}{Tools.ProtectionLine(store, attachment.Protection)}";

    /// <summary>A term with its other names, which semicolons separate, since a name may hold a comma.</summary>
    static string TermFull(Store store, Seals seals, Term term) =>
        $"{term.Id} {term.Name}, sealed {Tools.SealOf(store, seals, term.Id)}"
        + (term.Names.Count == 0 ? "" : $"\nOther names: {string.Join("; ", term.Names)}")
        + $"\nDescribed {Tools.Judged(term.Described)}\n{term.Explanation}"
        + (InReadingLanguage(store, term.Id, $"{term.Translated?.Name}\n{term.Translated?.Explanation}") is { } translated ? $"\n{translated}" : "");

    /// <summary>When an entry was last read for use, which a check leaves as it is, on a line of its own; or nothing where the server holds no time.</summary>
    static string LastRead(Store store, string id) => store.Reads.LastOf(id) is { } at ? $"\nLast read for use: {Clock.Minute(at)}" : "";

    /// <summary>The pace at which an entry's subject ages, as the full form names it after its check, or nothing.</summary>
    static string Pace(string? ages) => ages is null ? "" : $", ages {ages}";

    static string PageFull(Store store, Seals seals, Page page)
    {
        var text = new StringBuilder($"{page.Id} {page.Title}, sealed {Tools.SealOf(store, seals, page.Id)}");
        text.Append($"\nDescription: {page.Description}");
        text.Append($"\nBuilt {Tools.Judged(page.Built)}");
        text.Append(page.Check is { } check
            ? $"\nChecked{Pace(check.Ages)} {Tools.Judged(check.Judged)}; reads since: {store.ReadsOf(page.Id):N0}"
            : $"\nNot checked yet; reads: {store.ReadsOf(page.Id):N0}");
        text.Append(LastRead(store, page.Id));
        if (store.DueSince(page, Clock.Now()) is { } due)
            text.Append($"\nCheck due since {Clock.Minute(due)}");
        if (InReadingLanguage(store, page.Id, page.Translated?.Title) is { } title)
            text.Append($"\n{title}");
        text.Append($"\nOverview: {TextLine(store, page.Id)}");
        if (page.Introduction.Length > 0)
            text.Append($"\nIntroduction:\n{page.Introduction}");
        foreach (var section in page.Sections)
        {
            text.Append($"\nSection {section.Heading} ({section.Id}), reading text: {TextLine(store, section.Id)}{(store.HeadingWaits(section.Id) is { } waits ? $"; no {store.Settings.ReadingLanguage.Name} version of {waits}" : "")}");
            Statements(store, text, section, full: true);
        }
        Links(store, text, page.Links);
        return text.ToString();
    }

    static string SectionFull(Store store, Seals seals, Page page, Section section)
    {
        var text = new StringBuilder($"{section.Id} {section.Heading}, a section of {page.Title} ({page.Id}); {page.Id} sealed {Tools.SealOf(store, seals, page.Id)}");
        text.Append($"\nReading text: {TextLine(store, section.Id)}");
        Statements(store, text, section, full: true);
        Links(store, text, EntryReader.Link().Matches(section.Text).Select(link => link.Groups["id"].Value).ToList());
        // Last, so that the translated text does not run into the section's own.
        if (InReadingLanguage(store, section.Id, section.Translated is { } translated ? $"{translated.Heading}{(translated.Text.Length == 0 ? "" : $"\n{translated.Text}")}" : null) is { } heading)
            text.Append($"\n{heading}");
        return text.ToString();
    }

    /// <summary>
    /// A page's title, a section's heading with the text under it, or a term's name with its
    /// explanation in the reading language, or that it has no version in it yet; null where that
    /// language is English.
    /// </summary>
    static string? InReadingLanguage(Store store, string subject, string? translated)
    {
        var language = store.Settings.ReadingLanguage;
        return language == Languages.English ? null
            : store.HeadingWaits(subject) is { } waits ? $"In {language.Name}, the store's reading language: no version of {waits} yet"
            : $"In {language.Name}, the store's reading language: {translated}";
    }

    /// <summary>A section's or page's reading text in one line: its identifier and its state, or none.</summary>
    static string TextLine(Store store, string subject) =>
        store.TextOf.TryGetValue(subject, out var id) ? $"{id}, {TextState(store, store.Texts[id])}" : "none";

    /// <summary>
    /// Whether a reading text shows: checked and current, not checked yet, or stale with what made
    /// it so; and of one that shows, whether it has its version in a reading language other than English.
    /// </summary>
    static string TextState(Store store, ReadingText reading)
    {
        var stale = store.Staleness(reading);
        if (stale.Count > 0)
            return $"stale, since {string.Join("; ", stale)}";
        if (reading.Check is null)
            return "not checked yet, so it does not show";
        var language = store.Settings.ReadingLanguage;
        return "checked and current" + (language == Languages.English ? "" : store.WaitsForTranslation(reading) ? $", no {language.Name} version yet" : $", with its {language.Name} version");
    }

    /// <summary>A reading text whole, with the statements its sentences name, its diagram and its state.</summary>
    static string TextFull(Store store, Seals seals, ReadingText reading)
    {
        var text = new StringBuilder($"{reading.Id} reading text of {WriteTextTool.Subject(store, reading.Of)}, sealed {Tools.SealOf(store, seals, reading.Id)}");
        text.Append($"\nState: {TextState(store, reading)}");
        text.Append($"\nWritten {Tools.Judged(reading.Written)}");
        text.Append(reading.Check is { } check
            ? $"\nChecked {Tools.Judged(check.Judged)}, {Tools.Count(check.Corrections, "correction")}"
            : "\nNot checked yet");
        text.Append($"\nText:\n{reading.Body}");
        Diagram("Diagram", null);
        if (reading.Translation is { } translation && Languages.Of(translation.Language) is { } language)
        {
            text.Append($"\nTranslation into {language.Name}, written {Tools.Judged(translation.Written)}:\n{translation.Body}");
            Diagram($"Diagram in {language.Name}", language);
        }
        text.Append("\nStatements it names:");
        foreach (var basis in reading.RestsOn)
        {
            text.Append("\n- ");
            text.Append(store.Statements.TryGetValue(basis.Id, out var statement)
                ? $"{basis.Id} {Tools.Level(store, statement)}: {Tools.OneLine(store, statement.Text)}"
                : $"{basis.Id} is no longer in the store");
        }
        return text.ToString();

        void Diagram(string label, Language? language)
        {
            if (!store.HasDiagram(reading.Id, language))
                return;
            try
            {
                text.Append($"\n{label}:\n{File.ReadAllText(Path.Combine(store.Folder, Store.DiagramOf(reading.Id, language))).TrimEnd()}");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                text.Append($"\n{label}: it cannot be read: {e.Message}");
            }
        }
    }

    /// <summary>The links of a text with the titles of what they name, beside the identifiers the text holds.</summary>
    static void Links(Store store, StringBuilder text, IReadOnlyList<string> links)
    {
        if (links.Count == 0)
            return;
        text.Append("\nLinks: ").AppendJoin("; ", links.Distinct(StringComparer.Ordinal).Select(link =>
            store.Pages.TryGetValue(link, out var page) ? $"[[{link}]] {page.Title}"
            : store.Sections.TryGetValue(link, out var place) ? $"[[{link}]] {place.Page.Title} › {place.Section.Heading}"
            : $"[[{link}]] faulty"));
    }

    static string FaultyFull(Store store, Seals seals, string id, string reason)
    {
        string path = Ids.FileOf(id);
        string sealedText = store.StateOf(id) is null ? "" : $", sealed {Tools.SealOf(store, seals, id)}";
        string file;
        try
        {
            file = File.ReadAllText(Path.Combine(store.Folder, path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            file = $"It cannot be read: {e.Message}";
        }
        if (file.Length > PieceLength)
            file = file[..PieceLength] + "\n…";
        // A reading text is written by its section or page, not by its identifier, so a faulty one goes first.
        if (Ids.KindOf(id) == Kind.Text)
            return $"{id} is faulty{sealedText}: {reason}\nIts file {path}:\n{file}\nTo repair it, delete it with delete and this sealed value, then write the text anew with write_text.";
        // An attachment has no tool that writes it anew, so its file is attached again in its place.
        if (Ids.KindOf(id) == Kind.Attachment)
            return $"{id} is faulty{sealedText}: {reason}\nIts file {path}:\n{file}\nTo repair it, ask the user for the file it describes, whose content lies beside it, attach that to the task anew with write_task, then delete this one with delete, this sealed value and user_agreed.";
        string tool = $"write_{Ids.Noun(Ids.KindOf(id)!.Value)}";
        return $"{id} is faulty{sealedText}: {reason}\nIts file {path}:\n{file}\nTo repair it, write it anew with {tool}, its id and this sealed value, giving every field as for a new {Ids.Noun(Ids.KindOf(id)!.Value)}.";
    }

    /// <summary>
    /// An answer that would reach the size limit, cut at a line with a last line saying so; a page
    /// can be read section by section instead.
    /// </summary>
    static string Fitted(string text, bool page)
    {
        if (text.Length <= AnswerBudget)
            return text;
        int cut = text.LastIndexOf('\n', AnswerBudget - 200);
        return text[..(cut > 0 ? cut : AnswerBudget - 200)]
            + (page ? "\n… the answer reached its size limit; read the page's sections one by one." : "\n… the answer reached its size limit and is cut here.");
    }

    /// <summary>
    /// A copy's content: text in pieces, an image as an image, any other format as an embedded
    /// file; with asText, the text read from a PDF, .docx or mail in pieces.
    /// </summary>
    static CallToolResult Content(Store store, string id, int piece, bool asText)
    {
        if (store.Attachments.TryGetValue(id, out var attachment))
            return attachment.ContentFile is { } attached
                ? Delivered($"{attachment.Name} ({id})", id, Path.Combine(store.Folder, Ids.Folder(Kind.Attachment), attached), attachment.MediaType, piece, asText)
                : Tools.Refuse($"{id} has lost its content: no file lies beside its description.");
        if (!store.Sources.TryGetValue(id, out var source))
        {
            return store.Faulty.ContainsKey(id) ? Tools.Refuse($"{id} is faulty, so its content cannot be read; read it with full set to see why.")
                : Ids.KindOf(id) is { } kind && store.Exists(id) ? Tools.Refuse($"with_content reads the content of a copy or an attachment, and {id} is {Ids.WithArticle(kind)}.")
                : Tools.Refuse($"{id} is no entry of the store. Search for it, or check the identifier.");
        }
        if (!source.IsCopy)
            return Tools.Refuse($"{id} is a reference, whose content is not in the store. Read it where its location says: {source.Location}");
        if (source.ContentFile is not { } file)
            return Tools.Refuse($"{id} is a copy without content of its own, such as a folder, which holds only its description.");
        return Delivered($"{source.Title} ({id})", id, Path.Combine(store.Folder, Ids.Folder(Kind.Source), file), source.MediaType!, piece, asText);
    }

    /// <summary>The content of the file at <paramref name="path"/>, which belongs to the copy or the attachment <paramref name="id"/>.</summary>
    static CallToolResult Delivered(string named, string id, string path, string mediaType, int piece, bool asText)
    {
        string type = CopyText.TypeOf(mediaType);
        long length = new FileInfo(path).Length;
        string heading = $"{named}, {mediaType}";

        if (asText && !IsText(type))
        {
            if (!CopyText.IsDocument(type))
                return Tools.Refuse($"as_text reads the text of a PDF, a .docx or a mail, and {id} is {mediaType}; read it without as_text.");
            var (read, reason) = CopyText.Of(path, type);
            if (read is null)
                return Tools.Refuse($"{id} gives no text, since {reason}; read it without as_text to receive the file.");
            return Pieced($"{heading}, its text", id, read, piece);
        }
        if (IsText(type))
        {
            // Text that is no UTF-8 travels as an embedded file, as the client handed it over.
            if (CopyText.Of(path, type).Text is { } text)
            {
                return Pieced(heading, id, text, piece);
            }
        }
        if (piece > 1)
            return Tools.Refuse(CopyText.IsDocument(type)
                ? $"piece is {piece}, but {id} is {mediaType}, which comes in pieces only with as_text."
                : $"piece is {piece}, but only a text comes in pieces, and {id} is {mediaType}.");
        if (length > LargestDelivered)
            return Tools.Refuse($"The content of {id} holds {length:N0} bytes, more than the {LargestDelivered:N0} that one answer carries. Ask the user to open the file in McDarg's data folder.");
        byte[] bytes = File.ReadAllBytes(path);
        if (type is "image/png" or "image/jpeg" or "image/gif" or "image/webp")
            return new CallToolResult { Content = [new TextContentBlock { Text = $"{heading}, {bytes.Length:N0} bytes:" }, ImageContentBlock.FromBytes(bytes, type)] };
        return new CallToolResult
        {
            Content =
            [
                new TextContentBlock { Text = $"{heading}, {bytes.Length:N0} bytes, as an embedded file:" },
                new EmbeddedResourceBlock { Resource = BlobResourceContents.FromBytes(bytes, $"mcdarg://{Ids.Folder(Ids.KindOf(id)!.Value)}/{Path.GetFileName(path)}", mediaType) },
            ],
        };
    }

    /// <summary>A text, a copy's or the text read from one, as the piece asked for, naming the next.</summary>
    static CallToolResult Pieced(string heading, string id, string text, int piece)
    {
        var pieces = Pieces(text);
        if (piece > pieces.Count)
            return Tools.Refuse($"piece is {piece}, but the content of {id} has {Tools.Count(pieces.Count, "piece")}.");
        if (pieces.Count == 1)
            return Tools.Answer($"{heading}:\n{text}");
        string next = piece < pieces.Count ? $"\nPiece {piece + 1} of {pieces.Count} follows; read it with piece {piece + 1}." : "";
        return Tools.Answer($"{heading}, piece {piece} of {pieces.Count}:\n{pieces[piece - 1]}{next}");
    }

    internal static bool IsText(string type) =>
        type.StartsWith("text/", StringComparison.Ordinal)
        || type is "application/json" or "application/xml" or "application/yaml" or "application/x-yaml" or "application/javascript"
        || type.EndsWith("+json", StringComparison.Ordinal) || type.EndsWith("+xml", StringComparison.Ordinal);

    /// <summary>A text in pieces of at most <paramref name="most"/> characters, cut at a line break where one lies in the second half.</summary>
    internal static List<string> Pieces(string text, int most = PieceLength)
    {
        var pieces = new List<string>();
        for (int start = 0; start < text.Length;)
        {
            int length = Math.Min(most, text.Length - start);
            if (start + length < text.Length)
            {
                int cut = text.LastIndexOf('\n', start + length - 1, length);
                if (cut >= start + most / 2)
                    length = cut + 1 - start;
                else if (char.IsHighSurrogate(text[start + length - 1]))
                    length--;
            }
            pieces.Add(text.Substring(start, length));
            start += length;
        }
        return pieces.Count == 0 ? [""] : pieces;
    }
}
