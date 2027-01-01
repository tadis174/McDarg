using System.Globalization;

namespace McDarg;

/// <summary>
/// The words of the pages on tasks: the overview of all areas, an area's page and a task's page.
/// A task's history, the description of an attachment and of an area and the event a task waits
/// for stand in English on them, as they are written.
/// </summary>
internal sealed record TaskWords
{
    public required string Title { get; init; }

    /// <summary>The numbers of the tasks that are up and that rest, and of the proposals.</summary>
    public required Func<int, int, int, string> Counts { get; init; }

    /// <summary>The words that lead to the history of these numbers on the status page.</summary>
    public required string Moved { get; init; }

    /// <summary>What stands in place of the lists in a store without tasks.</summary>
    public required string NoTask { get; init; }

    public required string WithDeadline { get; init; }

    public required string Again { get; init; }

    public required string Areas { get; init; }

    public required string AreasAbout { get; init; }

    /// <summary>What stands for the tasks without an area in place of an area's name.</summary>
    public required string General { get; init; }

    public required string Up { get; init; }

    public required string NothingUp { get; init; }

    public required string Proposals { get; init; }

    public required string ProposalsAbout { get; init; }

    public required string Resting { get; init; }

    /// <summary>The heading of the ended tasks an area's page shows, by how many it shows and how many there are.</summary>
    public required Func<int, int, string> EndedLast { get; init; }

    /// <summary>How many more tasks are up, how many rest and how many proposals there are, for an area in the overview.</summary>
    public required Func<int, string> MoreUp { get; init; }

    public required Func<int, string> SomeResting { get; init; }

    public required Func<int, string> SomeProposals { get; init; }

    /// <summary>The line that unfolds the rest of a long list, and the one of a long history.</summary>
    public required Func<int, string> More { get; init; }

    public required Func<int, string> Earlier { get; init; }

    public required Func<DateOnly, string> Day { get; init; }

    public required Func<string, string> DueBy { get; init; }

    /// <summary>The same for a deadline that has passed.</summary>
    public required Func<string, string> WasDueBy { get; init; }

    /// <summary>What stands before the time since when a task is up, and before the time at which it ended.</summary>
    public required string UpSince { get; init; }

    public required string EndedAt { get; init; }

    public required string Done { get; init; }

    public required string Discarded { get; init; }

    public required string IsProposal { get; init; }

    /// <summary>What a resting task's state begins with, before what it waits for.</summary>
    public required string Rests { get; init; }

    public required Func<string, string> Until { get; init; }

    /// <summary>What stands before the event a task waits for, and the marks that quote it.</summary>
    public required string Happens { get; init; }

    public required (string Open, string Close) Quotes { get; init; }

    /// <summary>What stands before and after the numbers of the tasks a task waits for, by how many they are.</summary>
    public required Func<int, (string Before, string After)> TasksEnd { get; init; }

    public required string And { get; init; }

    /// <summary>What joins the things a task waits for, of which the first to occur counts, with its spaces.</summary>
    public required string Or { get; init; }

    public required string Begun { get; init; }

    public required string High { get; init; }

    public required string Low { get; init; }

    /// <summary>The names of the open periods, such as 2025 and 2026.</summary>
    public required Func<string, string> Open { get; init; }

    /// <summary>A rhythm by its number and its unit in the singular: a calendar rhythm, and a distance from the last time.</summary>
    public required Func<int, string, string> Every { get; init; }

    public required Func<int, string, string> After { get; init; }

    public required string State { get; init; }

    public required string Deadline { get; init; }

    public required string Rhythm { get; init; }

    public required string OpenPeriods { get; init; }

    public required string NextPeriod { get; init; }

    public required Func<string, string> From { get; init; }

    public required string LastTime { get; init; }

    public required string Area { get; init; }

    public required string Tags { get; init; }

    public required string Formerly { get; init; }

    public required string RefersTo { get; init; }

    public required string WaitingForIt { get; init; }

    public required string Protection { get; init; }

    public required string Applies { get; init; }

