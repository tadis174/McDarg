namespace McDarg;

/// <summary>
/// A task: what the user or an AI application has to do. Its state is not held but computed, as
/// <see cref="TaskStates"/> says, from the days, the rhythm and what it waits for. A task without
/// <see cref="Decided"/> is a proposal, which the user has not decided on.
/// </summary>
internal sealed record UserTask(string Id, int Number, string Title, Stamp Written, Stamp? Decided, string Summary)
{
    /// <summary>Other names under which the task is found, such as its number in the program it was taken over from.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>The area the task belongs to, or null for a general task.</summary>
    public string? AreaId { get; init; }

    public IReadOnlyList<string> Tags { get; init; } = [];

    public Stamp? TagsJudged { get; init; }

    /// <summary>The kinds of protection judged for the task's title, summary, what it waits for and its history together.</summary>
    public IReadOnlyList<ProtectionAnswer> Protection { get; init; } = [];

    /// <summary>high or low, or null for any other task.</summary>
    public string? Priority { get; init; }

    public Stamp? Begun { get; init; }

    /// <summary>The time zone of the task's days by its IANA name, or null where the task names no day and has no rhythm.</summary>
    public string? Zone { get; init; }

    /// <summary>The end of the day by which the task has to be done; null for one with a rhythm.</summary>
    public DateTime? Due { get; init; }

    public Rest? Rests { get; init; }

    /// <summary>
    /// The time at which a call ended the task's rest before what it waited for had occurred by the
    /// server's own reckoning, or took an ended task up again.
    /// </summary>
    public DateTime? UpSince { get; init; }

    public Rhythm? Rhythm { get; init; }

    public Ending? Ended { get; init; }

    /// <summary>The entries of the knowledge and the other tasks that the task refers to.</summary>
    public IReadOnlyList<string> RefersTo { get; init; } = [];

    public TaskTranslation? Translated { get; init; }

    /// <summary>What happened and what the user decided, the oldest first, which lies in a file of its own and only grows.</summary>
    public IReadOnlyList<HistoryEntry> History { get; init; } = [];

    /// <summary>Whether the history holds a text later than the last title or summary, which then lags behind it.</summary>
    public bool HistoryIsNewer => History.Any(entry => entry.Text.Length > 0 && entry.Changed.At > Written.At);

    /// <summary>The title in the language, or null where it has no version in it.</summary>
    public string? TitleIn(Language language) => language == Languages.English ? Title : Translated?.Language == language.Code ? Translated.Title : null;

    /// <summary>The summary in the language, or null where it has no version in it.</summary>
    public string? SummaryIn(Language language) => language == Languages.English ? Summary : Translated?.Language == language.Code ? Translated.Summary : null;

    /// <summary>What of the title and the summary has no version in the language, as a line names it, or null.</summary>
    public string? Lacks(Language language)
    {
        bool title = TitleIn(language) is null, summary = Summary.Length > 0 && SummaryIn(language) is null;
        return title && summary ? "the title and the summary" : title ? "the title" : summary ? "the summary" : null;
    }
}

/// <summary>
/// What a task waits for, at least one of an event in words, a day, by its beginning, and other
/// tasks: the first of them to occur ends the rest.
/// </summary>
internal sealed record Rest(string? For, DateTime? Until, IReadOnlyList<string> Tasks, Stamp Judged);

/// <summary>How a task ended, as done or discarded.</summary>
internal sealed record Ending(string As, Stamp Judged);

/// <summary>A task's title and summary in another language, by its code, each null where it has no version in it.</summary>
internal sealed record TaskTranslation(string Language, Stamp Written, string? Title, string? Summary);

/// <summary>
/// An entry of a task's history: who made the call and when, what it changed in the task's state,
/// such as decided or done 2026, and its text, which is empty where the call gave none.
/// </summary>
internal sealed record HistoryEntry(Stamp Changed, IReadOnlyList<string> Changes, string Text);

/// <summary>
/// How a task recurs, every <see cref="Count"/> of <see cref="Unit"/>, in the singular: a distance
/// from the last time, or a calendar rhythm, whose <see cref="First"/> period the later ones are
/// computed from.
/// </summary>
internal sealed record Rhythm(int Count, string Unit)
{
    public static readonly string[] DistanceUnits = ["day", "week", "month", "year"];
    public static readonly string[] CalendarUnits = ["week", "month", "quarter", "year"];

    /// <summary>The first period of a calendar rhythm, or null for a distance.</summary>
    public Period? First { get; init; }

    /// <summary>The periods of a calendar rhythm that are settled or have days of their own.</summary>
    public IReadOnlyList<PeriodNote> Periods { get; init; } = [];

    /// <summary>For a distance, when the task was last done, or null before the first time.</summary>
    public DateTime? Last { get; init; }

    /// <summary>The length as the files and the tools write it, such as 1 year or 3 months.</summary>
    public string Length => $"{Count} {Unit}{(Count == 1 ? "" : "s")}";
}

/// <summary>A period of a calendar rhythm: its name, such as 2026 or 2026-Q4, the beginning of the day it is up from, and the end of the day it is due by, where it has a deadline.</summary>
internal sealed record Period(string Name, DateTime From, DateTime? Due);

/// <summary>What sets a period apart from the computed one: days of its own, and that it is settled, done or left-out.</summary>
internal sealed record PeriodNote(string Name, DateTime? From, DateTime? Due, string? Settled);

/// <summary>A file attached to a task; its content lies in <see cref="ContentFile"/> beside the description.</summary>
internal sealed record Attachment(string Id, string Of, string Name, string MediaType, string Fingerprint, Stamp Added, string Description)
{
    public string? ContentFile { get; init; }

    /// <summary>The kinds of protection judged for the attachment's name, description and content, apart from the task's.</summary>
    public IReadOnlyList<ProtectionAnswer> Protection { get; init; } = [];
}

/// <summary>A group of tasks from which the next one is chosen together.</summary>
internal sealed record Area(string Id, string Name, Stamp Described, string Description)
{
    /// <summary>What stands for the general tasks in place of an area's name.</summary>
    public const string None = "none";

    /// <summary>The kinds of protection judged for the area's name and description.</summary>
    public IReadOnlyList<ProtectionAnswer> Protection { get; init; } = [];
}
