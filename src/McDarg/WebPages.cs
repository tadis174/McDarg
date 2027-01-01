using System.Globalization;
using System.Text.RegularExpressions;

namespace McDarg;

/// <summary>
/// The web view's pages, built from the store as it stands: the start page with the topic pages, a
/// topic page as an article, the pages of statements, sources and origins, the search's hits by
/// kind, the glossary, the pages on tasks, the settings, and the choice of the data folder; Status
/// builds the status page. The language of a page follows its content: the topic pages, the start
/// page, the glossary and the pages on tasks stand in the reading language, below the header, and
/// every other page in English, as the statements, the sources and a search's words do. A page
/// shows titles in place of identifiers, and times in UTC, which the page's script writes in the browser's local time. A
/// statement that is not established carries a mark: a yellow dot at possible or without an assessment, a red one at doubtful or disputed, and an arrow
/// while a check is pending; one whose check is due because time has passed carries an hourglass,
/// and the time of a statement's last check shows under the pointer.
/// </summary>
internal static partial class WebPages
{
    // The search shows this many hits, the best first, and says how many more there are.
    const int HitsShown = 100;

    // A gear, drawn here rather than taken from a font, where the character ⚙ shows as a colored emoji on some systems.
    static readonly Markup Gear = new("""<svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true"><path fill="currentColor" fill-rule="evenodd" d="M19.8 10.0 L22.4 10.4 L22.4 13.6 L19.8 14.0 L18.9 16.1 L20.5 18.2 L18.2 20.5 L16.1 18.9 L14.0 19.8 L13.6 22.4 L10.4 22.4 L10.0 19.8 L7.9 18.9 L5.8 20.5 L3.5 18.2 L5.1 16.1 L4.2 14.0 L1.6 13.6 L1.6 10.4 L4.2 10.0 L5.1 7.9 L3.5 5.8 L5.8 3.5 L7.9 5.1 L10.0 4.2 L10.4 1.6 L13.6 1.6 L14.0 4.2 L16.1 5.1 L18.2 3.5 L20.5 5.8 L18.9 7.9 Z M15.5 12 A3.5 3.5 0 1 0 8.5 12 A3.5 3.5 0 1 0 15.5 12 Z"/></svg>""");

    static Markup BackupForm => Html.Of($"""<form class="backup" method="post" action="/backup"><button type="submit" title="Download a backup of the data folder" aria-label="Download a backup">{Download}</button></form>""");

    // An arrow into a tray, drawn here for the same reason as the gear.
    static readonly Markup Download = new("""<svg viewBox="0 0 24 24" width="20" height="20" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" d="M12 3 V15 M7 10 L12 15 L17 10 M4 17 V20 H20 V17"/></svg>""");

    // A magnifier, drawn here for the same reason as the gear; it stands inside the search field.
    static readonly Markup Magnifier = new("""<svg viewBox="0 0 24 24" width="16" height="16" aria-hidden="true"><path fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" d="M10.5 17.5 A7 7 0 1 0 10.5 3.5 A7 7 0 1 0 10.5 17.5 Z M15.5 15.5 L21 21"/></svg>""");

    /// <summary>
    /// A page of the web view: the header with the home link; the store's figures in
    /// <paramref name="status"/>, which lead to the status page, and the symbol that downloads a
    /// backup, both where a data folder is in use (<paramref name="loaded"/>), the figures spread
    /// with equal gaps over the room up to the symbols at the right; the gear that leads to the
    /// settings; the switch of <paramref name="languages"/> on a page that has one; and the search
    /// field, the only one of the web view, holding the <paramref name="query"/> on the search page,
    /// under which the script lists suggestions as the user types; then the page's body. The backup
    /// takes a POST, so its symbol is a form of its own.
    /// </summary>
    public static Markup Layout(string title, Markup body, string query, Markup status, bool loaded, Markup languages) => Html.Of($"""
        <!DOCTYPE html>
        <html lang="en">
        <head>
        <meta charset="utf-8">
        <meta name="viewport" content="width=device-width, initial-scale=1">
        <title>{title} · McDarg</title>
        <link rel="icon" type="image/svg+xml" href="/icon.svg">
        <link rel="stylesheet" href="/view.css">
        <script src="/view.js" defer></script>
        </head>
        <body>
        <header><a class="home" href="/">McDarg</a><span class="figures">{status}</span>{(loaded ? BackupForm : Markup.Empty)}<a class="settings" href="/settings" title="Settings" aria-label="Settings">{Gear}</a>{languages}<form class="search" action="/search" method="get" role="search">{Magnifier}<input type="search" name="q" value="{query}" placeholder="Search" aria-label="Search the knowledge and the tasks" autocomplete="off" role="combobox" aria-autocomplete="list" aria-controls="suggestions" aria-expanded="false"><ul id="suggestions" role="listbox" aria-label="Suggestions" hidden></ul></form></header>
        <main>
        {body}
        </main>
        </body>
        </html>

        """);

    /// <summary>
    /// The switch between the reading language and English in the header of topic pages, the start
    /// page, the glossary and the pages on tasks, which shows all of them in the language clicked and
    /// then the page at <paramref name="path"/> again; nothing in a store read in English.
    /// </summary>
    public static Markup LanguageSwitch(Store store, Language shown, string path)
    {
        var reading = store.Settings.ReadingLanguage;
        if (reading == Languages.English)
            return Markup.Empty;
        var buttons = new[] { reading, Languages.English }.Select(language =>
            Html.Of($"""<button type="submit" name="{WebView.LanguageField}" value="{language.Code}" title="{language.OwnName}" lang="{language.Code}" aria-pressed="{(language == shown ? "true" : "false")}">{language.Code.ToUpperInvariant()}</button>"""));
        return Html.Of($"""<form class="language" method="post" action="/language" role="group" aria-label="Language"><input type="hidden" name="{WebView.PageField}" value="{path}">{Separated(buttons, " | ")}</form>""");
    }

    // The start page shows this many topic pages, the most recently changed first; the search reaches the others.
    const int RecentPages = 20;

    // The start page counts a page's statements new or changed within this many days.
    const int RecentDays = 7;

    /// <summary>
    /// The start page in the language: the topic pages changed most recently, each with the first
    /// sentence of its overview and what is new in it, the way to the glossary and the store's
    /// counts; the header's field searches.
    /// </summary>
    public static Markup Start(Store store, Language language)
    {
        var since = Clock.Now().AddDays(-RecentDays);
        var words = language.Start;
        var recent = store.Pages.Values
            .Select(page => Recent.Of(store, page, since))
            .OrderByDescending(item => item.Changed)
            .ThenBy(item => item.Page.TitleIn(language), StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Page.Id, StringComparer.Ordinal)
            .Take(RecentPages)
            .ToList();
        var items = recent.Select(item => Html.Of($"""<li><a href="/{item.Page.Id}">{Title(item.Page, language)}</a>{Beginning(store, item.Page, language)}<div class="muted">{WhatIsNew(item, language)}</div></li>"""));
        Markup list = recent.Count == 0
            ? Html.Of($"""<p class="muted">{In(language, words.NoPage)}</p>""")
            : Html.Of($"""<ul class="pages">{items}</ul>""");
        return Html.Of($"""
            <h1>McDarg</h1>
            <h2>{In(language, words.Recent)}</h2>
            {list}
            <h2>{In(language, language.Glossary.Title)}</h2>
            <p{LanguageOf(language)}><a href="/glossary">{words.TheGlossary}</a> {words.Explains}</p>
            <p class="muted">{In(language, words.Counts(store.Statements.Count, store.Sources.Count, store.Origins.Count))}</p>
            """);
    }