    public required string AppliesNot { get; init; }

    public required string NotJudged { get; init; }

    public required string NoSummary { get; init; }

    public required string Stale { get; init; }

    public required string Attachments { get; init; }

    public required string OpenFile { get; init; }

    public required string Download { get; init; }

    public required string MissingFile { get; init; }

    public required string History { get; init; }

    public static readonly TaskWords English = new()
    {
        Title = "Tasks",
        Counts = (up, resting, proposals) => $"{up:N0} up, {resting:N0} resting, {(proposals == 1 ? "1 proposal waits" : $"{proposals:N0} proposals wait")} for your decision.",
        Moved = "How the numbers moved",
        NoTask = "The store holds no task yet. Tell your AI application what you have to do.",
        WithDeadline = "With a deadline",
        Again = "Up again",
        Areas = "Areas",
        AreasAbout = "The one longest without work first, each with its next task.",
        General = "General tasks",
        Up = "Up",
        NothingUp = "Nothing is up",
        Proposals = "Proposals",
        ProposalsAbout = "Found by an AI application; each waits for your decision.",
        Resting = "Resting",
        EndedLast = (shown, all) => shown == all ? $"Ended: {all:N0}" : $"The {shown:N0} ended last of {all:N0}; a search finds the others",
        MoreUp = count => $"{count:N0} more up",
        SomeResting = count => $"{count:N0} resting",
        SomeProposals = count => Tools.Count(count, "proposal"),
        More = count => $"{count:N0} more",
        Earlier = count => count == 1 ? "1 earlier entry" : $"{count:N0} earlier entries",
        Day = day => day.ToString("d MMMM yyyy", CultureInfo.InvariantCulture),
        DueBy = day => $"due by {day}",
        WasDueBy = day => $"was due by {day}",
        UpSince = "up since",
        EndedAt = "ended",
        Done = "done",
        Discarded = "discarded",
        IsProposal = "a proposal, which waits for your decision",
        Rests = "rests",
        Until = day => $"until {day}",
        Happens = "until this happens:",
        Quotes = ("“", "”"),
        TasksEnd = count => count == 1 ? ("until task", "has ended") : ("until the tasks", "have ended"),
        And = "and",
        Or = ", or ",
        Begun = "begun",
        High = "high priority",
        Low = "low priority",
        Open = periods => $"{periods} open",
        Every = (count, unit) => count == 1 ? $"every {unit}" : $"every {count} {unit}s",
        After = (count, unit) => $"{count} {unit}{(count == 1 ? "" : "s")} after the last time",
        State = "State",
        Deadline = "Deadline",
        Rhythm = "Rhythm",
        OpenPeriods = "Open",
        NextPeriod = "Next",
        From = day => $"from {day}",
        LastTime = "Last done",
        Area = "Area",
        Tags = "Tags",
        Formerly = "Formerly",
        RefersTo = "Refers to",
        WaitingForIt = "Waiting for it",
        Protection = "Protection",
        Applies = "applies",
        AppliesNot = "does not apply",
        NotJudged = "not judged",
        NoSummary = "No summary yet.",
        Stale = "The history is newer than the summary, which may not say what holds now.",
        Attachments = "Attachments",
        OpenFile = "Open",
        Download = "Download",
        MissingFile = "Its content is missing in the data folder.",
        History = "History",
    };

    static readonly CultureInfo GermanDays = CultureInfo.GetCultureInfo("de");

    static string Some(int count) => count.ToString("N0", Languages.GermanNumbers);

    static string GermanUnit(int count, string unit) => (unit, count) switch
    {
        ("day", 1) => "Tag",
        ("day", _) => "Tage",
        ("week", 1) => "Woche",
        ("week", _) => "Wochen",
        ("month", 1) => "Monat",
        ("month", _) => "Monate",
        ("quarter", 1) => "Quartal",
        ("quarter", _) => "Quartale",
        (_, 1) => "Jahr",
        _ => "Jahre",
    };

