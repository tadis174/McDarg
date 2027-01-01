using System.Globalization;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace McDarg;

/// <summary>Times as the data folder keeps them: in UTC, to the millisecond.</summary>
internal static class Clock
{
    public static DateTime Now()
    {
        var now = DateTime.UtcNow;
        return new DateTime(now.Ticks - now.Ticks % TimeSpan.TicksPerMillisecond, DateTimeKind.Utc);
    }

    /// <summary>A time as the files write it, such as 2026-11-27T20:08:03.123Z.</summary>
    public static string Exact(DateTime time) => time.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>A time as the tools show it, cut to the minute, such as 2026-11-28T14:52Z.</summary>
    public static string Minute(DateTime time) => time.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);

    /// <summary>The day of a time in UTC, such as 2026-11-28.</summary>
    public static string Day(DateTime time) => time.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>The kinds of entry, each named in an identifier by its prefix.</summary>
internal enum Kind { Origin, Source, Statement, Page, Section, Tag, Term, Text, Area, Task, Attachment }

/// <summary>
/// Identifiers: a prefix that names the kind, a hyphen and 8 characters of Crockford's Base32 in
/// lowercase, the digits and the letters without i, l, o and u.
/// </summary>
internal static partial class Ids
{
    // \z rather than $, which also admits a line break at the end, such as a YAML block scalar leaves.
    [GeneratedRegex(@"^(ori|src|stm|pg|sec|tag|trm|txt|area|tsk|att)-[0-9a-hjkmnp-tv-z]{8}\z")]
    public static partial Regex Pattern();

    public static Kind? KindOf(string id) => Pattern().IsMatch(id)
        ? id[..id.IndexOf('-')] switch
        {
            "ori" => Kind.Origin,
            "src" => Kind.Source,
            "stm" => Kind.Statement,
            "pg" => Kind.Page,
            "sec" => Kind.Section,
            "tag" => Kind.Tag,
            "txt" => Kind.Text,
            "area" => Kind.Area,
            "tsk" => Kind.Task,
            "att" => Kind.Attachment,
            _ => Kind.Term,
        }
        : null;

    /// <summary>The folder of the data folder that holds a kind's files; sections live in their pages.</summary>
    public static string Folder(Kind kind) => kind switch
    {
        Kind.Origin => "origins",
        Kind.Source => "sources",
        Kind.Statement => "statements",
        Kind.Page => "pages",
        Kind.Tag => "tags",
        Kind.Term => "terms",
        Kind.Text => "texts",
        Kind.Area => "areas",
        Kind.Task => "tasks",
        Kind.Attachment => "attachments",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A section has no folder of its own."),
    };

    public static readonly Kind[] KindsWithFiles = [Kind.Origin, Kind.Source, Kind.Statement, Kind.Page, Kind.Tag, Kind.Term, Kind.Text, Kind.Area, Kind.Task, Kind.Attachment];

    const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    static string Prefix(Kind kind) => kind switch
    {
        Kind.Origin => "ori",
        Kind.Source => "src",
        Kind.Statement => "stm",
        Kind.Page => "pg",
        Kind.Section => "sec",
        Kind.Tag => "tag",
        Kind.Text => "txt",
        Kind.Area => "area",
        Kind.Task => "tsk",
        Kind.Attachment => "att",
        _ => "trm",
    };

    /// <summary>A new identifier of the kind, drawn at random until <paramref name="taken"/> does not hold it.</summary>
    public static string New(Kind kind, Func<string, bool> taken)
    {
        while (true)
        {
            string id = $"{Prefix(kind)}-{Draw()}";
            if (!taken(id))
                return id;
        }
    }

    /// <summary>8 characters drawn at random from the identifiers' alphabet.</summary>
    public static string Draw()
    {
        var characters = new char[8];
        for (int index = 0; index < characters.Length; index++)
            characters[index] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        return new string(characters);
    }

