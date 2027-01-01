using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool waiting_work. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class WaitingWorkTool
{
    // A faulty file's content in the list of reports is cut here; read with full set shows more of it.
    const int ContentInReport = 2_000;

    public const string Description = """
        Shows the work that waits for a judgment. Without work it names how many entries wait of each kind; with work it lists the entries of that kind, the oldest first, for marked the most read since their last check first, then the oldest, for read_often and due the pages first, each the most read or the longest due first, and for translation and text page by page, the pages whose statements have been unchanged the longest first, since their texts last longest. Entries named in leave_out do not appear, so that the list goes on behind those you could not settle.

        The kinds of work: marked, statements an input of which changed after their assessment, each with what changed, of which a run checks as many as its limit allows, since a mark is a normal state and no debt; unassessed, statements without an assessment; uninterpreted, sources that wait for an interpretation, a copy until its first and a reference recorded as hard to read again when it is new and after every change; unclassified, entries with a kind of protection open for them, since they were never judged for it or their text or the kind changed, which applications not admitted to the kind do not see meanwhile; origin_record, origins whose record of confirmations and contradictions by other origins no longer fits their rating; read_often, topic pages and statements read at least as often since their last check as their threshold in the settings, each with its reads; due, topic pages and statements whose subject ages and whose last check lies further back than the days the settings give their pace, each with the day of its last check; and report, what the server reports by itself: a file that failed its check at start, with the error and the file's content; a file that a change found changed, deleted or created outside the server, with that change, which stays on the list until the server stops; a number of the observation at start above its threshold; or a journal that reaches back fewer days than its threshold; and last, since they serve people rather than models, translation, pages, sections, terms and tasks not ended whose title, heading with its text, checked reading text, name and explanation or summary has no version in the settings' reading language, unless that is English; and text, sections and pages whose reading text is stale or not checked yet, and those with statements but no reading text.

        Work off one kind at a stretch, since each asks for a judgment of its own, marked after the other kinds, then translation, then text. A marked statement is checked against what changed and assessed anew with write_statement, as its description says, also of a changed source that no longer holds what the statement rests on; where another source replaces one it rests on, it is checked against that one and then rests on it. An unassessed statement is assessed. An uninterpreted source is read and interpreted. An unclassified entry is read, a source with its content, and judged with classify for the kinds open for it alone, the user asked where you are in doubt. An origin is rated anew or its rating confirmed with write_origin. An entry read often or due is checked as a whole, since the work leans on it or time has passed: a page as the prompt check_page says, ending with write_page and checked; a statement at its sources and, where its subject ages, against newer ones, ending with its assessment given anew or again, with ages. A faulty file is repaired by writing the entry anew, corrected. A file found changed outside the server is for the user to learn of: the change went on from the server's own state, and journal with that change shows the content found, of which you write anew what is worth keeping, with your own judgment, unless a later change of the entry dealt with it already. A threshold crossed is for the user, who changes settings in the web view. A reading text is written by one helper, and checked and translated by another, with write_text; write_page translates titles and headings, write_term terms, write_task tasks.
        """;

    [McpServerTool(Name = "waiting_work", ReadOnly = true, OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WaitingWork(
        DataFolder data,
        Viewer viewer,
        [Description("The kind of work to list. Left out, the answer counts each kind."), AllowedValues("marked", "unassessed", "uninterpreted", "unclassified", "origin_record", "read_often", "due", "report", "translation", "text")] string? work = null,
        [Description("Default 20.")] int limit = 20,
        [Description("With `work` other than `report`, the entries to leave out of the list, by the identifier their lines begin with.")] List<string>? leave_out = null) =>
        Tools.Reading(data, viewer, store =>
        {
            if (limit < 1)
                return Tools.Refuse($"limit is {limit}, where a whole number from 1 on belongs.");
            // Reports have no identifier, and several can share a subject, so that leaving out one could hide another.
            if (leave_out is { Count: > 0 } && work is null or "report")
                return Tools.Refuse(work is null ? "leave_out leaves entries out of the list of one kind of work. Name the kind in work as well."
                    : "leave_out names entries by their identifier, and a report has none. Call again without it.");
            if (work is null)
            {
                return Tools.Answer($"Waiting work: marked {Marked(store).Count:N0}, unassessed {Unassessed(store).Count:N0}, uninterpreted {Uninterpreted(store).Count:N0}, "
                    + (store.KindsInUse.Count > 0 ? $"unclassified {Unclassified(store).Count:N0}, " : "")
                    + $"origin_record {OriginRecords(store).Count:N0}, read_often {ReadOften(store).Count:N0}, due {Due(store).Count:N0}, report {store.Reports.Count:N0}, "
                    + (store.Settings.ReadingLanguage == Languages.English ? "" : $"translation {Translations(store).Count:N0}, ")
                    + $"text {Texts(store).Count:N0}"
                    + (store.HiddenCount is > 0 and var hidden ? $"\nHidden from this application and not counted: {(hidden == 1 ? "1 entry" : $"{hidden:N0} entries")}, unclassified ones among them; only an application that sees them can work them off, which the user should know" : ""));
            }
            Func<int, string> heading;
            List<Item> items;
            string order = "the oldest first";
            switch (work)
            {
                case "marked":
                    (heading, items) = (Plural("marked statement", "marked statements"), Marked(store));
                    order = "the most read first, then the oldest";
                    break;
                case "unassessed": (heading, items) = (Plural("unassessed statement", "unassessed statements"), Unassessed(store)); break;
                case "uninterpreted": (heading, items) = (Plural("uninterpreted source", "uninterpreted sources"), Uninterpreted(store)); break;
                case "unclassified":
                    (heading, items) = (Plural("entry not classified for every kind of protection", "entries not classified for every kind of protection"), Unclassified(store));
                    order = "the statements most read first, then the sources, tasks, attachments and areas";
                    break;
                case "origin_record": (heading, items) = (Plural("origin whose record no longer fits its rating", "origins whose record no longer fits their rating"), OriginRecords(store)); break;
                case "read_often":
                    (heading, items) = (Plural("entry read often since its last check", "entries read often since their last check"), ReadOften(store));
                    order = "the pages first, each the most read first";
                    break;
                case "due":
                    (heading, items) = (Plural("entry whose check is due", "entries whose check is due"), Due(store));
                    order = "the pages first, each the one due longest first";
                    break;
                case "report": (heading, items) = (Plural("report", "reports"), Reports(store)); break;
                case "text":
                    (heading, items) = (Plural("section or page that waits for its reading text", "sections and pages that wait for their reading texts"), Texts(store));
                    order = QuietestFirst;
                    break;
                case "translation":
                    (heading, items) = (Plural("section, page, term or task that waits for a translation", "sections, pages, terms and tasks that wait for a translation"), Translations(store));
                    order = QuietestFirst + ", then the terms by name and the tasks by number";
                    break;
                default: return Tools.Refuse($"work is {work}, where marked, unassessed, uninterpreted, unclassified, origin_record, read_often, due, report, translation or text belongs.");
            }

            var leftOut = (leave_out ?? []).Select(id => id.Trim()).ToHashSet(StringComparer.Ordinal);
            var listed = items.Where(item => !leftOut.Contains(item.Id)).ToList();
            string missing = listed.Count < items.Count ? $", {items.Count - listed.Count:N0} left out" : "";
            var answer = new StringBuilder($"{heading(items.Count)}{missing}, {order}");
            foreach (var item in listed.Take(limit))
                answer.Append('\n').Append(item.Text);
            if (listed.Count > limit)
                answer.Append($"\n{listed.Count - limit:N0} more; raise limit to see them");
            return Tools.Answer(Tools.Fitted(answer.ToString(), "lower limit, or name the entries shown in leave_out to see those behind them"));
        });

    /// <summary>An entry of a list of work: the identifier its line begins with, by which leave_out names it, or a report's subject, and its text.</summary>
    sealed record Item(string Id, string Text);

    static Func<int, string> Plural(string one, string many) => count => count == 1 ? $"1 {one}" : $"{count:N0} {many}";

    /// <summary>
    /// How many statements wait for a check, each counted once: marked, unassessed, read often or
    /// due, by the same rules as the lists of those kinds. The web view's header shows it. The
    /// caller holds the store's read lock.
    /// </summary>
    public static int WaitingStatements(Store store)
    {
        var now = Clock.Now();
        return store.Statements.Values.Count(statement =>
            statement.Trust is null
            || store.DueSince(statement, now) is not null
            || store.ReadsOf(statement.Id) is int reads && reads > 0 && reads >= store.Settings.ReadsStatements
            || Marks.Of(store, statement).Count > 0);
    }

    /// <summary>
    /// The statements an input of which changed after their assessment, each with what changed: the
    /// most read since their last check first, since a run that stops at a limit then checks first
    /// what the work leans on, and of equally often read ones the earliest mark first.
    /// </summary>
    static List<Item> Marked(Store store) => Shown(store)
        .Select(statement => (Statement: statement, Marks: Marks.Of(store, statement)))
        .Where(pair => pair.Marks.Count > 0)
        .Select(pair => (pair.Statement, pair.Marks, Since: pair.Marks.Min(mark => mark.At), Reads: store.ReadsOf(pair.Statement.Id)))
        .OrderByDescending(pair => pair.Reads).ThenBy(pair => pair.Since).ThenBy(pair => pair.Statement.Id, StringComparer.Ordinal)
        .Select(pair => new Item(pair.Statement.Id, $"- {pair.Statement.Id} since {Clock.Minute(pair.Since)}: {string.Join("; ", pair.Marks.Select(mark => mark.Text))}\n  {Tools.OneLine(store, pair.Statement.Text)}"))
        .ToList();

    /// <summary>The statements without an assessment, the one whose text or evidence changed longest ago first.</summary>
    static List<Item> Unassessed(Store store) => Shown(store)
        .Where(statement => statement.Trust is null)
        .OrderBy(statement => statement.Written.At).ThenBy(statement => statement.Id, StringComparer.Ordinal)
        .Select(statement => new Item(statement.Id, $"- {statement.Id} since {Clock.Minute(statement.Written.At)}\n  {Tools.OneLine(store, statement.Text)}"))
        .ToList();

    /// <summary>The sources that wait for an interpretation, the one read longest ago first.</summary>
    static List<Item> Uninterpreted(Store store) => store.Sources.Values
        .Where(source => source.WaitsForInterpretation && !store.IsHidden(source.Id))
        .OrderBy(source => source.Read.At).ThenBy(source => source.Id, StringComparer.Ordinal)
        .Select(source => new Item(source.Id, $"- {source.Id} {source.Title} since {Clock.Minute(source.Read.At)}: "
            + (source.Interpretation is { } interpretation ? $"version {source.Read.Version} read, version {interpretation.Version} interpreted" : "never interpreted")))
        .ToList();

    /// <summary>The statements the address shows, so that no hidden one stands on a list of work.</summary>
    static IEnumerable<Statement> Shown(Store store) => store.Statements.Values.Where(statement => !store.IsHidden(statement.Id));

    /// <summary>
    /// The entries with a kind of protection that is open for them, each with the open kinds and
    /// their former answers: the statements most read first, since hiding them costs most, then the
    /// sources by title, the tasks by number, the attachments and the areas.
    /// </summary>
    static List<Item> Unclassified(Store store)
    {
        if (store.KindsInUse.Count == 0)
            return [];
        string Open(IReadOnlyList<ProtectionAnswer> answers)
        {
            var open = store.OpenKinds(answers);
            var former = answers.Where(answer => answer.Applies && open.Contains(answer.Kind) && store.Tags.ContainsKey(answer.Kind)).Select(answer => store.Tags[answer.Kind].Name).ToList();
            return $"open for {Tools.Listed(Tools.OpenNames(store, answers))}" + (former.Count > 0 ? $"; {Tools.Listed(former)} applied before" : "");
        }
        var statements = Shown(store)
            .Where(statement => store.OpenKinds(statement.Protection).Count > 0)
            .OrderByDescending(statement => store.ReadsOf(statement.Id)).ThenBy(statement => statement.Id, StringComparer.Ordinal)
            .Select(statement => new Item(statement.Id, $"- {statement.Id} {Open(statement.Protection)}\n  {Tools.OneLine(store, statement.Text)}"));
        var sources = store.Sources.Values
            .Where(source => !store.IsHidden(source.Id) && store.OpenKinds(source.Protection).Count > 0)
            .OrderBy(source => source.Title, StringComparer.OrdinalIgnoreCase).ThenBy(source => source.Id, StringComparer.Ordinal)
            .Select(source => new Item(source.Id, $"- {source.Id} {source.Title}, {(source.IsCopy ? "a copy" : "a reference")}, {Open(source.Protection)}"
                + (source.Description.Length > 0 ? $"\n  {Tools.Short(store, source.Description)}" : "")));
        IEnumerable<Item> Others(IEnumerable<object> entries) => entries
            .Where(entry => !store.IsHidden(Store.IdOf(entry)) && store.OpenKinds(Store.ProtectionOf(entry)).Count > 0)
            .Select(entry => new Item(Store.IdOf(entry), $"- {Store.IdOf(entry)} {entry switch { UserTask task => $"{task.Number} {task.Title}, a task", Attachment attachment => $"{attachment.Name}, an attachment of {TaskText.Named(store, attachment.Of)}", var area => $"{((Area)area).Name}, an area" }}, {Open(Store.ProtectionOf(entry))}"));
        return [.. statements, .. sources, .. Others(store.Tasks.Values.OrderBy(task => task.Number)), .. Others(store.Attachments.Values.OrderBy(attachment => attachment.Id, StringComparer.Ordinal)),
            .. Others(store.Areas.Values.OrderBy(area => area.Name, StringComparer.OrdinalIgnoreCase))];
    }

    /// <summary>
    /// The origins whose record crosses a threshold of the settings against their rating by a
    /// change made after their rating was last judged, so that a rating given again clears an
    /// origin until such a change; the one whose change lies furthest back first.
    /// </summary>
    static List<Item> OriginRecords(Store store) => store.Origins.Values
        .Select(origin => (Origin: origin, Record: Marks.RecordOf(store, origin.Id)))
        .Select(pair => (pair.Origin, pair.Record, Since: CrossedBy(store.Settings, pair.Origin.Rating, pair.Record)))
        .Where(item => item.Since > item.Origin.RatingJudged.At)
        .OrderBy(item => item.Since).ThenBy(item => item.Origin.Id, StringComparer.Ordinal)
        .Select(item => new Item(item.Origin.Id, $"- {item.Origin.Id} {item.Origin.Title} since {Clock.Minute(item.Since!.Value)}: rated {item.Origin.Rating}; of {Tools.Count(item.Record.Statements, "statement")} its sources state or contradict, sources of other origins confirm {item.Record.Confirmations:N0} and contradict {item.Record.Contradictions:N0}"))
        .ToList();

    /// <summary>
    /// The topic pages and statements read at least as often since their last check as their
    /// threshold in the settings: the pages first, since checking a page gives its statements'
    /// assessments again, and each the most read first.
    /// </summary>
    static List<Item> ReadOften(Store store)
    {
        var pages = store.Pages.Values
            .Select(page => (Page: page, Reads: store.ReadsOf(page.Id)))
            .Where(pair => pair.Reads > 0 && pair.Reads >= store.Settings.ReadsPages)
            .OrderByDescending(pair => pair.Reads).ThenBy(pair => pair.Page.Id, StringComparer.Ordinal)
            .Select(pair => new Item(pair.Page.Id, $"- {pair.Page.Id} {pair.Page.Title}: read {Times(pair.Reads)}"
                + (pair.Page.Check is { } check ? $" since its check at {Clock.Minute(check.Judged.At)}" : ", never checked")));
        var statements = Shown(store)
            .Select(statement => (Statement: statement, Reads: store.ReadsOf(statement.Id)))
            .Where(pair => pair.Reads > 0 && pair.Reads >= store.Settings.ReadsStatements)
            .OrderByDescending(pair => pair.Reads).ThenBy(pair => pair.Statement.Id, StringComparer.Ordinal)
            .Select(pair => new Item(pair.Statement.Id, $"- {pair.Statement.Id}: read {Times(pair.Reads)}"
                + (pair.Statement.Trust is { } trust ? $" since its assessment at {Clock.Minute(trust.Judged.At)}" : ", never assessed")
                + $"\n  {Tools.OneLine(store, pair.Statement.Text)}"));
        return [.. pages, .. statements];
    }

    static string Times(int reads) => reads == 1 ? "once" : $"{reads:N0} times";

    /// <summary>
    /// The topic pages and statements whose check is due because more days have passed since their
    /// last check than the settings give their pace: the pages first, since checking a page gives
    /// its statements' assessments again, and each the one due longest first.
    /// </summary>
    static List<Item> Due(Store store)
    {
        var now = Clock.Now();
        var pages = store.Pages.Values
            .Select(page => (Page: page, Since: store.DueSince(page, now)))
            .Where(pair => pair.Since is not null)
            .OrderBy(pair => pair.Since).ThenBy(pair => pair.Page.Id, StringComparer.Ordinal)
            .Select(pair => new Item(pair.Page.Id, $"- {pair.Page.Id} {pair.Page.Title}: ages {pair.Page.Check!.Ages}, last checked on {Clock.Day(pair.Page.Check.Judged.At)}"));
        var statements = Shown(store)
            .Select(statement => (Statement: statement, Since: store.DueSince(statement, now)))
            .Where(pair => pair.Since is not null)
            .OrderBy(pair => pair.Since).ThenBy(pair => pair.Statement.Id, StringComparer.Ordinal)
            .Select(pair => new Item(pair.Statement.Id, $"- {pair.Statement.Id}: ages {pair.Statement.Trust!.Ages}, last checked on {Clock.Day(pair.Statement.Trust.Judged.At)}"
                + $"\n  {Tools.OneLine(store, pair.Statement.Text)}"));
        return [.. pages, .. statements];
    }

    // The order of the reading texts' work, by pages, whose texts last the longer the longer their statements have stood.
    const string QuietestFirst = "page by page, the pages whose statements have been unchanged the longest first";

    /// <summary>
    /// The sections and pages that wait for their reading text, as <see cref="ByPage"/> orders
    /// them: those whose text is stale or not checked yet, and those with statements and no text.
    /// </summary>
    static List<Item> Texts(Store store) => ByPage(store, (subject, statements) =>
    {
        if (!store.TextOf.TryGetValue(subject, out var id))
        {
            // A text that restates protected statements is there, though this application does not see it.
            return store.Real.TextOf.ContainsKey(subject) || statements == 0 ? null
                : "no reading text" + (Ids.KindOf(subject) == Kind.Page ? ", the page's overview" : $", {Tools.Count(statements, "statement")}");
        }
        var reading = store.Texts[id];
        var stale = store.Staleness(reading);
        return stale.Count > 0 ? $"{id} stale, since {string.Join("; ", stale)}"
            : reading.Check is null ? $"{id} not checked yet, written {Clock.Minute(reading.Written.At)}"
            : null;
    });

    /// <summary>
    /// The pages whose title, and the sections whose heading and text under it, have no version in
    /// the settings' reading language, and those whose reading text shows without one, as
    /// <see cref="ByPage"/> orders them, and then the terms whose name and explanation have
    /// none and the tasks that have not ended and whose title or summary has none; nothing where that
    /// language is English.
    /// </summary>
    static List<Item> Translations(Store store) => [.. ByPage(store, (subject, _) =>
    {
        string? text = store.TextOf.TryGetValue(subject, out var id) && store.WaitsForTranslation(store.Texts[id])
            ? $"{id}{(store.HasDiagram(id) ? " with its diagram" : "")}"
            : null;
        string lacking = string.Join(" and ", new[] { store.HeadingWaits(subject), text }.OfType<string>());
        return lacking.Length == 0 ? null : $"no {store.Settings.ReadingLanguage.Name} version of {lacking}";
    }), .. SearchTool.Listed(store, Kind.Term)
        .Select(id => (Term: store.Terms[id], Waits: store.HeadingWaits(id)))
        .Where(pair => pair.Waits is not null)
        .Select(pair => new Item(pair.Term.Id, $"- {pair.Term.Id} {pair.Term.Name}: no {store.Settings.ReadingLanguage.Name} version of {pair.Waits}")),
        .. store.Tasks.Values.Where(task => task.Ended is null && !store.IsHidden(task.Id)).OrderBy(task => task.Number)
        .Select(task => (Task: task, Lacks: task.Lacks(store.Settings.ReadingLanguage)))
        .Where(pair => pair.Lacks is not null)
        .Select(pair => new Item(pair.Task.Id, $"- {pair.Task.Id} {pair.Task.Number} {pair.Task.Title}: no {store.Settings.ReadingLanguage.Name} version of {pair.Lacks}"))];

    /// <summary>
    /// What waits on each page's overview and on its sections, whose number of statements goes in
    /// with them, the page's own for the overview. The page whose newest statement is the oldest
    /// comes first, since a changed statement makes a text stale and quiet pages keep theirs, and
    /// a page's overview before its sections, so that a run that stops at a limit leaves whole pages.
    /// </summary>
    static List<Item> ByPage(Store store, Func<string, int, string?> waits) => store.Pages.Values
        .Select(page => (Page: page, Statements: page.Sections.SelectMany(section => section.Statements).Distinct(StringComparer.Ordinal).ToList()))
        .OrderBy(pair => pair.Statements.Select(id => store.Statements.GetValueOrDefault(id)?.Written.At ?? DateTime.MinValue).DefaultIfEmpty(DateTime.MinValue).Max())
        .ThenBy(pair => pair.Page.Id, StringComparer.Ordinal)
        .SelectMany(pair => pair.Page.Sections.Select(section => (Subject: section.Id, section.Statements.Count)).Prepend((Subject: pair.Page.Id, pair.Statements.Count)))
        .Select(pair => (pair.Subject, Waits: waits(pair.Subject, pair.Count)))
        .Where(pair => pair.Waits is not null)
        .Select(pair => new Item(pair.Subject, $"- {pair.Subject} {WriteTextTool.Subject(store, pair.Subject)}: {pair.Waits}"))
        .ToList();

    /// <summary>
    /// When what puts the record across a threshold of the settings against the rating last
    /// changed, null where it crosses none. Past the contradictions only a contradicted statement
    /// counts, since a change of any other says nothing against the rating, and an origin with
    /// thousands of statements would wait again right after each rating.
    /// </summary>
    static DateTime? CrossedBy(Settings settings, string rating, Record record) =>
        record.Contradictions == 0
            ? rating != "reliable" && record.Confirmations >= settings.RecordConfirmations ? record.Changed : null
            : rating != "not-reliable" && record.Contradictions >= settings.RecordContradictions ? record.ContradictedChanged : null;

    /// <summary>
    /// What the server reports by itself, in the order it arose, a faulty entry's file or
    /// settings.yaml with its content. A file found changed outside appears without it, since the
    /// change wrote over the content found, which the journal keeps.
    /// </summary>
    static List<Item> Reports(Store store) => store.Reports.Select(report => new Item(report.Subject, ReportText(store, report))).ToList();

    static string ReportText(Store store, Report report)
    {
        string item = $"- {report.Subject}: {report.Text}";
        string path = Path.Combine(store.Folder, report.Subject);
        bool entryFile = report.Subject.EndsWith(".md", StringComparison.Ordinal)
            && Ids.KindsWithFiles.Any(kind => report.Subject.StartsWith(Ids.Folder(kind) + "/", StringComparison.Ordinal));
        if (report.Change is not null || !(entryFile || report.Subject == Settings.FileName) || !File.Exists(path))
            return item;
        string content;
        try
        {
            content = File.ReadAllText(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"{item}\n  It cannot be read: {e.Message}";
        }
        // NUL characters, which a fault of the disk can leave by the thousand, say nothing and break some
        // clients. In a text in UTF-16, one stands beside each letter, and without them it can be read.
        content = Regex.Replace(content, "\0+", run => run.Length < 4 ? "" : $"[{run.Length:N0} NUL characters]");
        if (content.Length > ContentInReport)
            content = content[..ContentInReport] + "\n…";
        string fence = new('`', Math.Max(3, content.Split('\n').Select(line => line.TakeWhile(character => character == '`').Count()).DefaultIfEmpty(0).Max() + 1));
        return $"{item}\n{fence}\n{content.TrimEnd('\n')}\n{fence}";
    }
}
