using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool write_tag. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class WriteTagTool
{
    public const string Description = """
        Creates a tag or changes it. Tags say what a statement is about, such as a topic, and narrow a search. With protects, a tag is a kind of protection instead, such as customer data: applications the user did not admit to it see only entries judged not to fall under it. The user decides which kinds there are. To create one, leave out id; to change one, pass its id and the sealed value from reading it in the full form. Every call names your exact model name.

        name is the tag's name, unique in the store, in lowercase. description tells models when to assign the tag; other models assign it by this text, so make it precise. Search with kind tag first: create a tag only where no listed tag fits. Renaming a tag is a change of its name; merging two tags is delete with the tag kept as replacement.
        """;

    [McpServerTool(Name = "write_tag", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WriteTag(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The tag to change; left out to create one.")] string? id = null,
        [Description("The tag's sealed value; with `id` only.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("The tag's name. Required to create.")] string? name = null,
        [Description("When to assign the tag. Required to create.")] string? description = null,
        [Description("The tag is a kind of protection; false makes a kind a plain tag again. Only at the user's word.")] bool? protects = null,
        [Description("With a kind's new `description`: whether the kind covers more than before, which opens it for every entry.")] bool? covers_more = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            Tag? old = null;
            bool anew = false;
            if (id is not null)
            {
                var (entry, faulty, refusal) = Tools.Target(store, seals, id, @sealed, Kind.Tag);
                if (refusal is not null)
                    return refusal;
                (old, anew) = ((Tag?)entry, faulty);
            }
            else if (@sealed is not null)
                return Tools.Refuse("sealed goes with id, to change an existing tag; leave both out to create one.");

            string? newName = name is null ? null : Tools.Clean(name);
            string? newDescription = description is null ? null : Tools.Clean(description);
            if (old is null && newName is null)
                return Tools.Refuse("name is missing, which a new tag requires.");
            if (old is null && newDescription is null)
                return Tools.Refuse("description is missing, which a new tag requires: it tells models when to assign the tag.");
            if (old is not null && newName is null && newDescription is null && protects is null)
                return Tools.Refuse("The call changes nothing: give name, description or protects.");
            bool isKind = old?.Protects is not null, becomesKind = protects == true && !isKind;
            if (becomesKind && store.Statements.Values.Count(statement => statement.Tags.Contains(id ?? "")) + store.Tasks.Values.Count(task => task.Tags.Contains(id ?? "")) is > 0 and var carrying)
                return Tools.Refuse($"{(carrying == 1 ? "1 entry carries" : $"{carrying:N0} entries carry")} {id} as a tag for a topic, which a kind of protection is not. Create a kind of its own, and classify the entries under this tag with classify.");
            if (anew && protects is null && store.IsKind(id!))
                return Tools.Refuse($"{id} is faulty and may be a kind of protection, so the call that writes it anew says with protects whether it is one. true keeps hiding what it protected, until each entry is classified for it again; false, only at the user's word, shows it.");
            bool described = newDescription is not null && newDescription != old?.Description;
            if (isKind && described && protects != false && covers_more is null)
                return Tools.Refuse($"{id} is a kind of protection, so a new description says with covers_more whether the kind covers more than before. true opens the kind for every entry, since none was judged for what is new; false keeps their answers.");
            if (covers_more is not null && !(isKind && described && protects != false))
                return Tools.Refuse("covers_more goes with a new description of a kind of protection; leave it out.");
            if (newName is not null)
            {
                if (Tools.OneLineOnly("name", newName) is { } refusal)
                    return refusal;
                if (newName != newName.ToLowerInvariant())
                    return Tools.Refuse($"name is {newName}, where a name in lowercase belongs, such as {newName.ToLowerInvariant()}.");
                if (store.Tags.Values.FirstOrDefault(tag => tag.Name == newName && tag.Id != id) is { } other)
                    return Tools.Refuse($"The name {newName} belongs to {other.Id} already. Assign that tag, or choose another name.");
                // The name in a faulty tag's file counts as well, or both tags would be faulty at the next start.
                if (store.FaultyTagNames.Where(pair => pair.Value == newName && pair.Key != id).Select(pair => pair.Key).Order(StringComparer.Ordinal).FirstOrDefault() is { } faulty)
                    return Tools.Refuse($"The name {newName} belongs to {faulty} as well, whose file is faulty. Choose another name, or write {faulty} anew with another name first.");
            }
            if (newDescription is { Length: 0 })
                return Tools.Refuse("description is empty, where the text that tells models when to assign the tag belongs.");

            var stamp = Tools.StampOf(server, model);
            var tag = old is null
                ? new Tag(id ?? Ids.New(Kind.Tag, store.Exists), newName!, stamp, newDescription!, protects == true ? stamp : null)
                : old with
                {
                    Name = newName ?? old.Name,
                    Described = newDescription is not null && newDescription != old.Description ? stamp : old.Described,
                    Description = newDescription ?? old.Description,
                    Protects = protects == false ? null : becomesKind || covers_more == true ? stamp : old.Protects,
                };
            if (tag == old)
                return Tools.Answer($"{tag.Id} {tag.Name} unchanged, sealed {Tools.SealOf(store, seals, tag.Id)}");
            var change = new Change(store, stamp);
            change.Put(tag);
            change.Commit();
            string done = old is not null ? "changed" : anew ? "written anew" : "created";
            int entries = store.Real.Protected().Count();
            string kind = tag.Protects == stamp && entries > 0 ? $"\nIt is open for {(entries == 1 ? "1 entry" : $"{entries:N0} entries")}, which applications not admitted to it do not see until classified for it; work them off with waiting_work and classify"
                : isKind && tag.Protects is null ? "\nIt is no kind of protection any more, so it hides nothing"
                : "";
            return Tools.Answer($"{tag.Id} {tag.Name} {done}, sealed {Tools.SealOf(store, seals, tag.Id)}{kind}");
        });
}
