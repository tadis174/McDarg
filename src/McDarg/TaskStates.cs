namespace McDarg;

internal enum TaskState { Up, Resting, Ended, Proposal }

/// <summary>
/// Where a task stands at a moment: its state; since when it is in it, for one that is up or
/// ended; for a resting one the time at which it is up again, where that is known; the open
/// periods of a calendar rhythm, the oldest first, and the next one to open; its nearest deadline;
/// and whether what it was put to rest for has occurred.
/// </summary>
internal sealed record TaskStanding(TaskState State, DateTime Since, DateTime? UpAt, IReadOnlyList<Period> Open, Period? Next, DateTime? Due, bool RestOver);

/// <summary>
/// Computes where tasks stand from what their files hold, as docs/format.md says: nothing starts
/// at a given time, so a task is up once a client asks after its day has come.
/// </summary>
internal static class TaskStates
{
    /// <summary>Where the task stands at <paramref name="now"/>; <paramref name="tasks"/> gives the tasks it may wait for.</summary>
    public static TaskStanding Of(UserTask task, DateTime now, Func<string, UserTask?> tasks)
    {
        var periods = task.Rhythm?.First is not null ? Periods(task, now) : ([], null);
        if (task.Ended is { } ended)
            return new(TaskState.Ended, ended.Judged.At, null, [], null, null, false);
        var due = task.Due ?? periods.Open.Min(period => period.Due);
        if (task.Decided is not { } decided)
            return new(TaskState.Proposal, (task.History.Count > 0 ? task.History[0].Changed : task.Written).At, null, periods.Open, periods.Next, due, false);

        var since = task.UpSince is { } taken && taken > decided.At ? taken : decided.At;
        bool restOver = false;
        if (task.Rests is { } rest)
        {
            if (Over(rest, now, tasks) is not { } over)
                return new(TaskState.Resting, rest.Judged.At, rest.Until, periods.Open, periods.Next, due, false);
            restOver = true;
            since = Later(since, over);
        }
        if (task.Rhythm is { First: not null })
        {
            return periods.Open.Count == 0
                ? new(TaskState.Resting, since, periods.Next?.From, [], periods.Next, null, restOver)
                : new(TaskState.Up, Later(since, periods.Open[0].From), null, periods.Open, periods.Next, due, restOver);
        }
        if (task.Rhythm is { Last: { } last } distance && ZoneOf(task) is { } zone)
        {
            var again = Days.Begin(Days.Shift(Days.Of(last, zone), distance.Count, distance.Unit), zone);
            return again > now
                ? new(TaskState.Resting, last, again, [], null, null, restOver)
                : new(TaskState.Up, Later(since, again), null, [], null, null, restOver);
        }
        return new(TaskState.Up, since, null, [], null, due, restOver);
    }

    static DateTime Later(DateTime one, DateTime other) => one > other ? one : other;

    /// <summary>The time at which the first of what the task waited for occurred, or null while none has: its day, or the end of the last of its tasks.</summary>
    static DateTime? Over(Rest rest, DateTime now, Func<string, UserTask?> tasks)
    {
        DateTime? day = rest.Until <= now ? rest.Until : null, ended = null;
        if (rest.Tasks.Count > 0)
        {
            // A task that is missing or faulty has not ended as far as the server can tell.
            var ends = rest.Tasks.Select(id => tasks(id)?.Ended?.Judged.At).ToList();
            if (ends.All(end => end is not null))
                ended = ends.Max();
        }
        return day is null || ended < day ? ended ?? day : day;
    }

    public static TimeZoneInfo? ZoneOf(UserTask task) => task.Zone is { } name ? Days.Zone(name) : null;

    /// <summary>The period of the task's calendar rhythm <paramref name="index"/> periods after the first, with the days of its own where it has any.</summary>
    public static (Period Period, string? Settled) PeriodAt(Rhythm rhythm, int index, TimeZoneInfo zone)
    {
        var first = rhythm.First!;
        string name = McDarg.Periods.NameOf(McDarg.Periods.PlaceOf(first.Name, rhythm.Unit)!.Value + index * rhythm.Count, rhythm.Unit);
        var note = rhythm.Periods.FirstOrDefault(note => note.Name == name);
        int steps = index * rhythm.Count;
        var from = note?.From ?? (index == 0 ? first.From : Days.Begin(Days.Shift(Days.Of(first.From, zone), steps, rhythm.Unit), zone));
        var due = note?.Due ?? (index == 0 || first.Due is null ? first.Due : Days.End(Days.Shift(Days.EndingAt(first.Due.Value, zone), steps, rhythm.Unit), zone));
        return (new Period(name, from, due), note?.Settled);
    }

    /// <summary>How many periods after the first the named one lies, or null where the rhythm has no period of that name.</summary>
    public static int? IndexOf(Rhythm rhythm, string name) =>
        McDarg.Periods.PlaceOf(name, rhythm.Unit) is { } place && McDarg.Periods.PlaceOf(rhythm.First!.Name, rhythm.Unit) is { } first
            && place >= first && (place - first) % rhythm.Count == 0
            ? (place - first) / rhythm.Count
            : null;

    /// <summary>The periods that have begun and are not settled, the oldest first, and the one that opens next.</summary>
    static (IReadOnlyList<Period> Open, Period? Next) Periods(UserTask task, DateTime now)
    {
        var rhythm = task.Rhythm!;
        if (ZoneOf(task) is not { } zone)
            return ([], null);
        var open = new List<Period>();
        Period? next = null;
        // A period with a day of its own can open before or after its neighbors, so each of those is looked at.
        int noted = rhythm.Periods.Select(note => IndexOf(rhythm, note.Name) ?? 0).DefaultIfEmpty(0).Max();
        for (int index = 0; ; index++)
        {
            var (period, settled) = PeriodAt(rhythm, index, zone);
            if (settled is null)
            {
                if (period.From <= now)
                    open.Add(period);
                else if (next is null || period.From < next.From)
                    next = period;
            }
            // The next one may be a period put off, after which regular ones have begun.
            if ((index > noted && period.From > now) || period.From.Year > 8000)
                return (open, next);
        }
    }
}
