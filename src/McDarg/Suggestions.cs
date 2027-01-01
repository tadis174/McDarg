using System.Globalization;
using System.Text;

namespace McDarg;

/// <summary>
/// The suggestions that the web view's search field lists as the user types, the terms above the
/// topic pages: the terms whose names and the topic pages whose titles hold a word beginning with
/// each typed word, case and accents ignored. A page whose title begins with the whole of what is
/// typed comes first, then the others by title; terms likewise by the name that matched. A
/// suggestion shows a title or a name, never a statement, so it counts neither as a read nor among
/// the day's searches.
/// </summary>
internal static class Suggestions
{
    // Fewer characters than this suggest nothing, since one letter matches most of the store.
    public const int MinimumLength = 2;

    public const int PagesShown = 5;
    public const int TermsShown = 3;

    /// <summary>A suggestion: where it leads, the title or name it shows, and for a term found under another name, that name.</summary>
    public sealed record Item(string Href, string Text, string? Also);

    public static (IReadOnlyList<Item> Pages, IReadOnlyList<Item> Terms) For(Store store, string typed)
    {
        typed = typed.Trim();
        var words = WordsOf(typed);
        if (typed.Length < MinimumLength || words.Count == 0)
            return ([], []);
        string whole = Fold(typed);
        var pages = store.Pages.Values
            .Where(page => Matches(page.Title, words))
            .OrderBy(page => Fold(page.Title).StartsWith(whole, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(page => page.Title, StringComparer.OrdinalIgnoreCase)
            .ThenBy(page => page.Id, StringComparer.Ordinal)
            .Take(PagesShown)
            .Select(page => new Item($"/{page.Id}", page.Title, null))
            .ToList();
        var terms = store.Terms.Values
            .Select(term => (Term: term, Name: term.AllNames.FirstOrDefault(name => Matches(name, words))))
            .Where(found => found.Name is not null)
            .OrderBy(found => Fold(found.Name!).StartsWith(whole, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(found => found.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(found => found.Term.Id, StringComparer.Ordinal)
            .Take(TermsShown)
            .Select(found => new Item($"/glossary#{found.Term.Id}", found.Term.Name, found.Name == found.Term.Name ? null : found.Name))
            .ToList();
        return (pages, terms);
    }

    static bool Matches(string text, IReadOnlyList<string> typed)
    {
        var words = WordsOf(text);
        return typed.All(word => words.Any(candidate => candidate.StartsWith(word, StringComparison.Ordinal)));
    }

    /// <summary>The words of a text, folded: letters and digits, apart at everything else.</summary>
    static List<string> WordsOf(string text)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        foreach (char c in Fold(text))
        {
            if (char.IsLetterOrDigit(c))
                word.Append(c);
            else if (word.Length > 0)
            {
                words.Add(word.ToString());
                word.Clear();
            }
        }
        if (word.Length > 0)
            words.Add(word.ToString());
        return words;
    }

    // Lower case without accents, so that "Muller" finds "Müller" and "Backup" finds "backup".
    static string Fold(string text)
    {
        var decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                folded.Append(c);
        return folded.ToString();
    }
}