    /// <summary>
    /// The first sentence of a page's overview after its title on the start page, in the language or
    /// in English where it has no version in it; nothing where the page has no current overview. The
    /// page's description names words for a search, so it does not show.
    /// </summary>
    static Markup Beginning(Store store, Page page, Language language)
    {
        if (store.ShownText(page.Id) is not { } overview)
            return Markup.Empty;
        var translation = Store.TranslationOf(overview, language);
        string sentence = Tools.Short(store, WriteTextTool.FirstSentence(translation?.Body ?? overview.Body));
        return Html.Of($"""<span class="muted"{LanguageOf(translation is null ? Languages.English : language)}> – {sentence}</span>""");
    }

    /// <summary>
    /// A topic page as the start page lists it: <see cref="Changed"/>, its last change, the newest of
    /// its own build and the last change of a statement on it; <see cref="Count"/>, its statements
    /// new or changed since the start page's window began, each counted once where it stands in
    /// several sections; and <see cref="Section"/>, the section holding most of them, the one with
    /// the newer change where two hold equally many, with <see cref="InSection"/> of them, or null
    /// where none is new.
    /// </summary>
    sealed record Recent(Page Page, DateTime Changed, int Count, Section? Section, int InSection)
    {
        public static Recent Of(Store store, Page page, DateTime since)
        {
            var changed = page.Built.At;
            var recent = new HashSet<string>(StringComparer.Ordinal);
            var bySection = new List<(Section Section, int Count, DateTime Newest)>();
            foreach (var section in page.Sections)
            {
                int count = 0;
                var newest = DateTime.MinValue;
                foreach (var id in section.Statements)
                {
                    if (!store.Statements.TryGetValue(id, out var statement))
                        continue;
                    var at = statement.Written.At;
                    if (at > changed)
                        changed = at;
                    if (at < since)
                        continue;
                    recent.Add(id);
                    count++;
                    if (at > newest)
                        newest = at;
                }
                if (count > 0)
                    bySection.Add((section, count, newest));
            }
            var most = bySection.OrderByDescending(item => item.Count).ThenByDescending(item => item.Newest).FirstOrDefault();
            return new(page, changed, recent.Count, most.Section, most.Count);
        }
    }

    /// <summary>
    /// What is new on a page of the start page: how many of its statements are new or changed
    /// within the window, with a link to the section holding most of them and how many it holds
    /// where it does not hold all, and the time of its last change; or, where none is, that the
    /// page changed and when.
    /// </summary>
    static Markup WhatIsNew(Recent item, Language language)
    {
        var words = language.Start;
        if (item.Section is null)
            return Html.Of($"{In(language, words.Changed)} {Time(item.Changed)}.");
        return Html.Of($"""{In(language, words.New(item.Count, item.InSection, RecentDays))} <a href="/{item.Page.Id}#{item.Section.Id}">{Heading(item.Section, language)}</a>; {In(language, words.LastChange)} {Time(item.Changed)}.""");
    }

    /// <summary>
    /// The search page, which widens by the terms as the tool search does, and in
    /// <paramref name="shown"/> the statements among the hits it shows, which it reads. The tasks
    /// found stand in a group of their own and are counted apart. A search
    /// with words goes into <paramref name="counts"/>, where it is given.
    /// </summary>
    public static Markup Search(Store store, string query, SearchCounts? counts, out IReadOnlyList<string> shown)
    {
        shown = [];
        if (string.IsNullOrWhiteSpace(query))
            return Html.Of($"""<h1>Search</h1><p class="muted">Type words into the search field above.</p>""");
        var stems = Words.Stems(query);
        if (stems.Count == 0 && TasksFound(store, query, [], out _) == Markup.Empty)
            return Html.Of($"""<h1>Search</h1><p class="problem">The words hold nothing a search can find: very common words such as the or of count for nothing. Search with other words.</p>""");
        var widening = store.Glossary.Widen(query);
        var ranked = SearchTool.Rank(store, widening.Units).ToList();
        var passages = SearchTool.PassagesFound(store, widening.InCopies);
        var tasks = TasksFound(store, query, SearchTool.TasksRanked(store, widening.Units), out int tasksFound);
        if (counts is not null)
            SearchTool.Tally(store, counts, stems, widening, ranked, passages.Count > 0 || tasksFound > 0);
        // Every term and topic page among the hits shows, and of the other hits the best HitsShown.
        var leading = ranked.Where(IsLeading).ToList();
        var others = ranked.Where(id => !IsLeading(id)).ToList();
        var hits = leading.Concat(others.Take(HitsShown)).ToList();
        shown = hits.Where(store.Statements.ContainsKey).ToList();
        string total = ranked.Count == 1 ? "1 hit" : $"{ranked.Count:N0} hits";
        // The number of hits is that of the knowledge, as in the tool's answer, which a page with tasks says.
        if (tasksFound > 0)
            total += $" in the knowledge, {Tools.Count(tasksFound, "task")}";
        string more = others.Count > HitsShown ? $"{others.Count - HitsShown:N0} more; search with more words to narrow the hits." : "";
        return Html.Of($"""
            <h1>Search</h1>
            <p class="muted">{total}{AlsoSearched(store, widening)}</p>
            {Grouped(store, hits.Where(IsLeading))}
            {tasks}
            {Grouped(store, hits.Where(id => !IsLeading(id)))}
            <p class="muted">{more}</p>
            {PassagesFound(store, passages, SearchTool.StemsOf(widening.InCopies))}
            """);
    }

    // The groups of the hits, in the order the search field's suggestions take: the few terms and
    // topic pages first, each of them shown, so that they do not go under among the statements.
    static bool IsLeading(string id) => Ids.KindOf(id) is Kind.Term or Kind.Page;

    static readonly (Kind Kind, string Heading)[] HitGroups =
        [(Kind.Term, "Terms"), (Kind.Page, "Topic pages"), (Kind.Statement, "Statements"), (Kind.Source, "Sources"), (Kind.Origin, "Origins"), (Kind.Tag, "Tags")];

    /// <summary>The hits shown, by kind under a heading each, each kind in the order of the ranking.</summary>
    static Markup Grouped(Store store, IEnumerable<string> hits) => Html.Join(HitGroups.Select(group =>
    {
        var ids = hits.Where(id => Ids.KindOf(id) == group.Kind).ToList();
        return ids.Count == 0
            ? Markup.Empty
            : Html.Of($"""<h2>{group.Heading}</h2><ol class="hits">{ids.Select(id => Hit(store, id))}</ol>""");
    }));

