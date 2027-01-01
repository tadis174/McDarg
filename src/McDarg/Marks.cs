namespace McDarg;

/// <summary>What changed for a statement since its assessment, and when; a statement carrying one waits for a check.</summary>
internal readonly record struct Mark(string Text, DateTime At);

/// <summary>An origin's record: of the statements its sources state or contradict explicitly, how many a source of another origin confirms and contradicts; when any of these statements last changed; and when a contradicted one did.</summary>
internal readonly record struct Record(int Statements, int Confirmations, int Contradictions, DateTime? Changed, DateTime? ContradictedChanged);

/// <summary>
/// What the server computes rather than stores: a statement's marks and an origin's record.
/// </summary>
internal static class Marks
{
    /// <summary>
    /// The inputs of an assessed statement that changed since its assessment: a newer version of
    /// a source or statement it rests on; a statement it rests on whose level changed, or an origin
    /// of its sources rated at another level, after the model received that input; a source
    /// assigned to an origin, found missing or replaced by another after that; and its own text
    /// or evidence changed after the assessment. Each input counts from its own time, since a
    /// model reads its inputs one after another, and a change made before its read is one the
    /// model saw. An origin's rating counts against each of its sources, since a sealed value from
    /// a writing tool's answer does not show the rating, so a rating made between the reads of two
    /// sources from one origin marks the statement although the later read showed it. A
    /// confirmation at the same level marks nothing, since a rating and an assessment keep the
    /// time their level was set. An unassessed statement has no marks: it waits for its first
    /// assessment instead.
    /// </summary>
    public static List<Mark> Of(Store store, Statement statement)
    {
        var marks = new List<Mark>();
        if (statement.Trust is null)
            return marks;
        var origins = new HashSet<string>(StringComparer.Ordinal);
        foreach (var evidence in statement.Evidence)
        {
            // An assessed statement's inputs all hold a time, as EntryReader and write_statement make sure.
            var asOf = evidence.AsOf!.Value;
            if (store.Sources.TryGetValue(evidence.Id, out var source))
            {
                if (source.Read.Version > evidence.Version)
                    marks.Add(new($"{source.Id} now v{source.Read.Version}, checked v{evidence.Version}", source.Read.At));
                if (source.MissingSince is { } missing && missing > asOf)
                    marks.Add(new($"{source.Id} missing since {Clock.Minute(missing)}", missing));
                if (source.ReplacedBy is { } replacement && replacement.Judged.At > asOf)
                    marks.Add(new($"{source.Id} replaced by {replacement.Id} at {Clock.Minute(replacement.Judged.At)}", replacement.Judged.At));
                if (source.OriginJudged is { } assigned && assigned.At > asOf)
                    marks.Add(new($"{source.Id} assigned to {source.OriginId} at {Clock.Minute(assigned.At)}", assigned.At));
                if (source.OriginId is { } originId && store.Origins.TryGetValue(originId, out var origin)
                    && origin.RatingSince > asOf && origins.Add(originId))
                {
                    marks.Add(new($"{originId} rated {origin.Rating} since {Clock.Minute(origin.RatingSince)}", origin.RatingSince));
                }
            }
            else if (store.Statements.TryGetValue(evidence.Id, out var input))
            {
                if (input.Version > evidence.Version)
                    marks.Add(new($"{input.Id} now v{input.Version}, checked v{evidence.Version}", input.Written.At));
                if (input.Trust is { } level && level.Since > asOf)
                    marks.Add(new($"{input.Id} now {level.Level} since {Clock.Minute(level.Since)}", level.Since));
            }
        }
        if (statement.Written.At > statement.Trust.Judged.At)
            marks.Add(new($"text or evidence changed at {Clock.Minute(statement.Written.At)}", statement.Written.At));
        return marks;
    }

    /// <summary>
    /// The origin's record. It takes every statement that a source of the origin states or
    /// contradicts explicitly, by evidence with the derivation stated, and counts how many of them a
    /// source of another origin agrees with and how many one disagrees with: for a statement the
    /// origin states, a source that supports it confirms and one that contradicts it contradicts;
    /// for a statement the origin contradicts, the other way round. What a model only assumes from
    /// a source counts on neither side, and a statement that the origin both states and contradicts
    /// counts on neither side either. Changed is the latest change among what the record counts:
    /// the statements' text or evidence and the assignments of their sources; ContradictedChanged
    /// is the latest among the contradicted statements alone.
    /// </summary>
    public static Record RecordOf(Store store, string originId)
    {
        var positions = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string sourceId in store.ReferrersOf(originId))
        {
            if (!store.Sources.TryGetValue(sourceId, out var source) || source.OriginId != originId)
                continue;
            foreach (string statementId in store.ReferrersOf(sourceId))
            {
                if (!store.Statements.TryGetValue(statementId, out var statement))
                    continue;
                foreach (var evidence in statement.Evidence.Where(evidence => evidence.Id == sourceId && evidence.Derivation == "stated"))
                    (positions.TryGetValue(statementId, out var relations) ? relations : positions[statementId] = new(StringComparer.Ordinal)).Add(evidence.Relation);
            }
        }

        int confirmations = 0, contradictions = 0;
        DateTime? changed = null, contradictedChanged = null;
        foreach (var (statementId, relations) in positions)
        {
            var statement = store.Statements[statementId];
            var latest = statement.Written.At;
            bool confirmed = false, contradicted = false;
            foreach (var evidence in statement.Evidence.Where(evidence => evidence.Derivation != "assumed"))
            {
                if (!store.Sources.TryGetValue(evidence.Id, out var other) || other.OriginId is null)
                    continue;
                latest = Later(latest, other.OriginJudged!.At);
                if (other.OriginId == originId || relations.Count != 1)
                    continue;
                if (evidence.Relation == relations.First())
                    confirmed = true;
                else
                    contradicted = true;
            }
            confirmations += confirmed ? 1 : 0;
            contradictions += contradicted ? 1 : 0;
            changed = Later(changed, latest);
            if (contradicted)
                contradictedChanged = Later(contradictedChanged, latest);
        }
        return new Record(positions.Count, confirmations, contradictions, changed, contradictedChanged);

        static DateTime Later(DateTime? one, DateTime other) => one > other ? one.Value : other;
    }
}
