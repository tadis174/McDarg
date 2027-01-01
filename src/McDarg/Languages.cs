using System.Globalization;

namespace McDarg;

/// <summary>
/// A language a person can read topic pages, the start page, the glossary and the pages on tasks
/// in: its code, as settings.yaml, a translation and a diagram's file name it; its name in English;
/// its name in itself, as the settings page offers it; and the words each of these pages has of its own.
/// </summary>
internal sealed record Language(string Code, string Name, string OwnName, PageWords Words, StartWords Start, GlossaryWords Glossary, TaskWords Tasks);

/// <summary>
/// The words a topic page has of its own beside those of the store, in the language the page
/// stands in. What it shows of a single statement or source, the hints under the pointer
/// included, stays in English as they do.
/// </summary>
internal sealed record PageWords
{
    public required string Contents { get; init; }

    public required string References { get; init; }

    /// <summary>The line above a section's folded statements, by their number.</summary>
    public required Func<int, string> Statements { get; init; }

    /// <summary>What stands in a list for a statement whose file is faulty, by its identifier.</summary>
    public required Func<string, string> Faulty { get; init; }

    /// <summary>
    /// The line that warns of statements not established opens with this, by the number its first
    /// part names; <see cref="Possible"/> and <see cref="Doubtful"/> are its parts by their numbers.
    /// </summary>
    public required Func<int, string> Uncertain { get; init; }

    public required Func<int, string> Possible { get; init; }

    public required Func<int, string> Doubtful { get; init; }

    /// <summary>What an image of a diagram shows, by the section or page it belongs to.</summary>
    public required Func<string, string> Diagram { get; init; }

    /// <summary>The legend of the marks: its opening, what each mark says, and what follows them.</summary>
    public required LegendWords Legend { get; init; }

    /// <summary>What stands before who changed the page last.</summary>
    public required string Built { get; init; }
}

/// <summary>The words of the legend of the marks; <see cref="Against"/> explains the red footnote number of a page that has footnotes.</summary>
internal sealed record LegendWords(string Marks, string Possible, string Doubtful, string Pending, string Due, string Against, string Rest);

/// <summary>The words the start page has of its own.</summary>
internal sealed record StartWords
{
    public required string Recent { get; init; }

    /// <summary>What stands in place of the list in a store without topic pages.</summary>
    public required string NoPage { get; init; }

    /// <summary>
    /// What stands before the section holding most of a page's new statements: how many are new,
    /// how many of them it holds, and within how many days.
    /// </summary>
    public required Func<int, int, int, string> New { get; init; }

    /// <summary>What stands before the time of a page's last change, after its new statements, and alone.</summary>
    public required string LastChange { get; init; }

    public required string Changed { get; init; }

    /// <summary>The words that lead to the glossary, and what they go on with.</summary>
    public required string TheGlossary { get; init; }

    public required string Explains { get; init; }

    /// <summary>The store's numbers of statements, sources and origins.</summary>
    public required Func<int, int, int, string> Counts { get; init; }
}

/// <summary>The words the glossary has of its own.</summary>
internal sealed record GlossaryWords
{
    public required string Title { get; init; }

    public required string About { get; init; }

    public required string NoTerm { get; init; }

    /// <summary>The line of a term's other names.</summary>
    public required Func<IReadOnlyList<string>, string> Also { get; init; }
}

/// <summary>
/// The languages of the pages for people. A page's title, headings and reading texts and a term's
/// name and explanation are written in English, the language of the statements, and translated
/// into the reading language of the settings.
/// </summary>
internal static class Languages
{
    public static readonly Language English = new("en", "English", "English", new PageWords
    {
        Contents = "Contents",
        References = "References",
        Statements = count => count == 1 ? "The section's statement" : $"The section's {count} statements",
        Faulty = id => $"[The statement {id} is faulty.]",
        Uncertain = _ => "Of the statements below,",
        Possible = count => $"{(count == 1 ? "1 statement is" : $"{count} statements are")} possible or not assessed yet",
        Doubtful = count => $"{(count == 1 ? "1 statement is" : $"{count} statements are")} doubtful or disputed",
        Diagram = subject => $"Diagram of {subject}",
        Legend = new LegendWords(
            "Marks:",
            "possible, or not assessed yet",
            "doubtful or disputed",
            "a check is pending, since something the statement rests on changed",
            "a check is due, since time has passed since the last one.",
            "A red footnote number names a source that contradicts the statement.",
            "A statement without a mark is confirmed or probable. The pointer resting on a mark shows its level, and resting on a statement when it was last checked."),
        Built = "Built by",
    }, new StartWords
    {
        Recent = "Recently changed",
        NoPage = "The store holds no topic page yet.",
        New = (count, inSection, days) => $"{Tools.Count(count, "statement")} new or changed in the last {days} days, {(inSection == count ? "" : $"{inSection:N0} of them ")}in",
        LastChange = "last change",
        Changed = "Changed",
        TheGlossary = "The glossary",
        Explains = "explains the terms the store's texts speak of and names their other names, under which a search finds them as well.",
        Counts = (statements, sources, origins) => $"{Tools.Count(statements, "statement")}, {Tools.Count(sources, "source")} and {Tools.Count(origins, "origin")} in the store.",
    }, new GlossaryWords
    {
        Title = "Glossary",
        About = "The terms the store's texts speak of, each with its other names, under which a search finds it as well.",
        NoTerm = "The store holds no term yet.",
        Also = names => $"Also {Tools.Listed(names)}",
    }, TaskWords.English);

