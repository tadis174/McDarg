using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>The part of the reader that reads the files of tasks, their histories, attachments and areas.</summary>
internal static partial class EntryReader
{
    static readonly string[] Priorities = ["high", "low"];
    static readonly string[] Endings = ["done", "discarded"];
    static readonly string[] Settlements = ["done", "left-out"];

    /// <summary>The kinds of entry a task can refer to.</summary>
    public static readonly Kind[] ReferredKinds = [Kind.Origin, Kind.Source, Kind.Statement, Kind.Page, Kind.Tag, Kind.Term, Kind.Task];

    /// <summary>What an entry of a history names as changed: a change of the state, for three of them followed by a period, or a merge, followed by the number merged.</summary>
    [GeneratedRegex(@"^(proposed|decided|begun|not begun|rests|up|done|discarded|rhythm|due|area|(done|left-out|period) [0-9QW-]+|merged [0-9]+)\z")]
    private static partial Regex HistoryChange();

    /// <summary>A line that opens an entry of a history: its time and its record.</summary>
    [GeneratedRegex(@"^## (?<at>\d{4}-\d{2}-\d{2}T[0-9:.]+Z) (?<record>\{.*\})[ \t]*\r?$", RegexOptions.Multiline)]
    internal static partial Regex HistoryHeading();

    /// <summary>A line that a reader could take for the opening of an entry of a history, which no text may hold.</summary>
    [GeneratedRegex(@"^## \d{4}-\d{2}-\d{2}T", RegexOptions.Multiline)]
    internal static partial Regex LikeHistoryHeading();

    /// <summary>A task from its file, and its history from the file beside it, where it has one.</summary>
    public static UserTask Task(string id, string text, string? history = null)
    {
        var (fields, body, _) = Split(text);
        int number = fields.Version("number", required: true)!.Value;
        var names = fields.TextList("names");
        string title = fields.Text("title", required: true)!;
        var written = fields.Stamp("written", required: true)!;
        var decided = fields.Stamp("decided");
        string? area = fields.Id("area", [Kind.Area]);
        var tagFields = fields.Map("tags");
        var tags = tagFields?.IdList("ids", [Kind.Tag]) ?? [];
        var tagsJudged = tagFields?.Stamp("judged", required: true);
        tagFields?.Done();
        var protection = Protection(fields);
        string? priority = fields.OneOf("priority", Priorities);
        var begun = fields.Stamp("begun");
        string? zone = fields.Text("zone");
        var due = fields.Time("due");
        var restFields = fields.Map("rests");
        var rests = restFields is null
            ? null
            : new Rest(restFields.Text("for"), restFields.Time("until"), restFields.OptionalIdList("tasks", [Kind.Task]), restFields.Stamp("judged", required: true)!);
        restFields?.Done();
        var upSince = fields.Time("up-since");
        var rhythm = fields.Map("rhythm") is { } rhythmFields ? RhythmOf(rhythmFields) : null;
        var endedFields = fields.Map("ended");
        var ended = endedFields is null ? null : new Ending(endedFields.OneOf("as", Endings, required: true)!, endedFields.Stamp("judged", required: true)!);
        endedFields?.Done();
        var refersTo = fields.OptionalIdList("refers-to", ReferredKinds);
        var translationFields = fields.Map("translation");
        string? language = translationFields?.OneOf("language", Languages.Translated, required: true);
        string? translatedTitle = translationFields?.Text("title");
        var translatedAt = translationFields?.Stamp("written", required: true);
        translationFields?.Done();
        fields.Done();

        if (rests is { For: null, Until: null, Tasks.Count: 0 })
            throw new FaultException("rests names nothing the task waits for; it holds for, until or tasks.");
        if (zone is null && (due is not null || rhythm is not null || rests?.Until is not null))
            throw new FaultException("zone is missing, which a task that names a day or has a rhythm needs.");
        if (zone is not null && Days.Zone(zone) is null)
            throw new FaultException($"zone is {zone}, which is no time zone's name in the IANA database, such as Europe/Berlin.");
        if (due is not null && rhythm is not null)
            throw new FaultException("due and rhythm stand together, where a calendar rhythm gives each period its deadline and a distance has none.");

        string[] parts = TranslationHeading().Split(body, 2);
        string? translatedSummary = parts.Length > 1 ? parts[1].Trim() : null;
        if (language is null && translatedSummary is not null)
            throw new FaultException($"The body holds {TranslationLine}, but the front matter names no translation.");
        if (language is not null && translatedTitle is null && string.IsNullOrEmpty(translatedSummary))
            throw new FaultException("The front matter names a translation, but neither the title nor the summary has one.");
        return new UserTask(id, number, title, written, decided, parts[0].Trim())
        {
            Names = names,
            AreaId = area,
            Tags = tags,
            TagsJudged = tagsJudged,
            Protection = protection,
            Priority = priority,
            Begun = begun,
            Zone = zone,
            Due = due,
            Rests = rests,
            UpSince = upSince,
            Rhythm = rhythm,
            Ended = ended,
            RefersTo = refersTo,
            Translated = language is null ? null : new TaskTranslation(language, translatedAt!, translatedTitle, string.IsNullOrEmpty(translatedSummary) ? null : translatedSummary),
            History = history is null ? [] : History(id, history),
        };
    }