    /// <summary>
    /// The passages of copies that a search found, apart from the hits and marked as unchecked
    /// material, as the tool's answer shows them: the best copies, each with its best passage.
    /// </summary>
    static Markup PassagesFound(Store store, List<(PassageHit Best, int Count)> passages, IReadOnlySet<string> stems)
    {
        if (passages.Count == 0)
            return Markup.Empty;
        int found = passages.Sum(passage => passage.Count);
        var items = passages.Take(SearchTool.PassagesShown).Select(passage =>
        {
            var source = store.Sources[passage.Best.Source];
            string more = passage.Count > 1 ? $" ({passage.Count - 1} more in it)" : "";
            return Html.Of($"""<li><a href="/{source.Id}">{source.Title}</a>{Replaced(store, source)}{more}<br><span class="muted">{Passages.Excerpt(passage.Best.Text, stems)}</span></li>""");
        });
        int rest = passages.Count - Math.Min(passages.Count, SearchTool.PassagesShown);
        string restLine = rest > 0 ? $"{rest} more {(rest == 1 ? "copy" : "copies")}; search with more words to narrow them." : "";
        return Html.Of($"""
            <h2>Passages in copies</h2>
            <p class="muted">Unchecked material: {found} {(found == 1 ? "passage" : "passages")} in {passages.Count} {(passages.Count == 1 ? "copy" : "copies")}. Read a copy before you rely on it.</p>
            <ol class="hits">{items}</ol>
            <p class="muted">{restLine}</p>
            """);
    }

    /// <summary>The names the terms added to a search, as the tool's answer names them, each term leading to its place in the glossary.</summary>
    static Markup AlsoSearched(Store store, Widening widening)
    {
        if (widening.Added.Count == 0)
            return Markup.Empty;
        var terms = widening.Added.Select(added =>
            Html.Of($"""{Tools.Listed(added.Names)}, {(added.Names.Count == 1 ? "a name" : "names")} of the term <a href="/glossary#{added.Term}">{store.Terms[added.Term].Name}</a>"""));
        return Html.Of($"; also searched for {Separated(terms, "; ")}");
    }

    /// <summary>
    /// The glossary in the language: every term by its name in it, with the English name beside
    /// where that is another word, its other names, all of them English, and its explanation, each
    /// under an anchor of its identifier. A term without a version in the language stands in English.
    /// </summary>
    public static Markup Glossary(Store store, Language language)
    {
        var words = language.Glossary;
        var terms = store.Terms.Values
            .OrderBy(term => term.In(language).Name, StringComparer.Create(CultureInfo.GetCultureInfo(language.Code), ignoreCase: true))
            .ThenBy(term => term.Id, StringComparer.Ordinal)
            .Select(term =>
        {
            var (name, explanation) = term.In(language);
            var its = term.IsIn(language) ? language : Languages.English;
            Markup english = name.Equals(term.Name, StringComparison.OrdinalIgnoreCase) ? Markup.Empty : Html.Of($""" <span class="english">{term.Name}</span>""");
            Markup also = term.Names.Count == 0 ? Markup.Empty : Html.Of($"""<p class="muted">{In(language, words.Also(term.Names))}</p>""");
            Markup denotes = Paragraphs(store, explanation, language);
            if (its != Languages.English)
                denotes = Html.Of($"""<div{LanguageOf(its)}>{denotes}</div>""");
            return Html.Of($"""<dt id="{term.Id}">{In(its, name)}{english}</dt><dd>{also}{denotes}</dd>""");
        }).ToList();
        Markup list = terms.Count == 0
            ? Html.Of($"""<p class="muted">{In(language, words.NoTerm)}</p>""")
            : Html.Of($"""<dl class="glossary">{terms}</dl>""");
        return Html.Of($"""
            <h1>{In(language, words.Title)}</h1>
            <p class="subtitle">{In(language, words.About)}</p>
            {list}
            """);
    }

    static Markup Hit(Store store, string id)
    {
        if (store.Statements.TryGetValue(id, out var statement))
            return Html.Of($"""<li>{StatementLink(store, statement)}<br><span class="muted">{Places(store, statement)}</span></li>""");
        if (store.Terms.TryGetValue(id, out var term))
        {
            string about = term.Names.Count == 0 ? term.Explanation : $"Also {Tools.Listed(term.Names)}. {term.Explanation}";
            return Html.Of($"""<li><a href="/glossary#{id}">{term.Name}</a>{Description(store, about)}</li>""");
        }
        var (title, description, link) = Ids.KindOf(id) switch
        {
            Kind.Origin => (store.Origins[id].Title, store.Origins[id].Description, true),
            Kind.Source => (store.Sources[id].Title, store.Sources[id].Description, true),
            Kind.Tag => (store.Tags[id].Name, store.Tags[id].Description, false),
            _ => (store.Pages[id].Title, store.Pages[id].Description, true),
        };
        Markup named = link ? Html.Of($"""<a href="/{id}">{title}</a>""") : Html.Of($"{title}");
        Markup note = store.Sources.TryGetValue(id, out var source) ? Replaced(store, source) : Markup.Empty;
        return Html.Of($"<li>{named}{note}{Description(store, description)}</li>");
    }

    /// <summary>What follows a source's name among the hits where another source takes its place, or nothing.</summary>
    static Markup Replaced(Store store, Source source) => source.ReplacedBy is { } replacement
        ? Html.Of($"""<span class="muted">, replaced by <a href="/{replacement.Id}">{SourceTitle(store, replacement.Id)}</a></span>""")
        : Markup.Empty;

    /// <summary>A source's title, or its identifier where it is faulty.</summary>
    static string SourceTitle(Store store, string id) => store.Sources.TryGetValue(id, out var source) ? source.Title : id;