    static readonly Language German = new("de", "German", "Deutsch", new PageWords
    {
        Contents = "Inhalt",
        References = "Belege",
        Statements = count => count == 1 ? "Die Aussage dieses Abschnitts" : $"Die {count} Aussagen dieses Abschnitts",
        Faulty = id => $"[Die Aussage {id} ist fehlerhaft.]",
        Uncertain = first => first == 1 ? "Von den Aussagen darunter ist" : "Von den Aussagen darunter sind",
        Possible = count => $"{count} nur möglich oder noch nicht beurteilt",
        Doubtful = count => $"{count} zweifelhaft oder umstritten",
        Diagram = subject => $"Diagramm zu {subject}",
        Legend = new LegendWords(
            "Zeichen:",
            "nur möglich oder noch nicht beurteilt",
            "zweifelhaft oder umstritten",
            "eine Prüfung steht aus, weil sich etwas geändert hat, worauf die Aussage beruht",
            "eine Prüfung ist fällig, weil die letzte lange zurückliegt.",
            "Eine rote Fußnotennummer nennt eine Quelle, die der Aussage widerspricht.",
            "Eine Aussage ohne Zeichen ist bestätigt oder wahrscheinlich. Ruht der Mauszeiger auf einem Zeichen, zeigt er dessen Stufe, und auf einer Aussage, wann sie zuletzt geprüft wurde."),
        Built = "Zuletzt geändert von",
    }, new StartWords
    {
        Recent = "Zuletzt geändert",
        NoPage = "Der Speicher enthält noch keine Themenseite.",
        New = (count, inSection, days) => $"{Number(count, "Aussage", "Aussagen")} in den letzten {days} Tagen neu oder geändert, {(inSection == count ? "" : $"davon {Number(inSection)} ")}in",
        LastChange = "letzte Änderung",
        Changed = "Geändert am",
        TheGlossary = "Das Glossar",
        Explains = "erklärt die Begriffe, von denen die Texte im Speicher handeln, und nennt ihre englischen Namen, unter denen eine Suche sie findet.",
        Counts = (statements, sources, origins) => $"{Number(statements, "Aussage", "Aussagen")}, {Number(sources, "Quelle", "Quellen")} und {Number(origins, "Herkunft", "Herkünfte")} im Speicher.",
    }, new GlossaryWords
    {
        Title = "Glossar",
        About = "Die Begriffe, von denen die Texte im Speicher handeln, jeder mit seinen englischen Namen, unter denen eine Suche ihn findet.",
        NoTerm = "Der Speicher enthält noch keinen Begriff.",
        Also = names => $"Auch {Tools.Listed(names, "und")}",
    }, TaskWords.German);

    public static readonly NumberFormatInfo GermanNumbers = new() { NumberGroupSeparator = "." };

    static string Number(int count) => count.ToString("N0", GermanNumbers);

    static string Number(int count, string one, string many) => $"{Number(count)} {(count == 1 ? one : many)}";

    /// <summary>English and the languages the texts for people can be translated into.</summary>
    public static readonly IReadOnlyList<Language> All = [English, German];

    /// <summary>The codes a translation can bear, every one but that of English.</summary>
    public static readonly string[] Translated = [.. All.Where(language => language != English).Select(language => language.Code)];

    /// <summary>The language with this code, or null where McDarg offers none.</summary>
    public static Language? Of(string? code) => All.FirstOrDefault(language => language.Code == code);
}