    static Rhythm RhythmOf(Fields fields)
    {
        string? after = fields.Text("after"), every = fields.Text("every");
        if ((after is null) == (every is null))
            throw new FaultException("rhythm holds either after, a distance from the last time, or every, a calendar rhythm.");
        var units = after is null ? Rhythm.CalendarUnits : Rhythm.DistanceUnits;
        var rhythm = LengthOf((after ?? every)!, units)
            ?? throw new FaultException($"rhythm.{(after is null ? "every" : "after")} is {after ?? every}, where a whole number of {string.Join(", ", units.Select(unit => unit + "s"))} belongs, such as 3 months.");
        if (after is not null)
            rhythm = rhythm with { Last = fields.Time("last") };
        else
        {
            var first = fields.Map("first", required: true)!;
            var period = new Period(first.Text("period", required: true)!, first.Time("from", required: true)!.Value, first.Time("due"));
            first.Done();
            if (Periods.PlaceOf(period.Name, rhythm.Unit) is null)
                throw new FaultException($"rhythm.first.period is {period.Name}, which names no {rhythm.Unit}.");
            rhythm = rhythm with { First = period };
            var notes = fields.Maps("periods").Select(entry =>
            {
                var note = new PeriodNote(entry.Text("period", required: true)!, entry.Time("from"), entry.Time("due"), entry.OneOf("settled", Settlements));
                entry.Done();
                if (TaskStates.IndexOf(rhythm, note.Name) is null)
                    throw new FaultException($"rhythm.periods names {note.Name}, which is no period of this rhythm.");
                return note;
            }).ToList();
            if (notes.GroupBy(note => note.Name, StringComparer.Ordinal).FirstOrDefault(group => group.Count() > 1) is { } twice)
                throw new FaultException($"rhythm.periods names {twice.Key} twice.");
            rhythm = rhythm with { Periods = notes };
        }
        fields.Done();
        return rhythm;
    }

    /// <summary>A length such as 3 months or 1 year as a rhythm of that length, or null for a text that is none of these units.</summary>
    public static Rhythm? LengthOf(string text, string[] units)
    {
        string[] words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length != 2 || !int.TryParse(words[0], NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count is < 1 or > 999)
            return null;
        string unit = words[1].EndsWith('s') ? words[1][..^1] : words[1];
        return units.Contains(unit) ? new Rhythm(count, unit) : null;
    }

    /// <summary>The entries of a history's file, the oldest first.</summary>
    internal static List<HistoryEntry> History(string id, string text)
    {
        var (fields, body, bodyLine) = Split(text);
        string of = fields.Id("of", [Kind.Task], required: true)!;
        fields.Done();
        if (of != id)
            throw new FaultException($"The history beside {id} names {of} as its task.");
        var headings = HistoryHeading().Matches(body);
        if ((headings.Count > 0 ? body[..headings[0].Index] : body).Trim().Length > 0)
            throw new FaultException("The history holds a text above its first entry, where each entry opens with a line of its time and its record.");
        var entries = new List<HistoryEntry>(headings.Count);
        for (int index = 0; index < headings.Count; index++)
        {
            var heading = headings[index];
            int start = heading.Index + heading.Length, end = index + 1 < headings.Count ? headings[index + 1].Index : body.Length;
            try
            {
                entries.Add(Entry(heading.Groups["at"].Value, heading.Groups["record"].Value, body[start..end].Trim()));
            }
            catch (FaultException e)
            {
                throw new FaultException($"The history's line {bodyLine + body.AsSpan(0, heading.Index).Count('\n')}: {e.Message}");
            }
        }
        return entries;
    }