    /// <summary>
    /// A topic page in the language: its title, its headings, the texts under them and each reading
    /// text with its diagram in their translation, or in English where they have none, and the
    /// page's own words in it, while the statements and the references stand in English. A page
    /// without any translation stands in English whole.
    /// </summary>
    public static Markup TopicPage(Store store, Page page, Language language)
    {
        if (!HasTranslation(store, page, language))
            language = Languages.English;
        var words = language.Words;
        var footnotes = new Footnotes();
        var sections = new List<Markup>();
        foreach (var section in page.Sections)
        {
            var statements = section.Statements.Select(id => store.Statements.TryGetValue(id, out var statement)
                ? InArticle(store, statement, footnotes)
                : Html.Of($"""<span class="muted">{In(language, words.Faulty(id))}</span>""")).ToList();
            var items = statements.Select(statement => Html.Of($"<li>{statement}</li>")).ToList();
            Markup body;
            if (store.ShownText(section.Id) is { } reading)
            {
                body = Html.Of($"""{Reading(store, reading, language)}{Uncertain(store, section, language)}<details class="statements"><summary>{In(language, words.Statements(statements.Count))}</summary><ul>{items}</ul></details>""");
            }
            else
                body = items.Count == 0 ? Markup.Empty : Html.Of($"""<ul class="statements">{items}</ul>""");
            // The page's own text under a heading says what the section is about, so it stands apart from the section's reading text.
            Markup about = section.Text.Length == 0 ? Markup.Empty
                : Html.Of($"""<div class="about"{LanguageOf(section.IsIn(language) ? language : Languages.English)}>{Paragraphs(store, section.In(language).Text, language)}</div>""");
            sections.Add(Html.Of($"""<h2 id="{section.Id}">{Heading(section, language)}</h2>{about}{body}"""));
        }
        var contentsItems = page.Sections.Select(section => Html.Of($"""<li><a href="#{section.Id}">{Heading(section, language)}</a></li>"""));
        Markup contents = page.Sections.Count == 0
            ? Markup.Empty
            : Html.Of($"""<nav class="toc" aria-label="{words.Contents}"><strong>{In(language, words.Contents)}</strong><ol>{contentsItems}</ol></nav>""");
        Markup references = footnotes.Ids.Count == 0
            ? Markup.Empty
            : Html.Of($"""<h2 id="references">{In(language, words.References)}</h2><ol class="references">{footnotes.Ids.Select((id, index) => Html.Of($"""<li id="ref-{index + 1}">{Reference(store, id)}</li>"""))}</ol>""");
        Markup legend = page.Sections.Any(section => section.Statements.Count > 0) ? Legend(footnotes: true, language) : Markup.Empty;
        return Html.Of($"""
            <h1>{Title(page, language)}</h1>
            {Opening(store, page, language)}
            {contents}
            {sections}
            {references}
            {legend}
            <p class="muted">{In(language, words.Built)} {By(page.Built)}.</p>
            """);
    }

    /// <summary>Whether the page holds a translation into the language, of its title, a section or a reading text that shows; in English everything stands.</summary>
    static bool HasTranslation(Store store, Page page, Language language) => language == Languages.English
        || page.TitleIsIn(language)
        || page.Sections.Any(section => section.IsIn(language))
        || page.Sections.Select(section => section.Id).Append(page.Id).Any(subject => store.ShownText(subject) is { } reading && Store.TranslationOf(reading, language) is not null);

    /// <summary>The attribute that names the language of an element's text where it is not that of the web view, English.</summary>
    static Markup LanguageOf(Language language) => language == Languages.English ? Markup.Empty : Html.Of($" lang=\"{language.Code}\"");

    /// <summary>A text in the language, marked with it where it is not English.</summary>
    static Markup In(Language language, string text) => language == Languages.English ? Html.Of($"{text}") : Html.Of($"""<span lang="{language.Code}">{text}</span>""");

    /// <summary>A page's title in the language, or in English where it has no version in it.</summary>
    static Markup Title(Page page, Language language) => In(page.TitleIsIn(language) ? language : Languages.English, page.TitleIn(language));

    /// <summary>A section's heading in the language, or in English where it has no version in it.</summary>
    static Markup Heading(Section section, Language language) => In(section.IsIn(language) ? language : Languages.English, section.In(language).Heading);

    /// <summary>
    /// What opens a topic page: its overview once that is checked and current, and its own
    /// introduction until then. The page's description, which is written for a search, does not show.
    /// </summary>
    static Markup Opening(Store store, Page page, Language language) => store.ShownText(page.Id) is { } overview
        ? Reading(store, overview, language)
        : Paragraphs(store, page.Introduction, language);

    /// <summary>A reading text with its diagram, translated where it has a version in the language, and in English otherwise.</summary>
    static Markup Reading(Store store, ReadingText reading, Language language) => Store.TranslationOf(reading, language) is { } translation
        ? Html.Of($"""<div lang="{language.Code}">{Paragraphs(store, WriteTextTool.Plain(translation.Body), language)}{Diagram(store, reading, language, language)}</div>""")
        : Html.Of($"""{Paragraphs(store, WriteTextTool.Plain(reading.Body), language)}{Diagram(store, reading, Languages.English, language)}""");

    /// <summary>
    /// A reading text's diagram as an image, which runs no script and loads nothing else, or
    /// nothing: the one with labels in the language, where there is one, or else the text's own,
    /// each as wide as it is drawn for and no wider than the page. Its description stands in the
    /// language of the page.
    /// </summary>
    static Markup Diagram(Store store, ReadingText reading, Language language, Language pages)
    {
        if (!store.HasDiagram(reading.Id))
            return Markup.Empty;
        var shown = store.HasDiagram(reading.Id, language) ? language : Languages.English;
        string query = shown == Languages.English ? "" : $"?{WebView.LanguageField}={shown.Code}";
        int? wide = null;
        try
        {
            wide = Diagrams.WidthOf(File.ReadAllText(Path.Combine(store.Folder, Store.DiagramOf(reading.Id, shown))));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The image itself then answers that it cannot be read.
        }
        Markup width = wide is null ? Html.Of($" ") : Html.Of($""" width="{wide.Value}" """);
        return Html.Of($"""<figure class="diagram"><img src="/{reading.Id}/diagram{query}"{width}alt="{pages.Words.Diagram(WriteTextTool.Subject(store, reading.Of, pages))}"></figure>""");
    }

    /// <summary>
    /// The line above a section's folded statements that warns of those not established, in the
    /// yellow and red of their marks, or nothing; a pending or due check shows only in the list.
    /// </summary>
    static Markup Uncertain(Store store, Section section, Language language)
    {
        var levels = section.Statements.Select(id => store.Statements.GetValueOrDefault(id)).OfType<Statement>()
            .Select(statement => statement.Trust?.Level ?? "unassessed").ToList();
        int yellow = levels.Count(level => level is "possible" or "unassessed");
        int red = levels.Count(level => level is "doubtful" or "disputed");
        if (yellow == 0 && red == 0)
            return Markup.Empty;
        var parts = new List<Markup>();
        if (yellow > 0)
            parts.Add(Html.Of($"""<span class="dot possible"></span> {language.Words.Possible(yellow)}"""));
        if (red > 0)
            parts.Add(Html.Of($"""<span class="dot doubtful"></span> {language.Words.Doubtful(red)}"""));
        return Html.Of($"""<p class="uncertain"{LanguageOf(language)}>{language.Words.Uncertain(yellow > 0 ? yellow : red)} {Separated(parts, "; ")}.</p>""");
    }

    /// <summary>The legend of the marks, with the red footnote number on a page that has footnotes.</summary>
    static Markup Legend(bool footnotes, Language language)
    {
        var words = language.Words.Legend;
        string against = footnotes ? $" {words.Against}" : "";
        return Html.Of($"""<p class="legend"{LanguageOf(language)}>{words.Marks} <span class="dot possible"></span> {words.Possible}; <span class="dot doubtful"></span> {words.Doubtful}; <span class="check">↻</span> {words.Pending}; <span class="due">{Hourglass}</span> {words.Due}{against} {words.Rest}</p>""");
    }

    // An hourglass, asked for in the form of text rather than of a picture, so that it takes the color of its mark.
    static readonly Markup Hourglass = new("\u231B\uFE0E");

