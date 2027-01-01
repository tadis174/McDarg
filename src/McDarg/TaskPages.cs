using System.Globalization;

namespace McDarg;

/// <summary>
/// The web view's pages on tasks: the overview of all areas, in the order the tool tasks gives
/// and with the resting tasks below it, the page of an area and that of a task. They show tasks
/// and change none. They stand in the reading language, while the history, the descriptions of
/// areas and attachments and the event a task waits for stand in English, as they are written. A
/// day shows as the one meant in the task's own time zone.
/// </summary>
internal static partial class WebPages
{
    // A list shows this many tasks before it folds the rest.
    const int TasksShown = 20;

    // An area's page shows this many of its ended tasks, the latest; the search reaches the others.
    const int EndedShown = 20;

    // A task's page shows this many entries of its history, the newest, before it folds the rest.
    const int EntriesShown = 20;

    // The search page shows this many tasks, the best.
    const int TaskHitsShown = 10;

    /// <summary>The address of the overview, and of the page with the tasks without an area.</summary>
    public const string TasksPath = "/tasks";

    public const string GeneralPath = "/tasks/general";

    static List<(UserTask Task, TaskStanding Standing)> Standings(Store store)
    {
        var now = Clock.Now();
        return store.Tasks.Values.Select(task => (task, store.StandingOf(task, now))).ToList();
    }

    /// <summary>The resting tasks by the time at which they are up again, those that wait for something without a day last.</summary>
    static IEnumerable<(UserTask Task, TaskStanding Standing)> ByReturn(IEnumerable<(UserTask Task, TaskStanding Standing)> tasks) => tasks
        .Where(pair => pair.Standing.State == TaskState.Resting)
        .OrderBy(pair => pair.Standing.UpAt ?? DateTime.MaxValue).ThenBy(pair => pair.Task.Number);

    /// <summary>
    /// The overview of all areas: what is up with a deadline, what is up again on its day or by its
    /// rhythm, each area with its next task, and what rests, the next to come up first.
    /// </summary>
    public static Markup TasksPage(Store store, Language language)
    {
        var words = language.Tasks;
        var all = Standings(store);
        if (all.Count == 0 && store.Areas.Count == 0)
            return Html.Of($"""<h1>{In(language, words.Title)}</h1><p class="muted">{In(language, words.NoTask)}</p>""");
        var up = TaskText.InOrderOfChoice(all.Where(pair => pair.Standing.State == TaskState.Up)).ToList();
        var resting = ByReturn(all).ToList();
        int proposals = all.Count(pair => pair.Standing.State == TaskState.Proposal);
        var byArea = all.ToLookup(pair => pair.Task.AreaId ?? "", StringComparer.Ordinal);
        var areas = TaskText.AreasByLastWork(store, all).Select(area =>
        {
            var ups = up.Where(pair => pair.Task.AreaId == area).ToList();
            int rest = resting.Count(pair => pair.Task.AreaId == area), waiting = byArea[area ?? ""].Count(pair => pair.Standing.State == TaskState.Proposal);
            var others = new List<string>();
            if (ups.Count > 1)
                others.Add(words.MoreUp(ups.Count - 1));
            if (rest > 0)
                others.Add(words.SomeResting(rest));
            if (waiting > 0)
                others.Add(words.SomeProposals(waiting));
            Markup next = ups.Count > 0 ? TaskLink(ups[0].Task, language) : Html.Of($"""<span class="muted">{In(language, words.NothingUp)}</span>""");
            return Html.Of($"""<li><strong>{AreaLink(store, area, language)}</strong>: {next}<div class="muted">{In(language, string.Join(", ", others))}</div></li>""");
        }).ToList();
        return Html.Of($"""
            <h1>{In(language, words.Title)}</h1>
            <p class="subtitle">{In(language, words.Counts(up.Count, resting.Count, proposals))} <a href="/status#tasks">{In(language, words.Moved)}</a></p>
            {TaskList(store, words.WithDeadline, up.Where(pair => pair.Standing.Due is not null), language, area: true)}
            {TaskList(store, words.Again, up.Where(pair => pair.Standing.Due is null && TaskText.HasDay(pair.Task)), language, area: true)}
            <h2>{In(language, words.Areas)}</h2>
            <p class="muted">{In(language, words.AreasAbout)}</p>
            <ul class="tasks">{areas}</ul>
            {TaskList(store, words.Resting, resting, language, area: true)}
            """);
    }