    /// <summary>The path of an entry's file within the data folder, such as statements/stm-3fq8wz2k.md.</summary>
    public static string FileOf(string id) => $"{Folder(KindOf(id)!.Value)}/{id}.md";

    /// <summary>The path of the file that holds a task's history, beside the task's own, such as tasks/tsk-d4n8x2qm.history.md.</summary>
    public static string HistoryFileOf(string task) => $"{Folder(Kind.Task)}/{task}{HistorySuffix}";

    public const string HistorySuffix = ".history.md";

    /// <summary>The kind as the tools name it, such as statement or page.</summary>
    public static string Noun(Kind kind) => kind switch
    {
        Kind.Origin => "origin",
        Kind.Source => "source",
        Kind.Statement => "statement",
        Kind.Page => "page",
        Kind.Section => "section",
        Kind.Tag => "tag",
        Kind.Text => "text",
        Kind.Area => "area",
        Kind.Task => "task",
        Kind.Attachment => "attachment",
        _ => "term",
    };

    /// <summary>The kind with its article, such as a statement or an area.</summary>
    public static string WithArticle(Kind kind) => $"{(kind is Kind.Origin or Kind.Area or Kind.Attachment ? "an" : "a")} {Noun(kind)}";
}

/// <summary>
/// Who did something and when: the client program and its version, or web-view for a change the
/// user made in the web view; the model, which the web view's change has not; and the time in UTC.
/// </summary>
internal sealed record Stamp(string By, string? Model, DateTime At)
{
    public const string WebView = "web-view";
}

/// <summary>An origin; <see cref="RatingSince"/> is when its rating took its present level.</summary>
internal sealed record Origin(string Id, string Title, string? Location, string Rating, DateTime RatingSince, Stamp RatingJudged, string Description);

internal sealed record SourceRead(int Version, string? Fingerprint, DateTime At);

internal sealed record Interpretation(int Version, Stamp Judged);

/// <summary>The source that takes another's place, such as a new edition, and who said so and when.</summary>
internal sealed record Replacement(string Id, Stamp Judged);

/// <summary>
/// A source; a copy's content, where it has one, lies in <see cref="ContentFile"/> beside the
/// description. <see cref="HardToReread"/> says of a reference that reading it again takes much,
/// such as a long specification. <see cref="OnlyToSearch"/> says of a copy that it is kept to be
/// found by a search, such as one of many mails, and not to be interpreted unasked.
/// </summary>
internal sealed record Source(
    string Id,
    string Title,
    bool IsCopy,
    string? Location,
    string? MediaType,
    string? PartOf,
    string? PathWithin,
    string? OriginId,
    Stamp? OriginJudged,
    bool HardToReread,
    bool OnlyToSearch,
    SourceRead Read,
    Interpretation? Interpretation,
    DateTime? MissingSince,
    Replacement? ReplacedBy,
    string Description)
{
    public string? ContentFile { get; init; }

    /// <summary>
    /// Since when the parts of a changed file, which are references of their own, wait to be compared by
    /// a client: since the file was found changed, or since it went where it came back changed. Null once
    /// a client has said that they are compared.
    /// </summary>
    public DateTime? PartsOpenSince { get; init; }

    /// <summary>The kinds of protection judged for the source, whose title, description and content they concern.</summary>
    public IReadOnlyList<ProtectionAnswer> Protection { get; init; } = [];

    /// <summary>
    /// Whether the source waits for an interpretation: a copy until its first unless it is
    /// kept only to be searched, and a reference that is hard to read again until its present
    /// version has one. Any other reference never waits, since a question that needs it reads it
    /// again. Neither does a source found missing, which cannot be read, nor one that another
    /// replaces, which is read in its place.
    /// </summary>
    public bool WaitsForInterpretation => MissingSince is null && ReplacedBy is null
        && (IsCopy ? Interpretation is null && !OnlyToSearch : HardToReread && (Interpretation is null || Interpretation.Version < Read.Version));
}