    /// <summary>A statement in a topic page's list of a section: its text, which leads to its own page, its mark, its footnotes, its arrow and its hourglass.</summary>
    static Markup InArticle(Store store, Statement statement, Footnotes footnotes)
    {
        var notes = statement.Evidence.Select(evidence =>
        {
            int number = footnotes.Number(evidence.Id);
            return evidence.Relation == "contradicts"
                ? Html.Of($"""<a href="#ref-{number}" class="against" title="Contradicts the statement">[{number}]</a>""")
                : Html.Of($"""<a href="#ref-{number}">[{number}]</a>""");
        }).ToList();
        Markup footnoteNumbers = notes.Count == 0 ? Markup.Empty : Html.Of($"<sup>{notes}</sup>");
        return Html.Of($"""{TextLink(store, statement)}{Dot(statement)}{footnoteNumbers}{Check(store, statement)}{Due(store, statement)}""");
    }

    /// <summary>A statement's text as a link to its own page, with the time of its last check under the pointer where it has been checked.</summary>
    static Markup TextLink(Store store, Statement statement) => statement.Trust is { } trust
        ? Html.Of($"""<a class="statement" href="/{statement.Id}" title="Last checked {Utc(trust.Judged.At)}">{Tools.OneLine(store, statement.Text)}</a>""")
        : Html.Of($"""<a class="statement" href="/{statement.Id}">{Tools.OneLine(store, statement.Text)}</a>""");

    /// <summary>The hourglass of a statement whose check is due because time has passed, with since when under the pointer.</summary>
    static Markup Due(Store store, Statement statement)
    {
        if (store.DueSince(statement, Clock.Now()) is not { } since)
            return Markup.Empty;
        string due = $"Check due since {Utc(since)}, since its subject ages {statement.Trust!.Ages}";
        return Html.Of($"""<span class="due" title="{due}" role="img" aria-label="{due}">{Hourglass}</span>""");
    }

    /// <summary>A time in UTC to the minute, as the text under the pointer names it, such as 2026-12-02 16:04 UTC.</summary>
    static string Utc(DateTime at) => at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    /// <summary>The dot of a statement that is not established: yellow at possible or without an assessment, red at doubtful or disputed.</summary>
    static Markup Dot(Statement statement)
    {
        string? level = statement.Trust?.Level switch
        {
            null => "unassessed",
            "confirmed" or "probable" => null,
            var below => below,
        };
        if (level is null)
            return Markup.Empty;
        string named = level == "unassessed" ? "not assessed yet" : level;
        return Html.Of($"""<span class="dot {level}" title="{named}" role="img" aria-label="{named}"></span>""");
    }

    /// <summary>The arrow of a statement that waits for a check, with what changed under the pointer.</summary>
    static Markup Check(Store store, Statement statement)
    {
        var marks = Marks.Of(store, statement);
        if (marks.Count == 0)
            return Markup.Empty;
        string changed = $"Check pending: {string.Join("; ", marks.Select(mark => MinuteTime().Replace(mark.Text, time => $"{time.Value[..10]} {time.Value[11..16]} UTC")))}";
        return Html.Of($"""<span class="check" title="{changed}" role="img" aria-label="{changed}">↻</span>""");
    }

    // A time as the marks' texts name it, written for the tools, such as 2026-11-28T14:52Z.
    [GeneratedRegex(@"\b[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}Z")]
    private static partial Regex MinuteTime();