    /// <summary>An area's page, or that of the general tasks for null: what is up in the order of the choice, the proposals, what rests and the tasks that ended last.</summary>
    public static Markup AreaPage(Store store, string? areaId, Language language)
    {
        var words = language.Tasks;
        var own = Standings(store).Where(pair => pair.Task.AreaId == areaId).ToList();
        List<(UserTask Task, TaskStanding Standing)> Those(TaskState state) => own.Where(pair => pair.Standing.State == state).ToList();
        var up = TaskText.InOrderOfChoice(Those(TaskState.Up)).ToList();
        var resting = ByReturn(own).ToList();
        var proposals = Those(TaskState.Proposal).OrderBy(pair => pair.Task.Number).ToList();
        var ended = Those(TaskState.Ended).OrderByDescending(pair => pair.Standing.Since).ThenBy(pair => pair.Task.Number).ToList();
        // The tasks of an area stay reachable while its file is faulty, below the reason.
        Markup about = areaId is null ? Markup.Empty
            : store.Areas.TryGetValue(areaId, out var area) ? InEnglish(language, Paragraphs(store, area.Description))
            : InEnglish(language, Html.Of($"""<p class="problem">The area's file failed its check, so the store does not use it: {store.Faulty.GetValueOrDefault(areaId)}</p>"""));
        Markup nothing = up.Count == 0 ? Html.Of($"""<h2>{In(language, words.Up)}</h2><p class="muted">{In(language, words.NothingUp)}.</p>""") : Markup.Empty;
        Markup endedList = ended.Count == 0
            ? Markup.Empty
            : Html.Of($"""<details class="more"><summary>{In(language, words.EndedLast(Math.Min(ended.Count, EndedShown), ended.Count))}</summary><ul class="tasks">{ended.Take(EndedShown).Select(pair => TaskItem(store, pair.Task, pair.Standing, language, area: false))}</ul></details>""");
        return Html.Of($"""
            <h1>{AreaName(store, areaId, language)}</h1>
            <p class="subtitle">{In(language, words.Counts(up.Count, resting.Count, proposals.Count))} <a href="{TasksPath}">{In(language, words.Title)}</a></p>
            {about}
            {nothing}
            {TaskList(store, words.Up, up, language, area: false)}
            {TaskList(store, words.Proposals, proposals, language, area: false, words.ProposalsAbout)}
            {TaskList(store, words.Resting, resting, language, area: false)}
            {endedList}
            """);
    }

    /// <summary>The tasks under a heading, the first <see cref="TasksShown"/> of them and the others folded, or nothing where there are none.</summary>
    static Markup TaskList(Store store, string heading, IEnumerable<(UserTask Task, TaskStanding Standing)> tasks, Language language, bool area, string about = "")
    {
        var items = tasks.Select(pair => TaskItem(store, pair.Task, pair.Standing, language, area)).ToList();
        if (items.Count == 0)
            return Markup.Empty;
        Markup note = about.Length == 0 ? Markup.Empty : Html.Of($"""<p class="muted">{In(language, about)}</p>""");
        Markup more = items.Count <= TasksShown
            ? Markup.Empty
            : Html.Of($"""<details class="more"><summary>{In(language, language.Tasks.More(items.Count - TasksShown))}</summary><ul class="tasks">{items.Skip(TasksShown)}</ul></details>""");
        return Html.Of($"""<h2>{In(language, heading)}</h2>{note}<ul class="tasks">{items.Take(TasksShown)}</ul>{more}""");
    }

    /// <summary>A task in a list: its number, its title, which leads to its page, and below them its area, where the list holds several, and its state.</summary>
    static Markup TaskItem(Store store, UserTask task, TaskStanding standing, Language language, bool area)
    {
        var parts = new List<Markup>();
        if (area)
            parts.Add(AreaLink(store, task.AreaId, language));
        var state = InList(store, task, standing, language);
        if (state.Count > 0)
            parts.Add(Separated(state, ", "));
        return Html.Of($"""<li>{TaskLink(task, language)}<div class="muted">{Separated(parts, " · ")}</div></li>""");
    }