    static HistoryEntry Entry(string time, string record, string text)
    {
        if (!DateTime.TryParseExact(time, "yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at))
            throw new FaultException($"{time} is no time in UTC to the millisecond, such as 2026-11-27T20:08:03.123Z.");
        if (YamlText.Read(record, "entry's record") is not [{ RootNode: YamlMappingNode map }])
            throw new FaultException("the entry's record holds no fields.");
        var fields = new Fields(map, null);
        string by = fields.Text("by", required: true)!;
        string? model = fields.Text("model");
        var changes = fields.TextList("change");
        fields.Done();
        if (model is null && by != Stamp.WebView)
            throw new FaultException("the entry's record names no model.");
        if (changes.FirstOrDefault(change => !HistoryChange().IsMatch(change)) is { } unknown)
            throw new FaultException($"the entry's record names {unknown} as changed, which is no change of a task's state.");
        if (changes.Count == 0 && text.Length == 0)
            throw new FaultException("the entry says neither what it changed nor what happened.");
        return new HistoryEntry(new Stamp(by, model, at), changes, text);
    }

    public static Attachment Attachment(string id, string text)
    {
        var (fields, body, _) = Split(text);
        string of = fields.Id("of", [Kind.Task], required: true)!;
        string name = fields.Text("name", required: true)!;
        string mediaType = fields.Text("media-type", required: true)!;
        string fingerprint = fields.Fingerprint("fingerprint") ?? throw new FaultException("fingerprint is missing.");
        var added = fields.Stamp("added", required: true)!;
        var protection = Protection(fields);
        fields.Done();
        string description = body.Trim();
        if (description.Length == 0)
            throw new FaultException("The attachment has no description below its front matter.");
        return new Attachment(id, of, name, mediaType, fingerprint, added, description) { Protection = protection };
    }

    public static Area Area(string id, string text)
    {
        var (fields, body, _) = Split(text);
        string name = fields.Text("name", required: true)!;
        var described = fields.Stamp("described", required: true)!;
        var protection = Protection(fields);
        fields.Done();
        if (name.Equals(McDarg.Area.None, StringComparison.OrdinalIgnoreCase))
            throw new FaultException($"{name} is no name for an area, since it stands for the general tasks.");
        string description = body.Trim();
        if (description.Length == 0)
            throw new FaultException("The area has no description below its front matter.");
        return new Area(id, name, described, description) { Protection = protection };
    }
}

/// <summary>The part of the writer that writes the files of tasks, their histories, attachments and areas.</summary>
internal static partial class EntryWriter
{
    static string Task(UserTask task)
    {
        var front = new StringBuilder("---\n");
        front.Append("number: ").Append(task.Number).Append('\n');
        if (task.Names.Count > 0)
            front.Append("names: [").AppendJoin(", ", task.Names.Select(name => Scalar(name, flow: true))).Append("]\n");
        Field(front, "title", task.Title);
        front.Append("written: ").Append(Stamp(task.Written)).Append('\n');
        if (task.Decided is { } decided)
            front.Append("decided: ").Append(Stamp(decided)).Append('\n');
        if (task.AreaId is not null)
            front.Append("area: ").Append(task.AreaId).Append('\n');
        if (task.Tags.Count > 0)
        {
            front.Append("tags:\n")
                .Append("  ids: [").AppendJoin(", ", task.Tags).Append("]\n")
                .Append("  judged: ").Append(Stamp(task.TagsJudged!)).Append('\n');
        }
        Protection(front, task.Protection);
        if (task.Priority is not null)
            front.Append("priority: ").Append(task.Priority).Append('\n');
        if (task.Begun is { } begun)
            front.Append("begun: ").Append(Stamp(begun)).Append('\n');
        Field(front, "zone", task.Zone);
        if (task.Due is { } due)
            front.Append("due: ").Append(Clock.Exact(due)).Append('\n');
        if (task.Rests is { } rest)
        {
            front.Append("rests:\n");
            if (rest.For is not null)
                front.Append("  for: ").Append(Scalar(rest.For, flow: false)).Append('\n');
            if (rest.Until is { } until)
                front.Append("  until: ").Append(Clock.Exact(until)).Append('\n');
            if (rest.Tasks.Count > 0)
                front.Append("  tasks: [").AppendJoin(", ", rest.Tasks).Append("]\n");
            front.Append("  judged: ").Append(Stamp(rest.Judged)).Append('\n');
        }
        if (task.UpSince is { } since)
            front.Append("up-since: ").Append(Clock.Exact(since)).Append('\n');
        if (task.Rhythm is { } rhythm)
        {
            front.Append("rhythm:\n").Append(rhythm.First is null ? "  after: " : "  every: ").Append(rhythm.Length).Append('\n');
            if (rhythm.Last is { } last)
                front.Append("  last: ").Append(Clock.Exact(last)).Append('\n');
            if (rhythm.First is { } first)
                front.Append("  first: ").Append(PeriodFields(first.Name, first.From, first.Due, null)).Append('\n');
            if (rhythm.Periods.Count > 0)
            {
                front.Append("  periods:\n");
                foreach (var note in rhythm.Periods)
                    front.Append("    - ").Append(PeriodFields(note.Name, note.From, note.Due, note.Settled)).Append('\n');
            }
        }
        if (task.Ended is { } ended)
            front.Append("ended:\n").Append("  as: ").Append(ended.As).Append('\n').Append("  judged: ").Append(Stamp(ended.Judged)).Append('\n');
        if (task.RefersTo.Count > 0)
            front.Append("refers-to: [").AppendJoin(", ", task.RefersTo).Append("]\n");
        if (task.Translated is not { } translated)
            return Close(front, task.Summary);
        front.Append("translation:\n").Append("  language: ").Append(translated.Language).Append('\n');
        if (translated.Title is not null)
            front.Append("  title: ").Append(Scalar(translated.Title, flow: false)).Append('\n');
        front.Append("  written: ").Append(Stamp(translated.Written)).Append('\n');
        return Close(front, translated.Summary is null ? task.Summary : $"{task.Summary}\n\n{EntryReader.TranslationLine}\n\n{translated.Summary}".TrimStart('\n'));
    }

    static string PeriodFields(string name, DateTime? from, DateTime? due, string? settled) =>
        $"{{period: {Scalar(name, flow: true)}{(from is { } begins ? $", from: {Clock.Exact(begins)}" : "")}{(due is { } ends ? $", due: {Clock.Exact(ends)}" : "")}{(settled is null ? "" : $", settled: {settled}")}}}";

    /// <summary>The text of the file that holds a task's history, read back once as <see cref="Text(object)"/> does; empty where the task has none.</summary>
    public static string HistoryText(UserTask task)
    {
        if (task.History.Count == 0)
            return "";
        string text = ComposeHistory(task);
        if (ComposeHistory(EntryReader.Task(task.Id, Task(task), text)) != text)
            throw new InvalidOperationException($"The history of {task.Id} would not read back as written.");
        return text;
    }

    static string ComposeHistory(UserTask task)
    {
        var text = new StringBuilder("---\nof: ").Append(task.Id).Append("\n---\n");
        // The entries of a long history name the same few programs, models and changes.
        var scalars = new Dictionary<string, string>(StringComparer.Ordinal);
        string Written(string value) => scalars.TryGetValue(value, out string? written) ? written : scalars[value] = Scalar(value, flow: true);
        foreach (var entry in task.History)
        {
            text.Append("\n## ").Append(Clock.Exact(entry.Changed.At)).Append(" {by: ").Append(Written(entry.Changed.By));
            if (entry.Changed.Model is not null)
                text.Append(", model: ").Append(Written(entry.Changed.Model));
            if (entry.Changes.Count > 0)
                text.Append(", change: [").AppendJoin(", ", entry.Changes.Select(Written)).Append(']');
            text.Append("}\n");
            if (entry.Text.Length > 0)
                text.Append('\n').Append(entry.Text).Append('\n');
        }
        return text.ToString();
    }

    static string Attachment(Attachment attachment)
    {
        var front = new StringBuilder("---\n");
        front.Append("of: ").Append(attachment.Of).Append('\n');
        Field(front, "name", attachment.Name);
        Field(front, "media-type", attachment.MediaType);
        front.Append("fingerprint: ").Append(attachment.Fingerprint).Append('\n')
            .Append("added: ").Append(Stamp(attachment.Added)).Append('\n');
        Protection(front, attachment.Protection);
        return Close(front, attachment.Description);
    }

    static string Area(Area area)
    {
        var front = new StringBuilder("---\n");
        Field(front, "name", area.Name);
        front.Append("described: ").Append(Stamp(area.Described)).Append('\n');
        Protection(front, area.Protection);
        return Close(front, area.Description);
    }
}
