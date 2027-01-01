using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>
/// A section of write_page's sections, as a client passes it. Its schema requires nothing, since
/// an item with the identifier and the translation alone leaves the section as it is; any other
/// needs its heading, which the tool asks for.
/// </summary>
internal sealed record SectionItem(
    [property: JsonPropertyName("heading")] string? Heading = null,
    [property: JsonPropertyName("id")] string? Id = null,
    [property: JsonPropertyName("text")] string? Text = null,
    [property: JsonPropertyName("statements")] List<string>? Statements = null,
    [property: JsonPropertyName("translated_heading")] string? TranslatedHeading = null,
    [property: JsonPropertyName("translated_text")] string? TranslatedText = null)
{
    /// <summary>Whether the item gives a section of the page its translation and nothing else.</summary>
    public bool TranslatesOnly => Id is not null && Heading is null && Text is null && Statements is null && (TranslatedHeading is not null || TranslatedText is not null);
}

/// <summary>The tool write_page. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed partial class WritePageTool
{
    public const string Description = """
        Creates a topic page or changes one. A page orders the statements on one topic into sections and works new ones in. To create one, leave out id; to change one, pass its id and the sealed value from reading it in the full form. Every call names your exact model name.

        title names the topic and may change. description is one line saying what the page answers and naming other terms for its topic, so that search finds it under them. introduction is the page's own text at its top, which the page's overview replaces in the web view once write_text has written it and another has checked it.

        sections lists only the sections that change, each whole: its identifier, left out for a new section; its heading; its own text; and its statements in their order. Sections the call does not name stay as they are. A section of another page that the call names moves to this page, so that a page can be split in one call. order gives the order of all the page's sections, where it changes; in it, the word new stands for the call's new sections, in the order of sections. remove lists sections to drop; their statements stay in the store.

        The page's own text, its introduction and the text under a heading, introduces and claims nothing: every claim is a statement. The reading texts that people read, a page's overview and a section's text, are written with write_text. A section's statements stand in the order a reader needs them: first the main one, the rule or the conclusion the others add up to, then its exceptions and details; a section whose statements add up to nothing more, such as a list of like entries, has none. The last section says what the page covers, what it leaves out and what is open, a page not yet written included. A link to another page or section is its identifier in double square brackets, such as [[pg-h3v8n2qd]]. A statement may stand on several pages, and a change of it holds on all of them; to place a new statement, write_statement takes place.

        Where the store's reading language is not English, which reading the page in the full form names, the web view shows a page in it: give translated_title with a title, and with a section translated_heading and, where it has a text of its own, translated_text. Translate every sentence, with nothing added or left out, in the plain words an author of that language would choose; names of programs, types, files and commands and the links stay as they are. A title, heading or text changed without its translation shows in English until it has one, which the answer names; an item of sections with id and the translation alone leaves the section as it is.

        checked records that you have checked the page as a whole: each of its statements at its sources, newer sources where its subject ages, and its cut against the pages it links to and that link to it. The page's reads count anew from then on. With checked, ages says how fast the page's subject ages: fast, slow or none; left out, the page keeps its pace. Once the days the settings give its pace have passed since the check, the page waits on the list of work.

        The server records the call as the page's last build, but not one that gives translations alone. A page that other pages link to cannot be deleted without a replacement, and deleting a page leaves its statements in place.
        """;

    static readonly string[] Paces = ["fast", "slow", "none"];

    // A line of a section's text that the page's file would read as a statement of the section.
    [GeneratedRegex(@"^- stm-\S*$")]
    private static partial Regex StatementLine();

    [McpServerTool(Name = "write_page", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WritePage(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The page to change; left out to create one.")] string? id = null,
        [Description("The page's sealed value; with `id` only.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("The page's title. Required to create.")] string? title = null,
        [Description("The title in the store's reading language, where that is not English.")] string? translated_title = null,
        [Description("One line on what the page answers and other terms for its topic. Required to create.")] string? description = null,
        [Description("The page's own text at its top.")] string? introduction = null,
        [Description("Each section that changes, whole; `id` left out for a new one; `statements` is the list of statement identifiers in order; `translated_heading` and `translated_text` as for the title.")] List<SectionItem>? sections = null,
        [Description("The order of all sections; `new` stands for the call's new sections, in the order of `sections`.")] List<string>? order = null,
        [Description("Sections to drop.")] List<string>? remove = null,
        [Description("Records that you checked the page as a whole; with `id` only. Default false.")] bool @checked = false,
        [Description("How fast the page's subject ages; with `checked` only. Left out, the pace stays."), AllowedValues("fast", "slow", "none")] string? ages = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            Page? old = null;
            bool anew = false;
            if (id is not null)
            {
                var (entry, faulty, refusal) = Tools.Target(store, seals, id, @sealed, Kind.Page);
                if (refusal is not null)
                    return refusal;
                (old, anew) = ((Page?)entry, faulty);
            }
            else if (@sealed is not null)
                return Tools.Refuse("sealed goes with id, to change an existing page; leave both out to create one.");
            else if (@checked)
                return Tools.Refuse("checked records the check of an existing page, so it goes with id; leave it out to create one.");
            if (ages is not null && !@checked)
                return Tools.Refuse("ages goes with checked, since the pace is judged with the check of the page as a whole. Pass checked as well, or leave ages out.");
            if (ages is not null && !Paces.Contains(ages))
                return Tools.Refuse($"ages is {ages}, where fast, slow or none belongs.");
            if (old is not null && title is null && translated_title is null && description is null && introduction is null && sections is null && order is null && remove is null && !@checked)
                return Tools.Refuse("The call changes nothing: give title, translated_title, description, introduction, sections, order, remove or checked.");
            var language = store.Settings.ReadingLanguage;
            if (language == Languages.English && (translated_title is not null || (sections ?? []).Any(item => item is { TranslatedHeading: not null } or { TranslatedText: not null })))
                return Tools.Refuse("The store's reading language is English, so its pages need no translation. Leave translated_title, translated_heading and translated_text out; the user chooses another language in the web view's settings.");
            if (old is null && remove is { Count: > 0 })
                return Tools.Refuse("remove drops sections of an existing page, and this call creates one.");

            string? newTitle = title is null ? null : Tools.Clean(title);
            string? newDescription = description is null ? null : Tools.Clean(description);
            if (old is null && newTitle is null)
                return Tools.Refuse("title is missing, which a new page requires.");
            if (old is null && newDescription is null)
                return Tools.Refuse("description is missing, which a new page requires: one line on what the page answers and other terms for its topic.");
            if (newTitle is not null && Tools.OneLineOnly("title", newTitle) is { } badTitle)
                return badTitle;
            if (newDescription is not null && Tools.OneLineOnly("description", newDescription) is { } badDescription)
                return badDescription;
            string? titleTranslated = translated_title is null ? null : Tools.Clean(translated_title);
            if (titleTranslated is not null && Tools.OneLineOnly("translated_title", titleTranslated) is { } badTranslatedTitle)
                return badTranslatedTitle;
            string? newIntroduction = introduction is null ? null : Tools.Clean(introduction);
            if (newIntroduction is not null && Unfit("introduction", newIntroduction, inSection: false) is { } badIntroduction)
                return badIntroduction;

            if (@checked && old!.Sections.SelectMany(section => section.Statements).Where(store.IsHidden).Distinct(StringComparer.Ordinal).ToList() is { Count: > 0 } unseen)
                return Tools.Refuse($"{id} holds {Tools.Count(unseen.Count, "statement")} protected and not shown to this application, so it cannot check the page as a whole. Leave out checked, and have the page checked in an application that sees them.");

            string pageId = id ?? Ids.New(Kind.Page, store.Exists);
            var current = old?.Sections ?? [];
            // A page written anew keeps the sections its faulty file named, which others may link to.
            var ownWhileFaulty = anew ? store.FaultySections.GetValueOrDefault(pageId) ?? [] : [];
            var drawn = new HashSet<string>(StringComparer.Ordinal);
            var changed = new Dictionary<string, Section>(StringComparer.Ordinal);
            var added = new List<(Section Section, bool New)>();
            var movedFrom = new Dictionary<string, Page>(StringComparer.Ordinal);
            var moves = new List<(Section Section, string Losing)>();
            foreach (var (item, index) in (sections ?? []).Select((item, index) => (item, index + 1)))
            {
                string at = $"sections[{index}]";
                if (item is null)
                    return Tools.Refuse($"{at} is empty, where a section with its heading belongs.");
                if (item.TranslatesOnly)
                {
                    if (current.FirstOrDefault(other => other.Id == item.Id) is not { } translating)
                        return Tools.NoEntry($"{at}.id", item.Id!, $"a section of {pageId}");
                    if (!drawn.Add(item.Id!))
                        return Tools.Refuse($"{item.Id} stands twice in sections; name each section once.");
                    var (given, problem) = TranslationOf(item, at, translating.Text, language);
                    if (problem is not null)
                        return problem;
                    changed[item.Id!] = translating with { Translated = given };
                    continue;
                }
                string heading = Tools.Clean(item.Heading ?? "");
                if (heading.Length == 0)
                    return Tools.Refuse($"{at}.heading is missing, which every section requires.");
                if (BadHeading($"{at}.heading", heading) is { } badHeading)
                    return badHeading;
                string text = Tools.Clean(item.Text ?? "");
                if (Unfit($"{at}.text", text, inSection: true) is { } badText)
                    return badText;
                var statements = item.Statements ?? [];
                foreach (string statement in statements)
                {
                    if (!store.Statements.ContainsKey(statement) && !(store.Faulty.ContainsKey(statement) && Ids.KindOf(statement) == Kind.Statement))
                        return Tools.NoEntry($"{at}.statements", statement, "a statement");
                }
                if (statements.GroupBy(statement => statement, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
                    return Tools.Refuse($"{twice.Key} stands twice in {at}.statements; a statement stands once in a section.");
                var (translation, badTranslation) = TranslationOf(item, at, text, language);
                if (badTranslation is not null)
                    return badTranslation;

                if (item.Id is null)
                {
                    string newId = Ids.New(Kind.Section, other => store.Exists(other) || drawn.Contains(other));
                    drawn.Add(newId);
                    added.Add((new Section(newId, heading, text, statements) { Translated = translation }, true));
                    continue;
                }
                // A section whose heading and text stay as they were keeps its translation.
                var before = store.Sections.TryGetValue(item.Id, out var stood) && stood.Section.Heading == heading && stood.Section.Text == text ? stood.Section.Translated : null;
                var section = new Section(item.Id, heading, text, statements) { Translated = translation ?? before };
                if (!drawn.Add(item.Id))
                    return Tools.Refuse($"{item.Id} stands twice in sections; name each section once.");
                if (current.Any(other => other.Id == item.Id))
                    changed[item.Id] = section;
                else if (ownWhileFaulty.Contains(item.Id))
                {
                    // A section stands on one page, so one that the faulty file of another page
                    // names as well would make both faulty again at the next start.
                    if (store.FaultySections.Where(pair => pair.Key != pageId && pair.Value.Contains(item.Id)).Select(pair => pair.Key).Order(StringComparer.Ordinal).FirstOrDefault() is { } other)
                        return Tools.Refuse($"{item.Id} stands in the faulty file of {other} as well, and a section stands on one page. Write {other} anew without it first, or leave it out here.");
                    added.Add((section, false));
                }
                else if (store.Sections.TryGetValue(item.Id, out var elsewhere))
                {
                    added.Add((section, false));
                    moves.Add((section, elsewhere.Page.Id));
                    var losing = movedFrom.GetValueOrDefault(elsewhere.Page.Id) ?? elsewhere.Page;
                    movedFrom[elsewhere.Page.Id] = losing with { Sections = losing.Sections.Where(other => other.Id != item.Id).ToList() };
                }
                else
                    return Tools.NoEntry($"{at}.id", item.Id, "a section");
            }

            var removed = new List<Section>();
            foreach (string section in remove ?? [])
            {
                if (current.FirstOrDefault(other => other.Id == section) is not { } toRemove)
                    return Tools.NoEntry("remove", section, $"a section of {pageId}");
                if (changed.ContainsKey(section))
                    return Tools.Refuse($"{section} stands in sections and in remove; a section is changed or dropped.");
                if (!removed.Contains(toRemove))
                    removed.Add(toRemove);
            }

            var kept = current.Where(section => !removed.Contains(section)).Select(section => changed.GetValueOrDefault(section.Id) ?? section).ToList();
            List<Section> final;
            if (order is not null)
            {
                var named = kept.Concat(added.Where(pair => !pair.New).Select(pair => pair.Section)).ToDictionary(section => section.Id, StringComparer.Ordinal);
                var fresh = added.Where(pair => pair.New).Select(pair => pair.Section).ToList();
                final = [];
                bool newPlaced = false;
                foreach (string item in order)
                {
                    if (item == "new")
                    {
                        if (newPlaced || fresh.Count == 0)
                            return Tools.Refuse(fresh.Count == 0 ? "order holds new, but the call has no new sections." : "order holds new twice; it stands once for all the call's new sections.");
                        final.AddRange(fresh);
                        newPlaced = true;
                    }
                    else if (named.Remove(item, out var section))
                        final.Add(section);
                    else
                        return Tools.Refuse(final.Any(other => other.Id == item)
                            ? $"order holds {item} twice."
                            : $"order holds {item}, which is no section of {pageId} after this call.");
                }
                if (fresh.Count > 0 && !newPlaced)
                    return Tools.Refuse("order lacks new, which stands for the call's new sections.");
                if (named.Count > 0)
                    return Tools.Refuse($"order lacks {string.Join(", ", named.Keys)}; it gives the order of all the page's sections.");
            }
            else
            {
                // Without order, the sections the call adds stand before the page's last section,
                // which says what the page covers.
                var adding = added.Select(pair => pair.Section).ToList();
                final = kept.Count == 0 ? adding : [.. kept.SkipLast(1), .. adding, kept[^1]];
            }

            // A faulty page written anew drops the sections its file named that the call leaves
            // out, unless the faulty file of another page names them as well.
            var dropped = ownWhileFaulty
                .Where(section => final.All(kept => kept.Id != section)
                    && !store.FaultySections.Any(pair => pair.Key != pageId && pair.Value.Contains(section)))
                .ToList();

            string finalIntroduction = newIntroduction ?? old?.Introduction ?? "";
            var links = Links(finalIntroduction).Concat(final.SelectMany(section => Links(section.Text))).ToList();
            var sectionsAfter = new HashSet<string>(final.Select(section => section.Id), StringComparer.Ordinal);
            foreach (string link in links.Distinct(StringComparer.Ordinal))
            {
                bool exists = Ids.KindOf(link) switch
                {
                    Kind.Page => link == pageId || store.Pages.ContainsKey(link) || store.Faulty.ContainsKey(link),
                    Kind.Section => sectionsAfter.Contains(link) || (store.Exists(link) && !removed.Any(section => section.Id == link) && !dropped.Contains(link)),
                    _ => false,
                };
                if (!exists)
                    return Tools.Refuse($"The link [[{link}]] names no page or section of the store. Search for the page's title to find its identifier.");
            }
            foreach (var section in removed)
            {
                var linking = store.ReferrersOf(section.Id).Where(referrer => referrer != pageId && store.Pages.ContainsKey(referrer)).ToList();
                if (linking.Count > 0)
                    return Tools.Refuse($"{section.Id} cannot be dropped while {string.Join(", ", linking)} links to it. Change those links first.");
            }
            foreach (string section in dropped)
            {
                var linking = store.ReferrersOf(section).Where(referrer => referrer != pageId && store.Pages.ContainsKey(referrer)).ToList();
                if (linking.Count > 0)
                    return Tools.Refuse($"{section}, which the faulty file of {pageId} names, cannot be dropped while {string.Join(", ", linking)} links to it. Name it in sections, or change those links first.");
            }

            // A statement this address hides stays on its page, since the model that leaves it out does not know what it says.
            var held = final.Concat(movedFrom.Values.SelectMany(losing => losing.Sections)).SelectMany(section => section.Statements).ToHashSet(StringComparer.Ordinal);
            var lost = (old?.Sections ?? []).Concat(movedFrom.Keys.SelectMany(losing => store.Pages[losing].Sections)).SelectMany(section => section.Statements)
                .Where(statement => store.IsHidden(statement) && !held.Contains(statement)).Distinct(StringComparer.Ordinal).ToList();
            if (lost.Count > 0)
                return Tools.Refuse($"The call would take {string.Join(", ", lost)} off the page, protected and not shown to this application. Keep each at its place in its section's statements.");

            var stamp = Tools.StampOf(server, model);
            bool translates = titleTranslated is not null || (sections ?? []).Any(item => item.TranslatedHeading is not null);
            // A call that gives translations alone leaves the page as it was built.
            bool onlyTranslates = translates && title is null && description is null && introduction is null && order is null && remove is null && !@checked
                && (sections ?? []).All(item => item.TranslatesOnly);
            string finalTitle = newTitle ?? old!.Title;
            string? keptTitle = old?.Title == finalTitle && old.Translated?.Language == language.Code ? old.Translated.Title : null;
            var translated = translates ? new PageTranslation(language.Code, stamp, titleTranslated ?? keptTitle)
                : old?.Translated is { } present ? present with { Title = old.Title == finalTitle ? present.Title : null }
                : null;
            // A check keeps the page's pace where the call leaves ages out.
            var check = @checked ? new PageCheck(ages switch { null => old?.Check?.Ages, "none" => null, _ => ages }, stamp) : old?.Check;
            var page = (new Page(pageId, finalTitle, newDescription ?? old!.Description, onlyTranslates ? old!.Built : stamp, finalIntroduction, final, links, check) { Translated = translated }).WithTranslationRecord(stamp);
            var change = new Change(store, stamp);
            change.Put(page);
            foreach (var losing in movedFrom.Values)
                change.Put((losing with { Built = stamp }).WithTranslationRecord(stamp));
            change.Commit();

            string done = onlyTranslates ? "translated" : old is not null ? "changed" : anew ? "written anew" : "created";
            var answer = new StringBuilder($"{pageId} {page.Title} {done}, sealed {Tools.SealOf(store, seals, pageId)}");
            foreach (var (section, isNew) in added)
            {
                if (isNew)
                    answer.Append($"\nNew section {section.Heading} ({section.Id})");
            }
            foreach (var (section, losing) in moves)
                answer.Append($"\nSection {section.Heading} ({section.Id}) moved from {store.Pages[losing].Title} ({losing}); {losing} sealed {Tools.SealOf(store, seals, losing)}");
            foreach (var section in removed)
                answer.Append($"\nSection {section.Heading} ({section.Id}) removed; its statements stay in the store");
            foreach (string section in dropped)
                answer.Append($"\nSection {section}, which the faulty file named, dropped; its statements stay in the store");
            if (@checked)
                answer.Append("\nRecorded as checked; the page's reads count anew from now");
            // Of a page the call changed, only what it wrote; of one it translated, all that still lacks its version.
            var written = onlyTranslates ? page.Sections : page.Sections.Where(section => changed.ContainsKey(section.Id) || added.Any(pair => pair.Section.Id == section.Id));
            if (Untranslated(page, onlyTranslates || newTitle is not null, written, language) is { } lacking)
                answer.Append('\n').Append(lacking);
            return Tools.Answer(answer.ToString());
        });

    /// <summary>
    /// The translation an item of sections gives for a section with the text, null where it gives
    /// none, or the refusal of one that does not fit: a heading that is no heading, a text where
    /// the section has none, none where it has one, or other links than the text's.
    /// </summary>
    static (SectionTranslation? Given, CallToolResult? Refusal) TranslationOf(SectionItem item, string at, string text, Language language)
    {
        if (item.TranslatedHeading is null && item.TranslatedText is null)
            return (null, null);
        string heading = Tools.Clean(item.TranslatedHeading ?? "");
        if (heading.Length == 0)
            return (null, Tools.Refuse($"{at}.translated_heading is missing: a section's heading and the text under it are translated together."));
        if (BadHeading($"{at}.translated_heading", heading) is { } badHeading)
            return (null, badHeading);
        string translated = Tools.Clean(item.TranslatedText ?? "");
        if (Unfit($"{at}.translated_text", translated, inSection: true) is { } badText)
            return (null, badText);
        if (translated.Split('\n').FirstOrDefault(EntryReader.TranslatedHeading().IsMatch) is { } line)
            return (null, Tools.Refuse($"{at}.translated_text holds the line {line}, which the page's file would read as the heading of another section's translation. Write it otherwise."));
        return EntryReader.UnlikeTranslation(text, translated) is { } unlike
            ? (null, Tools.Refuse($"{at}.translated_text {unlike}. Translate the section's text as it stands, with its links."))
            : (new SectionTranslation(language.Code, heading, translated), null);
    }

    static CallToolResult? BadHeading(string field, string heading) =>
        heading.Contains('\n') || heading.Contains("{#", StringComparison.Ordinal) || heading.Contains("[[", StringComparison.Ordinal)
            ? Tools.Refuse($"{field} is \"{heading}\", where one line without {{# and without links belongs.")
            : null;

    /// <summary>
    /// The line that names what of a page has no version in the reading language yet, the title
    /// where <paramref name="title"/> asks for it, and of the sections; null where nothing lacks it.
    /// </summary>
    static string? Untranslated(Page page, bool title, IEnumerable<Section> sections, Language language)
    {
        var lacking = sections.Where(section => !section.IsIn(language)).Select(section => $"{section.Heading} ({section.Id})").ToList();
        if (title && !page.TitleIsIn(language))
            lacking.Insert(0, "the title");
        return lacking.Count == 0 ? null
            : $"No {language.Name} version yet, so shown in English: {string.Join("; ", lacking)}. Give {(lacking.Count == 1 ? "it" : "them")} with write_page, translated_title for the title and an item of sections with id, translated_heading and translated_text for a section.";
    }

    static IEnumerable<string> Links(string text) =>
        EntryReader.Link().Matches(text).Select(link => link.Groups["id"].Value);

    /// <summary>
    /// The refusal for a text of the page's own that its file could not hold as written: a line
    /// beginning with ## would start a section, and in a section a line such as - stm-… would read
    /// as one of its statements. Null where the text fits.
    /// </summary>
    static CallToolResult? Unfit(string field, string text, bool inSection)
    {
        foreach (string line in text.Split('\n'))
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
                return Tools.Refuse($"{field} holds a line beginning with ##, which the page's file would read as a section's heading. Make it a section of its own, or write it otherwise.");
            if (inSection && StatementLine().IsMatch(line))
                return Tools.Refuse($"{field} holds the line {line}, which the page's file would read as a statement of the section. List statements in statements.");
        }
        return null;
    }
}