    /// <summary>What a list says of a task: until when or for what it rests, its deadline, its open periods, since when a task with a day is up, its rhythm, whether work has begun, and its priority; of an ended one when and how it ended.</summary>
    static List<Markup> InList(Store store, UserTask task, TaskStanding standing, Language language)
    {
        var words = language.Tasks;
        if (standing.State == TaskState.Ended)
            return [EndedLine(task, language)];
        var parts = new List<Markup>();
        if (standing.State == TaskState.Resting)
            parts.Add(WaitsFor(store, task, standing, language, full: false));
        if (standing.Due is { } due && TaskStates.ZoneOf(task) is { } zone)
            parts.Add(In(language, DueBy(due, zone, words)));
        else if (standing.State == TaskState.Up && TaskText.HasDay(task))
            parts.Add(Html.Of($"{In(language, words.UpSince)} {Moment(task, standing.Since, language)}"));
        if (standing.Open.Count > 0)
            parts.Add(In(language, words.Open(TaskText.Names(standing.Open, words.And, words.More))));
        if (task.Rhythm is { } rhythm)
            parts.Add(In(language, RhythmOf(rhythm, words)));
        if (task.Begun is not null)
            parts.Add(In(language, words.Begun));
        if (task.Priority is { } priority)
            parts.Add(In(language, priority == "high" ? words.High : words.Low));
        return parts;
    }

    /// <summary>A deadline by its day, which ends at the time; one that has passed says so.</summary>
    static string DueBy(DateTime due, TimeZoneInfo zone, TaskWords words)
    {
        string day = words.Day(Days.EndingAt(due, zone));
        return due <= Clock.Now() ? words.WasDueBy(day) : words.DueBy(day);
    }

    static string RhythmOf(Rhythm rhythm, TaskWords words) => rhythm.First is null ? words.After(rhythm.Count, rhythm.Unit) : words.Every(rhythm.Count, rhythm.Unit);

    static Markup EndedLine(UserTask task, Language language) =>
        Html.Of($"{In(language, language.Tasks.EndedAt)} {Time(task.Ended!.Judged.At)}, {In(language, task.Ended.As == "done" ? language.Tasks.Done : language.Tasks.Discarded)}");

    /// <summary>A time of a task: the day, where a day of the task's zone begins at it, and else the time of the page.</summary>
    static Markup Moment(UserTask task, DateTime at, Language language) =>
        TaskStates.ZoneOf(task) is { } zone && Days.Begin(Days.Of(at, zone), zone) == at
            ? In(language, language.Tasks.Day(Days.Of(at, zone)))
            : Time(at);

    /// <summary>What a resting task waits for, its day, an event and other tasks, of which the first to occur ends the rest; a long event whole only where <paramref name="full"/>.</summary>
    static Markup WaitsFor(Store store, UserTask task, TaskStanding standing, Language language, bool full)
    {
        var words = language.Tasks;
        var zone = TaskStates.ZoneOf(task);
        string Day(DateTime at) => words.Until(words.Day(Days.Of(at, zone!)));
        if (task.Rests is not { } rest || standing.RestOver)
            return In(language, standing.UpAt is { } again && zone is not null ? Day(again) : words.Rests);
        var parts = new List<Markup>();
        if (rest.Until is { } until && zone is not null)
            parts.Add(In(language, Day(until)));
        if (rest.For is { } happens)
            parts.Add(Html.Of($"{In(language, $"{words.Happens} {words.Quotes.Open}")}{InEnglish(language, Html.Of($"{(full ? Tools.OneLine(store, happens) : Tools.Short(store, happens))}"), "span")}{In(language, words.Quotes.Close)}"));
        if (rest.Tasks.Count > 0)
        {
            var (before, after) = words.TasksEnd(rest.Tasks.Count);
            var numbers = rest.Tasks.Select(id => Html.Of($"""<a href="/{id}">{(store.Tasks.TryGetValue(id, out var other) ? $"{other.Number}" : id)}</a>"""));
            parts.Add(Html.Of($"{In(language, before)} {Separated(numbers, $" {words.And} ")} {In(language, after)}"));
        }
        // A day of a task whose zone is faulty cannot be named.
        return parts.Count == 0 ? In(language, words.Rests) : Separated(parts, words.Or);
    }