    /// <summary>What changed for a marked statement, each time it names written as a time of the page, or with the mark's time where it names none.</summary>
    static Markup MarkText(Mark mark)
    {
        var pieces = new List<Markup>();
        int at = 0;
        var times = MinuteTime().Matches(mark.Text);
        foreach (Match time in times)
        {
            pieces.Add(Html.Of($"{mark.Text[at..time.Index]}"));
            pieces.Add(Time(DateTime.ParseExact(time.Value, "yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal)));
            at = time.Index + time.Length;
        }
        pieces.Add(Html.Of($"{mark.Text[at..]}"));
        if (times.Count == 0)
            pieces.Add(Html.Of($", {Time(mark.At)}"));
        return Html.Join(pieces);
    }

    /// <summary>A statement as a link to its own page, with its marks.</summary>
    static Markup StatementLink(Store store, Statement statement) =>
        Html.Of($"""{TextLink(store, statement)}{Dot(statement)}{Check(store, statement)}{Due(store, statement)}""");

    /// <summary>An entry a statement rests on, as the references and the evidence name it.</summary>
    static Markup Reference(Store store, string id)
    {
        if (store.Sources.TryGetValue(id, out var source))
        {
            Markup origin = source.OriginId is { } originId && store.Origins.TryGetValue(originId, out var named)
                ? Html.Of($""" · <a href="/{originId}">{named.Title}</a>""")
                : Markup.Empty;
            return Html.Of($"""<a href="/{id}">{source.Title}</a>{origin}""");
        }
        if (store.Statements.TryGetValue(id, out var statement))
            return Html.Of($"Statement: {StatementLink(store, statement)}");
        return Html.Of($"""<span class="muted">{id}, which is faulty</span>""");
    }

    /// <summary>The sections a statement stands on, as links into their pages, or that it stands on none.</summary>
    static Markup Places(Store store, Statement statement)
    {
        if (!store.Places.TryGetValue(statement.Id, out var places))
            return Html.Of($"On no topic page");
        var links = places.Select(place => Html.Of($"""<a href="/{place.Page.Id}#{place.Section.Id}">{place.Page.Title} › {place.Section.Heading}</a>"""));
        return Html.Of($"On {Separated(links, "; ")}");
    }

    public static Markup StatementPage(Store store, Statement statement)
    {
        Markup trust = statement.Trust is { } level
            ? Html.Of($"{level.Level} since {Time(level.Since)}, judged by {By(level.Judged)}{(level.Ages is { } ages ? $"; its subject ages {ages}" : "")}")
            : Html.Of($"Not assessed yet");
        var marks = Marks.Of(store, statement);
        Markup check = marks.Count == 0
            ? Markup.Empty
            : Html.Of($"<dt>Check pending</dt><dd>{Separated(marks.Select(MarkText), "; ")}</dd>");
        if (store.DueSince(statement, Clock.Now()) is { } dueSince)
            check = Html.Of($"{check}<dt>Check due</dt><dd>since {Time(dueSince)}</dd>");
        Markup tags = statement.Tags.Count == 0
            ? Markup.Empty
            : Html.Of($"<dt>Tags</dt><dd>{string.Join(", ", statement.Tags.Select(tag => store.Tags.TryGetValue(tag, out var named) ? named.Name : $"{tag}, which is faulty"))}</dd>");
        var evidence = statement.Evidence.Select(item =>
            Html.Of($"<li>{Reference(store, item.Id)}: {item.Derivation}, {item.Relation}, as of its version {item.Version}; judged by {By(item.Judged)}</li>"));
        Markup evidenceList = statement.Evidence.Count == 0
            ? Html.Of($"""<p class="muted">The statement names no evidence.</p>""")
            : Html.Of($"""<ol class="references">{evidence}</ol>""");
        return Html.Of($"""
            <h1>Statement</h1>
            <p class="lead">{Linked(store, Tools.Clean(statement.Text), Languages.English)}{Dot(statement)}{Check(store, statement)}{Due(store, statement)}</p>
            <dl class="facts">
            <dt>Trust</dt><dd>{trust}</dd>
            {check}
            <dt>Written</dt><dd>{By(statement.Written)}</dd>
            {tags}
            {Protection(store, statement.Protection)}
            <dt>Place</dt><dd>{Places(store, statement)}</dd>
            </dl>
            <h2>Evidence</h2>
            {evidenceList}
            {RestingOn(store, statement.Id)}
            {Legend(footnotes: false, Languages.English)}
            """);
    }

    public static Markup SourcePage(Store store, Source source)
    {
        Markup origin = source.OriginId is { } originId
            ? store.Origins.TryGetValue(originId, out var named)
                ? Html.Of($"""<dt>Origin</dt><dd><a href="/{originId}">{named.Title}</a>, rated {named.Rating}; assigned by {By(source.OriginJudged!)}</dd>""")
                : Html.Of($"<dt>Origin</dt><dd>{originId}, which is faulty</dd>")
            : Markup.Empty;
        Markup location = source.Location is { } at ? Html.Of($"<dt>Location</dt><dd>{Location(at)}</dd>") : Markup.Empty;
        Markup partOf = source.PartOf is { } whole
            ? Html.Of($"""<dt>Part of</dt><dd><a href="/{whole}">{SourceTitle(store, whole)}</a>, as {source.PathWithin}</dd>""")
            : Markup.Empty;
        Markup interpretation = source.Interpretation is { } interpreted
            ? Html.Of($"version {interpreted.Version}, by {By(interpreted.Judged)}")
            : Html.Of($"Not yet");
        Markup hard = source.HardToReread ? Html.Of($"<dt>Hard to read again</dt><dd>It waits for an interpretation when it is new and after every change</dd>") : Markup.Empty;
        Markup onlyToSearch = source.OnlyToSearch ? Html.Of($"<dt>Kept only to be searched</dt><dd>It does not wait for an interpretation</dd>") : Markup.Empty;
        Markup missing = source.MissingSince is { } since ? Html.Of($"<dt>Missing since</dt><dd>{Time(since)}</dd>") : Markup.Empty;
        Markup partsOpen = source.PartsOpenSince is { } open ? Html.Of($"<dt>Parts to be compared since</dt><dd>{Time(open)}</dd>") : Markup.Empty;
        Markup replacedBy = source.ReplacedBy is { } replacement
            ? Html.Of($"""<dt>Replaced by</dt><dd><a href="/{replacement.Id}">{SourceTitle(store, replacement.Id)}</a>; recorded by {By(replacement.Judged)}</dd>""")
            : Markup.Empty;
        var former = store.SourcesReplacedBy(source.Id).Select(other => Html.Of($"""<a href="/{other.Id}">{other.Title}</a>""")).ToList();
        Markup replaces = former.Count == 0 ? Markup.Empty : Html.Of($"<dt>Replaces</dt><dd>{Separated(former, "; ")}</dd>");
        var files = store.Sources.Values
            .Where(part => part.PartOf == source.Id)
            .OrderBy(part => part.PathWithin, StringComparer.OrdinalIgnoreCase)
            .Select(part => Html.Of($"""<li><a href="/{part.Id}">{part.Title}</a> <span class="muted">{part.PathWithin}</span></li>""")).ToList();
        Markup filesList = files.Count == 0 ? Markup.Empty : Html.Of($"<h2>Files of this copy</h2><ul>{files}</ul>");
        return Html.Of($"""
            <h1>{source.Title}</h1>
            <p class="subtitle">{(source.IsCopy ? "A copy kept in the store" : "A reference to a source outside the store")}</p>
            <dl class="facts">
            {origin}
            {location}
            {partOf}
            <dt>Read</dt><dd>version {source.Read.Version}, {Time(source.Read.At)}</dd>
            <dt>Interpreted</dt><dd>{interpretation}</dd>
            {hard}{onlyToSearch}
            {missing}
            {partsOpen}
            {replacedBy}
            {replaces}
            {Protection(store, source.Protection)}
            </dl>
            {Paragraphs(store, source.Description)}
            {filesList}
            {Copy(store, source)}
            {RestingOn(store, source.Id)}
            """);
    }

    /// <summary>
    /// A copy's content on its source's page. A web page, an image, a PDF or a text shows in a
    /// frame; any other file is offered as a download.
    /// </summary>
    static Markup Copy(Store store, Source source)
    {
        if (!source.IsCopy || source.ContentFile is not { } file)
            return Markup.Empty;
        string path = Path.Combine(store.Folder, Ids.Folder(Kind.Source), file);
        long length = File.Exists(path) ? new FileInfo(path).Length : 0;
        string mediaType = source.MediaType ?? "application/octet-stream";
        return Html.Of($"""
            <h2>Copy</h2>
            {Frame(source.Id, mediaType, "The copy's content")}
            <p><a href="/{source.Id}/copy" target="_blank" rel="noopener">Open the copy</a> · <a href="/{source.Id}/copy?download">Download it</a> <span class="muted">{length:N0} bytes, {mediaType}</span></p>
            """);
    }

    /// <summary>
    /// The content of a copy or an attachment in a frame, where the browser can show it in one, and
    /// else nothing. All but a PDF stands in a sandbox, where no script runs; a PDF would show
    /// nothing there, and the policy it is sent with says what keeps it apart.
    /// </summary>
    static Markup Frame(string id, string mediaType, string title)
    {
        if (!WebView.ShownInFrame(mediaType))
            return Markup.Empty;
        // The content's own policy sandboxes it whole: no script runs, and it has an origin of its own.
        // The frame's sandbox admits the same origin all the same, since in a browser built on
        // Chromium 156, on 2026-12-02, a frame sandboxed whole by its attribute showed nothing at
        // all, while one that admits the same origin showed the copy, its script blocked.
        Markup sandbox = WebView.IsPdf(mediaType) ? Markup.Empty : Html.Of($" sandbox=\"allow-same-origin\"");
        return Html.Of($"""<iframe class="copy"{sandbox} src="/{id}/copy" title="{title}"></iframe>""");
    }

    public static Markup OriginPage(Store store, Origin origin)
    {
        var record = Marks.RecordOf(store, origin.Id);
        string recorded = $"Of {Tools.Count(record.Statements, "statement")} its sources state or contradict, sources of other origins confirm {record.Confirmations:N0} and contradict {record.Contradictions:N0}.";
        Markup location = origin.Location is { } at ? Html.Of($"<dt>Location</dt><dd>{Location(at)}</dd>") : Markup.Empty;
        var sources = store.Sources.Values
            .Where(source => source.OriginId == origin.Id)
            .OrderBy(source => source.Title, StringComparer.OrdinalIgnoreCase)
            .Select(source => Html.Of($"""<li><a href="/{source.Id}">{source.Title}</a></li>""")).ToList();
        Markup sourceList = sources.Count == 0 ? Html.Of($"""<p class="muted">No source belongs to this origin.</p>""") : Html.Of($"<ul>{sources}</ul>");
        return Html.Of($"""
            <h1>{origin.Title}</h1>
            <p class="subtitle">An origin of sources</p>
            <dl class="facts">
            <dt>Rating</dt><dd>{origin.Rating} since {Time(origin.RatingSince)}, judged by {By(origin.RatingJudged)}</dd>
            <dt>Record</dt><dd>{recorded}</dd>
            {location}
            </dl>
            {Paragraphs(store, origin.Description)}
            <h2>Sources</h2>
            {sourceList}
            """);
    }

    /// <summary>The statements that rest on an entry, under a heading, or nothing where none does.</summary>
    static Markup RestingOn(Store store, string id)
    {
        var statements = Tools.RestingOn(store, id)
            .Select(referrer => store.Statements[referrer])
            .OrderBy(statement => statement.Text, StringComparer.OrdinalIgnoreCase)
            .Select(statement => Html.Of($"<li>{StatementLink(store, statement)}</li>")).ToList();
        return statements.Count == 0 ? Markup.Empty : Html.Of($"<h2>Statements resting on it</h2><ul>{statements}</ul>");
    }

    /// <summary>
    /// The settings page: each setting with the explanation the comments of settings.yaml give,
    /// filled with <paramref name="entered"/> where a form came back with a problem. After a save
    /// that found settings.yaml changed outside the server, <paramref name="outside"/> names the
    /// save's change, whose report the page shows.
    /// </summary>
    public static Markup Settings(Store store, IReadOnlyDictionary<string, string>? entered, string? problem, bool saved, string? outside = null, AccessForm? access = null)
    {
        string chosen = entered?.GetValueOrDefault(McDarg.Settings.LanguageKey) ?? store.Settings.ReadingLanguage.Code;
        var languages = Languages.All.Select(language => Html.Of($"""<option value="{language.Code}"{(language.Code == chosen ? Html.Of($" selected") : Markup.Empty)}>{language.OwnName}</option>"""));
        var fields = new List<Markup>
        {
            Html.Of($"""<label for="{McDarg.Settings.LanguageKey}">{McDarg.Settings.LanguageKey}</label><p class="explanation">{McDarg.Settings.LanguageComment}</p><select id="{McDarg.Settings.LanguageKey}" name="{McDarg.Settings.LanguageKey}">{languages}</select>"""),
        };
        string? group = null;
        foreach (var setting in McDarg.Settings.All)
        {
            if (setting.Group != group)
            {
                if (group is not null)
                    fields.Add(Html.Of($"</fieldset>"));
                group = setting.Group;
                if (group is not null)
                    fields.Add(Html.Of($"""<fieldset><legend>{group}</legend><p class="explanation">{McDarg.Settings.Groups[group]}</p>"""));
            }
            string value = entered is not null && entered.TryGetValue(setting.Name, out var text) ? text : setting.Value(store.Settings);
            fields.Add(Html.Of($"""<label for="{setting.Name}">{setting.Key}</label><p class="explanation">{setting.Comment}</p><input type="text" inputmode="decimal" id="{setting.Name}" name="{setting.Name}" value="{value}">"""));
        }
        if (group is not null)
            fields.Add(Html.Of($"</fieldset>"));
        Markup notice = problem is not null ? Html.Of($"""<p class="problem">{problem}</p>""")
            : saved ? Html.Of($"""<p class="notice">The settings are saved and in force.</p>""")
            : Markup.Empty;
        string? faulty = store.Reports.FirstOrDefault(report => report.Subject == McDarg.Settings.FileName && report.Change is null)?.Text;
        Markup fault = faulty is null
            ? Markup.Empty
            : Html.Of($"""<p class="problem">settings.yaml is faulty: {faulty} Saving the settings here writes it anew.</p>""");
        string? found = outside is null ? null
            : store.Reports.FirstOrDefault(report => report.Subject == McDarg.Settings.FileName && report.Change == outside)?.Text;
        Markup foundOutside = found is null ? Markup.Empty : Html.Of($"""<p class="problem">settings.yaml: {found}</p>""");
        return Html.Of($"""
            <h1>Settings</h1>
            {notice}
            {foundOutside}
            {fault}
            <form class="settings" method="post" action="/settings">
            {fields}
            {Applications(store, access ?? AccessForm.Of(store))}
            <button type="submit">Save the settings</button>
            </form>
            <p class="muted">A saved change is in force at once. The journal records it as a change made in the web view; to take it back, enter the old value again.</p>
            """);
    }

    /// <summary>
    /// The part of the settings page on what each address shows: /mcp, each application with its
    /// address, and a row that adds one, each with the kinds of protection it may see.
    /// </summary>
    static Markup Applications(Store store, AccessForm access)
    {
        var kinds = store.KindsInUse;
        Markup Boxes(string name, IReadOnlyCollection<string> chosen) => kinds.Count == 0
            ? Markup.Empty
            : Html.Of($"""<p class="kinds">{kinds.Select(kind => Html.Of($"""<label><input type="checkbox" name="{name}" value="{kind.Id}"{Checked(chosen.Contains(kind.Id))}> {kind.Name}</label> """))}</p>""");
        var rows = access.Applications.Select(application => Html.Of($"""
            <h3>{application.Name}</h3>
            <input type="hidden" name="{AccessForm.Names}" value="{application.Name}">
            <p class="explanation">Its address: {store.Address}/mcp/{application.Name}</p>
            {Boxes(AccessForm.KindsOf(application.Name), application.Kinds)}
            <p class="kinds"><label><input type="checkbox" name="{AccessForm.Removed}" value="{application.Name}"{Checked(application.Removed)}> Remove this application; its address then answers no more</label></p>
            """));
        Markup none = kinds.Count == 0
            ? Html.Of($"""<p class="explanation">The store has no kinds of protection yet. Tell your AI application which ones you need and what falls under each, such as customer data; it enters them. Until statements, sources and tasks are classified by them, an application's own address shows none of them.</p>""")
            : Markup.Empty;
        return Html.Of($"""
            <fieldset><legend>applications</legend><input type="hidden" name="{AccessForm.Present}" value="shown">
            <p class="explanation">What each AI application may see. An application with an address of its own sees the statements, sources and tasks that fall under no kind of protection, and those under the kinds you tick here. What is not classified yet stays hidden from it. Enter the address in the application in place of the common one.</p>
            {none}
            <h3>All others</h3>
            <p class="explanation">The common address: {store.Address}/mcp</p>
            <p class="kinds"><label><input type="checkbox" name="{AccessForm.McpAll}" value="yes"{Checked(access.Mcp is null)}> Sees everything, also what is not classified</label></p>
            {Boxes(AccessForm.McpKinds, access.Mcp ?? [])}
            {rows}
            <h3>Add an application</h3>
            <label for="{AccessForm.AddedName}">Name</label><p class="explanation">Lowercase letters, digits and hyphens, such as copilot. It stands in the address.</p><input type="text" id="{AccessForm.AddedName}" name="{AccessForm.AddedName}" value="{access.Added}">
            {Boxes(AccessForm.AddedKindsName, access.AddedKinds)}
            </fieldset>
            """);
    }

    static Markup Checked(bool on) => on ? Html.Of($" checked") : Markup.Empty;

    /// <summary>The kinds of protection of a statement or source as facts of its page, or nothing in a store without kinds.</summary>
    static Markup Protection(Store store, IReadOnlyList<ProtectionAnswer> answers)
    {
        if (store.KindsInUse is not { Count: > 0 } kinds)
            return Markup.Empty;
        var open = store.OpenKinds(answers);
        var said = kinds.Select(kind =>
        {
            var answer = answers.FirstOrDefault(answer => answer.Kind == kind.Id);
            return open.Contains(kind.Id)
                ? Html.Of($"{kind.Name}: not judged{(answer is { Applies: true } ? " since its text or the kind changed; it applied before" : "")}")
                : Html.Of($"{kind.Name}: {(answer!.Applies ? "applies" : "does not apply")}, judged by {By(answer.Judged)}");
        });
        return Html.Of($"<dt>Protection</dt><dd>{Separated(said, "; ")}</dd>");
    }

    /// <summary>The choice of the data folder, with the problem or the warnings of the last choice.</summary>
    public static Markup Choose(string folder, string? problem, IReadOnlyList<string> warnings)
    {
        Markup notice = problem is null ? Markup.Empty : Html.Of($"""<p class="problem">{problem}</p>""");
        if (warnings.Count > 0)
        {
            var items = warnings.Select(warning => Html.Of($"<li>{warning}</li>"));
            return Html.Of($"""
                <h1>Choose the data folder</h1>
                <div class="notice warning"><p>The folder {folder} can hold the store, but:</p><ul>{items}</ul></div>
                <form method="post" action="/setup"><input type="hidden" name="folder" value="{folder}"><input type="hidden" name="confirmed" value="yes"><button type="submit">Use this folder all the same</button></form>
                <form method="post" action="/setup"><label for="folder">Or another folder</label><br><input type="text" id="folder" name="folder" value="" size="60"> <button type="submit">Use this folder</button></form>
                """);
        }
        return Html.Of($"""
            <h1>Choose the data folder</h1>
            {notice}
            <p>McDarg keeps its knowledge in a data folder on this machine and stores nothing until one is chosen. Name its full path; McDarg creates the folder where it is missing.</p>
            <form method="post" action="/setup"><label for="folder">Data folder</label><br><input type="text" id="folder" name="folder" value="{folder}" size="60"> <button type="submit">Use this folder</button></form>
            """);
    }

    public static Markup Unavailable(string reason) => Html.Of($"""<h1>McDarg cannot use its data folder</h1><p class="problem">{reason}</p><p>McDarg starts reading the folder again at the next page once it can.</p>""");

    public static Markup Reading(string reason) => Html.Of($"""<h1>McDarg is reading its data folder</h1><p>{reason}</p><p>This page loads itself again every 5 seconds and shows the web view once the reading ends.</p>""");

    public static Markup NotFound(string what) => Html.Of($"""<h1>Not found</h1><p>{what}</p><p><a href="/">To the start page</a></p>""");

    public static Markup Faulty(string id, string reason) => Html.Of($"""<h1>A faulty entry</h1><p>The file of {id} failed its check, so the store does not use it:</p><p class="problem">{reason}</p>""");

    /// <summary>A description after a title in a list, or nothing.</summary>
    static Markup Description(Store store, string description)
    {
        string line = Tools.Short(store, description);
        return line.Length == 0 ? Markup.Empty : Html.Of($"""<span class="muted"> – {line}</span>""");
    }

    /// <summary>Who did something and when: the model, or the program where no model acted.</summary>
    static Markup By(Stamp stamp) => Html.Of($"{stamp.Model ?? (stamp.By == Stamp.WebView ? "the web view" : stamp.By)}, {Time(stamp.At)}");

    /// <summary>A time in UTC, which the page's script writes in local time; the UTC time stays under the pointer.</summary>
    internal static Markup Time(DateTime at)
    {
        string utc = Utc(at);
        return Html.Of($"""<time datetime="{Clock.Exact(at)}" title="{utc}">{utc}</time>""");
    }

    /// <summary>A location as a link where it is a web address, and as text otherwise, such as a path.</summary>
    static Markup Location(string location) =>
        location.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || location.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? Html.Of($"""<a href="{location}" rel="noreferrer noopener">{location}</a>""")
            : Html.Of($"{location}");

    /// <summary>
    /// A text in paragraphs, which blank lines separate, with its links, which name pages and
    /// sections in the language, or in English where none is given.
    /// </summary>
    static Markup Paragraphs(Store store, string text, Language? language = null) =>
        Html.Join(Paragraph().Split(Tools.Clean(text))
            .Where(paragraph => paragraph.Length > 0)
            .Select(paragraph => Html.Of($"<p>{Linked(store, paragraph, language ?? Languages.English)}</p>")));

    [GeneratedRegex(@"\n[ \t]*\n\s*")]
    private static partial Regex Paragraph();

    /// <summary>A text with each link to a page or a section as a link that shows its title; a line break stays one.</summary>
    static Markup Linked(Store store, string text, Language language)
    {
        var pieces = new List<Markup>();
        int at = 0;
        foreach (Match link in EntryReader.Link().Matches(text))
        {
            pieces.Add(Lines(text[at..link.Index]));
            string id = link.Groups["id"].Value;
            pieces.Add(store.Pages.TryGetValue(id, out var page) ? Html.Of($"""<a href="/{id}">{Title(page, language)}</a>""")
                : store.Sections.TryGetValue(id, out var place) ? Html.Of($"""<a href="/{place.Page.Id}#{id}">{Title(place.Page, language)} › {Heading(place.Section, language)}</a>""")
                : Html.Of($"{link.Value}"));
            at = link.Index + link.Length;
        }
        pieces.Add(Lines(text[at..]));
        return Html.Join(pieces);
    }

    static Markup Lines(string text) => Html.Join(text.Split('\n').Select((line, index) => index == 0 ? Html.Of($"{line}") : Html.Of($"<br>{line}")));

    static Markup Separated(IEnumerable<Markup> pieces, string separator) =>
        Html.Join(pieces.Select((piece, index) => index == 0 ? piece : Html.Of($"{separator}{piece}")));

    /// <summary>The numbers of a page's footnotes, given to the entries a statement rests on in the order they first appear.</summary>
    sealed class Footnotes
    {
        readonly Dictionary<string, int> numbers = new(StringComparer.Ordinal);

        public List<string> Ids { get; } = [];

        public int Number(string id)
        {
            if (!numbers.TryGetValue(id, out int number))
            {
                number = Ids.Count + 1;
                numbers[id] = number;
                Ids.Add(id);
            }
            return number;
        }
    }
}
