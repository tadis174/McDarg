namespace McDarg;

/// <summary>A passage of a copy that a search found: its source, the piece of read's with_content it stands in, its text and its rank.</summary>
internal sealed record PassageHit(string Source, int Piece, string Text, Found Found);

/// <summary>
/// The search index of the copies' content: every copy whose content is text that reads as UTF-8,
/// and every PDF, .docx and mail copy whose text can be read, cut into passages of up to about
/// <see cref="PassageLength"/> characters. It is an index of its own beside the entries' index,
/// so that the content of copies, which is unchecked material, neither changes how the entries
/// rank nor takes their place among the first hits. A passage lies within one piece of the copy
/// as read with with_content delivers it, with as_text for a PDF, .docx or mail, so that a hit names
/// the piece to read. Copies come in the language they were written in, so a passage in German is
/// indexed by its German stems and any other by its English ones, and a search looks for both.
/// </summary>
/// <remarks>
/// The passages' text is held in memory, so that a search shows an excerpt without reading files.
/// The observation at start measures the memory it takes together with the entries' index. What
/// would overturn holding it: that observation crossing its threshold in settings.yaml.
/// </remarks>
internal sealed class Passages
{
    const int PassageLength = 1_000;

    readonly SearchIndex index = new();

    // Each passage by its key, the source's identifier, a hash sign and the passage's number.
    readonly Dictionary<string, (string Source, int Piece, string Text)> passages = new(StringComparer.Ordinal);

    // The keys of each source's passages, so that a change replaces them all.
    readonly Dictionary<string, List<string>> ofSource = new(StringComparer.Ordinal);

    // The content file and media type each source's passages were read from. A copy's content
    // never changes, so a change of the source that keeps both, such as of its title, reads
    // nothing again, which for a long PDF would hold the write lock for seconds.
    readonly Dictionary<string, (string File, string Type)> readFrom = new(StringComparer.Ordinal);

    /// <summary>
    /// Indexes the content of the source, replacing what the index held for it before. A source
    /// without content of its own, a reference, or content without text that can be read leaves
    /// nothing in the index; content that cannot be read leaves what the index held before.
    /// </summary>
    public void Set(string folder, Source source)
    {
        if (!source.IsCopy || source.ContentFile is not { } file || source.MediaType is not { } mediaType)
        {
            Remove(source.Id);
            return;
        }
        string type = CopyText.TypeOf(mediaType);
        if (!ReadTool.IsText(type) && !CopyText.IsDocument(type))
        {
            Remove(source.Id);
            return;
        }
        if (readFrom.TryGetValue(source.Id, out var was) && was == (file, type))
            return;
        string? text;
        try
        {
            text = CopyText.Of(Path.Combine(folder, Ids.Folder(Kind.Source), file), type).Text;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A copy never changes, so a content held in a lock for a moment, such as by a virus
            // scanner, keeps the passages read before rather than dropping out of the search.
            return;
        }
        Remove(source.Id);
        readFrom[source.Id] = (file, type);
        if (text is null)
            return;
        bool document = CopyText.IsDocument(type);
        bool german = Words.IsGerman(document ? CopyText.WithoutAdditions(text, type) : text, least: 1) ?? false;
        var keys = new List<string>();
        var pieces = ReadTool.Pieces(text);
        for (int piece = 0; piece < pieces.Count; piece++)
        {
            foreach (string passage in Cut(pieces[piece]))
            {
                if (string.IsNullOrWhiteSpace(passage))
                    continue;
                string key = $"{source.Id}#{keys.Count + 1}";
                passages[key] = (source.Id, piece + 1, passage);
                // What McDarg added, such as the lines that name a PDF's pages, stays in the
                // passage's text but out of its words. A passage whose words do not speak clearly
                // for either language, such as a list of names with a single von, counts as
                // written in the copy's.
                string words = document ? CopyText.WithoutAdditions(passage, type) : passage;
                index.Set(key, Words.IsGerman(words, least: 2) ?? german ? Words.GermanStems(words) : Words.Stems(words));
                keys.Add(key);
            }
        }
        if (keys.Count > 0)
            ofSource[source.Id] = keys;
    }

    /// <summary>Takes the source's passages out of the index.</summary>
    public void Remove(string sourceId)
    {
        readFrom.Remove(sourceId);
        if (!ofSource.Remove(sourceId, out var keys))
            return;
        foreach (string key in keys)
        {
            passages.Remove(key);
            index.Remove(key);
        }
    }

    /// <summary>The passages holding at least one of the units, the best first, ranked as the entries are.</summary>
    public IEnumerable<PassageHit> Find(IEnumerable<string[][]> units) =>
        index.Find(units)
            .OrderByDescending(pair => pair.Value.Matched)
            .ThenByDescending(pair => pair.Value.Score)
            .ThenBy(pair => passages[pair.Key].Source, StringComparer.Ordinal)
            .ThenBy(pair => int.Parse(pair.Key[(pair.Key.IndexOf('#') + 1)..]))
            .Select(pair => new PassageHit(passages[pair.Key].Source, passages[pair.Key].Piece, passages[pair.Key].Text, pair.Value));

    /// <summary>
    /// A piece in passages of at most <see cref="PassageLength"/> characters, each cut, where it
    /// can be in its second half, at an empty line, else at a line break, else at a space.
    /// </summary>
    static IEnumerable<string> Cut(string piece)
    {
        for (int start = 0; start < piece.Length;)
        {
            int length = Math.Min(PassageLength, piece.Length - start);
            if (start + length < piece.Length)
            {
                int least = start + PassageLength / 2;
                int cut = piece.LastIndexOf("\n\n", start + length - 1, length, StringComparison.Ordinal);
                if (cut < least)
                    cut = piece.LastIndexOf('\n', start + length - 1, length);
                if (cut < least)
                    cut = piece.LastIndexOf(' ', start + length - 1, length);
                if (cut >= least)
                    length = cut + 1 - start;
                else if (char.IsHighSurrogate(piece[start + length - 1]))
                    length--;
            }
            yield return piece.Substring(start, length);
            start += length;
        }
    }

    /// <summary>
    /// About 200 characters of the passage around the first word that a search found in it, with
    /// its white space run together, marked with … where it is cut.
    /// </summary>
    public static string Excerpt(string passage, IReadOnlySet<string> stems)
    {
        const int Around = 200;
        int at = 0;
        foreach (var (start, _, stem, german) in Words.Spans(passage))
        {
            if (stems.Contains(stem) || german is not null && stems.Contains(german))
            {
                at = start;
                break;
            }
        }
        const int Slack = 20;
        int from = Math.Max(0, at - Around / 4);
        int to = Math.Min(passage.Length, from + Around);
        from = Math.Max(0, to - Around);
        // Cut at a space near either end, so that no word is shown in part, keeping the word found.
        if (from > 0)
        {
            for (int index = from; index < Math.Min(at, from + Slack); index++)
            {
                if (char.IsWhiteSpace(passage[index]))
                {
                    from = index + 1;
                    break;
                }
            }
        }
        if (to < passage.Length)
        {
            for (int index = to - 1; index > Math.Max(at, to - Slack); index--)
            {
                if (char.IsWhiteSpace(passage[index]))
                {
                    to = index;
                    break;
                }
            }
        }
        if (from < to && char.IsLowSurrogate(passage[from]))
            from++;
        if (to < passage.Length && to > from && char.IsHighSurrogate(passage[to - 1]))
            to--;
        string shown = string.Join(' ', passage[from..to].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return $"{(from > 0 ? "…" : "")}{shown}{(to < passage.Length ? "…" : "")}";
    }
}