    /// <summary>A task's number and its title, which leads to its page, in the language or in English where it has no version in it.</summary>
    static Markup TaskLink(UserTask task, Language language) => Html.Of($"""<span class="number">{task.Number}</span> <a href="/{task.Id}">{TaskTitle(task, language)}</a>""");

    static Markup TaskTitle(UserTask task, Language language) => task.TitleIn(language) is { } title ? In(language, title) : Html.Of($"{task.Title}");

    /// <summary>An area's name, or what stands for the general tasks; a faulty one's identifier.</summary>
    static Markup AreaName(Store store, string? id, Language language) => id is null ? In(language, language.Tasks.General) : Html.Of($"{(store.Areas.TryGetValue(id, out var area) ? area.Name : id)}");

    static Markup AreaLink(Store store, string? id, Language language) => Html.Of($"""<a href="{(id is null ? GeneralPath : $"/{id}")}">{AreaName(store, id, language)}</a>""");

    /// <summary>A piece that stands in English on a page in the language, marked where that is another one.</summary>
    static Markup InEnglish(Language language, Markup piece, string element = "div") => language == Languages.English
        ? piece
        : new Markup($"<{element} lang=\"{Languages.English.Code}\">{piece}</{element}>");

    /// <summary>
    /// A task's page: its state with its days and rhythm, its area, tags and references, its
    /// summary, its attachments with their content where the browser can show it, and its history,
    /// the newest entry first.
    /// </summary>
    public static Markup TaskPage(Store store, UserTask task, Language language)
    {
        var words = language.Tasks;
        var now = Clock.Now();
        var standing = store.StandingOf(task, now);
        Markup Fact(string name, Markup value) => Html.Of($"<dt>{In(language, name)}</dt><dd>{value}</dd>");
        var facts = new List<Markup> { Fact(words.State, StateOf(store, task, standing, language, full: true)) };
        if (task.Ended is null && TaskStates.ZoneOf(task) is { } zone)
        {
            string Named(Period period, bool from) => string.Join(", ", new[] { period.Name, from ? words.From(words.Day(Days.Of(period.From, zone))) : null, period.Due is { } due ? DueBy(due, zone, words) : null }.OfType<string>());
            if (task.Due is { } end)
                facts.Add(Fact(words.Deadline, In(language, DueBy(end, zone, words))));
            if (task.Rhythm is { } rhythm)
                facts.Add(Fact(words.Rhythm, In(language, RhythmOf(rhythm, words))));
            if (standing.Open.Count > 0)
            {
                var open = standing.Open.Take(TaskText.PeriodsNamed).Select(period => In(language, Named(period, from: false)));
                int rest = standing.Open.Count - TaskText.PeriodsNamed;
                facts.Add(Fact(words.OpenPeriods, Separated(rest > 0 ? open.Append(In(language, words.More(rest))) : open, "; ")));
            }
            if (standing.Next is { } next)
                facts.Add(Fact(words.NextPeriod, In(language, Named(next, from: true))));
            if (task.Rhythm?.Last is { } last)
                facts.Add(Fact(words.LastTime, Moment(task, last, language)));
        }
        facts.Add(Fact(words.Area, AreaLink(store, task.AreaId, language)));
        if (task.Tags.Count > 0)
            facts.Add(Fact(words.Tags, InEnglish(language, Html.Of($"{string.Join(", ", task.Tags.Select(tag => store.Tags.TryGetValue(tag, out var named) ? named.Name : $"{tag}, which is faulty"))}"), "span")));
        if (task.Names.Count > 0)
            facts.Add(Fact(words.Formerly, Html.Of($"{string.Join(", ", task.Names)}")));
        if (task.RefersTo.Count > 0)
            facts.Add(Fact(words.RefersTo, Separated(task.RefersTo.Select(id => Referred(store, id, language)), "; ")));
        var waiting = TaskText.WaitingFor(store, task.Id, now);
        if (waiting.Count > 0)
            facts.Add(Fact(words.WaitingForIt, Separated(waiting.Select(other => TaskLink(other, language)), "; ")));
        if (KindsOf(store, task.Protection, language) is { Value.Length: > 0 } kinds)
            facts.Add(Fact(words.Protection, kinds));

        Markup summary = task.Summary.Length == 0
            ? Html.Of($"""<p class="muted">{In(language, words.NoSummary)}</p>""")
            : task.SummaryIn(language) is { } own ? Html.Of($"<div{LanguageOf(language)}>{Paragraphs(store, own, language)}</div>") : Paragraphs(store, task.Summary, language);
        Markup stale = task.HistoryIsNewer && task.Ended is null ? Html.Of($"""<p class="notice">{In(language, words.Stale)}</p>""") : Markup.Empty;
        var attachments = store.AttachmentsOf(task.Id);
        Markup files = attachments.Count == 0
            ? Markup.Empty
            : Html.Of($"<h2>{In(language, words.Attachments)}</h2>{attachments.Select(attachment => AttachmentOn(store, attachment, language))}");
        return Html.Of($"""
            <h1>{TaskTitle(task, language)} <span class="number">{task.Number}</span></h1>
            <dl class="facts">{facts}</dl>
            {summary}
            {stale}
            {files}
            {HistoryOf(store, task, language)}
            """);
    }