    public static readonly TaskWords German = new()
    {
        Title = "Aufgaben",
        Counts = (up, resting, proposals) => $"{Some(up)} {(up == 1 ? "steht" : "stehen")} an, {Some(resting)} {(resting == 1 ? "ruht" : "ruhen")}, {Some(proposals)} {(proposals == 1 ? "Vorschlag wartet" : "Vorschläge warten")} auf deine Entscheidung.",
        Moved = "Verlauf der Zahlen",
        NoTask = "Der Speicher enthält noch keine Aufgabe. Sag deiner KI-Anwendung, was du zu tun hast.",
        WithDeadline = "Mit Frist",
        Again = "Wieder dran",
        Areas = "Bereiche",
        AreasAbout = "Der am längsten unbearbeitete zuerst, jeder mit seiner nächsten Aufgabe.",
        General = "Allgemeine Aufgaben",
        Up = "Steht an",
        NothingUp = "Nichts steht an",
        Proposals = "Vorschläge",
        ProposalsAbout = "Von einer KI-Anwendung gefunden; jeder wartet auf deine Entscheidung.",
        Resting = "Ruht",
        EndedLast = (shown, all) => shown == all ? $"Beendet: {Some(all)}" : $"Die {Some(shown)} zuletzt beendeten von {Some(all)}; eine Suche findet die anderen",
        MoreUp = count => $"{Some(count)} weitere {(count == 1 ? "steht" : "stehen")} an",
        SomeResting = count => $"{Some(count)} {(count == 1 ? "ruht" : "ruhen")}",
        SomeProposals = count => $"{Some(count)} {(count == 1 ? "Vorschlag" : "Vorschläge")}",
        More = count => $"{Some(count)} weitere",
        Earlier = count => count == 1 ? "1 älterer Eintrag" : $"{Some(count)} ältere Einträge",
        Day = day => day.ToString("d. MMMM yyyy", GermanDays),
        DueBy = day => $"fällig am {day}",
        WasDueBy = day => $"war fällig am {day}",
        UpSince = "steht an seit",
        EndedAt = "beendet am",
        Done = "erledigt",
        Discarded = "verworfen",
        IsProposal = "ein Vorschlag, der auf deine Entscheidung wartet",
        Rests = "ruht",
        Until = day => $"bis {day}",
        Happens = "bis Folgendes eintritt:",
        Quotes = ("„", "“"),
        TasksEnd = count => count == 1 ? ("bis Aufgabe", "beendet ist") : ("bis die Aufgaben", "beendet sind"),
        And = "und",
        Or = " oder ",
        Begun = "begonnen",
        High = "hohe Priorität",
        Low = "niedrige Priorität",
        Open = periods => $"{periods} offen",
        Every = (count, unit) => count > 1 ? $"alle {count} {GermanUnit(count, unit)}"
            : unit switch { "day" or "month" => "jeden ", "week" => "jede ", _ => "jedes " } + GermanUnit(1, unit),
        After = (count, unit) => $"{count} {GermanUnit(count, unit)} nach dem letzten Mal",
        State = "Stand",
        Deadline = "Frist",
        Rhythm = "Rhythmus",
        OpenPeriods = "Offen",
        NextPeriod = "Danach",
        From = day => $"ab {day}",
        LastTime = "Zuletzt erledigt",
        Area = "Bereich",
        Tags = "Schlagwörter",
        Formerly = "Früher",
        RefersTo = "Bezieht sich auf",
        WaitingForIt = "Darauf warten",
        Protection = "Schutz",
        Applies = "gilt",
        AppliesNot = "gilt nicht",
        NotJudged = "nicht beurteilt",
        NoSummary = "Noch keine Zusammenfassung.",
        Stale = "Der Verlauf ist neuer als die Zusammenfassung. Sie nennt vielleicht nicht den neuesten Stand.",
        Attachments = "Anhänge",
        OpenFile = "Öffnen",
        Download = "Herunterladen",
        MissingFile = "Der Inhalt fehlt im Datenordner.",
        History = "Verlauf",
    };
}
