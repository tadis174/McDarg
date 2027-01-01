using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool delete. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class DeleteTool
{
    public const string Description = """
        Deletes an entry, or merges it into another. Pass the entry's id, the sealed value from reading it in the full form and your exact model name.

        Without a replacement, the server refuses to delete an entry while anything refers to it, as references lists: resolve the references first, such as by withdrawing a statement or deriving it anew from another source.

        With a replacement of the same kind, the server merges in one step: it points every reference at the replacement; for statements, the replacement takes over the deleted statement's evidence; for pages, the deleted page's sections move to the replacement, before its last section; for terms, the replacement takes over the deleted term's name and other names as other names of its own; for tasks, the replacement takes over the deleted task's history, attachments, former names and number, and keeps its own title, summary and days; for areas, it takes over the tasks; and it marks for a check every statement whose evidence changes. It refuses a merge that would close a cycle of supporting statements. The merge is one change, which take_back takes back whole.

        A copy, a task and an attachment are deleted only after the user agreed, a task with its history and its attachments; write_task with done or discard ends a task and keeps it. Ask the user first, naming the entry, and pass user_agreed; the server refuses without it. The journal keeps what was deleted as long as the store's limit on space allows, so that the deletion can be taken back meanwhile.
        """;

    [McpServerTool(Name = "delete", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult Delete(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The entry to delete.")] string id,
        [Description("Its sealed value.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("An entry of the same kind that takes over its references.")] string? replacement = null,
        [Description("The user agreed to delete this entry; required for a copy, a task and an attachment.")] bool user_agreed = false) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            if (Ids.KindOf(id) is not { } kind)
                return Tools.Refuse($"id is {id}, where the identifier of the entry to delete belongs, such as stm-3fq8wz2k{(TaskNumbers.Number(id) is null ? "" : "; read_task gives a task's")}.");
            if (kind == Kind.Section)
            {
                return store.Sections.TryGetValue(id, out var place)
                    ? Tools.Refuse($"{id} is a section of {place.Page.Id}, which write_page drops with remove; its statements stay in the store.")
                    : Tools.NoEntry("id", id, "an entry");
            }
            if ((store.Locked(id) ?? (replacement is null ? null : store.Locked(replacement))) is { } locked)
                return Tools.Refuse(locked);
            if (kind == Kind.Attachment && replacement is not null)
                return Tools.Refuse($"{id} is an attachment, which no other takes over; delete it without a replacement.");
            if (store.Pages.TryGetValue(id, out var holding) && replacement is null && holding.Sections.Any(section => section.Statements.Any(store.IsHidden)))
                return Tools.Refuse($"{id} holds statements that are protected and not shown to this application, so it cannot delete the page.");
            if (replacement is null && store.IsKind(id))
                return Tools.Refuse(store.Faulty.ContainsKey(id)
                    ? $"{id} is faulty and may be a kind of protection, and deleting it would show what it hides. Repair it first with write_tag."
                    : $"{id} {store.Tags[id].Name} is a kind of protection, and deleting it would show what it hides. At the user's word, make it a plain tag first with write_tag and protects false, or name a kind as replacement that takes its entries over.");
            bool faulty = store.Faulty.ContainsKey(id);
            var entry = store.Entry(id);
            if (entry is null && !faulty)
                return Tools.Refuse($"{id} is no entry of the store. Search for it, or check the identifier.");
            if (Tools.Unsealed(store, seals, id, @sealed) is { } unsealed)
                return unsealed;

            var contents = Tools.ContentsOf(store, id);
            bool copy = Tools.IsCopy(store, id);
            if (copy && !user_agreed)
                return Tools.Refuse($"{id} is a copy, which holds what cannot be fetched again, and is deleted only after the user agreed. Ask the user, naming the copy, then pass user_agreed.");

            if (kind is Kind.Task or Kind.Attachment && !user_agreed)
                return Tools.Refuse(kind == Kind.Task
                    ? $"{(entry is null ? id : Label(entry))} is a task, which is deleted with its history and its attachments only after the user agreed; write_task with done or discard ends it and keeps it. Ask the user, naming the task, then pass user_agreed."
                    : $"{(entry is null ? id : Label(entry))} is an attachment, which is deleted only after the user agreed. Ask the user, naming it, then pass user_agreed.");
            var attachments = kind == Kind.Task ? store.AttachmentsOf(id) : [];
            if (attachments.FirstOrDefault(attachment => store.IsHidden(attachment.Id)) is { } unseen)
                return Tools.Refuse($"{id} has the attachment {unseen.Id}, which is protected and not shown to this application, so it cannot delete the task.");

            var stamp = Tools.StampOf(server, model);
            if (replacement is null)
                return Alone(store, id, entry, contents, attachments, stamp);

            if (kind == Kind.Text)
                return Tools.Refuse($"{id} is a reading text, which no other text takes over; delete it without a replacement.");
            if (faulty)
                return Tools.Refuse($"{id} is faulty, so nothing of it can pass to a replacement. Write it anew first, or resolve its references and delete it without a replacement.");
            if (replacement == id)
                return Tools.Refuse($"replacement is {id} itself; name another {Ids.Noun(kind)}, which takes over its references.");
            if (Ids.KindOf(replacement) != kind)
                return Tools.Refuse($"replacement is {replacement}, where {Ids.WithArticle(kind)} belongs: a merge joins two entries of the same kind.");
            if (store.Entry(replacement) is not { } kept)
                return store.Faulty.ContainsKey(replacement)
                    ? Tools.Refuse($"{replacement} is faulty; repair it before it takes over {id}.")
                    : Tools.Refuse($"{replacement} is no {Ids.Noun(kind)} of the store. Search for it, or check the identifier.");

            var merge = entry switch
            {
                Statement statement => MergeStatement(store, statement, (Statement)kept, stamp),
                Page page => MergePage(store, page, (Page)kept, stamp),
                Source source => MergeSource(store, source, (Source)kept, stamp),
                Origin origin => MergeOrigin(store, origin, (Origin)kept, stamp),
                Term term => MergeTerm(term, (Term)kept, stamp),
                UserTask task => MergeTask(store, task, (UserTask)kept, attachments, stamp),
                Area area => MergeArea(store, area, (Area)kept),
                _ => MergeTag(store, (Tag)entry!, (Tag)kept, stamp),
            };
            if (merge.Refusal is { } refusal)
                return refusal;

            // Whatever takes the entry's place, the tasks that refer to it refer to that now.
            var referring = kind == Kind.Task ? []
                : store.ReferrersOf(id).Select(referrer => store.Tasks.GetValueOrDefault(referrer)).OfType<UserTask>().Where(task => task.RefersTo.Contains(id)).ToList();
            foreach (var task in referring)
            {
                int written = merge.Written.FindIndex(other => Store.IdOf(other) == task.Id);
                var present = written < 0 ? task : (UserTask)merge.Written[written];
                var repointed = present with { RefersTo = Replaced(present.RefersTo, id, replacement) };
                if (written < 0)
                    merge.Written.Add(repointed);
                else
                    merge.Written[written] = repointed;
            }

            var waiting = TaskText.Waiting(store, [id], stamp.At);
            var change = new Change(store, stamp);
            change.Remove(id);
            foreach (string content in contents)
                change.Delete($"{Ids.Folder(kind)}/{content}");
            foreach (var written in merge.Written)
                change.Put(written);
            string name = change.Commit();

            var answer = new StringBuilder($"{Label(entry!)} merged into {Label(kept)}: {merge.Summary}{(referring.Count > 0 ? $"; {Tools.Count(referring.Count, "task")} {(referring.Count == 1 ? "refers" : "refer")} to it now" : "")}");
            answer.Append(TaskText.TurnedLines(store, waiting, stamp.At));
            answer.Append(Tools.MarkedLine(store, merge.Marked, ""));
            answer.Append(Tools.SealedLine(store, seals, merge.Written.Select(Store.IdOf)));
            answer.Append($"\nChange {name}");
            return Tools.Answer(answer.ToString());
        });

    /// <summary>The list with the replacement in place of the deleted entry, or once where it holds both.</summary>
    static List<string> Replaced(IReadOnlyList<string> list, string deleted, string replacement) =>
        list.Select(item => item == deleted ? replacement : item).Distinct(StringComparer.Ordinal).ToList();

    /// <summary>Deletes an entry nothing refers to, with the content of a copy or an attachment beside it, and a task with its attachments.</summary>
    static CallToolResult Alone(Store store, string id, object? entry, List<string> contents, List<Attachment> attachments, Stamp stamp)
    {
        // A reading text of a deleted page goes with it, as every change deletes such texts, and so do a task's attachments.
        var referrers = ReferencesTool.Groups(store, id).SelectMany(group => group.Lines).Select(line => line.Referrer)
            .Where(referrer => Ids.KindOf(referrer) != Kind.Text && attachments.All(attachment => attachment.Id != referrer)).Distinct(StringComparer.Ordinal).ToList();
        if (referrers.Count > 0)
        {
            const int Named = 10;
            string more = referrers.Count > Named ? $" and {referrers.Count - Named:N0} more" : "";
            string refer = referrers.Count == 1 ? "1 entry refers" : $"{referrers.Count:N0} entries refer";
            return Tools.Refuse($"{id} cannot be deleted while {refer} to it: {string.Join(", ", referrers.Take(Named))}{more}. Resolve them first, as references lists them, or name a replacement of the same kind.");
        }
        var change = new Change(store, stamp);
        change.Remove(id);
        foreach (string content in contents)
            change.Delete($"{Ids.Folder(Ids.KindOf(id)!.Value)}/{content}");
        foreach (var attachment in attachments)
        {
            change.Remove(attachment.Id);
            if (attachment.ContentFile is { } file)
                change.Delete($"{Ids.Folder(Kind.Attachment)}/{file}");
        }
        string name = change.Commit();
        string with = Ids.KindOf(id) != Kind.Task ? "" : attachments.Count == 0 ? " with its history" : $" with its history and {Tools.Count(attachments.Count, "attachment")}";
        string kept = with + (contents.Count > 0 || Ids.KindOf(id) == Kind.Task ? $"; the journal keeps {(Ids.KindOf(id) == Kind.Task ? "them" : "its content")} as long as the store's limit on space allows" : "");
        return Tools.Answer($"{(entry is null ? id : Label(entry))} deleted{kept}\nChange {name}");
    }

    /// <summary>
    /// A statement merged into another: the replacement takes over the evidence it lacks, every
    /// statement and page that names the deleted statement names the replacement, and each
    /// statement whose evidence changes records the merge as written, so that it is marked.
    /// </summary>
    static Merge MergeStatement(Store store, Statement deleted, Statement replacement, Stamp stamp)
    {
        var changed = new Dictionary<string, Statement>(StringComparer.Ordinal);
        int takenOver = 0;
        var evidence = replacement.Evidence.Where(item => item.Id != deleted.Id).ToList();
        foreach (var item in deleted.Evidence)
        {
            if (item.Id == replacement.Id || evidence.Any(other => other.Id == item.Id))
                continue;
            // An input keeps the time its model received it; one without a time, from an unassessed
            // statement whose file names none, takes the merge's, since an assessed statement's
            // inputs all hold one.
            evidence.Add(item with { AsOf = item.AsOf ?? stamp.At, Judged = stamp });
            takenOver++;
        }
        if (evidence.Count != replacement.Evidence.Count || takenOver > 0)
            changed[replacement.Id] = replacement with { Evidence = evidence, Written = stamp };

        int statements = 0;
        foreach (string referrer in store.ReferrersOf(deleted.Id).Where(referrer => referrer != replacement.Id && store.Statements.ContainsKey(referrer)).ToList())
        {
            var statement = store.Statements[referrer];
            if (!statement.Evidence.Any(item => item.Id == deleted.Id))
                continue;
            statements++;
            changed[referrer] = statement with { Evidence = Repointed(store, statement.Evidence, deleted.Id, replacement.Id, stamp), Written = stamp };
        }

        var after = store.Statements.Values.Where(statement => statement.Id != deleted.Id).Select(statement => changed.GetValueOrDefault(statement.Id) ?? statement);
        if (Store.SupportingCycles(after).FirstOrDefault() is { Cycle: { } cycle })
            return Merge.Refused($"Merging {deleted.Id} into {replacement.Id} would close a cycle of supporting statements: {string.Join(", ", cycle)}. Change the evidence of one of them first, or decide otherwise.");

        var pages = PagesHolding(store, deleted.Id, replacement.Id, stamp);
        var parts = new List<string>();
        if (pages.Count > 0)
            parts.Add(Tools.Count(pages.Count, "page"));
        if (statements > 0)
            parts.Add(Tools.Count(statements, "statement"));
        string evidenceTaken = takenOver == 1 ? "1 evidence entry taken over" : $"{takenOver:N0} evidence entries taken over";
        string summary = string.Join("; ", new[] { PointAt(parts, pages.Count + statements), evidenceTaken }.Where(part => part.Length > 0));
        return new Merge([.. changed.Values, .. pages], changed.Keys.ToList(), summary, null);
    }

    /// <summary>The pages that hold the deleted statement, each holding the replacement in its place, or once where a section holds both.</summary>
    static List<object> PagesHolding(Store store, string deleted, string replacement, Stamp stamp)
    {
        var pages = new List<object>();
        foreach (string referrer in store.ReferrersOf(deleted).Where(store.Pages.ContainsKey).ToList())
        {
            var page = store.Pages[referrer];
            var sections = page.Sections.Select(section => section.Statements.Contains(deleted)
                ? section with
                {
                    Statements = section.Statements.Contains(replacement)
                        ? section.Statements.Where(statement => statement != deleted).ToList()
                        : section.Statements.Select(statement => statement == deleted ? replacement : statement).ToList(),
                }
                : section).ToList();
            pages.Add(page with { Sections = sections, Built = stamp });
        }
        return pages;
    }

    /// <summary>
    /// A page merged into another: its sections move to the replacement before its last section,
    /// which says what the page covers, and every link to the deleted page leads to the replacement.
    /// </summary>
    static Merge MergePage(Store store, Page deleted, Page replacement, Stamp stamp)
    {
        string from = $"[[{deleted.Id}]]", to = $"[[{replacement.Id}]]";
        Section Relinked(Section section) => section with
        {
            Text = section.Text.Replace(from, to, StringComparison.Ordinal),
            Translated = section.Translated is { } translated ? translated with { Text = translated.Text.Replace(from, to, StringComparison.Ordinal) } : null,
        };
        Page Rebuilt(Page page, IReadOnlyList<Section> sections)
        {
            string introduction = page.Introduction.Replace(from, to, StringComparison.Ordinal);
            var relinked = sections.Select(Relinked).ToList();
            var links = EntryReader.Link().Matches(introduction).Concat(relinked.SelectMany(section => EntryReader.Link().Matches(section.Text)))
                .Select(link => link.Groups["id"].Value).ToList();
            return (page with { Introduction = introduction, Sections = relinked, Links = links, Built = stamp }).WithTranslationRecord(stamp);
        }

        var own = replacement.Sections;
        IReadOnlyList<Section> sections = own.Count == 0 ? deleted.Sections : [.. own.SkipLast(1), .. deleted.Sections, own[^1]];
        var written = new List<object> { Rebuilt(replacement, sections) };
        // The deleted page itself may link to itself, and goes all the same.
        var linking = store.ReferrersOf(deleted.Id).Where(referrer => referrer != replacement.Id && referrer != deleted.Id && store.Pages.ContainsKey(referrer)).ToList();
        foreach (string referrer in linking)
            written.Add(Rebuilt(store.Pages[referrer], store.Pages[referrer].Sections));
        string links = linking.Count switch
        {
            0 => "",
            1 => "; 1 page links to it now",
            _ => $"; {linking.Count:N0} pages link to it now",
        };
        return new Merge(written, [], $"{Tools.Count(deleted.Sections.Count, "section")} moved{links}", null);
    }

    /// <summary>
    /// A source merged into another: the statements resting on it, the files of it and the sources
    /// it replaces name the replacement instead. A source that replaces the deleted one then
    /// replaces the replacement, unless another does so already, or the replacement is that source
    /// or replaces it in turn, as where a former edition goes in favor of a later one.
    /// </summary>
    static Merge MergeSource(Store store, Source deleted, Source replacement, Stamp stamp)
    {
        // A file of the deleted source, or a file of one of its files, cannot take its place, since
        // the files of the deleted source would then belong to themselves.
        for (var above = replacement; above.PartOf is { } partOf && store.Sources.TryGetValue(partOf, out var next); above = next)
        {
            if (partOf == deleted.Id)
                return Merge.Refused($"{replacement.Id} is a file within {deleted.Id}, so it cannot take its place. Name the source above them as the replacement, or decide otherwise.");
        }
        var written = new List<object>();
        var statements = new List<string>();
        int files = 0, replaced = 0;
        foreach (string referrer in store.ReferrersOf(deleted.Id).Where(referrer => referrer != replacement.Id).ToList())
        {
            if (store.Statements.TryGetValue(referrer, out var statement) && statement.Evidence.Any(item => item.Id == deleted.Id))
            {
                written.Add(statement with { Evidence = Repointed(store, statement.Evidence, deleted.Id, replacement.Id, stamp), Written = stamp });
                statements.Add(referrer);
            }
            else if (store.Sources.TryGetValue(referrer, out var other))
            {
                bool file = other.PartOf == deleted.Id, former = other.ReplacedBy?.Id == deleted.Id;
                if (former && store.IsReplacedInTurn(replacement.Id, referrer))
                    return Merge.Refused($"{referrer} is replaced by {deleted.Id} and itself replaces {replacement.Id}, directly or over other sources, so the merge would have the two replace each other. Name the later source as the replacement, or take one of the replacements back first with write_source and replaces left empty.");
                written.Add(other with
                {
                    PartOf = file ? replacement.Id : other.PartOf,
                    ReplacedBy = former ? other.ReplacedBy! with { Id = replacement.Id } : other.ReplacedBy,
                });
                files += file ? 1 : 0;
                replaced += former ? 1 : 0;
            }
        }
        var successor = replacement.ReplacedBy?.Id == deleted.Id ? null : replacement.ReplacedBy;
        if (successor is null && deleted.ReplacedBy is { } later && !store.IsReplacedInTurn(later.Id, replacement.Id))
            successor = later with { Judged = stamp };
        var marked = statements.ToList();
        string standing = "";
        // Parts that wait to be compared go on waiting, at the reference that stays.
        var partsOpenSince = replacement.IsCopy || deleted.PartsOpenSince is null || replacement.PartsOpenSince < deleted.PartsOpenSince
            ? replacement.PartsOpenSince : deleted.PartsOpenSince;
        if (successor != replacement.ReplacedBy || partsOpenSince != replacement.PartsOpenSince)
            written.Add(replacement with { ReplacedBy = successor, PartsOpenSince = partsOpenSince });
        if (successor != replacement.ReplacedBy)
        {
            marked.AddRange(Tools.RestingOn(store, replacement.Id));
            standing = successor is null ? $"{replacement.Id} is no longer replaced" : $"{replacement.Id} is replaced by {Tools.SourceNamed(store, successor.Id)} now";
        }
        var parts = new List<string>();
        if (statements.Count > 0)
            parts.Add(Tools.Count(statements.Count, "statement"));
        if (files > 0)
            parts.Add(Tools.Count(files, "file"));
        if (replaced > 0)
            parts.Add(Tools.Count(replaced, "former source"));
        string pointing = PointAt(parts, statements.Count + files + replaced, nothing: replacement.ReplacedBy?.Id == deleted.Id ? "" : "nothing referred to it");
        return new Merge(written, marked, string.Join("; ", new[] { pointing, standing }.Where(part => part.Length > 0)), null);
    }

    /// <summary>An origin merged into another: its sources are assigned to the replacement, a judgment the merge makes, which marks the statements resting on them.</summary>
    static Merge MergeOrigin(Store store, Origin deleted, Origin replacement, Stamp stamp)
    {
        var sources = store.ReferrersOf(deleted.Id).Where(referrer => store.Sources.TryGetValue(referrer, out var source) && source.OriginId == deleted.Id)
            .Select(referrer => store.Sources[referrer]).ToList();
        var written = sources.Select(source => (object)(source with { OriginId = replacement.Id, OriginJudged = stamp })).ToList();
        var resting = sources.SelectMany(source => Tools.RestingOn(store, source.Id)).ToList();
        return new Merge(written, resting, PointAt(sources.Count > 0 ? [Tools.Count(sources.Count, "source")] : [], sources.Count, nothing: "it had no sources"), null);
    }

    /// <summary>
    /// A task merged into another, whose own title, summary, state and days stay. The replacement
    /// takes over the history, with an entry that keeps what the deleted task said, its
    /// attachments, its former names and its number as one of them, and every task that waited for
    /// the deleted one or referred to it does so for the replacement. A kind of protection applies
    /// where it applied to either and is open where it was open for one of them.
    /// </summary>
    static Merge MergeTask(Store store, UserTask deleted, UserTask replacement, List<Attachment> attachments, Stamp stamp)
    {
        var tasks = new Dictionary<string, UserTask>(StringComparer.Ordinal);
        var waiting = store.ReferrersOf(deleted.Id).Select(referrer => store.Tasks.GetValueOrDefault(referrer)).OfType<UserTask>().Where(task => task.Id != replacement.Id).ToList();
        foreach (var task in waiting)
        {
            bool waits = task.Rests?.Tasks.Contains(deleted.Id) == true;
            if (waits && replacement.Rhythm is not null)
                return Merge.Refused($"{TaskText.Named(store, task.Id)} waits for {Label(deleted)}, and {Label(replacement)}, which would take its place, recurs and never ends. Let that task rest for something else first.");
            tasks[task.Id] = task with
            {
                Rests = waits ? task.Rests! with { Tasks = Replaced(task.Rests.Tasks, deleted.Id, replacement.Id) } : task.Rests,
                RefersTo = Replaced(task.RefersTo, deleted.Id, replacement.Id),
            };
        }

        // The replacement cannot wait for what it takes over.
        var rest = replacement.Rests is { } own && own.Tasks.Contains(deleted.Id) ? own with { Tasks = own.Tasks.Where(task => task != deleted.Id).ToList() } : replacement.Rests;
        bool freed = rest is { For: null, Until: null, Tasks.Count: 0 };
        string said = $"Merged into this task: {deleted.Number} {deleted.Title}.{(deleted.Summary.Length > 0 ? $"\n\n{deleted.Summary}" : "")}";
        var merged = replacement with
        {
            Names = replacement.Names.Concat(deleted.Names).Append(deleted.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)).Distinct(StringComparer.OrdinalIgnoreCase).ToList(),
            Rests = freed ? null : rest,
            UpSince = freed ? stamp.At : replacement.UpSince,
            RefersTo = replacement.RefersTo.Where(entry => entry != deleted.Id).ToList(),
            History = [.. replacement.History.Concat(deleted.History).OrderBy(entry => entry.Changed.At), new HistoryEntry(stamp, [$"merged {deleted.Number}"], said)],
            Protection = Joined(store, deleted.Protection, replacement.Protection),
        };
        // A wait that the merge closes to a circle would never end.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var next = new Stack<string>(merged.Rests?.Tasks ?? []);
        while (next.TryPop(out string? link))
        {
            if (link == replacement.Id)
                return Merge.Refused($"Merging {Label(deleted)} into {Label(replacement)} would have the task wait for itself over others. Let one of them rest for something else first.");
            if (seen.Add(link) && (tasks.GetValueOrDefault(link) ?? store.Tasks.GetValueOrDefault(link)) is { Ended: null, Rests: { } further })
                further.Tasks.ToList().ForEach(next.Push);
        }
        var written = new List<object> { merged };
        written.AddRange(tasks.Values);
        written.AddRange(attachments.Select(attachment => attachment with { Of = replacement.Id }));
        var parts = new List<string> { $"its history, its name {deleted.Number}" };
        if (attachments.Count > 0)
            parts.Add(Tools.Count(attachments.Count, "attachment"));
        string pointing = tasks.Count > 0 ? $"; {Tools.Count(tasks.Count, "task")} {(tasks.Count == 1 ? "names" : "name")} it now" : "";
        return new Merge(written, [], $"{string.Join(" and ", parts)} taken over{pointing}", null);
    }

    /// <summary>The answers of two entries joined into one: a kind applies where it applied to either, and is open where it was open for one of them.</summary>
    static IReadOnlyList<ProtectionAnswer> Joined(Store store, IReadOnlyList<ProtectionAnswer> deleted, IReadOnlyList<ProtectionAnswer> kept)
    {
        var open = store.OpenKinds(deleted).Concat(store.OpenKinds(kept)).ToHashSet(StringComparer.Ordinal);
        return deleted.Concat(kept).GroupBy(answer => answer.Kind, StringComparer.Ordinal).Select(answers =>
        {
            var applying = answers.Where(answer => answer.Applies && !answer.Outdated).ToList();
            return applying.Count > 0 && applying.Any(answer => !store.OpenKinds([answer]).Contains(answers.Key)) ? applying.First(answer => !store.OpenKinds([answer]).Contains(answers.Key))
                : open.Contains(answers.Key) ? answers.Last() with { Applies = answers.Any(answer => answer.Applies), Outdated = true }
                : answers.Last();
        }).ToList();
    }

    /// <summary>An area merged into another, which takes over its tasks and keeps its own name and description.</summary>
    static Merge MergeArea(Store store, Area deleted, Area replacement)
    {
        var tasks = store.ReferrersOf(deleted.Id).Select(referrer => store.Tasks.GetValueOrDefault(referrer)).OfType<UserTask>().Where(task => task.AreaId == deleted.Id).ToList();
        return new Merge([.. tasks.Select(task => task with { AreaId = replacement.Id })], [],
            tasks.Count == 0 ? "it had no tasks" : $"{Tools.Count(tasks.Count, "task")} {(tasks.Count == 1 ? "belongs" : "belong")} to it now", null);
    }

    /// <summary>A tag merged into another: every statement and task carrying it carries the replacement, a judgment of tags the merge makes.</summary>
    static Merge MergeTag(Store store, Tag deleted, Tag replacement, Stamp stamp)
    {
        if (deleted.Protects is not null || replacement.Protects is not null)
            return MergeKind(store, deleted, replacement, stamp);
        var written = new List<object>();
        // A tag that was a kind of protection once is also named by the answers for it, which no tag for a topic takes over.
        foreach (var statement in store.ReferrersOf(deleted.Id).Where(store.Statements.ContainsKey).Select(referrer => store.Statements[referrer]).Where(statement => statement.Tags.Contains(deleted.Id)).ToList())
        {
            var tags = statement.Tags.Select(tag => tag == deleted.Id ? replacement.Id : tag).Distinct(StringComparer.Ordinal).ToList();
            written.Add(statement with { Tags = tags, TagsJudged = stamp });
        }
        int statements = written.Count;
        foreach (var task in store.ReferrersOf(deleted.Id).Select(referrer => store.Tasks.GetValueOrDefault(referrer)).OfType<UserTask>().Where(task => task.Tags.Contains(deleted.Id)).ToList())
            written.Add(task with { Tags = Replaced(task.Tags, deleted.Id, replacement.Id), TagsJudged = stamp });
        var carrying = new List<string>();
        if (statements > 0)
            carrying.Add(Tools.Count(statements, "statement"));
        if (written.Count > statements)
            carrying.Add(Tools.Count(written.Count - statements, "task"));
        string summary = written.Count == 0 ? "nothing carried it" : $"{string.Join(" and ", carrying)} {(written.Count == 1 ? "carries" : "carry")} it now";
        return new Merge(written, [], summary, null);
    }

    /// <summary>
    /// A kind of protection merged into another, which covers what both did: it applies where
    /// either applied, does not apply where neither did, and is open wherever one of them was.
    /// </summary>
    static Merge MergeKind(Store store, Tag deleted, Tag replacement, Stamp stamp)
    {
        if (deleted.Protects is null || replacement.Protects is null)
            return Merge.Refused($"Of {deleted.Id} {deleted.Name} and {replacement.Id} {replacement.Name} only one is a kind of protection, so neither can take the other's place.");
        // An address admitted to the replacement alone would show at once what the deleted kind hides from it.
        var showing = store.Settings.Applications.Select(application => (Address: $"/mcp/{application.Key}", Kinds: application.Value))
            .Prepend((Address: "/mcp", Kinds: store.Settings.Mcp ?? []))
            .Where(address => address.Kinds.Contains(replacement.Id) && !address.Kinds.Contains(deleted.Id))
            .Select(address => address.Address).ToList();
        if (showing.Count > 0)
            return Merge.Refused($"{Tools.Listed(showing)} {(showing.Count == 1 ? "is" : "are")} admitted to {replacement.Name} and not to {deleted.Name}, so the merge would show there what {deleted.Name} hides. Ask the user, who sets in the web view's settings what each address may see.");
        int protects = 0;
        IReadOnlyList<ProtectionAnswer>? Merged(IReadOnlyList<ProtectionAnswer> answers)
        {
            var open = store.OpenKinds(answers);
            var from = answers.FirstOrDefault(answer => answer.Kind == deleted.Id);
            var to = answers.FirstOrDefault(answer => answer.Kind == replacement.Id);
            bool fromCounts = from is not null && !open.Contains(deleted.Id), toCounts = to is not null && !open.Contains(replacement.Id);
            var merged = (fromCounts && from!.Applies) || (toCounts && to!.Applies) ? toCounts && to!.Applies ? to : new ProtectionAnswer(replacement.Id, true, false, stamp)
                : fromCounts && toCounts ? to
                : (from ?? to) is null ? null
                : new ProtectionAnswer(replacement.Id, from is { Applies: true } || to is { Applies: true }, true, stamp);
            protects += merged is { Applies: true, Outdated: false } ? 1 : 0;
            if (merged == to && from is not { Applies: true })
                return null;
            return [.. answers.Where(answer => answer != from && answer != to), .. merged is null ? Array.Empty<ProtectionAnswer>() : [merged]];
        }
        var written = new List<object>();
        foreach (object entry in store.Protected())
        {
            if (Merged(Store.ProtectionOf(entry)) is { } answers)
                written.Add(Store.WithProtection(entry, answers));
        }
        return new Merge(written, [], $"it applies to {protects:N0} {(protects == 1 ? "entry" : "entries")} now", null);
    }

    /// <summary>
    /// A term merged into another: the replacement takes over the deleted term's name and other
    /// names as other names of its own, after its own, a change of its names that the merge records
    /// as described. No two names of the store come to the same search words, so neither do they.
    /// </summary>
    static Merge MergeTerm(Term deleted, Term replacement, Stamp stamp)
    {
        var names = replacement.Names.Concat(deleted.AllNames).ToList();
        return new Merge([replacement with { Names = names, Described = stamp }], [], $"{Tools.Count(deleted.AllNames.Count, "name")} taken over", null);
    }

    /// <summary>
    /// Evidence in which the replacement takes the deleted entry's place, judged by the merge, at
    /// the replacement's present version as of the merge; where the list names the replacement
    /// already, the deleted entry's line goes and the replacement's own stays.
    /// </summary>
    static List<Evidence> Repointed(Store store, IReadOnlyList<Evidence> evidence, string deleted, string replacement, Stamp stamp)
    {
        bool holds = evidence.Any(item => item.Id == replacement);
        return evidence
            .Where(item => item.Id != deleted || !holds)
            .Select(item => item.Id == deleted ? new Evidence(replacement, store.VersionOf(replacement)!.Value, stamp.At, item.Derivation, item.Relation, stamp) : item)
            .ToList();
    }

    /// <summary>A line such as 1 page and 1 statement point at it now, or what <paramref name="nothing"/> says where none does.</summary>
    static string PointAt(List<string> parts, int count, string nothing = "") =>
        parts.Count == 0 ? nothing : $"{string.Join(" and ", parts)} {(count == 1 ? "points" : "point")} at it now";

    /// <summary>An entry as an answer names it: its identifier, with its title or name where it has one.</summary>
    internal static string Label(object entry) => entry switch
    {
        Source source => $"{source.Id} {source.Title}",
        Origin origin => $"{origin.Id} {origin.Title}",
        Tag tag => $"{tag.Id} {tag.Name}",
        Term term => $"{term.Id} {term.Name}",
        Page page => $"{page.Id} {page.Title}",
        UserTask task => TaskText.Named(task),
        Attachment attachment => $"{attachment.Id} {attachment.Name}",
        Area area => $"{area.Id} {area.Name}",
        _ => Store.IdOf(entry),
    };

    /// <summary>What a merge writes, which statements it may mark, what its answer says, or why it is refused.</summary>
    sealed record Merge(List<object> Written, List<string> Marked, string Summary, CallToolResult? Refusal)
    {
        public static Merge Refused(string reason) => new([], [], "", Tools.Refuse(reason));
    }
}