    /// <summary>
    /// A task's state in words: up and since when, until when or for what it rests, when and how it
    /// ended, or a proposal; whether work has begun, and its priority. In a search, where no facts
    /// stand beside it and <paramref name="full"/> is false, also its open periods and its deadline.
    /// </summary>
    static Markup StateOf(Store store, UserTask task, TaskStanding standing, Language language, bool full)
    {
        var words = language.Tasks;
        if (standing.State == TaskState.Ended)
            return EndedLine(task, language);
        var parts = new List<Markup>
        {
            standing.State switch
            {
                TaskState.Proposal => In(language, words.IsProposal),
                TaskState.Up => Html.Of($"{In(language, words.UpSince)} {Moment(task, standing.Since, language)}"),
                // A rest that can name nothing says only that it rests.
                _ => WaitsFor(store, task, standing, language, full) is var waits && waits == In(language, words.Rests) ? waits : Html.Of($"{In(language, words.Rests)} {waits}"),
            },
        };
        if (!full && standing.Open.Count > 0)
            parts.Add(In(language, words.Open(TaskText.Names(standing.Open, words.And, words.More))));
        if (!full && standing.Due is { } due && TaskStates.ZoneOf(task) is { } zone)
            parts.Add(In(language, DueBy(due, zone, words)));
        if (task.Begun is not null)
            parts.Add(In(language, words.Begun));
        if (task.Priority is { } priority)
            parts.Add(In(language, priority == "high" ? words.High : words.Low));
        return Separated(parts, ", ");
    }

    /// <summary>An entry a task refers to, as a link to where it shows.</summary>
    static Markup Referred(Store store, string id, Language language) => store.Entry(id) switch
    {
        UserTask task => TaskLink(task, language),
        Page page => Html.Of($"""<a href="/{id}">{Title(page, language)}</a>"""),
        Term term => Html.Of($"""<a href="/{id}">{In(term.IsIn(language) ? language : Languages.English, term.In(language).Name)}</a>"""),
        Tag tag => InEnglish(language, Html.Of($"{tag.Name}"), "span"),
        Statement or Source => InEnglish(language, Reference(store, id), "span"),
        Origin origin => InEnglish(language, Html.Of($"""<a href="/{id}">{origin.Title}</a>"""), "span"),
        _ => Html.Of($"""<a href="/{id}">{id}</a>"""),
    };

    /// <summary>The kinds of protection with whether each applies, or nothing in a store without kinds.</summary>
    static Markup KindsOf(Store store, IReadOnlyList<ProtectionAnswer> answers, Language language)
    {
        var words = language.Tasks;
        var open = store.OpenKinds(answers);
        return Separated(store.KindsInUse.Select(kind => Html.Of($"{kind.Name}: {In(language, open.Contains(kind.Id) ? words.NotJudged : answers.First(answer => answer.Kind == kind.Id).Applies ? words.Applies : words.AppliesNot)}")), "; ");
    }

