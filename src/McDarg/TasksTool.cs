using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Text;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool tasks. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class TasksTool
{
    public const string Description = """
        Lists tasks: what the user or an AI application has to do. Call it to answer what is up, to choose the next task or to see what waits. To find out what there is on a topic, in knowledge and tasks alike, use search instead, and search with kind task before you create a task, to see whether it exists.

        A task is up when there is something to do now. It rests while it waits for a day, its rhythm or an event, and has ended when it is done or discarded. A proposal is no task yet: a model found it, and the user has not decided on it.

        In a project whose instructions name an area, answer what is up with that area; without parameters, tasks gives an overview of all areas: first the tasks with a deadline that are up, the nearest first, then what came up again on its day or by its rhythm, then each area with its identifier, its description and its next task, the area longest without work first. An area is a group of tasks from which the next one is chosen together, such as a project; a task without one is a general task, listed with area none.

        With area alone, it gives what the choice of the next task needs: the area's tasks that are up, in the order of the choice, its proposals, and what is due in other areas. That order is the nearest deadline, then what has been begun, then the higher priority, then what has been up longest. Recommend the first, or another and say why; where your instructions set an order of their own, it applies. Put the proposals to the user as well, and say what is due elsewhere: the user takes it up there or names a day until which it rests.

        With state, tag or text, it lists the tasks that match, in the area given or in all, and nothing else: up in the order of the choice, resting ones by the day they come up, ended ones the latest first. text finds a passage letter for letter, such as a file's name, to gather the tasks that concern the same file; the answer also says how many proposals hold it.

        Times stand in UTC, with the day meant and its time zone in brackets; tell the user the day. The first line gives the present time.
        """;

    [McpServerTool(Name = "tasks", ReadOnly = true, OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult Tasks(
        DataFolder data,
        Viewer viewer,
        [Description("Only tasks of this area, by its name or its identifier; none for the general tasks.")] string? area = null,
        [Description("Only tasks in this state; open stands for up and resting. Default up, and with text open."), AllowedValues("up", "resting", "open", "ended", "proposal")] string? state = null,
        [Description("Only tasks that carry this tag, by its name or its identifier, or to which this kind of protection applies.")] string? tag = null,
        [Description("Only tasks whose title, summary or history holds this text, letter for letter but for case.")] string? text = null,
        [Description("The most tasks a list shows. Default 20.")] int limit = 20) =>
        Tools.Reading(data, viewer, store =>
        {
            if (limit < 1)
                return Tools.Refuse($"limit is {limit}, where a whole number from 1 on belongs.");
            string? areaId = null;
            if (area is not null)
            {
                (areaId, var refusal) = TaskText.AreaNamed(store, "area", area);
                if (refusal is not null)
                    return refusal;
            }
            string? tagId = null;
            if (tag is not null)
            {
                (tagId, var refusal) = Tools.TagOf(store, "tag", tag, "a list narrows by it", writing: false);
                if (refusal is not null)
                    return refusal;
            }
            // A passage is compared as it stands, so only its line breaks are made those of the files.
            text = text?.ReplaceLineEndings("\n");
            if (text is not null && text.Trim().Length == 0)
                return Tools.Refuse("text is empty, where a passage the tasks hold belongs, such as a file's name.");

            var now = Clock.Now();
            var all = store.Tasks.Values.Where(task => !store.IsHidden(task.Id)).Select(task => (Task: task, Standing: store.StandingOf(task, now))).ToList();
            string answer = state is not null || tag is not null || text is not null
                ? Matching(store, all, area is not null, areaId, state, tagId, text, limit)
                : area is not null ? Choice(store, all, areaId, limit)
                : Overview(store, all, limit);
            return Tools.Answer(Tools.Fitted($"Now {Clock.Minute(now)}. {answer}", "lower limit or narrow the list"));
        });

    static string Line(Store store, UserTask task, TaskStanding standing, bool state = false, bool area = false) =>
        $"{TaskText.Named(task)}{(area ? $", {TaskText.AreaName(store, task.AreaId)}" : "")}{TaskText.InList(store, task, standing, state)}";

    static void Append(StringBuilder answer, IReadOnlyList<string> lines, int limit)
    {
        foreach (string line in lines.Take(limit))
            answer.Append('\n').Append(line);
        if (lines.Count > limit)
            answer.Append($"\n{lines.Count - limit:N0} more; raise limit to see them");
    }

    static string Scope(Store store, string? areaId) => areaId is null ? "General tasks" : TaskText.AreaName(store, areaId);

    /// <summary>The tasks that match, in the area given or in all, and how many proposals hold a passage of text.</summary>
    static string Matching(Store store, List<(UserTask Task, TaskStanding Standing)> all, bool inArea, string? areaId, string? state, string? tag, string? text, int limit)
    {
        bool InTitleOrSummary(UserTask task) => text is null || task.Title.Contains(text, StringComparison.OrdinalIgnoreCase) || task.Summary.Contains(text, StringComparison.OrdinalIgnoreCase);
        var matching = all
            .Where(pair => !inArea || pair.Task.AreaId == areaId)
            .Where(pair => tag is null || (store.IsKind(tag) ? pair.Task.Protection.Any(answer => answer.Kind == tag && answer.Applies) && !store.OpenKinds(pair.Task.Protection).Contains(tag) : pair.Task.Tags.Contains(tag)))
            .Where(pair => InTitleOrSummary(pair.Task) || pair.Task.History.Any(entry => entry.Text.Contains(text!, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        state ??= text is null ? "up" : "open";
        IEnumerable<(UserTask Task, TaskStanding Standing)> In(TaskState wanted) => matching.Where(pair => pair.Standing.State == wanted);
        var up = TaskText.InOrderOfChoice(In(TaskState.Up));
        var resting = In(TaskState.Resting).OrderBy(pair => pair.Standing.UpAt ?? DateTime.MaxValue).ThenBy(pair => pair.Task.Number);
        var listed = (state switch
        {
            "up" => up,
            "resting" => resting,
            "open" => up.Concat(resting),
            "ended" => In(TaskState.Ended).OrderByDescending(pair => pair.Standing.Since).ThenBy(pair => pair.Task.Number),
            _ => In(TaskState.Proposal).OrderBy(pair => pair.Task.Number),
        }).ToList();
        string what = state switch { "up" => $"{Tools.Count(listed.Count, "task")} up", "proposal" => Tools.Count(listed.Count, "proposal"), _ => Tools.Count(listed.Count, $"{state} task") };
        var answer = new StringBuilder($"{(inArea ? Scope(store, areaId) : "All areas")}: {what}");
        if (tag is not null)
            answer.Append(store.IsKind(tag) ? $" under {store.Tags[tag].Name}" : $" carrying {store.Tags[tag].Name}");
        if (text is not null)
            answer.Append($" holding \"{text}\"");
        // In a list of one state, the state is plain from its heading; ended ones say when and how.
        Append(answer, listed.Select(pair => Line(store, pair.Task, pair.Standing, state: state is "open" or "ended", area: !inArea)
            + (InTitleOrSummary(pair.Task) ? "" : "; in its history")).ToList(), limit);
        int proposals = In(TaskState.Proposal).Count();
        if (text is not null && state != "proposal" && proposals > 0)
            answer.Append($"\n{Tools.Count(proposals, "proposal")} {(proposals == 1 ? "holds" : "hold")} it as well; state proposal lists {(proposals == 1 ? "it" : "them")}");
        return answer.ToString();
    }

    /// <summary>What the choice of an area's next task needs: its tasks that are up, its proposals, and what is due in other areas.</summary>
    static string Choice(Store store, List<(UserTask Task, TaskStanding Standing)> all, string? areaId, int limit)
    {
        var own = all.Where(pair => pair.Task.AreaId == areaId).ToList();
        var up = TaskText.InOrderOfChoice(own.Where(pair => pair.Standing.State == TaskState.Up)).ToList();
        var proposals = own.Where(pair => pair.Standing.State == TaskState.Proposal).OrderBy(pair => pair.Task.Number).ToList();
        var answer = new StringBuilder($"{Scope(store, areaId)}: {up.Count:N0} up, {own.Count(pair => pair.Standing.State == TaskState.Resting):N0} resting, {Tools.Count(proposals.Count, "proposal")}");
        if (up.Count > 0)
        {
            answer.Append("\nUp, in the order of the choice:");
            Append(answer, up.Select(pair => Line(store, pair.Task, pair.Standing)).ToList(), limit);
        }
        if (proposals.Count > 0)
        {
            answer.Append("\nProposals, for the user to decide on:");
            Append(answer, proposals.Select(pair => Line(store, pair.Task, pair.Standing)).ToList(), limit);
        }
        var due = TaskText.InOrderOfChoice(all.Where(pair => pair.Task.AreaId != areaId && pair.Standing.State == TaskState.Up && TaskText.HasDay(pair.Task))).ToList();
        if (due.Count > 0)
            answer.Append($"\nDue in other areas: {Line(store, due[0].Task, due[0].Standing, area: true)}{(due.Count > 1 ? $"; {due.Count - 1:N0} more, which tasks without area shows" : "")}");
        return answer.ToString();
    }

    /// <summary>The overview of all areas: deadlines first, then what came up again, then each area's own next task, the area longest without work first.</summary>
    static string Overview(Store store, List<(UserTask Task, TaskStanding Standing)> all, int limit)
    {
        var up = TaskText.InOrderOfChoice(all.Where(pair => pair.Standing.State == TaskState.Up)).ToList();
        int Count(TaskState state) => all.Count(pair => pair.Standing.State == state);
        var answer = new StringBuilder($"All areas: {up.Count:N0} up, {Count(TaskState.Resting):N0} resting, {Tools.Count(Count(TaskState.Proposal), "proposal")}");
        var deadlines = up.Where(pair => pair.Standing.Due is not null).ToList();
        if (deadlines.Count > 0)
        {
            answer.Append("\nWith a deadline, the nearest first:");
            Append(answer, deadlines.Select(pair => Line(store, pair.Task, pair.Standing, area: true)).ToList(), limit);
        }
        var again = up.Where(pair => pair.Standing.Due is null && TaskText.HasDay(pair.Task)).ToList();
        if (again.Count > 0)
        {
            answer.Append("\nUp again on their day or by their rhythm:");
            Append(answer, again.Select(pair => Line(store, pair.Task, pair.Standing, area: true)).ToList(), limit);
        }

        var byArea = all.ToLookup(pair => pair.Task.AreaId ?? "", StringComparer.Ordinal);
        var areas = TaskText.AreasByLastWork(store, all);
        if (areas.Count > 0)
            answer.Append("\nAreas, the one longest without work first:");
        foreach (string? id in areas)
        {
            var (name, description) = id is null ? ("General tasks (area none)", "")
                : !store.IsHidden(id) && store.Areas.TryGetValue(id, out var area) ? ($"{area.Name} ({id})", Tools.Short(store, area.Description))
                : (TaskText.AreaName(store, id), "");
            var ups = up.Where(pair => pair.Task.AreaId == id).ToList();
            int proposals = byArea[id ?? ""].Count(pair => pair.Standing.State == TaskState.Proposal);
            answer.Append($"\n- {name}{(description.Length > 0 ? $": {description}" : "")}");
            answer.Append($"\n  {(ups.Count == 0 ? "Nothing up" : $"Next: {Line(store, ups[0].Task, ups[0].Standing)}{(ups.Count > 1 ? $"; {ups.Count - 1:N0} more up" : "")}")}{(proposals > 0 ? $"; {Tools.Count(proposals, "proposal")}" : "")}");
        }
        return answer.ToString();
    }
}
