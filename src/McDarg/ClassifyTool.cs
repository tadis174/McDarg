using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool classify. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class ClassifyTool
{
    // How many entries the answer names by identifier before it counts the rest.
    const int Named = 50;

    public const string Description = """
        Records for many entries at once which kinds of protection apply to them, where the store has any; search with kind tag shows them. Applications the user did not admit to a kind see only what is judged not to fall under it, so an entry stays hidden from them until it is classified. Every call names your exact model name.

        Judge each entry by its own content against the description of each kind, not by what it rests on; a source or an attachment by its title or name, its description and its content, a task by its title, its summary and its history. Read what you classify first, and where you are in doubt, ask the user, since what an application has read cannot be taken back.

        entries names statements, sources, tasks, attachments and areas by their identifiers. A page or a section stands for its statements, a tag for the statements and tasks carrying it, an origin for its sources, and the word all for the whole store; area names an area whose tasks to classify. Entries named in such a way get answers only for kinds still open for them. Name all only at the user's word, such as that the store holds nothing of a new kind.

        applies lists the kinds that apply to every one of the entries, so classify entries that differ in separate calls. does_not_apply lists those that do not; left out, every other kind of the store counts as not applying. Give it where you judged only some kinds, such as a new one: a kind named in neither keeps its answer.
        """;

    [McpServerTool(Name = "classify", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult Classify(
        DataFolder data,
        Viewer viewer,
        McpServer server,
        [Description("The kinds of protection that apply to each entry, by name or identifier; empty where none does.")] List<string> applies,
        [Description("Statements, sources, tasks, attachments and areas, or pages, sections, tags and origins that stand for theirs, by identifier; or the word all. Left out only with area.")] List<string>? entries = null,
        [Description("An area whose tasks to classify, by its name or its identifier; none for the general tasks.")] string? area = null,
        [Description("The kinds that do not apply. Left out, every other kind of the store.")] List<string>? does_not_apply = null,
        [Description("Required.")] string? model = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            if (store.KindsInUse.Count == 0)
                return Tools.Refuse("The store has no kinds of protection, so there is nothing to classify. The user decides on them; write_tag with protects creates one.");
            if (area is null && entries is null or [])
                return Tools.Refuse("entries is missing or empty; name the entries to classify, or an area whose tasks to classify.");
            var (applying, badApplies) = Tools.KindsNamed(store, "applies", applies);
            if (badApplies is not null)
                return badApplies;
            var (not, badNot) = Tools.KindsNamed(store, "does_not_apply", does_not_apply ?? []);
            if (badNot is not null)
                return badNot;
            if (applying.Intersect(not, StringComparer.Ordinal).FirstOrDefault() is { } both)
                return Tools.Refuse($"{store.Tags[both].Name} stands in applies and in does_not_apply.");
            if (does_not_apply is not null && applying.Count + not.Count == 0)
                return Tools.Refuse("applies and does_not_apply name no kind; name the kinds you judged, or leave does_not_apply out to judge every kind.");
            var judged = does_not_apply is null ? store.KindsInUse.Select(kind => kind.Id).ToList() : [.. applying, .. not];

            // Each entry with whether the call names it itself, which replaces the answers it has.
            var chosen = new Dictionary<string, bool>(StringComparer.Ordinal);
            int hidden = 0;
            if (area is not null)
            {
                var (areaId, refusal) = TaskText.AreaNamed(store, "area", area);
                if (refusal is not null)
                    return refusal;
                foreach (var task in store.Tasks.Values.Where(task => task.AreaId == areaId))
                {
                    if (store.IsHidden(task.Id))
                        hidden++;
                    else
                        chosen[task.Id] = false;
                }
            }
            foreach (string entry in entries ?? [])
            {
                if (Store.IsClassified(entry ?? "") && store.Entry(entry!) is not null)
                {
                    if (store.Locked(entry!) is { } locked)
                        return Tools.Refuse(locked);
                    chosen[entry!] = true;
                    continue;
                }
                IEnumerable<string>? members = entry == "all" ? store.Protected().Select(Store.IdOf)
                    : store.Pages.TryGetValue(entry ?? "", out var page) ? page.Sections.SelectMany(section => section.Statements)
                    : store.Sections.TryGetValue(entry ?? "", out var place) ? place.Section.Statements
                    : store.Tags.ContainsKey(entry ?? "") ? store.ReferrersOf(entry!).Where(id => store.Entry(id) switch { Statement statement => statement.Tags.Contains(entry!), UserTask task => task.Tags.Contains(entry!), _ => false })
                    : store.Origins.ContainsKey(entry ?? "") ? store.ReferrersOf(entry!).Where(id => store.Sources.TryGetValue(id, out var source) && source.OriginId == entry)
                    : null;
                if (members is null)
                    return store.Faulty.ContainsKey(entry ?? "")
                        ? Tools.Refuse($"{entry} is faulty; repair it before you classify it.")
                        : Tools.Refuse($"entries holds {entry}, where the identifier of a statement, a source, a task, an attachment, an area, a page, a section, a tag or an origin of the store belongs, or the word all.");
                foreach (string member in members.Distinct(StringComparer.Ordinal))
                {
                    if (store.IsHidden(member))
                        hidden++;
                    else if (Store.IsClassified(member) && store.Entry(member) is not null)
                        chosen.TryAdd(member, false);
                }
            }

            var stamp = Tools.StampOf(server, model);
            var change = new Change(store, stamp);
            var written = new List<string>();
            IReadOnlyList<ProtectionAnswer>? Answered(string id, IReadOnlyList<ProtectionAnswer> before)
            {
                var kinds = chosen[id] ? judged : judged.Intersect(store.OpenKinds(before), StringComparer.Ordinal).ToList();
                if (kinds.Count == 0)
                    return null;
                written.Add(id);
                return
                [
                    .. before.Where(answer => !kinds.Contains(answer.Kind)),
                    .. kinds.Select(kind => new ProtectionAnswer(kind, applying.Contains(kind), false, stamp)),
                ];
            }
            foreach (string id in chosen.Keys.Order(StringComparer.Ordinal))
            {
                object present = store.Entry(id)!;
                if (Answered(id, Store.ProtectionOf(present)) is { } answers)
                    change.Put(Store.WithProtection(present, answers));
            }
            string unseen = hidden == 0 ? "" : $"\n{hidden:N0} more {(hidden == 1 ? "is" : "are")} protected and not shown to this application, and stay as they were";
            if (written.Count == 0)
                return Tools.Answer($"Nothing to classify: no kind the call judges is open for the entries it names{unseen}");
            string name = change.Commit();

            var answer = new StringBuilder($"{written.Count:N0} {(written.Count == 1 ? "entry" : "entries")} classified: ");
            answer.Append(applying.Count == 0 ? "no kind judged applies" : $"{Tools.Listed(applying.Select(kind => store.Tags[kind].Name).ToList())} {(applying.Count == 1 ? "applies" : "apply")}");
            if (chosen.Count > written.Count)
                answer.Append($"; {chosen.Count - written.Count:N0} had an answer already");
            var open = written.Where(id => store.OpenKinds(Store.ProtectionOf(store.Real.Entry(id))).Count > 0).ToList();
            if (open.Count > 0)
                answer.Append($"\n{open.Count:N0} of them {(open.Count == 1 ? "is" : "are")} still open for another kind: {string.Join(", ", open.Take(Named))}{(open.Count > Named ? $" and {open.Count - Named:N0} more" : "")}");
            answer.Append(unseen);
            answer.Append($"\nChange {name}");
            return Tools.Answer(answer.ToString());
        });
}
