namespace McDarg;

/// <summary>What the glossary's terms add to a search: its units, and the names added for each term that widened it.</summary>
/// <param name="Units">The units the search ranks by: each holds alternatives, each a set of stems. A
/// word of the search is a unit of one alternative of one stem, and a term a unit with one
/// alternative for each of its names.</param>
/// <param name="Added">Each term that widened the search, by its identifier, with the names it added,
/// those whose words the search did not hold, in the term's order.</param>
/// <param name="InCopies">The units a search of the copies' passages ranks by, which hold the German
/// stems of the same words and names as further alternatives, since a copy may be in German.</param>
internal sealed record Widening(IReadOnlyList<string[][]> Units, IReadOnlyList<(string Term, IReadOnlyList<string> Names)> Added, IReadOnlyList<string[][]> InCopies)
{
    /// <summary>The units of a search that no term widens: each word on its own.</summary>
    public static IReadOnlyList<string[][]> Plain(IEnumerable<string> stems) =>
        stems.Distinct(StringComparer.Ordinal).Select(stem => new[] { new[] { stem } }).ToList();
}

/// <summary>
/// The names of the glossary's terms in use, as search compares them. Where the stems of a search
/// hold every stem of a name, in any order, the search also looks for the term's other names, and
/// all its names count as one unit, which an entry holds where it holds every stem of one of them.
/// A word that is only part of a name widens nothing. Each name holds a word that search compares,
/// and no two names in the store come to the same stems, so that a search's words name each term's
/// names unambiguously.
/// </summary>
internal sealed class Glossary
{
    /// <summary>Each term's names in the term's order, each with its distinct stems.</summary>
    readonly Dictionary<string, (string Name, string[] Stems)[]> terms = new(StringComparer.Ordinal);

    /// <summary>
    /// The stems a name comes to, distinct and sorted, as one text: the same for two names that
    /// search cannot tell apart, such as Model Context Protocol and protocol of the model context,
    /// and empty for a name that holds no word search compares.
    /// </summary>
    public static string Key(string name) => string.Join(' ', Words.Stems(name).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

    /// <summary>
    /// What is wrong with a term's names taken by themselves, or null: a name on several lines, a
    /// name that holds no word search compares, or two names that come to the same words.
    /// </summary>
    public static string? Problem(IReadOnlyList<string> names)
    {
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            if (name.Contains('\n') || name.Contains('\r'))
                return $"The name {name.ReplaceLineEndings(" ")} stands on several lines, where one line belongs.";
            string key = Key(name);
            if (key.Length == 0)
                return $"The name {name} holds no word that search compares.";
            if (seen.TryGetValue(key, out string? other))
                return $"The names {other} and {name} come to the same search words.";
            seen[key] = name;
        }
        return null;
    }

    /// <summary>Takes in a term's names, in place of those it had.</summary>
    public void Set(Term term) =>
        terms[term.Id] = [.. term.AllNames.Select(name => (name, Words.Stems(name).Distinct(StringComparer.Ordinal).ToArray()))];

    public void Remove(string id) => terms.Remove(id);

    /// <summary>
    /// The units of a search by <paramref name="text"/>, in the order of the search's words. A
    /// name matches where the search holds all its stems; where names of different terms share a
    /// stem, the longer name takes it first, so that no stem counts for two terms. Each matching
    /// term becomes one unit with all its names, and the stems its names took leave the words of
    /// the search; the other stems stand each as a unit of their own.
    /// </summary>
    public Widening Widen(string text)
    {
        var words = Words.Stems(text).Distinct(StringComparer.Ordinal).ToList();
        // The German stems of the search's words by their English one, which several words can share.
        var german = Words.Spans(text).Where(span => span.German is not null).ToLookup(span => span.Stem, span => span.German!, StringComparer.Ordinal);
        var held = words.ToHashSet(StringComparer.Ordinal);
        var candidates = terms
            .SelectMany(term => term.Value.Select((name, index) => (Term: term.Key, Index: index, name.Stems)))
            .Where(candidate => candidate.Stems.Length > 0 && candidate.Stems.All(held.Contains))
            .OrderByDescending(candidate => candidate.Stems.Length)
            .ThenBy(candidate => candidate.Term, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Index);
        var takenBy = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            if (candidate.Stems.Any(stem => takenBy.TryGetValue(stem, out string? other) && other != candidate.Term))
                continue;
            foreach (string stem in candidate.Stems)
                takenBy[stem] = candidate.Term;
        }

        // The terms in the order of the first word each took, as the search names them.
        var matched = words.Where(takenBy.ContainsKey).Select(stem => takenBy[stem]).Distinct(StringComparer.Ordinal).ToList();
        var units = new List<string[][]>();
        var inCopies = new List<string[][]>();
        foreach (string term in matched)
        {
            units.Add([.. terms[term].Select(name => name.Stems)]);
            inCopies.Add([.. units[^1], .. terms[term].Select(name => Words.GermanStems(name.Name).Distinct(StringComparer.Ordinal).ToArray()).Where(stems => stems.Length > 0)]);
        }
        foreach (string stem in words.Where(stem => !takenBy.ContainsKey(stem)))
        {
            units.Add([[stem]]);
            inCopies.Add([[stem], .. german[stem].Distinct(StringComparer.Ordinal).Select(other => new[] { other })]);
        }
        var added = matched
            .Select(term => (Term: term, Names: (IReadOnlyList<string>)terms[term].Where(name => !name.Stems.All(held.Contains)).Select(name => name.Name).ToList()))
            .Where(pair => pair.Names.Count > 0)
            .ToList();
        return new Widening(units, added, inCopies);
    }
}
