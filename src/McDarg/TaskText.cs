using System.Text;
using ModelContextProtocol.Protocol;

namespace McDarg;

/// <summary>What the tools for tasks share: finding a task or an area by what a client calls it, the order of the choice, and how a task, its days and its state are shown.</summary>
internal static class TaskText
{
    // A list of open periods names this many before it counts the rest.
    public const int PeriodsNamed = 12;

    /// <summary>
    /// The task that <paramref name="value"/> names by its identifier, its number, a former name or
    /// a former name's last part, such as T-7 of Household T-7, where one task alone has it; or the
    /// refusal. A former name is a hidden task's as well as its title, so such a task is found by its
    /// identifier and its number alone, and refused.
    /// </summary>
    public static (UserTask? Task, CallToolResult? Refusal) Find(Store store, string field, string? value)
    {
        string name = Tools.Clean(value ?? "");
        UserTask? found;
        if (Ids.KindOf(name) is { } kind)
        {
            if (kind != Kind.Task)
                return (null, Tools.Refuse($"{field} is {name}, which is {Ids.WithArticle(kind)}, where a task belongs: its identifier, its number or a former name, such as tsk-d4n8x2qm, 12 or Household T-7."));
            if (!store.Tasks.TryGetValue(name, out found))
                return (null, store.IsHidden(name) ? Hidden(name)
                    : store.Faulty.TryGetValue(name, out string? reason) ? Tools.Refuse($"{name} is faulty: {reason} Read it with read and full set to see its file.")
                    : Tools.Refuse($"{name} is no task of the store. Search with kind task, or check the identifier."));
        }
        else if (TaskNumbers.Number(name) is { } number && store.Tasks.Values.FirstOrDefault(task => task.Number == number) is { } numbered)
            found = numbered;
        else
        {
            var visible = store.Tasks.Values.Where(task => !store.IsHidden(task.Id)).ToList();
            var named = name.Length == 0 ? [] : visible.Where(task => task.Names.Any(former => former.Equals(name, StringComparison.OrdinalIgnoreCase))).ToList();
            if (named.Count == 0 && name.Length > 0)
                named = visible.Where(task => task.Names.Any(former => former.EndsWith(" " + name, StringComparison.OrdinalIgnoreCase))).ToList();
            if (named.Count > 1)
            {
                string tasks = Tools.Listed(named.OrderBy(task => task.Number).Select(task =>
                    $"{task.Number} {task.Names.First(former => former.Equals(name, StringComparison.OrdinalIgnoreCase) || former.EndsWith(" " + name, StringComparison.OrdinalIgnoreCase))}").ToList());
                return (null, Tools.Refuse($"{name} is the former name of {(named.Count == 2 ? "two" : $"{named.Count:N0}")} tasks: {tasks}. Name one by its number."));
            }
            if (named.Count == 0)
                return (null, Tools.Refuse($"{field} is {(name.Length == 0 ? "empty" : name)}, which names no task of the store: a task is named by its identifier, its number or a former name, such as tsk-d4n8x2qm, 12 or Household T-7. Search with kind task to find it."));
            found = named[0];
        }
        return store.IsHidden(found.Id) ? (null, Hidden(found.Id)) : (found, null);
    }

    static CallToolResult Hidden(string id) => Tools.Refuse($"{id} is protected and not shown to this application.");

