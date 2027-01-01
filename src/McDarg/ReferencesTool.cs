using System.ComponentModel;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool references. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class ReferencesTool
{
    public const string Description = """
        Lists what refers to an entry directly, grouped by kind: the statements that rest on a source or a statement or contradict it, the pages that hold a statement or link to a page or a section, the sources of an origin, the files of a copy made of several files and the sources that a source replaces, the statements and tasks that carry a tag, the entries a kind of protection applies to, and the tasks that refer to an entry, wait for a task or belong to an area, and a task's attachments. Each appears with identifier and title or text. The answer names the total first.

        Before you delete an entry, resolve every reference this tool lists: the server refuses to delete an entry that anything refers to, unless you name a replacement. Indirect references, entries that build on the entry over several steps, are not listed; once the entry really changes, the server marks what rests on it for a check.
        """;

    [McpServerTool(Name = "references", ReadOnly = true, OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult References(
        DataFolder data,
        Viewer viewer,
        [Description("The entry whose references to list.")] string id,
        [Description("Default 20.")] int limit = 20) =>
        Tools.Reading(data, viewer, store =>
        {
            if (limit < 1)
                return Tools.Refuse($"limit is {limit}, where a whole number from 1 on belongs.");
            if (NameOf(store, id) is not { } name)
                return Ids.KindOf(id) is null
                    ? Tools.Refuse($"id is {id}, where an entry's identifier belongs, such as src-9w4k2m7q.")
                    : Tools.Refuse($"{id} is no entry of the store. Search for it, or check the identifier.");

            var groups = Groups(store, id);
            int total = groups.SelectMany(group => group.Lines).Select(line => line.Referrer).Distinct(StringComparer.Ordinal).Count();
            var answer = new StringBuilder($"{Tools.Count(total, "reference")} to {name}");
            var shown = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (heading, lines) in groups)
            {
                bool headed = false;
                foreach (var (referrer, text) in lines)
                {
                    // An entry counts once, though it may stand on several lines, such as a page holding a statement twice.
                    if (!shown.Contains(referrer) && shown.Count >= limit)
                        continue;
                    shown.Add(referrer);
                    if (!headed)
                        answer.Append('\n').Append(heading).Append(':');
                    headed = true;
                    answer.Append("\n- ").Append(text);
                }
            }
            if (total > shown.Count)
                answer.Append($"\n{total - shown.Count:N0} more; raise limit to see them");
            return Tools.Answer(Tools.Fitted(answer.ToString(), "lower limit to see a part of them"));
        });

    /// <summary>What the answer calls the entry, with its identifier: its title, a statement's text, a section's page and heading.</summary>
    static string? NameOf(Store store, string id)
    {
        if (store.Faulty.ContainsKey(id))
            return $"{id}, which is faulty";
        return store.Entry(id) switch
        {
            Statement statement => $"\"{Tools.OneLine(store, statement.Text)}\" ({id})",
            Source source => $"{source.Title} ({id})",
            Origin origin => $"{origin.Title} ({id})",
            Tag tag => $"{tag.Name} ({id})",
            Term term => $"{term.Name} ({id})",
            Page page => $"{page.Title} ({id})",
            ReadingText reading => $"the reading text of {reading.Of} ({id})",
            UserTask => TaskText.Named(store, id),
            Attachment attachment => $"{attachment.Name} ({id})",
            Area area => $"{area.Name} ({id})",
            _ => store.Sections.TryGetValue(id, out var place) ? $"{place.Page.Title} › {place.Section.Heading} ({id})"
                : store.FaultySections.Values.Any(sections => sections.Contains(id)) ? $"{id}, a section of a faulty page"
                : null,
        };
    }

    /// <summary>
    /// The entries in use that name the entry, grouped by kind, each line with the entry that
    /// refers. A page counts the links to its sections, since they keep it from being deleted too.
    /// </summary>
    internal static List<(string Heading, List<(string Referrer, string Text)> Lines)> Groups(Store store, string id)
    {
        // An entry never counts as referring to itself, such as a page that links to itself, which goes with it.
        var referrers = store.ReferrersOf(id).Where(referrer => referrer != id).ToList();
        var statements = referrers.Where(store.Statements.ContainsKey).Select(referrer => store.Statements[referrer]).OrderBy(statement => statement.Id, StringComparer.Ordinal).ToList();
        var pages = referrers.Where(store.Pages.ContainsKey).Select(referrer => store.Pages[referrer]).OrderBy(page => page.Title, StringComparer.OrdinalIgnoreCase).ThenBy(page => page.Id, StringComparer.Ordinal).ToList();
        var sources = referrers.Where(store.Sources.ContainsKey).Select(referrer => store.Sources[referrer]).OrderBy(source => source.Title, StringComparer.OrdinalIgnoreCase).ThenBy(source => source.Id, StringComparer.Ordinal).ToList();

        // A task the address hides is named all the same, as a statement is, by its identifier alone.
        var tasks = referrers.Where(store.Tasks.ContainsKey).Select(referrer => store.Tasks[referrer]).OrderBy(task => task.Number).ToList();
        var attachments = referrers.Where(store.Attachments.ContainsKey).Select(referrer => store.Attachments[referrer]).OrderBy(attachment => attachment.Added.At).ThenBy(attachment => attachment.Id, StringComparer.Ordinal).ToList();
        (string, string) Line(UserTask task) => (task.Id, TaskText.Named(store, task.Id));

        var groups = new List<(string, List<(string, string)>)>();
        void Add(string heading, IEnumerable<(string Referrer, string Text)> lines)
        {
            var list = lines.ToList();
            if (list.Count > 0)
                groups.Add((heading, list));
        }

        string Text(Statement statement) => $"{statement.Id} {Tools.OneLine(store, statement.Text)}";
        IEnumerable<(string, string)> Resting(string relation) => statements
            .SelectMany(statement => statement.Evidence.Where(evidence => evidence.Id == id && evidence.Relation == relation)
                .Select(evidence => (statement.Id, $"{Text(statement)} ({evidence.Derivation}, {evidence.Relation})")));
        Add("Statements resting on it", Resting("supports"));
        Add("Statements it contradicts", Resting("contradicts"));
        Add("Statements carrying it", statements.Where(statement => statement.Tags.Contains(id)).Select(statement => (statement.Id, Text(statement))));
        if (store.Tags.TryGetValue(id, out var kind) && kind.Protects is not null)
        {
            bool Protects(IReadOnlyList<ProtectionAnswer> answers) => answers.Any(answer => answer.Kind == id && answer.Applies);
            Add("Statements it protects", statements.Where(statement => Protects(statement.Protection)).Select(statement => (statement.Id, Text(statement))));
            Add("Sources it protects", sources.Where(source => Protects(source.Protection)).Select(source => (source.Id, $"{source.Id} {source.Title}")));
            Add("Tasks it protects", tasks.Where(task => Protects(task.Protection)).Select(Line));
            Add("Attachments it protects", attachments.Where(attachment => Protects(attachment.Protection)).Select(attachment => (attachment.Id, $"{attachment.Id} {attachment.Name}")));
            Add("Areas it protects", referrers.Select(referrer => store.Areas.GetValueOrDefault(referrer)).OfType<Area>().Where(area => Protects(area.Protection))
                .OrderBy(area => area.Name, StringComparer.OrdinalIgnoreCase).Select(area => (area.Id, $"{area.Id} {area.Name}")));
        }
        Add("Tasks waiting for it", tasks.Where(task => task.Rests?.Tasks.Contains(id) == true).Select(Line));
        Add("Tasks referring to it", tasks.Where(task => task.RefersTo.Contains(id)).Select(Line));
        Add("Tasks carrying it", tasks.Where(task => task.Tags.Contains(id)).Select(Line));
        Add("Tasks of it", tasks.Where(task => task.AreaId == id).Select(Line));
        Add(OwnAttachments, attachments.Where(attachment => attachment.Of == id).Select(attachment => (attachment.Id, $"{attachment.Id} {attachment.Name}")));
        Add("Pages holding it", pages.SelectMany(page => page.Sections.Where(section => section.Statements.Contains(id))
            .Select(section => (page.Id, $"{page.Id} {page.Title} › {section.Heading} ({section.Id})"))));
        Add("Pages linking to it", pages.Where(page => page.Links.Contains(id)).Select(page => (page.Id, $"{page.Id} {page.Title}")));
        Add("Its reading text, which goes with it", referrers.Where(store.Texts.ContainsKey).Order(StringComparer.Ordinal).Select(referrer => (referrer, referrer)));
        Add("Sources of it", sources.Where(source => source.OriginId == id).Select(source => (source.Id, $"{source.Id} {source.Title}")));
        Add("Files of it", sources.Where(source => source.PartOf == id).Select(source => (source.Id, $"{source.Id} {source.Title}, path {source.PathWithin}")));
        Add("Sources it replaces", sources.Where(source => source.ReplacedBy?.Id == id).Select(source => (source.Id, $"{source.Id} {source.Title}")));

        var ownSections = store.Pages.TryGetValue(id, out var target) ? target.Sections.Select(section => section.Id)
            : store.FaultySections.GetValueOrDefault(id) ?? [];
        Add("Pages linking to its sections", ownSections
            .SelectMany(section => store.ReferrersOf(section).Where(referrer => referrer != id && store.Pages.ContainsKey(referrer))
                .Select(referrer => (Page: store.Pages[referrer], Section: section)))
            .OrderBy(link => link.Page.Title, StringComparer.OrdinalIgnoreCase).ThenBy(link => link.Page.Id, StringComparer.Ordinal)
            .Select(link => (link.Page.Id, $"{link.Page.Id} {link.Page.Title}, to {SectionName(store, link.Section)}")));
        return groups;
    }

    /// <summary>The heading over a task's attachments, which go with the task and keep it from nothing.</summary>
    const string OwnAttachments = "Its attachments, which go with it";

    static string SectionName(Store store, string section) =>
        store.Sections.TryGetValue(section, out var place) ? $"{place.Section.Heading} ({section})" : section;
}
