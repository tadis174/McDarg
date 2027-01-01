using System.ComponentModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>The tool journal. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class JournalTool
{
    // A change of many entries, such as a merge, names this many in its line of the list, and the rest as a count.
    const int EntriesInLine = 10;

    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public const string Description = """
        Lists the changes the server keeps, the newest first: each with its name, which is its time, the program and model that made it, or web-view for a change of the settings that the user made in the web view, and the entries it touched with identifier and title, noting where the change found an entry's file changed, deleted or created outside the server. Narrow the list to one entry or to one model.

        With change set, the journal shows one change field by field, such as version 1 → 2 with the old and the new text. An entry the change created or deleted appears whole. Where the change found a file changed outside the server, it went on from the server's own state, and the journal shows the content found against that state: it never counted, and take_back does not bring it back.

        The journal keeps as much history as fits below the store's limit on space, so its oldest changes go first. A change older than that can no longer be shown or taken back. take_back takes a change by the name this tool shows.
        """;

    [McpServerTool(Name = "journal", ReadOnly = true, OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult List(
        DataFolder data,
        Viewer viewer,
        [Description("Only changes that touched this entry.")] string? entry = null,
        [Description("Only changes this model made.")] string? by_model = null,
        [Description("Show this change field by field.")] string? change = null,
        [Description("Default 20.")] int limit = 20) =>
        Tools.Reading(data, viewer, store =>
        {
            if (limit < 1)
                return Tools.Refuse($"limit is {limit}, where a whole number from 1 on belongs.");
            if (change is not null)
            {
                if (entry is not null || by_model is not null)
                    return Tools.Refuse("change shows one change whole; leave out entry and by_model, which narrow the list.");
                return Show(store, change);
            }
            if (entry is not null)
            {
                if (Ids.KindOf(entry) is not { } kind)
                    return Tools.Refuse($"entry is {entry}, where an entry's identifier belongs, such as stm-3fq8wz2k.");
                if (kind == Kind.Section)
                    return Tools.Refuse(store.Sections.TryGetValue(entry, out var place)
                        ? $"{entry} is a section, which lies in the file of its page {place.Page.Id}; list the changes of the page."
                        : $"{entry} is a section, which lies in the file of its page; list the changes of the page.");
            }
            return Tools.Answer(Tools.Fitted(Listing(store, entry, by_model, limit), "lower limit or narrow the list"));
        });

    /// <summary>The changes, the newest first, each with what it did to each entry it touched.</summary>
    static string Listing(Store store, string? entry, string? byModel, int limit)
    {
        var unreadable = new List<string>();
        // Whether each file existed after the change being read: the next change of the file found it so, or else the file stands so now.
        var existsAfter = new Dictionary<string, bool>(StringComparer.Ordinal);
        var shown = new List<string>();
        int total = 0;
        foreach (var change in Journal.Changes(store.Folder, store.JournalCache, unreadable))
        {
            bool listed = (entry is null || change.Entries.Contains(entry)) && (byModel is null || change.Changed.Model == byModel);
            // Only a change shown asks for its files as they stand now: asking the file system for every file of a journal of 20,000 changes took most of a list's time.
            if (listed && shown.Count < limit)
            {
                var after = change.Files.ToDictionary(file => file.Path, file => existsAfter.TryGetValue(file.Path, out bool exists) ? exists : File.Exists(Path.Combine(store.Folder, file.Path)), StringComparer.Ordinal);
                shown.Add($"{Heading(change)}: {Touched(store, change, after)}");
            }
            foreach (var file in change.Files)
                existsAfter[file.Path] = file.Existed;
            if (listed)
                total++;
        }
        foreach (string line in unreadable)
            store.Log?.Write($"A journal entry could not be read and is left out of the journal's list: {line}");

        string narrowed = (entry is null ? "" : $" to {entry}") + (byModel is null ? "" : $" by {byModel}");
        var answer = new StringBuilder($"{Tools.Count(total, "change")}{narrowed}");
        foreach (string line in shown)
            answer.Append('\n').Append(line);
        if (total > shown.Count)
            answer.Append($"\n{total - shown.Count:N0} more; raise limit to see them");
        if (unreadable.Count == 1)
            answer.Append("\n1 journal entry could not be read and is left out; McDarg's log names it.");
        else if (unreadable.Count > 1)
            answer.Append($"\n{unreadable.Count:N0} journal entries could not be read and are left out; McDarg's log names them.");
        return answer.ToString();
    }

    /// <summary>A change's name with the program and model that made it, or web-view.</summary>
    static string Heading(JournalChange change) =>
        change.Changed.Model is null ? $"{change.Name} {change.Changed.By}" : $"{change.Name} {change.Changed.By} {change.Changed.Model}";

    /// <summary>The entries a change touched, each with its title where it has one and whether the change created, changed or deleted it.</summary>
    static string Touched(Store store, JournalChange change, Dictionary<string, bool> after)
    {
        var parts = new List<string>();
        Dictionary<string, byte[]>? previous = null;
        HashSet<string>? hidden = null;
        foreach (var group in change.Files.GroupBy(file => Journal.EntryOf(file.Path), StringComparer.Ordinal))
        {
            bool before = group.Any(file => file.Existed);
            bool now = group.Any(file => after[file.Path]);
            string verb = (before, now) switch { (false, true) => "created", (true, false) => "deleted", _ => "changed" };
            string? title = TitleNow(store, group.Key);
            if (title is null && before && Ids.KindOf(group.Key) is { } kind and not Kind.Statement)
            {
                try
                {
                    previous ??= Journal.PreviousContents(change);
                    // The title of an entry deleted since shows only where the change itself would show the entry.
                    hidden ??= store.Restricted ? HiddenIn(store, change, previous, Journal.FoundContents(change)) : [];
                    title = hidden.Contains(group.Key) ? null : TitleIn(kind, group.Key, previous.GetValueOrDefault(Ids.FileOf(group.Key)));
                }
                catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
                {
                    // The title stays out; the identifier names the entry.
                }
            }
            string outside = string.Concat(group.Where(file => file.Outside is not null).Select(file => $" (its {FileOrHistory(file.Path)} found {file.Outside} outside)"));
            parts.Add((title is null ? $"{group.Key} {verb}" : $"{group.Key} {title} {verb}") + outside);
        }
        string more = parts.Count > EntriesInLine ? $"; and {parts.Count - EntriesInLine:N0} more" : "";
        return string.Join("; ", parts.Take(EntriesInLine)) + more;
    }

    /// <summary>What a file is to its entry, of which a task has two: its own and its history.</summary>
    static string FileOrHistory(string path) => path.EndsWith(Ids.HistorySuffix, StringComparison.Ordinal) ? "history" : "file";

    /// <summary>The title of an entry in use, or its name for a tag or a term; null for a statement, which the list names by identifier alone.</summary>
    static string? TitleNow(Store store, string id) => store.Entry(id) switch
    {
        Source source => source.Title,
        Origin origin => origin.Title,
        Tag tag => tag.Name,
        Term term => term.Name,
        Page page => page.Title,
        ReadingText reading => $"text of {reading.Of}",
        UserTask task => $"{task.Number} {task.Title}",
        Attachment attachment => attachment.Name,
        Area area => area.Name,
        _ => null,
    };

    /// <summary>The title an entry's file gives, or null where it gives none that can be read.</summary>
    static string? TitleIn(Kind kind, string id, byte[]? content)
    {
        if (content is null)
            return null;
        try
        {
            string text = StrictUtf8.GetString(content);
            return kind switch
            {
                Kind.Source => EntryReader.Source(id, text).Title,
                Kind.Origin => EntryReader.Origin(id, text).Title,
                Kind.Tag => EntryReader.Tag(id, text).Name,
                Kind.Term => EntryReader.Term(id, text).Name,
                Kind.Page => EntryReader.Page(id, text).Title,
                Kind.Text => $"text of {EntryReader.Text(id, text).Of}",
                Kind.Task => EntryReader.Task(id, text) is var task ? $"{task.Number} {task.Title}" : null,
                Kind.Attachment => EntryReader.Attachment(id, text).Name,
                Kind.Area => EntryReader.Area(id, text).Name,
                _ => null,
            };
        }
        catch (Exception e) when (e is FaultException or DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// One change field by field: for each entry it touched, what each field held before and after
    /// it, and for a file it found changed outside the server, the content found against the
    /// server's own state, from which the change went on.
    /// </summary>
    static CallToolResult Show(Store store, string name)
    {
        if (!Journal.IsChangeName(name))
            return Tools.Refuse($"change is {name}, where a change's name belongs, such as 2026-11-28T14:52:07.310Z, as journal lists it.");
        if (Journal.Find(store.Folder, name) is not { } change)
            return Tools.Refuse($"The journal keeps no change named {name}; it may lie beyond the journal's reach. List the changes with journal.");

        Dictionary<string, byte[]> before, found;
        Dictionary<string, byte[]?> after;
        try
        {
            before = Journal.PreviousContents(change);
            found = Journal.FoundContents(change);
            after = ContentsAfter(store, change);
        }
        catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            return Tools.Refuse($"The journal entry of {name} cannot be read: {e.Message}");
        }

        var hidden = store.Restricted ? HiddenIn(store, change, before, found) : [];
        var answer = new StringBuilder(Heading(change));
        foreach (var group in change.Files.GroupBy(file => Journal.EntryOf(file.Path), StringComparer.Ordinal))
        {
            string id = group.Key;
            if (hidden.Contains(id))
            {
                answer.Append($"\n{id}: what it held then or later is protected and not shown to this application");
                continue;
            }
            var old = new List<(string Label, Value Value)>();
            var now = new List<(string Label, Value Value)>();
            foreach (var file in group)
            {
                old.AddRange(FieldsOf(file.Path, before.GetValueOrDefault(file.Path)));
                now.AddRange(FieldsOf(file.Path, after[file.Path]));
            }
            bool existed = group.Any(file => before.ContainsKey(file.Path));
            bool exists = group.Any(file => after[file.Path] is not null);
            string? title = TitleNow(store, id) ?? (Ids.KindOf(id) is { } kind
                ? TitleIn(kind, id, exists ? after.GetValueOrDefault(Ids.FileOf(id)) : before.GetValueOrDefault(Ids.FileOf(id)))
                : null);
            string named = title is null ? id : $"{id} {title}";

            if (!existed || !exists)
            {
                answer.Append('\n').Append(named).Append(existed ? " deleted" : " created");
                foreach (var (label, value) in existed ? old : now)
                    answer.Append($"\n  {label}: {value.Short}");
            }
            else
            {
                answer.Append('\n').Append(named);
                var differences = Differences(old, now);
                foreach (string line in differences)
                    answer.Append("\n  ").Append(line);
                if (differences.Count == 0)
                    answer.Append("\n  no field changed");
            }

            // A task has two files that can be found changed, its own and its history.
            foreach (var outside in group.Where(file => file.Outside is not null))
            {
                answer.Append($"\n  its {FileOrHistory(outside.Path)} was found {outside.Outside} outside McDarg, and the change went on from McDarg's own state");
                if (!found.TryGetValue(outside.Path, out byte[]? content))
                {
                    answer.Append('.');
                    continue;
                }
                answer.Append("; the content found, against that state:");
                var differing = Differences(FieldsOf(outside.Path, before.GetValueOrDefault(outside.Path)), FieldsOf(outside.Path, content));
                foreach (string line in differing)
                    answer.Append("\n    ").Append(line);
                if (differing.Count == 0)
                    answer.Append("\n    no field differs");
            }
        }
        return Tools.Answer(Tools.Fitted(answer.ToString()));
    }

    /// <summary>
    /// The entries of a change that a restricted address does not show: those hidden now, and those
    /// of which it hides the version before the change, the content found outside, or any version
    /// since. An entry classified anew without a change of its text held the same text before, so a
    /// later version that is hidden hides the earlier ones as well, and so does a later journal
    /// entry that cannot be read, since it may hold such a version.
    /// </summary>
    internal static HashSet<string> HiddenIn(Store store, JournalChange change, Dictionary<string, byte[]> before, Dictionary<string, byte[]> found)
    {
        var hidden = change.Entries.Where(store.IsHidden).ToHashSet(StringComparer.Ordinal);
        // A task's history shows by the answers in the task's own file, which every change of it holds as well.
        void Weigh(IEnumerable<KeyValuePair<string, byte[]>> contents)
        {
            foreach (var (path, content) in contents.Where(file => file.Key.EndsWith(".md", StringComparison.Ordinal) && !file.Key.EndsWith(Ids.HistorySuffix, StringComparison.Ordinal)))
            {
                string id = Journal.EntryOf(path);
                if (change.Entries.Contains(id) && !hidden.Contains(id) && !store.ShowsFile(id, content))
                    hidden.Add(id);
            }
        }
        Weigh(before);
        Weigh(found);
        var unreadable = new List<string>();
        foreach (var later in Journal.Changes(store.Folder, store.JournalCache, unreadable))
        {
            if (later.EntryPath == change.EntryPath)
                break;
            if (!later.Entries.Any(change.Entries.Contains))
                continue;
            try
            {
                Weigh(Journal.PreviousContents(later));
                Weigh(Journal.FoundContents(later));
            }
            catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                unreadable.Add(later.Name);
            }
        }
        return unreadable.Count == 0 ? hidden : [.. change.Entries];
    }

    /// <summary>Each field whose value differs between two versions of a file, as label: old → new.</summary>
    static List<string> Differences(List<(string Label, Value Value)> old, List<(string Label, Value Value)> now)
    {
        var oldValues = old.GroupBy(field => field.Label, StringComparer.Ordinal).ToDictionary(field => field.Key, field => field.Last().Value, StringComparer.Ordinal);
        var newValues = now.GroupBy(field => field.Label, StringComparer.Ordinal).ToDictionary(field => field.Key, field => field.Last().Value, StringComparer.Ordinal);
        var lines = new List<string>();
        foreach (string label in now.Select(field => field.Label).Concat(old.Select(field => field.Label)).Distinct(StringComparer.Ordinal))
        {
            Value? was = oldValues.TryGetValue(label, out var first) ? first : null, becomes = newValues.TryGetValue(label, out var second) ? second : null;
            if (was?.Exact == becomes?.Exact)
                continue;
            var (shownWas, shownBecomes) = (was?.Short ?? "(none)", becomes?.Short ?? "(none)");
            // Two times within one minute look alike when cut to the minute, so they stand exact.
            if (shownWas == shownBecomes)
                (shownWas, shownBecomes) = (was?.Exact ?? "(none)", becomes?.Exact ?? "(none)");
            lines.Add($"{label}: {shownWas} → {shownBecomes}");
        }
        return lines;
    }

    /// <summary>
    /// The content of each file the change touched as it stood right after the change: the
    /// previous content the next change of the file kept, or the file as it stands now where no
    /// later change touched it. Null where the file did not exist.
    /// </summary>
    static Dictionary<string, byte[]?> ContentsAfter(Store store, JournalChange change)
    {
        var after = new Dictionary<string, byte[]?>(StringComparer.Ordinal);
        var next = new Dictionary<string, JournalChange>(StringComparer.Ordinal);
        foreach (var later in Journal.Changes(store.Folder, store.JournalCache))
        {
            if (later.EntryPath == change.EntryPath)
                break;
            foreach (var file in later.Files.Where(file => change.Files.Any(touched => touched.Path == file.Path)))
                next[file.Path] = later;
        }
        var kept = new Dictionary<JournalChange, Dictionary<string, byte[]>>();
        foreach (var file in change.Files)
        {
            if (next.TryGetValue(file.Path, out var later))
            {
                bool existed = later.Files.First(other => other.Path == file.Path).Existed;
                if (!kept.TryGetValue(later, out var contents))
                    kept[later] = contents = Journal.PreviousContents(later);
                after[file.Path] = existed ? contents[file.Path] : null;
            }
            else
            {
                string full = Path.Combine(store.Folder, file.Path);
                after[file.Path] = File.Exists(full) ? File.ReadAllBytes(full) : null;
            }
        }
        return after;
    }

    /// <summary>
    /// A field's value: exact, which decides whether it changed, and short, as the answer shows
    /// it, with times to the minute and a record as its model and time.
    /// </summary>
    readonly record struct Value(string Exact, string Short)
    {
        public static Value Same(string text) => new(text, text);
    }

    /// <summary>
    /// The fields of a file as labels and values: an entry's fields of its front matter, a group's
    /// fields under the group's name, each item of a list of groups under its identifier, and its
    /// body by what it holds for its kind; the settings each by its name, such as
    /// observation.entries, so that the values a change replaced can be entered again; a copy's
    /// content and a diagram as its size and fingerprint; and a file that cannot be read so, such
    /// as a faulty one, whole.
    /// </summary>
    static List<(string Label, Value Value)> FieldsOf(string path, byte[]? content)
    {
        var fields = new List<(string, Value)>();
        if (content is null)
            return fields;
        if (Journal.IsSettings(path))
            return SettingsFields(content);
        if (!path.EndsWith(".md", StringComparison.Ordinal) || Ids.KindOf(Journal.EntryOf(path)) is not { } kind)
        {
            fields.Add((ContentLabel(path), Value.Same($"{content.Length:N0} bytes, sha256:{Convert.ToHexStringLower(SHA256.HashData(content))}")));
            return fields;
        }
        try
        {
            string text = StrictUtf8.GetString(content);
            if (path.EndsWith(Ids.HistorySuffix, StringComparison.Ordinal))
            {
                // Each entry by its time, with its place where several fell into one millisecond, so that a change shows those it added.
                foreach (var (entry, index) in EntryReader.History(Journal.EntryOf(path), text).GroupBy(entry => entry.Changed.At).SelectMany(group => group.Select((entry, index) => (entry, index))))
                    fields.Add(($"history {Clock.Exact(entry.Changed.At)}{(index > 0 ? $" {index + 1}" : "")}", Value.Same(Quoted(string.Join(": ", new[] { string.Join(", ", entry.Changes), entry.Text }.Where(part => part.Length > 0))))));
                return fields;
            }
            var (root, body) = FrontMatter(text);
            foreach (var (key, value) in root.Children)
                Flatten(fields, ((YamlScalarNode)key).Value!, value);
            if (kind == Kind.Page)
                PageFields(fields, path, text, body);
            else if (kind == Kind.Text)
                TextFields(fields, path, text);
            else if (kind == Kind.Term)
                TermFields(fields, path, text);
            else if (kind == Kind.Task)
            {
                var task = EntryReader.Task(Journal.EntryOf(path), text);
                if (task.Summary.Length > 0)
                    fields.Add(("summary", Value.Same(Quoted(task.Summary))));
                if (task.Translated is { Summary: { } translated } version)
                    fields.Add(($"summary in {Languages.Of(version.Language)!.Name}", Value.Same(Quoted(translated))));
            }
            else if (body.Trim().Length > 0)
                fields.Add((kind == Kind.Statement ? "text" : "description", Value.Same(Quoted(body.Trim()))));
            return fields;
        }
        catch (Exception e) when (e is FaultException or DecoderFallbackException or InvalidCastException)
        {
            // A faulty file appears whole, as it stood.
            return [("file", Value.Same(Quoted(Encoding.UTF8.GetString(content))))];
        }
    }

    /// <summary>
    /// The label of a file beside an entry's own: a copy's content, or a reading text's diagram,
    /// which names its language where its labels are translated, since a change can touch both.
    /// </summary>
    static string ContentLabel(string path)
    {
        string id = Journal.EntryOf(path);
        if (Ids.KindOf(id) != Kind.Text)
            return "content";
        return Languages.All.FirstOrDefault(language => language != Languages.English && Store.DiagramOf(id, language) == path) is { } translated
            ? $"diagram in {translated.Name}"
            : "diagram";
    }

    /// <summary>A reading text's body: the text and, apart from it, its translation.</summary>
    static void TextFields(List<(string, Value)> fields, string path, string text)
    {
        var reading = EntryReader.Text(Journal.EntryOf(path), text);
        fields.Add(("text", Value.Same(Quoted(reading.Body))));
        if (reading.Translation is { } translation)
            fields.Add(($"text in {Languages.Of(translation.Language)!.Name}", Value.Same(Quoted(translation.Body))));
    }

    /// <summary>A term's body: its explanation and, apart from it, the translated one.</summary>
    static void TermFields(List<(string, Value)> fields, string path, string text)
    {
        var term = EntryReader.Term(Journal.EntryOf(path), text);
        fields.Add(("explanation", Value.Same(Quoted(term.Explanation))));
        if (term.Translated is { } translated)
            fields.Add(($"explanation in {Languages.Of(translated.Language)!.Name}", Value.Same(Quoted(translated.Explanation))));
    }

    /// <summary>The settings each by its name, or the file whole where it holds no mapping of settings.</summary>
    static List<(string Label, Value Value)> SettingsFields(byte[] content)
    {
        try
        {
            var documents = YamlText.Read(StrictUtf8.GetString(content));
            if (documents.Count > 0 && documents[0].RootNode is YamlMappingNode root)
            {
                var fields = new List<(string, Value)>();
                foreach (var (key, value) in root.Children)
                    Flatten(fields, ((YamlScalarNode)key).Value!, value);
                return fields;
            }
        }
        catch (Exception e) when (e is FaultException or DecoderFallbackException or InvalidCastException)
        {
            // A faulty file appears whole, as it stood.
        }
        return [("file", Value.Same(Quoted(Encoding.UTF8.GetString(content))))];
    }

    /// <summary>A page's body: its introduction, the order of its sections, and each section's heading, text and statements.</summary>
    static void PageFields(List<(string, Value)> fields, string path, string text, string body)
    {
        try
        {
            var page = EntryReader.Page(Journal.EntryOf(path), text);
            if (page.Introduction.Length > 0)
                fields.Add(("introduction", Value.Same(Quoted(page.Introduction))));
            // An empty list stays out, so that the field shows as (none) on that side.
            if (page.Sections.Count > 0)
                fields.Add(("sections", Value.Same(string.Join(", ", page.Sections.Select(section => section.Id)))));
            foreach (var section in page.Sections)
            {
                fields.Add(($"{section.Id} heading", Value.Same(Quoted(section.Heading))));
                if (section.Text.Length > 0)
                    fields.Add(($"{section.Id} text", Value.Same(Quoted(section.Text))));
                if (section.Statements.Count > 0)
                    fields.Add(($"{section.Id} statements", Value.Same(string.Join(", ", section.Statements))));
                if (section.Translated is not { } translated)
                    continue;
                string language = Languages.Of(translated.Language)!.Name;
                fields.Add(($"{section.Id} heading in {language}", Value.Same(Quoted(translated.Heading))));
                if (translated.Text.Length > 0)
                    fields.Add(($"{section.Id} text in {language}", Value.Same(Quoted(translated.Text))));
            }
        }
        catch (FaultException)
        {
            fields.Add(("body", Value.Same(Quoted(body.Trim()))));
        }
    }

    /// <summary>The front matter of an entry's file as YAML, and its body, as the entry's reader splits them.</summary>
    static (YamlMappingNode Root, string Body) FrontMatter(string text)
    {
        var (_, body, _) = EntryReader.Split(text);
        string[] lines = text.Split('\n');
        int closing = Array.FindIndex(lines, 1, line => line.TrimEnd('\r') == "---");
        var documents = YamlText.Read(string.Join('\n', lines[1..closing]), "front matter", lineOffset: 1);
        return ((YamlMappingNode)documents[0].RootNode, body);
    }

    /// <summary>A text on one line, in double quotes where it holds a space or nothing, so that its ends show.</summary>
    static string Quoted(string text)
    {
        string line = string.Join(' ', text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
        return line.Length == 0 || line.Contains(' ') || line.Contains('"') ? $"\"{line}\"" : line;
    }

    /// <summary>A field of the front matter: a value as it stands, a record of who did something, a group's fields one by one, a list as one line or item by item.</summary>
    static void Flatten(List<(string, Value)> fields, string label, YamlNode node)
    {
        switch (node)
        {
            case YamlScalarNode scalar:
                fields.Add((label, Scalar(scalar.Value ?? "")));
                break;
            case YamlMappingNode map when Record(map) is { } record:
                fields.Add((label, record));
                break;
            case YamlMappingNode map:
                foreach (var (key, value) in map.Children)
                    Flatten(fields, $"{label}.{((YamlScalarNode)key).Value}", value);
                break;
            case YamlSequenceNode list when list.Children.All(item => item is YamlScalarNode):
                // Each item stands in quotes where it holds a space, such as a term's other names, so that a comma within one shows.
                fields.Add((label, Value.Same(string.Join(", ", list.Children.Select(item => Quoted(((YamlScalarNode)item).Value ?? ""))))));
                break;
            case YamlSequenceNode list:
                int index = 0;
                foreach (var item in list.Children)
                {
                    index++;
                    if (item is not YamlMappingNode entry)
                        continue;
                    string name = (entry.Children.TryGetValue(new YamlScalarNode("id"), out var id) || entry.Children.TryGetValue(new YamlScalarNode("period"), out id)) && id is YamlScalarNode { Value: { } value } ? value : index.ToString(CultureInfo.InvariantCulture);
                    string values = string.Join(", ", entry.Children
                        .Where(pair => ((YamlScalarNode)pair.Key).Value is not ("id" or "period") && pair.Value is YamlScalarNode)
                        .Select(pair => $"{((YamlScalarNode)pair.Key).Value} {((YamlScalarNode)pair.Value).Value}"));
                    var records = entry.Children.Where(pair => pair.Value is YamlMappingNode).Select(pair => Record((YamlMappingNode)pair.Value) ?? Value.Same(pair.Value.ToString())).ToList();
                    fields.Add(($"{label} {name}", new Value(
                        values + string.Concat(records.Select(record => " " + record.Exact)),
                        values + string.Concat(records.Select(record => " " + record.Short)))));
                }
                break;
        }
    }

    /// <summary>A scalar's value: a time exact and to the minute, any other text on one line.</summary>
    static Value Scalar(string text) =>
        DateTime.TryParseExact(text, "yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var time)
            ? new Value(text, Clock.Minute(time))
            : Value.Same(Quoted(text));

    /// <summary>A record of who did something and when: exact with the program, and short as its model and time; or null for a group that is none.</summary>
    static Value? Record(YamlMappingNode map)
    {
        var keys = map.Children.Keys.Select(key => ((YamlScalarNode)key).Value).ToHashSet(StringComparer.Ordinal);
        if (!keys.Contains("by") || !keys.Contains("at") || keys.Except(["by", "model", "at"]).Any())
            return null;
        string Field(string key) => map.Children.TryGetValue(new YamlScalarNode(key), out var value) ? ((YamlScalarNode)value).Value ?? "" : "";
        string by = Field("by"), model = Field("model");
        var at = Scalar(Field("at"));
        return new Value(
            $"({by}, {(model.Length > 0 ? model + ", " : "")}{at.Exact})",
            $"({(model.Length > 0 ? model : by)}, {at.Short})");
    }
}