    /// <summary>The identifier of the area that <paramref name="value"/> names by its name or its identifier, or null for the word none; or the refusal.</summary>
    public static (string? Id, CallToolResult? Refusal) AreaNamed(Store store, string field, string value)
    {
        string name = Tools.Clean(value);
        if (name.Equals(Area.None, StringComparison.OrdinalIgnoreCase))
            return (null, null);
        if (Ids.KindOf(name) is null)
        {
            var named = store.Areas.Values.FirstOrDefault(area => !store.IsHidden(area.Id) && area.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (named is not null)
                return (named.Id, null);
            var areas = store.Areas.Values.Where(area => !store.IsHidden(area.Id)).Select(area => area.Name).Order(StringComparer.OrdinalIgnoreCase).ToList();
            return (null, Tools.Refuse($"{field} is {(name.Length == 0 ? "empty" : name)}, which names no area of the store. "
                + (areas.Count == 0 ? "The store has no areas this application sees, so its tasks are general tasks, for which none stands." : $"Its areas: {Tools.Listed(areas)}; none stands for the general tasks.")));
        }
        return store.IsHidden(name) ? (null, Tools.Refuse($"{name} is protected and not shown to this application."))
            : store.Areas.ContainsKey(name) ? (name, null)
            : store.Faulty.ContainsKey(name) && Ids.KindOf(name) == Kind.Area ? (null, Tools.Refuse($"{name} is faulty; repair it before a call names it."))
            : (null, Tools.NoEntry(field, name, "an area"));
    }

    /// <summary>A task as an answer names it: 12 The tax return is filed (tsk-d4n8x2qm); a hidden one by its identifier alone.</summary>
    public static string Named(Store store, string id) =>
        store.IsHidden(id) ? $"{id}, {Store.HiddenTitle}"
        : store.Tasks.TryGetValue(id, out var task) ? Named(task)
        : $"{id}, which is faulty";

    public static string Named(UserTask task) => $"{task.Number} {task.Title} ({task.Id})";

    /// <summary>An area as an answer names it, by its name, or by its identifier where the address hides it.</summary>
    public static string AreaName(Store store, string? id) =>
        id is null ? "no area"
        : store.IsHidden(id) ? $"{id}, {Store.HiddenTitle}"
        : store.Areas.TryGetValue(id, out var area) ? area.Name
        : $"{id}, which is faulty";

    /// <summary>
    /// The order of the choice: the nearest deadline first, then what has been begun, then the
    /// higher priority, then what has been up longest.
    /// </summary>
    public static IEnumerable<(UserTask Task, TaskStanding Standing)> InOrderOfChoice(IEnumerable<(UserTask Task, TaskStanding Standing)> tasks) => tasks
        .OrderBy(pair => pair.Standing.Due ?? DateTime.MaxValue)
        .ThenBy(pair => pair.Task.Begun is null)
        .ThenBy(pair => pair.Task.Priority switch { "high" => 0, null => 1, _ => 2 })
        .ThenBy(pair => pair.Standing.Since)
        .ThenBy(pair => pair.Task.Number);

    /// <summary>
    /// The areas the address shows, by their identifiers, the one longest without work first, and
    /// null for the general tasks where there are any. An area that is hidden or faulty stands among
    /// them where a visible task lies in it.
    /// </summary>
    public static List<string?> AreasByLastWork(Store store, IReadOnlyCollection<(UserTask Task, TaskStanding Standing)> tasks)
    {
        var byArea = tasks.ToLookup(pair => pair.Task.AreaId ?? "", StringComparer.Ordinal);
        var areas = store.Areas.Values.Where(area => !store.IsHidden(area.Id)).Select(area => (Id: (string?)area.Id, Sort: area.Name)).ToList();
        if (byArea[""].Any())
            areas.Add((null, ""));
        areas.AddRange(byArea.Where(group => group.Key.Length > 0 && (store.IsHidden(group.Key) || !store.Areas.ContainsKey(group.Key))).Select(group => ((string?)group.Key, group.Key)));
        return areas.OrderBy(area => LastWork(byArea[area.Id ?? ""])).ThenBy(area => area.Sort, StringComparer.OrdinalIgnoreCase).Select(area => area.Id).ToList();
    }

    /// <summary>When an area's tasks were last worked on: the latest entry of a history but those of a task's creation.</summary>
    static DateTime LastWork(IEnumerable<(UserTask Task, TaskStanding Standing)> tasks) =>
        tasks.SelectMany(pair => pair.Task.History.Skip(1)).Select(entry => entry.Changed.At).DefaultIfEmpty(DateTime.MinValue).Max();

    /// <summary>
    /// The tasks that wait for the end of the task <paramref name="id"/> now, by their numbers. A
    /// rest that is over stays in its task's file until a call clears it, so what the file names
    /// decides nothing alone. A hidden task is among them, so an answer names each by its identifier.
    /// </summary>
    public static List<UserTask> WaitingFor(Store store, string id, DateTime now) => store.ReferrersOf(id)
        .Select(other => store.Tasks.GetValueOrDefault(other)).OfType<UserTask>()
        .Where(other => other.Rests?.Tasks.Contains(id) == true && store.StandingOf(other, now) is { State: TaskState.Resting, RestOver: false })
        .OrderBy(other => other.Number).ToList();

    /// <summary>Whether a task has a deadline, a day or a rhythm, for which other areas name it once it is up.</summary>
    public static bool HasDay(UserTask task) => task.Due is not null || task.Rhythm is not null || task.Rests?.Until is not null;

    public static string DueBy(DateTime due, TimeZoneInfo zone) => $"due by {Days.Ending(due, zone)}";

    /// <summary>The names of the open periods, such as 2025 and 2026.</summary>
    public static string Names(IReadOnlyList<Period> open, string and = "and", Func<int, string>? more = null) => open.Count <= PeriodsNamed
        ? Tools.Listed(open.Select(period => period.Name).ToList(), and)
        : $"{string.Join(", ", open.Take(PeriodsNamed).Select(period => period.Name))} {and} {more?.Invoke(open.Count - PeriodsNamed) ?? $"{open.Count - PeriodsNamed:N0} more"}";

    /// <summary>What a list says of a task after its name: its state, unless that is plain from the list, its open periods, its deadline, whether work has begun, and its priority.</summary>
    public static string InList(Store store, UserTask task, TaskStanding standing, bool state)
    {
        var parts = new List<string>();
        if (standing.State == TaskState.Resting)
            parts.Add(RestsUntil(store, task, standing));
        else if (state)
            parts.Add(standing.State switch { TaskState.Up => "up", TaskState.Ended => $"ended {Clock.Minute(standing.Since)}, {task.Ended!.As}", _ => "a proposal" });
        if (standing.State != TaskState.Ended)
        {
            if (standing.Open.Count > 0)
                parts.Add($"{Names(standing.Open)} open");
            if (standing.Due is { } due && TaskStates.ZoneOf(task) is { } zone)
                parts.Add(DueBy(due, zone));
            if (task.Begun is not null)
                parts.Add("begun");
            if (task.Priority is not null)
                parts.Add(task.Priority);
        }
        return string.Concat(parts.Select(part => $", {part}"));
    }

    /// <summary>How long a resting task rests: rests until 2027-03-01T23:00Z (2027-03-02 in Europe/Berlin), or for what.</summary>
    static string RestsUntil(Store store, UserTask task, TaskStanding standing)
    {
        if (!(task.Rests is { } rest && !standing.RestOver))
            return standing.UpAt is { } again && TaskStates.ZoneOf(task) is { } zone ? $"rests until {Days.Beginning(again, zone)}" : "rests";
        return "rests until " + WaitsFor(store, task, rest, full: false);
    }

    /// <summary>What a task waits for, each joined by or, since the first to occur ends the rest.</summary>
    static string WaitsFor(Store store, UserTask task, Rest rest, bool full)
    {
        var parts = new List<string>();
        if (rest.Until is { } until && TaskStates.ZoneOf(task) is { } zone)
            parts.Add(Days.Beginning(until, zone));
        if (rest.For is not null)
            parts.Add($"this happens: \"{(full ? rest.For : Tools.Short(store, rest.For))}\"");
        if (rest.Tasks.Count > 0)
            parts.Add($"{string.Join(" and ", rest.Tasks.Select(id => full ? Named(store, id) : store.IsHidden(id) ? id : store.Tasks.TryGetValue(id, out var other) ? $"{other.Number} ({id})" : id))} {(rest.Tasks.Count == 1 ? "has" : "have")} ended");
        return string.Join(", or ", parts);
    }

    /// <summary>
    /// A task's state in a sentence, for the answer of a change and for read_task: whether it is up
    /// and since when, rests and until when or for what, has ended or is a proposal, with its open
    /// periods, its deadline, and for a rhythm the next period.
    /// </summary>
    public static string State(Store store, UserTask task, TaskStanding standing)
    {
        var zone = TaskStates.ZoneOf(task);
        string Since(DateTime time) => zone is not null && Days.Begin(Days.Of(time, zone), zone) == time ? Days.Beginning(time, zone) : Clock.Minute(time);
        var parts = new List<string>();
        switch (standing.State)
        {
            case TaskState.Proposal:
                parts.Add("A proposal, which the user has not decided on");
                break;
            case TaskState.Ended:
                parts.Add($"Ended {Tools.Judged(task.Ended!.Judged)}, {task.Ended.As}");
                break;
            case TaskState.Up:
                parts.Add($"Up since {Since(standing.Since)}");
                break;
            default:
                parts.Add(task.Rests is { } rest && !standing.RestOver ? $"It rests until {WaitsFor(store, task, rest, full: true)}"
                    : standing.UpAt is { } again && zone is not null ? $"It rests until {Days.Beginning(again, zone)}{(standing.Next is { } next ? $", then {next.Name} is open" : "")}"
                    : "It rests");
                break;
        }
        if (standing.State != TaskState.Ended)
        {
            if (task.Begun is not null)
                parts.Add("begun");
            if (task.Priority is not null)
                parts.Add($"priority {task.Priority}");
            if (task.Due is { } due && zone is not null)
                parts.Add(DueBy(due, zone));
        }
        return string.Join(", ", parts);
    }

    /// <summary>What a recurring task's rhythm is and where it stands, in a sentence each, or nothing for another task.</summary>
    public static string RhythmLine(UserTask task, TaskStanding standing)
    {
        if (task.Rhythm is not { } rhythm || TaskStates.ZoneOf(task) is not { } zone)
            return "";
        if (rhythm.First is null)
            return $"\nAgain {rhythm.Length} after the last time, which {(rhythm.Last is { } last ? $"was {Clock.Minute(last)} ({Days.Text(Days.Of(last, zone))} in {zone.Id})" : "has not been yet")}";
        string length = rhythm.Count == 1 ? rhythm.Unit : rhythm.Length;
        var line = new StringBuilder($"\nEvery {length}, each period on its own. ");
        if (standing.Open.Count > 0)
            line.Append($"Open: {string.Join("; ", standing.Open.Take(PeriodsNamed).Select(period => period.Name + (period.Due is { } due ? $", {DueBy(due, zone)}" : "")))}");
        if (standing.Open.Count > PeriodsNamed)
            line.Append($"; and {standing.Open.Count - PeriodsNamed:N0} more");
        if (standing.Next is { } next)
            line.Append($"{(standing.Open.Count > 0 ? ". Then " : "Next: ")}{next.Name}, from {Days.Beginning(next.From, zone)}{(next.Due is { } until ? $", {DueBy(until, zone)}" : "")}");
        return line.ToString();
    }

    /// <summary>The line on what a task waited for where its rest is over but still stands in its file, or nothing.</summary>
    public static string WaitedLine(Store store, UserTask task, TaskStanding standing)
    {
        if (!standing.RestOver || task.Rests is not { } rest)
            return "";
        return $"\nIt had rested until {WaitsFor(store, task, rest, full: true)}";
    }

    /// <summary>The tasks that wait for any of the entries, each with its state at the time, for <see cref="TurnedLines"/> after a change of them.</summary>
    public static Dictionary<string, TaskState> Waiting(Store store, IEnumerable<string> ids, DateTime now) => ids.SelectMany(store.ReferrersOf).Distinct(StringComparer.Ordinal)
        .Select(other => store.Tasks.GetValueOrDefault(other)).OfType<UserTask>().Where(other => other.Rests?.Tasks.Count > 0)
        .ToDictionary(other => other.Id, other => store.StandingOf(other, now).State, StringComparer.Ordinal);

    /// <summary>The lines naming the waiting tasks that a change brought up or back to rest, since no call of their own says so; or nothing.</summary>
    public static string TurnedLines(Store store, Dictionary<string, TaskState> before, DateTime now)
    {
        string Line(TaskState from, TaskState to, string what, string over)
        {
            var turned = before.Where(pair => pair.Value == from).Select(pair => store.Tasks.GetValueOrDefault(pair.Key)).OfType<UserTask>()
                .Where(task => store.StandingOf(task, now).State == to).OrderBy(task => task.Number).ToList();
            return turned.Count == 0 ? "" : $"\n{what}, since {(turned.Count == 1 ? "its wait is" : "their waits are")} {over}: {string.Join("; ", turned.Select(task => Named(store, task.Id)))}";
        }
        return Line(TaskState.Resting, TaskState.Up, "Up now", "over") + Line(TaskState.Up, TaskState.Resting, "At rest again", "not over any more");
    }

    /// <summary>The line that says the history is newer than the summary, or nothing; an ended task has no present state to describe.</summary>
    public static string StaleLine(UserTask task) => task.HistoryIsNewer && task.Ended is null
        ? $"\nThe history is newer than the summary, which was last written {Clock.Minute(task.Written.At)}: bring it up to date"
        : "";

    /// <summary>The line that says what has no version in the reading language, or nothing; an ended task needs none.</summary>
    public static string LacksLine(Store store, UserTask task) =>
        task.Ended is null && task.Lacks(store.Settings.ReadingLanguage) is { } lacking
            ? $"\nNo {store.Settings.ReadingLanguage.Name} version of {lacking} yet; give it with write_task and translated_title or translated_summary"
            : "";
}
