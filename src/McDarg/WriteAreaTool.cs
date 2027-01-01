using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool write_area. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class WriteAreaTool
{
    public const string Description = """
        Creates an area or changes it. An area is a group of tasks from which the next one is chosen together, such as a project or a customer; the test is whether two of its tasks should stand side by side at that choice. The user decides which areas there are, so create, rename or merge one only at their word. A store without areas lacks nothing: its tasks are general tasks. What a task is about besides, such as a system or a kind of work, its tags say.

        To create one, leave out id; to change one, pass its id and the sealed value from read with full set. tasks without parameters lists the areas with their descriptions. Every call names your exact model name. description says what belongs to the area and which project or folder works on it, so that other models put tasks into the right one. To merge two areas, use delete with the one kept as replacement, which takes over the tasks.
        """;

    [McpServerTool(Name = "write_area", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WriteArea(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The area to change; left out to create one.")] string? id = null,
        [Description("The area's sealed value; with `id` only.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("The area's name, unique in the store. Required to create.")] string? name = null,
        [Description("What belongs to the area. Required to create.")] string? description = null,
        [Description("The kinds of protection that apply to the area's name and description, by their descriptions; empty where none does. Every other kind counts as not applying. Left out, a new or changed text is not classified.")] List<string>? protection = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            Area? old = null;
            bool anew = false;
            if (id is not null)
            {
                var (entry, faulty, refusal) = Tools.Target(store, seals, id, @sealed, Kind.Area);
                if (refusal is not null)
                    return refusal;
                (old, anew) = ((Area?)entry, faulty);
            }
            else if (@sealed is not null)
                return Tools.Refuse("sealed goes with id, to change an existing area; leave both out to create one.");

            string? newName = name is null ? null : Tools.Clean(name);
            string? newDescription = description is null ? null : Tools.Clean(description);
            if (old is null && newName is null)
                return Tools.Refuse("name is missing, which a new area requires.");
            if (old is null && newDescription is null)
                return Tools.Refuse("description is missing, which a new area requires: it says what belongs to the area, so that models put tasks into the right one.");
            if (old is not null && newName is null && newDescription is null && protection is null)
                return Tools.Refuse("The call changes nothing: give name, description or protection.");
            if (newDescription is { Length: 0 })
                return Tools.Refuse("description is empty, where the text that says what belongs to the area belongs.");
            if (newName is not null)
            {
                if (Tools.OneLineOnly("name", newName) is { } badName)
                    return badName;
                if (newName.Equals(Area.None, StringComparison.OrdinalIgnoreCase))
                    return Tools.Refuse($"{newName} is no name for an area, since it stands for the general tasks. Choose another.");
                if (Ids.KindOf(newName) is not null)
                    return Tools.Refuse($"{newName} has the form of an identifier, by which the tools would look for that entry. Choose another name.");
                // A hidden area holds its name as well, which the refusal then does not say of it.
                if (store.Real.Areas.Values.FirstOrDefault(area => area.Id != id && area.Name.Equals(newName, StringComparison.OrdinalIgnoreCase)) is { } other)
                    return Tools.Refuse(store.IsHidden(other.Id)
                        ? $"This name cannot be given: {other.Id}, which is protected and not shown to this application, stands in its way. Choose another name, or tell the user."
                        : $"The name {other.Name} belongs to {other.Id} already. Use that area, or choose another name.");
            }
            var (applying, unknownKind) = Tools.KindsNamed(store, "protection", protection ?? []);
            if (unknownKind is not null)
                return unknownKind;

            var stamp = Tools.StampOf(server, model);
            bool described = old is null || (newName ?? old.Name) != old.Name || (newDescription ?? old.Description) != old.Description;
            var written = new Area(id ?? Ids.New(Kind.Area, store.Exists), newName ?? old!.Name, described ? stamp : old!.Described, newDescription ?? old!.Description)
            {
                Protection = old is null ? [] : described ? Tools.Outdated(old.Protection) : old.Protection,
            };
            if (protection is not null)
                written = written with { Protection = Tools.Classified(store, written.Protection, applying, stamp) };
            if (written == old)
                return Tools.Answer($"{written.Id} {written.Name} unchanged, sealed {Tools.SealOf(store, seals, written.Id)}");
            var change = new Change(store, stamp);
            change.Put(written);
            change.Commit();
            string done = old is not null ? "changed" : anew ? "written anew" : "created";
            return Tools.Answer($"{written.Id} {written.Name} {done}, sealed {Tools.SealOf(store, seals, written.Id)}{Tools.OpenLine(store, written.Protection)}");
        });
}