/// <summary>
/// An entry of a statement's evidence: the source or statement it names, at the version that was
/// checked, which the model received at <see cref="AsOf"/>, the time of the sealed value passed
/// with it. A change of that input after that time marks an assessed statement for a check. Every
/// input of an assessed statement holds a time, which the reader takes from a single inputs-as-of
/// in the trust where the file names none for the input; only an unassessed statement's input may
/// hold none.
/// </summary>
internal sealed record Evidence(string Id, int Version, DateTime? AsOf, string Derivation, string Relation, Stamp Judged);

/// <summary>
/// A statement's assessment, which is its check; <see cref="Since"/> is when it took its present
/// level, and <see cref="Ages"/> the pace at which its subject ages, fast or slow, or null for a
/// subject that does not age.
/// </summary>
internal sealed record Trust(string Level, DateTime Since, Stamp Judged, string? Ages = null);

/// <summary>A statement; <see cref="Written"/> records the last change of its text or its evidence.</summary>
internal sealed record Statement(
    string Id,
    int Version,
    Stamp Written,
    IReadOnlyList<Evidence> Evidence,
    IReadOnlyList<string> Tags,
    Stamp? TagsJudged,
    Trust? Trust,
    string Text)
{
    /// <summary>The kinds of protection judged for the statement's text.</summary>
    public IReadOnlyList<ProtectionAnswer> Protection { get; init; } = [];
}

/// <summary>
/// A tag. <see cref="Protects"/> says who made it a kind of protection and when; an entry's answer
/// for the kind counts only if it was judged after that. A kind whose description comes to cover
/// more is made one anew, which opens it for every entry.
/// </summary>
internal sealed record Tag(string Id, string Name, Stamp Described, string Description, Stamp? Protects = null);

/// <summary>
/// A term of the glossary: its name, its other names, and its explanation; <see cref="Described"/>
/// records who created it or last changed its names or its explanation. <see cref="Translated"/>
/// belongs to the name and the explanation as they stand, so it goes when either is written anew
/// without it.
/// </summary>
internal sealed record Term(string Id, string Name, IReadOnlyList<string> Names, Stamp Described, string Explanation)
{
    /// <summary>The name and then the other names, in their order.</summary>
    public IReadOnlyList<string> AllNames => [Name, .. Names];

    public TermTranslation? Translated { get; init; }

    /// <summary>Whether the name and the explanation have their version in the language, which English always is.</summary>
    public bool IsIn(Language language) => language == Languages.English || Translated?.Language == language.Code;

    /// <summary>The name and the explanation in the language, or in English where they have no version in it.</summary>
    public (string Name, string Explanation) In(Language language) =>
        language != Languages.English && IsIn(language) ? (Translated!.Name, Translated.Explanation) : (Name, Explanation);
}

/// <summary>
/// A term in another language, by its code: who translated it and when, its name, which is the
/// English one where the language has none of its own, and its explanation.
/// </summary>
internal sealed record TermTranslation(string Language, Stamp Written, string Name, string Explanation);

/// <summary>
/// A section of a topic page. <see cref="Translated"/> belongs to the heading and the text as they
/// stand, so it goes when either is written anew without it; it moves with the section.
/// </summary>
internal sealed record Section(string Id, string Heading, string Text, IReadOnlyList<string> Statements)
{
    public SectionTranslation? Translated { get; init; }

    /// <summary>Whether the heading and the text under it have their version in the language, which English always is.</summary>
    public bool IsIn(Language language) => language == Languages.English || Translated?.Language == language.Code;

    /// <summary>The heading and the text under it in the language, or in English where they have no version in it.</summary>
    public (string Heading, string Text) In(Language language) =>
        language != Languages.English && IsIn(language) ? (Translated!.Heading, Translated.Text) : (Heading, Text);
}

/// <summary>A section's heading and its own text in another language, by its code; the text is empty where the section has none.</summary>
internal sealed record SectionTranslation(string Language, string Heading, string Text);

