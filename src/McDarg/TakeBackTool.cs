using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool take_back. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class TakeBackTool
{
    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    public const string Description = """
        Takes back one change of the journal by restoring the previous content of every file it touched. The taking back is a change of its own, which can be taken back in turn. Pass the change's name as journal shows it, and your exact model name.

        The server refuses when later changes touched the same entries, and names them: take those back first, the newest first, or decide otherwise. It checks the restored state like any change, such as that every reference still points at an existing entry. Where the change found a file changed outside the server, taking it back restores the server's own state from before the change, never the content found. A change of the settings is refused, since only the user changes them, in the web view. A change older than the journal's reach can no longer be taken back.

        For the marks, taking a change back counts as a change made now: the statements resting on what it restores are marked for a check where it differs from the present state. It refuses where taking the change back would remove a copy or an attachment, such as one the change recorded: ask the user, and delete it with delete and user_agreed. One that the change deleted it restores. The number of a task whose creation is taken back is not given again.
        """;

    [McpServerTool(Name = "take_back", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult TakeBack(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The change to take back, by its name.")] string change,
        [Description("Required.")] string? model = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            if (!Journal.IsChangeName(change))
                return Tools.Refuse($"change is {change}, where a change's name belongs, such as 2026-11-28T14:52:07.310Z, as journal lists it.");
            if (Journal.Find(store.Folder, change) is not { } taken)
                return Tools.Refuse($"The journal keeps no change named {change}; it may lie beyond the journal's reach, where a change can no longer be taken back. List the changes with journal.");
            if (!taken.Done)
                return Tools.Refuse($"{change} did not finish, and McDarg takes it back by itself before the next change.");
            if (taken.Files.Any(file => Journal.IsSettings(file.Path)))
                return Tools.Refuse($"{change} changed the store's settings, which only the user changes, in the web view at {data.ViewAddress}settings.");
            if (taken.Files.FirstOrDefault(file => !Journal.IsChangeable(file.Path)) is { } stray)
                return Tools.Refuse($"The journal entry of {change} names {stray.Path}, which is no file a change touches, so the change cannot be taken back. Ask the user to check the journal.");
            if (Later(store, taken) is { } later)
                return Tools.Refuse(later);

            Dictionary<string, byte[]> previous;
            try
            {
                previous = Journal.PreviousContents(taken);
            }
            catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
            {
                return Tools.Refuse($"The journal entry of {change} cannot be read, so the change cannot be taken back: {e.Message}");
            }

            if (store.Restricted && JournalTool.HiddenIn(store, taken, previous, []) is { Count: > 0 } hidden)
                return Tools.Refuse($"{change} touched {string.Join(", ", hidden.Order(StringComparer.Ordinal))}, which {(hidden.Count == 1 ? "is" : "are")} protected and not shown to this application, so it cannot take the change back.");

            var stamp = Tools.StampOf(server, model);
            var restored = new Dictionary<string, object>(StringComparer.Ordinal);
            var removed = new HashSet<string>(StringComparer.Ordinal);
            var touched = taken.Entries.ToHashSet(StringComparer.Ordinal);
            foreach (var group in taken.Files.GroupBy(file => Journal.EntryOf(file.Path), StringComparer.Ordinal))
            {
                string id = group.Key;
                var kind = Ids.KindOf(id)!.Value;
                string description = Ids.FileOf(id);
                if (!previous.TryGetValue(description, out byte[]? content))
                {
                    // The change created the entry, so taking it back deletes it, which a copy only allows through delete.
                    if (kind == Kind.Attachment)
                        return Tools.Refuse($"Taking back {change} would remove the attachment {Name(store, id)}, and an attachment goes only with delete, after the user agreed. Ask the user, naming it, then delete it with delete and user_agreed, or decide otherwise.");
                    if (Tools.IsCopy(store, id))
                        return Tools.Refuse($"Taking back {change} would remove the copy {Name(store, id)}, and a copy goes only with delete, after the user agreed. Ask the user, naming the copy, then delete it with delete and user_agreed, or decide otherwise.");
                    removed.Add(id);
                    continue;
                }
                object entry;
                try
                {
                    string text = StrictUtf8.GetString(content);
                    entry = kind switch
                    {
                        Kind.Origin => EntryReader.Origin(id, text),
                        Kind.Source => EntryReader.Source(id, text),
                        Kind.Statement => EntryReader.Statement(id, text),
                        Kind.Tag => EntryReader.Tag(id, text),
                        Kind.Term => EntryReader.Term(id, text),
                        Kind.Text => EntryReader.Text(id, text),
                        Kind.Area => EntryReader.Area(id, text),
                        Kind.Attachment => EntryReader.Attachment(id, text),
                        Kind.Task => TaskOf(store, id, text, group, previous),
                        _ => EntryReader.Page(id, text),
                    };
                }
                catch (Exception e) when (e is FaultException or DecoderFallbackException)
                {
                    return Tools.Refuse($"Taking back {change} would bring back a faulty file for {id}: {(e is DecoderFallbackException ? "it is not valid UTF-8." : e.Message)} Write {id} anew instead, or decide otherwise.");
                }
                restored[id] = Counted(store, ContentKept(store, Reopened(store, entry), group, previous), stamp);
            }

            if (Problem(store, change, restored, removed, touched) is { } problem)
                return Tools.Refuse(problem);

            var commit = new Change(store, stamp);
            foreach (string id in removed)
                commit.Remove(id);
            foreach (var entry in restored.Values)
                commit.Put(entry);
            foreach (var file in taken.Files.Where(file => !file.Path.EndsWith(".md", StringComparison.Ordinal)))
            {
                if (previous.TryGetValue(file.Path, out byte[]? content))
                    commit.WriteFile(file.Path, content);
                else
                    commit.Delete(file.Path);
            }
            var waiting = TaskText.Waiting(store, taken.Entries, stamp.At);
            string name = commit.Commit();

            var answer = new StringBuilder($"{change} taken back: ");
            answer.AppendJoin("; ", taken.Entries.Select(id => restored.TryGetValue(id, out var entry) ? $"{DeleteTool.Label(entry)} restored" : $"{id} deleted"));
            var candidates = restored.Values.SelectMany(entry => entry switch
            {
                Statement statement => Tools.RestingOn(store, statement.Id).Prepend(statement.Id),
                Source source => Tools.RestingOn(store, source.Id),
                Origin origin => store.ReferrersOf(origin.Id).Where(store.Sources.ContainsKey).SelectMany(source => Tools.RestingOn(store, source)),
                _ => [],
            });
            answer.Append(TaskText.TurnedLines(store, waiting, stamp.At));
            answer.Append(Tools.MarkedLine(store, candidates, ""));
            answer.Append(Tools.SealedLine(store, seals, restored.Keys));
            answer.Append($"\nChange {name}");
            return Tools.Answer(answer.ToString());
        });

    /// <summary>
    /// The refusal that names the later changes that touched an entry of the change, the newest
    /// first, since taking the change back would overwrite their work; or null where none did.
    /// </summary>
    static string? Later(Store store, JournalChange taken)
    {
        var entries = taken.Entries.ToHashSet(StringComparer.Ordinal);
        var later = new List<(string Name, List<string> Entries)>();
        var unreadable = new List<string>();
        foreach (var other in Journal.Changes(store.Folder, store.JournalCache, unreadable))
        {
            if (other.EntryPath == taken.EntryPath)
                break;
            var overlap = other.Entries.Where(entries.Contains).ToList();
            if (overlap.Count > 0)
                later.Add((other.Name, overlap));
        }
        // A later entry that cannot be read may have changed the same entries, whose work taking the change back would overwrite unseen.
        if (unreadable.Count > 0)
            return $"{taken.Name} cannot be taken back while a later journal entry cannot be read, since it may have changed the same entries: {unreadable[0]} Ask the user to check the journal.";
        if (later.Count == 0)
            return null;
        // An entry that changes often, such as a page, can have hundreds of later changes, of which the refusal names the newest.
        const int Named = 10;
        string Joined(List<string> ids) => ids.Count == 1 ? ids[0] : $"{string.Join(", ", ids.SkipLast(1))} and {ids[^1]}";
        if (later.Count == 1)
            return $"{taken.Name} touches {Joined(later[0].Entries)}, which {later[0].Name} changed later. Take that change back first, or decide otherwise.";
        string more = later.Count > Named ? $"; and {later.Count - Named:N0} more" : "";
        return $"{taken.Name} touches entries that {later.Count:N0} later changes changed: {string.Join("; ", later.Take(Named).Select(change => $"{Joined(change.Entries)} by {change.Name}"))}{more}. Take those changes back first, the newest first, or decide otherwise.";
    }

    static string Name(Store store, string id) => store.Entry(id) is { } entry ? DeleteTool.Label(entry) : id;

    /// <summary>
    /// The entry as it is restored: a version to which a kind of protection applied that the store
    /// no longer holds, such as one merged into another since, comes back open for every kind, since
    /// its other answers alone could show what that kind hid.
    /// </summary>
    static object Reopened(Store store, object entry) => entry switch
    {
        ReadingText or Page or Origin or Tag or Term => entry,
        _ when store.NamesGoneKind(Store.ProtectionOf(entry)) => Store.WithProtection(entry, Tools.Outdated(Store.ProtectionOf(entry))),
        _ => entry,
    };

    /// <summary>A task as it is restored, with its history as the change found it, or as it stands where the change left it alone.</summary>
    static UserTask TaskOf(Store store, string id, string text, IEnumerable<TouchedFile> files, Dictionary<string, byte[]> previous)
    {
        string path = Ids.HistoryFileOf(id);
        if (files.All(file => file.Path != path))
        {
            if (store.Tasks.TryGetValue(id, out var present))
                return EntryReader.Task(id, text) with { History = present.History };
            // The history of a faulty task is not held in memory, so it is read from its file.
            try
            {
                string file = Path.Combine(store.Folder, path);
                return EntryReader.Task(id, text, File.Exists(file) ? StrictUtf8.GetString(File.ReadAllBytes(file)) : null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new FaultException($"its history cannot be read: {e.Message}");
            }
        }
        return EntryReader.Task(id, text, previous.TryGetValue(path, out byte[]? history) ? StrictUtf8.GetString(history) : null);
    }

    /// <summary>A restored source or attachment with the content that lies beside it once the change is taken back.</summary>
    static object ContentKept(Store store, object entry, IEnumerable<TouchedFile> files, Dictionary<string, byte[]> previous)
    {
        if (entry is not (Source or Attachment))
            return entry;
        string? held = entry is Source ? store.Sources.GetValueOrDefault(Store.IdOf(entry))?.ContentFile : store.Attachments.GetValueOrDefault(Store.IdOf(entry))?.ContentFile;
        var touched = files.Where(file => !file.Path.EndsWith(".md", StringComparison.Ordinal)).ToList();
        string? kept = touched.Where(file => previous.ContainsKey(file.Path)).Select(file => file.Path[(file.Path.LastIndexOf('/') + 1)..]).FirstOrDefault();
        string? untouched = held is { } present && touched.All(file => !file.Path.EndsWith("/" + present, StringComparison.Ordinal))
            ? present
            : null;
        return entry is Source source ? source with { ContentFile = kept ?? untouched } : (Attachment)entry with { ContentFile = kept ?? untouched };
    }

    /// <summary>
    /// A restored entry as the marks need it, where it differs from the entry in use: a version
    /// other than the present one rises above it, a level other than the present one counts as set
    /// now, and an assignment to another origin or a replacement by another source counts as made
    /// now. So the statements resting on the entry are marked, as for any change; restoring the
    /// earlier values byte for byte would let an assessment made on the state taken back stand
    /// unmarked. A source whose version rises counts as read now, and its interpretation of the
    /// restored content keeps up with the new version. A statement keeps its written, since its
    /// assessment comes back with its text, and a later written would mark it for a check of the
    /// very text that assessment was made on.
    /// </summary>
    static object Counted(Store store, object entry, Stamp stamp) => (entry, store.Entry(Store.IdOf(entry))) switch
    {
        (Statement restored, Statement present) => restored with
        {
            Version = restored.Version == present.Version ? restored.Version : present.Version + 1,
            Trust = restored.Trust is { } trust && trust.Level != present.Trust?.Level ? trust with { Since = stamp.At } : restored.Trust,
        },
        (Source restored, Source present) when restored.Read.Version != present.Read.Version => Assigned(restored with
        {
            Read = restored.Read with { Version = present.Read.Version + 1, At = stamp.At },
            Interpretation = restored.Interpretation is { } interpretation && interpretation.Version == restored.Read.Version
                ? interpretation with { Version = present.Read.Version + 1 }
                : restored.Interpretation,
        }, present, stamp),
        (Source restored, Source present) => Assigned(restored, present, stamp),
        (Origin restored, Origin present) => restored.Rating == present.Rating ? restored : restored with { RatingSince = stamp.At },
        _ => entry,
    };

    /// <summary>A restored source whose assignment to another origin than the present one, and whose replacement by another source, count as made now.</summary>
    static Source Assigned(Source restored, Source present, Stamp stamp) => restored with
    {
        OriginJudged = restored.OriginId is not null && restored.OriginId != present.OriginId ? stamp : restored.OriginJudged,
        ReplacedBy = restored.ReplacedBy is { } replacement && replacement.Id != present.ReplacedBy?.Id ? replacement with { Judged = stamp } : restored.ReplacedBy,
    };

    /// <summary>
    /// What would be wrong with the store once the change is taken back, checked as the start
    /// checks the files: a restored entry naming what no longer exists, an entry the change did
    /// not touch naming what taking it back deletes, a cycle of supporting statements, a tag's
    /// name or a section that two entries hold, or two terms' names that come to the same search
    /// words; and two sources that would replace each other, which write_source refuses as well.
    /// Null where nothing is wrong.
    /// </summary>
    static string? Problem(Store store, string name, Dictionary<string, object> restored, HashSet<string> removed, HashSet<string> touched)
    {
        bool Stays(string id) => !restored.ContainsKey(id) && !removed.Contains(id);

        var sectionsAfter = new Dictionary<string, string>(StringComparer.Ordinal);
        var pagesAfter = store.Pages.Values.Where(page => Stays(page.Id)).Concat(restored.Values.OfType<Page>());
        foreach (var page in pagesAfter)
        {
            foreach (var section in page.Sections)
            {
                if (sectionsAfter.TryGetValue(section.Id, out string? other) && other != page.Id)
                    return $"Taking back {name} would put the section {section.Id} on {page.Id} while {other} holds it. Move it with write_page first, or decide otherwise.";
                sectionsAfter[section.Id] = page.Id;
            }
        }
        foreach (var (page, sections) in store.FaultySections.Where(pair => Stays(pair.Key)))
        {
            foreach (string section in sections)
            {
                if (sectionsAfter.TryGetValue(section, out string? other) && other != page)
                    return $"Taking back {name} would put the section {section} on {other} while the faulty file of {page} names it. Write {page} anew first, or decide otherwise.";
                sectionsAfter.TryAdd(section, page);
            }
        }

        bool Exists(string id) => Ids.KindOf(id) == Kind.Section
            ? sectionsAfter.ContainsKey(id)
            : restored.ContainsKey(id) || (!removed.Contains(id) && (store.Entry(id) is not null || store.Faulty.ContainsKey(id)));

        foreach (var (id, entry) in restored)
        {
            if (Store.References(entry).FirstOrDefault(target => !Exists(target)) is { } missing)
                return $"Taking back {name} would bring back {id}, which names {missing}, which no longer exists. Take back the change that removed it first, or decide otherwise.";
        }

        var gone = removed.Concat(store.Sections.Keys.Where(section => !sectionsAfter.ContainsKey(section)));
        foreach (string id in gone)
        {
            // A reading text of what is removed goes with it, as every change deletes such texts.
            if (store.ReferrersOf(id).FirstOrDefault(referrer => !touched.Contains(referrer) && Ids.KindOf(referrer) != Kind.Text) is { } referrer)
                return $"Taking back {name} would remove {id}, which {referrer} names. Change {referrer} first, or decide otherwise.";
        }

        foreach (var reading in restored.Values.OfType<ReadingText>())
        {
            var others = store.Texts.Values.Where(other => Stays(other.Id)).Concat(restored.Values.OfType<ReadingText>())
                .Where(other => other.Id != reading.Id && other.Of == reading.Of).Select(other => other.Id);
            if (others.FirstOrDefault() is { } other)
                return $"Taking back {name} would give {reading.Of} a second reading text beside {other}. Remove {other} with write_text first, or decide otherwise.";
        }

        var statements = store.Statements.Values.Where(statement => Stays(statement.Id)).Concat(restored.Values.OfType<Statement>());
        if (Store.SupportingCycles(statements).FirstOrDefault() is { Cycle: { } cycle })
            return $"Taking back {name} would close a cycle of supporting statements: {string.Join(", ", cycle)}. Change the evidence of one of them first, or decide otherwise.";

        Source? SourceAfter(string id) => removed.Contains(id) ? null : restored.GetValueOrDefault(id) as Source ?? store.Sources.GetValueOrDefault(id);
        foreach (var source in restored.Values.OfType<Source>())
        {
            if (source.ReplacedBy is { } replacement && Store.IsReplacedInTurn(replacement.Id, source.Id, SourceAfter))
                return $"Taking back {name} would have {source.Id} and {replacement.Id} replace each other, directly or over other sources. Take back that {source.Id} replaces another first, with write_source and replaces left empty, or decide otherwise.";
        }

        foreach (var tag in restored.Values.OfType<Tag>())
        {
            var others = store.Tags.Values.Where(other => Stays(other.Id)).Concat(restored.Values.OfType<Tag>()).Where(other => other.Id != tag.Id && other.Name == tag.Name).Select(other => other.Id)
                .Concat(store.FaultyTagNames.Where(pair => Stays(pair.Key) && pair.Value == tag.Name).Select(pair => pair.Key));
            if (others.FirstOrDefault() is { } other)
                return $"Taking back {name} would give {tag.Id} the name {tag.Name}, which {other} holds. Rename {other} first, or decide otherwise.";
        }

        foreach (var area in restored.Values.OfType<Area>())
        {
            // A hidden area holds its name as well, which the refusal then does not say of it.
            if (store.Real.Areas.Values.Where(other => Stays(other.Id)).Concat(restored.Values.OfType<Area>()).FirstOrDefault(other => other.Id != area.Id && other.Name.Equals(area.Name, StringComparison.OrdinalIgnoreCase)) is { } other)
                return store.IsHidden(other.Id)
                    ? $"Taking back {name} would give {area.Id} a name that cannot be given: {other.Id}, which is protected and not shown to this application, stands in its way. Decide otherwise, or tell the user."
                    : $"Taking back {name} would give {area.Id} the name {area.Name}, which {other.Id} holds. Rename {other.Id} first, or decide otherwise.";
        }

        // A task waits for none that recurs and for none that waits for it in turn, since neither wait would end.
        UserTask? TaskAfter(string id) => removed.Contains(id) ? null : restored.GetValueOrDefault(id) as UserTask ?? store.Tasks.GetValueOrDefault(id);
        foreach (var task in restored.Values.OfType<UserTask>())
        {
            var waiting = store.ReferrersOf(task.Id).Concat(restored.Keys).Distinct(StringComparer.Ordinal).Select(TaskAfter).OfType<UserTask>();
            if (task.Rhythm is not null && waiting.FirstOrDefault(other => other.Ended is null && other.Rests?.Tasks.Contains(task.Id) == true) is { } waiter)
                return $"Taking back {name} would have {DeleteTool.Label(task)} recur, while {DeleteTool.Label(waiter)} waits for its end. Change what that one waits for first, or decide otherwise.";
            if (task.Ended is null && (task.Rests?.Tasks ?? []).Select(TaskAfter).FirstOrDefault(other => other?.Rhythm is not null) is { } recurring)
                return $"Taking back {name} would have {DeleteTool.Label(task)} wait for {DeleteTool.Label(recurring)}, which recurs and never ends. Change that one first, or decide otherwise.";
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var next = new Stack<string>(task.Ended is null ? task.Rests?.Tasks ?? [] : []);
            while (next.TryPop(out string? link))
            {
                if (link == task.Id)
                    return $"Taking back {name} would have {DeleteTool.Label(task)} wait for itself over others. Change what one of them waits for first, or decide otherwise.";
                if (seen.Add(link) && TaskAfter(link) is { Ended: null, Rests: { } rest })
                    rest.Tasks.ToList().ForEach(next.Push);
            }
        }

        var termNames = store.Terms.Values.Where(term => Stays(term.Id)).Select(term => (term.Id, Names: term.AllNames, Faulty: false))
            .Concat(restored.Values.OfType<Term>().Select(term => (term.Id, Names: term.AllNames, Faulty: false)))
            .Concat(store.FaultyTermNames.Where(pair => Stays(pair.Key)).Select(pair => (Id: pair.Key, Names: pair.Value, Faulty: true)))
            .ToList();
        foreach (var term in restored.Values.OfType<Term>())
        {
            // A name the term holds now is no new collision with a faulty file, since restoring it
            // changes nothing at the next start.
            var held = store.Terms.TryGetValue(term.Id, out var now)
                ? now.AllNames.Select(Glossary.Key).ToHashSet(StringComparer.Ordinal)
                : new HashSet<string>(StringComparer.Ordinal);
            foreach (string termName in term.AllNames)
            {
                string key = Glossary.Key(termName);
                if (termNames.Where(other => other.Id != term.Id && !(other.Faulty && held.Contains(key)))
                        .FirstOrDefault(other => other.Names.Any(otherName => Glossary.Key(otherName) == key)) is { Id: { } other })
                    return $"Taking back {name} would give {term.Id} the name {termName}, which comes to the same search words as a name of {other}. Change {other} first, or decide otherwise.";
            }
        }
        return null;
    }
}