    /// <summary>
    /// An attachment on its task's page: its name, its description, and its content, an image as it
    /// is, and a PDF, a web page or a text in a frame; any other file is offered as a download.
    /// </summary>
    static Markup AttachmentOn(Store store, Attachment attachment, Language language)
    {
        var words = language.Tasks;
        Markup content;
        if (attachment.ContentFile is { } file && new FileInfo(Path.Combine(store.Folder, Ids.Folder(Kind.Attachment), file)) is { Exists: true, Length: var length })
        {
            string address = $"/{attachment.Id}/copy";
            Markup shown = WebView.IsImage(attachment.MediaType)
                ? Html.Of($"""<a href="{address}" target="_blank" rel="noopener"><img class="attachment" src="{address}" alt="{Tools.OneLine(store, attachment.Description)}"></a>""")
                : Frame(attachment.Id, attachment.MediaType, attachment.Name);
            content = Html.Of($"""{shown}<p><a href="{address}" target="_blank" rel="noopener">{In(language, words.OpenFile)}</a> · <a href="{address}?download">{In(language, words.Download)}</a> <span class="muted">{length:N0} bytes, {attachment.MediaType}</span></p>""");
        }
        else
            content = Html.Of($"""<p class="problem">{In(language, words.MissingFile)}</p>""");
        Markup kinds = KindsOf(store, attachment.Protection, language);
        Markup protection = kinds.Value.Length == 0 ? Markup.Empty : Html.Of($"""<p class="muted">{In(language, words.Protection)}: {kinds}</p>""");
        return Html.Of($"""<h3 id="{attachment.Id}">{attachment.Name}</h3>{InEnglish(language, Paragraphs(store, attachment.Description))}{content}{protection}""");
    }

    /// <summary>A task's history, the newest entry first, each with its time, who made the call and what it changed; or nothing where it has none.</summary>
    static Markup HistoryOf(Store store, UserTask task, Language language)
    {
        var words = language.Tasks;
        if (task.History.Count == 0)
            return Markup.Empty;
        var entries = task.History.Reverse().Select(entry =>
        {
            string changes = entry.Changes.Count == 0 ? "" : $" · {string.Join(", ", entry.Changes)}";
            return Html.Of($"""<li><div class="muted">{Time(entry.Changed.At)} · {entry.Changed.Model ?? entry.Changed.By}{changes}</div>{Paragraphs(store, entry.Text)}</li>""");
        }).ToList();
        Markup earlier = entries.Count <= EntriesShown
            ? Markup.Empty
            : Html.Of($"""<details class="more"><summary>{In(language, words.Earlier(entries.Count - EntriesShown))}</summary>{InEnglish(language, Html.Of($"""<ul class="history">{entries.Skip(EntriesShown)}</ul>"""))}</details>""");
        return Html.Of($"""<h2>{In(language, words.History)}</h2>{InEnglish(language, Html.Of($"""<ul class="history">{entries.Take(EntriesShown)}</ul>"""))}{earlier}""");
    }

    /// <summary>
    /// The tasks a search found, in a group of their own: the one whose number is all that was
    /// typed, and then the best, ended ones and proposals included, each with its area and its
    /// state; or nothing; and in <paramref name="count"/> how many they are. The search page stands in English.
    /// </summary>
    static Markup TasksFound(Store store, string query, OrderedDictionary<string, string?> found, out int count)
    {
        var tasks = found.Keys.Select(id => store.Tasks[id]).ToList();
        if (TaskNumbers.Number(query.Trim()) is { } number && store.Tasks.Values.FirstOrDefault(task => task.Number == number) is { } named)
        {
            tasks.Remove(named);
            tasks.Insert(0, named);
        }
        count = tasks.Count;
        if (count == 0)
            return Markup.Empty;
        var now = Clock.Now();
        var items = tasks.Take(TaskHitsShown).Select(task =>
        {
            var standing = store.StandingOf(task, now);
            Markup attachment = found.GetValueOrDefault(task.Id) is { } id && store.Attachments.TryGetValue(id, out var holds)
                ? Html.Of($""", in its attachment <a href="/{id}">{holds.Name}</a>""")
                : Markup.Empty;
            return Html.Of($"""<li>{TaskLink(task, Languages.English)}<br><span class="muted">{AreaLink(store, task.AreaId, Languages.English)} · {StateOf(store, task, standing, Languages.English, full: false)}{attachment}</span></li>""");
        });
        Markup more = tasks.Count > TaskHitsShown
            ? Html.Of($"""<p class="muted">{(tasks.Count - TaskHitsShown).ToString("N0", CultureInfo.InvariantCulture)} more tasks; search with more words to narrow them.</p>""")
            : Markup.Empty;
        return Html.Of($"""<h2>Tasks</h2><ol class="hits">{items}</ol>{more}""");
    }
}