/// <summary>
/// What a page holds in another language, by its code: who last gave a translation on the page and
/// when, and the title, or null where it has none; its sections hold their own.
/// </summary>
internal sealed record PageTranslation(string Language, Stamp Written, string? Title);

/// <summary>
/// A page's last check as a whole, a judgment, with <see cref="Ages"/>, the pace at which the
/// page's subject ages, fast or slow, or null for a subject that does not age.
/// </summary>
internal sealed record PageCheck(string? Ages, Stamp Judged);

/// <summary>
/// A statement a reading text names, with the version and the trust level it had when the text
/// was written or checked; unassessed stands for a statement without an assessment.
/// </summary>
internal sealed record Basis(string Id, int Version, string Level);

/// <summary>The check of a reading text by another than its writer, with the number of sentences the checker corrected.</summary>
internal sealed record TextCheck(int Corrections, Stamp Judged);

/// <summary>
/// A reading text: a section's text, which a person reads in place of its statements, or a page's
/// overview. <see cref="Of"/> names the section or the page. Each sentence names the statements
/// it rests on, as [stm-…] after it, and claims nothing they do not say. <see cref="RestsOn"/>
/// holds the statements that the text and its diagram name, as they stood when it was last
/// written or checked, and <see cref="Statements"/> a section's list of statements at that time;
/// a difference in either makes the text stale. A diagram, where the text has one, lies beside
/// its file as an SVG file of the same name. A <see cref="Translation"/> belongs to the text and
/// the diagram as they stand, so it goes when either is written anew.
/// </summary>
internal sealed record ReadingText(
    string Id,
    string Of,
    Stamp Written,
    IReadOnlyList<Basis> RestsOn,
    IReadOnlyList<string>? Statements,
    TextCheck? Check,
    string Body,
    Translation? Translation = null);

/// <summary>
/// A checked reading text in another language, by its code, with the same statements after its
/// sentences. The diagram with translated labels, where there is one, lies beside the text's file
/// under a name that ends in the code, such as txt-4k8m2q7w.de.svg; without it the text's own
/// diagram serves both.
/// </summary>
internal sealed record Translation(string Language, Stamp Written, string Body);

/// <summary>
/// A topic page; <see cref="Built"/> records its last change, and <see cref="Check"/> the last
/// check of the page as a whole, which a model records once it has checked the page's statements
/// and its cut, and from which the page's reads count.
/// </summary>
internal sealed record Page(
    string Id,
    string Title,
    string Description,
    Stamp Built,
    string Introduction,
    IReadOnlyList<Section> Sections,
    IReadOnlyList<string> Links,
    PageCheck? Check = null)
{
    /// <summary>The page's translations, or null where neither its title nor a section has one.</summary>
    public PageTranslation? Translated { get; init; }

    /// <summary>Whether the title has its version in the language, which English always is.</summary>
    public bool TitleIsIn(Language language) => language == Languages.English || (Translated is { Title: not null } translated && translated.Language == language.Code);

    /// <summary>The title in the language, or in English where it has no version in it.</summary>
    public string TitleIn(Language language) => language != Languages.English && TitleIsIn(language) ? Translated!.Title! : Title;

    /// <summary>
    /// The page with one record of its translations over them all, after a change gave or dropped
    /// some or brought sections of another page: a page holds one language besides English, that of
    /// the record, so a section in another loses its translation, and without any the record goes.
    /// </summary>
    public Page WithTranslationRecord(Stamp stamp)
    {
        string? language = Translated?.Language ?? Sections.FirstOrDefault(section => section.Translated is not null)?.Translated!.Language;
        var sections = Sections.Select(section => section.Translated is { } own && own.Language != language ? section with { Translated = null } : section).ToList();
        return this with
        {
            Sections = sections,
            Translated = language is null || (Translated?.Title is null && sections.All(section => section.Translated is null))
                ? null
                : Translated ?? new PageTranslation(language, stamp, null),
        };
    }
}
