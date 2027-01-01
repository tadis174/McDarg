namespace McDarg;

/// <summary>An entry a search found: how many of the search's units it holds, and its BM25 score.</summary>
internal readonly record struct Found(int Matched, double Score);

/// <summary>
/// The search index in memory: for each stem, the entries whose text holds it and how often. An
/// entry's text is what the tools show of it, as <see cref="TextOf"/> says. A search ranks the
/// entries first by how many of its units each holds and then by BM25, in which a rare stem weighs
/// more than a common one and a stem in a short text more than in a long one. A unit is a word of
/// the search, or a term of the glossary with all its names, as <see cref="Glossary"/> says. BM25
/// is the weighting that S. Robertson and H. Zaragoza describe in "The Probabilistic Relevance
/// Framework: BM25 and Beyond", Foundations and Trends in Information Retrieval 3(4), 2009, here
/// with their usual values k1 = 1.2 and b = 0.75, and with the form of the inverse document
/// frequency that stays positive for a stem that more than half of the entries hold.
/// </summary>
/// <remarks>
/// The index is McDarg's own code rather than a search library: it holds tens of thousands of
/// short entries, searches by words alone and replaces a single entry after a change. The
/// observation at start measures what it costs. What would overturn it: that observation crossing
/// its thresholds in settings.yaml, or searches that need what a library adds, such as an exact
/// sequence of words or words with typos.
/// </remarks>
internal sealed class SearchIndex
{
    const double K1 = 1.2;
    const double B = 0.75;

    /// <summary>A stem and the entries that hold it, each with how often; entries share the stem's string.</summary>
    sealed class Holders(string stem)
    {
        public string Stem { get; } = stem;

        public Dictionary<string, int> Counts { get; } = new(StringComparer.Ordinal);
    }

    readonly Dictionary<string, Holders> holders = new(StringComparer.Ordinal);
    readonly Dictionary<string, (int Length, string[] Stems)> entries = new(StringComparer.Ordinal);
    long totalLength;

    /// <summary>The text of an entry that a search compares: what the tools show of the entry.</summary>
    public static string TextOf(object entry) => entry switch
    {
        Origin origin => $"{origin.Title}\n{origin.Description}",
        Source source => $"{source.Title}\n{source.Description}",
        Statement statement => statement.Text,
        Tag tag => $"{tag.Name}\n{tag.Description}",
        Term term => $"{string.Join('\n', term.AllNames)}\n{term.Explanation}",
        Page page => $"{page.Title}\n{page.Description}\n{EntryReader.Link().Replace(page.Introduction, " ")}",
        UserTask task => $"{task.Title}\n{string.Join('\n', task.Names)}\n{task.Rests?.For}\n{task.Summary}\n{string.Join('\n', task.History.Select(change => change.Text))}",
        Attachment attachment => $"{attachment.Name}\n{attachment.Description}",
        _ => throw new ArgumentException($"{entry.GetType().Name} is no entry a search finds.", nameof(entry)),
    };

    /// <summary>Indexes the entry's text, replacing what the index held for the entry before.</summary>
    public void Set(string id, string text) => Set(id, Words.Stems(text));

    /// <summary>Indexes the entry by the stems of its text, replacing what the index held for it before.</summary>
    public void Set(string id, IReadOnlyList<string> stems)
    {
        Remove(id);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (string stem in stems)
            counts[stem] = counts.GetValueOrDefault(stem) + 1;
        var shared = new string[counts.Count];
        int next = 0;
        foreach (var (stem, count) in counts)
        {
            if (!holders.TryGetValue(stem, out var holding))
                holders[stem] = holding = new Holders(stem);
            holding.Counts[id] = count;
            shared[next++] = holding.Stem;
        }
        entries[id] = (stems.Count, shared);
        totalLength += stems.Count;
    }

    /// <summary>Takes the entry out of the index.</summary>
    public void Remove(string id)
    {
        if (!entries.Remove(id, out var entry))
            return;
        totalLength -= entry.Length;
        foreach (string stem in entry.Stems)
        {
            var holding = holders[stem];
            holding.Counts.Remove(id);
            if (holding.Counts.Count == 0)
                holders.Remove(stem);
        }
    }

    /// <summary>
    /// Every entry that holds at least one of the units, with what ranks it. Each unit holds
    /// alternatives, each a set of stems, and an entry holds the unit where it holds every stem of
    /// one of them. BM25 weighs a unit as one word: it stands in an entry as often as its
    /// alternatives do together, an alternative as often as its least frequent stem, and it is as
    /// rare as the entries that hold it are few. So an entry ranks the same whichever of a term's
    /// names it holds, and a unit of one stem weighs as that stem alone.
    /// </summary>
    public Dictionary<string, Found> Find(IEnumerable<string[][]> units)
    {
        var found = new Dictionary<string, Found>(StringComparer.Ordinal);
        if (entries.Count == 0 || totalLength == 0)
            return found;
        double averageLength = (double)totalLength / entries.Count;
        foreach (var unit in units)
        {
            // How often the unit stands in each entry that holds it.
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var alternative in unit)
            {
                var holdings = new List<Holders>();
                foreach (string stem in alternative.Distinct(StringComparer.Ordinal))
                {
                    if (!holders.TryGetValue(stem, out var holding))
                    {
                        holdings.Clear();
                        break;
                    }
                    holdings.Add(holding);
                }
                if (holdings.Count == 0)
                    continue;
                // Only an entry that holds the rarest stem can hold them all.
                var rarest = holdings.MinBy(holding => holding.Counts.Count)!;
                foreach (string id in rarest.Counts.Keys)
                {
                    int count = holdings.Min(holding => holding.Counts.GetValueOrDefault(id));
                    if (count > 0)
                        counts[id] = counts.GetValueOrDefault(id) + count;
                }
            }
            double held = counts.Count;
            double rarity = Math.Log(1 + (entries.Count - held + 0.5) / (held + 0.5));
            foreach (var (id, count) in counts)
            {
                double lengthFactor = K1 * (1 - B + B * entries[id].Length / averageLength);
                double score = rarity * count * (K1 + 1) / (count + lengthFactor);
                var before = found.GetValueOrDefault(id);
                found[id] = new Found(before.Matched + 1, before.Score + score);
            }
        }
        return found;
    }
}
