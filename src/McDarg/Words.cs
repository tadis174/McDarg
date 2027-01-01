using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using Snowball;

namespace McDarg;

/// <summary>
/// Turns text into the stems a search compares: English text, and the German text of copies. A
/// word is a run of letters and digits, in which an apostrophe between two letters and a dot
/// between two digits stay, so that user's and 10.0.15 are one word each. Words are folded to lower case without accents, very common words are
/// left out, and Snowball's English stemmer cuts each word to its stem, so that quoting, quotes and
/// quote all become quot. German text goes the same way through Snowball's German stemmer, so that
/// Lieferanten and Lieferant are one; its stems carry a mark that keeps them apart from English
/// ones. A word within a compound, such as Vertrag in Wartungsvertrag, is none of its own.
/// </summary>
internal static class Words
{
    // A longer run, such as a fingerprint or an encoded value, is no word anyone searches for.
    const int LongestWord = 64;

    // Words that stand in almost every English text and name no topic: the articles, the forms of
    // be, have and do, the modal verbs but can, may and will, which also name a thing or a month,
    // the commonest prepositions and conjunctions, the pronouns, the question words and the
    // negations. A search for one of them would make nearly every entry a hit.
    static readonly FrozenSet<string> Common = new[]
    {
        "a", "an", "the",
        "am", "are", "be", "been", "being", "is", "was", "were",
        "had", "has", "have", "having",
        "did", "do", "does", "doing",
        "could", "might", "must", "shall", "should", "would",
        "about", "as", "at", "by", "for", "from", "in", "into", "of", "on", "onto", "to", "with",
        "and", "because", "but", "if", "nor", "or", "so", "than", "then", "whether", "while",
        "he", "her", "hers", "him", "his", "i", "it", "its", "me", "my", "our", "she", "that", "their",
        "them", "there", "these", "they", "this", "those", "here", "we", "you", "your",
        "how", "what", "when", "where", "which", "who", "whom", "whose", "why",
        "no", "not",
    }.ToFrozenSet(StringComparer.Ordinal);

    // The same for German, folded as the text is: articles, pronouns, the forms of sein, haben and
    // werden, the modal verbs, prepositions, conjunctions and negations. A search looks for none of
    // them, and they tell a German text from an English one. The index holds them all the same,
    // since a term's name can hold one, such as Soll-Konzept, which Konzept alone does not name.
    static readonly FrozenSet<string> GermanCommon = new[]
    {
        "der", "die", "das", "den", "dem", "des", "ein", "eine", "einen", "einem", "einer", "eines",
        "kein", "keine", "keinen", "keinem", "keiner", "keines",
        "bin", "bist", "ist", "sind", "seid", "war", "waren", "ware", "sein", "gewesen",
        "habe", "haben", "hat", "hast", "hatte", "hatten", "gehabt",
        "werde", "werden", "wird", "wurde", "wurden", "worden",
        "kann", "konnen", "konnte", "konnten", "muss", "mussen", "musste", "soll", "sollen", "sollte", "sollten",
        "wollen", "wollte", "darf", "durfen", "mochte", "mochten",
        "ich", "du", "er", "sie", "es", "wir", "ihr", "mich", "mir", "dich", "dir", "ihn", "ihm", "ihnen", "uns", "euch", "sich", "man",
        "mein", "meine", "meinen", "dein", "deine", "deinen", "seine", "seinen", "seiner", "ihre", "ihren", "ihrer", "unser", "unsere", "unseren",
        "dieser", "diese", "dieses", "diesen", "diesem", "jeder", "jede", "jedes",
        "an", "am", "auf", "aus", "bei", "beim", "bis", "durch", "fur", "gegen", "im", "in", "ins", "mit", "nach", "ohne",
        "uber", "um", "unter", "vom", "von", "vor", "wegen", "zu", "zum", "zur", "zwischen",
        "und", "oder", "aber", "denn", "dass", "daß", "wenn", "weil", "ob", "als", "wie", "also", "sondern", "damit", "sowie",
        "nicht", "nichts", "noch", "nur", "auch", "schon", "so", "hier", "da", "dann", "dort",
        "was", "wer", "wen", "wem", "wo", "wann", "warum", "welche", "welcher", "welches",
    }.ToFrozenSet(StringComparer.Ordinal);

    // Very common German words that are English words as well, so that they tell neither language
    // from the other; those in both lists, such as in and so, count for neither anyway.
    static readonly FrozenSet<string> InBothLanguages = new[] { "also", "bin", "hat", "man", "war", "ware" }.ToFrozenSet(StringComparer.Ordinal);

    // Set before a German stem. No word holds it, so no German stem is taken for an English one.
    const string GermanMark = "de:";

    // Snowball's stemmer keeps the word it works on in the object, so each thread has its own, as
    // Snowball's README advises for stemming in several threads at once.
    [ThreadStatic]
    static EnglishStemmer? stemmer;

    [ThreadStatic]
    static GermanStemmer? germanStemmer;

    /// <summary>The stem of every word of the text that is not a very common one, in their order.</summary>
    public static List<string> Stems(string text)
    {
        var stems = new List<string>();
        foreach (string word in Split(Fold(text)))
        {
            if (!Common.Contains(word))
                stems.Add((stemmer ??= new EnglishStemmer()).Stem(word));
        }
        return stems;
    }

    /// <summary>
    /// The German stem, marked as such, of every word of the text that is no very common English
    /// one, in their order; the very common German ones are among them.
    /// </summary>
    public static List<string> GermanStems(string text)
    {
        var stems = new List<string>();
        foreach (var (start, length) in Bounds(text))
        {
            string word = text.Substring(start, length);
            string folded = Fold(word);
            if (folded.Length > 0 && !Common.Contains(folded))
                stems.Add(GermanStem(word));
        }
        return stems;
    }

    // Snowball's German stemmer takes the word with its umlauts and gives the stem without them. It
    // cuts an ending such as 's only after the plain apostrophe.
    static string GermanStem(string word) =>
        GermanMark + Fold((germanStemmer ??= new GermanStemmer()).Stem(word.Replace('’', '\'').ToLowerInvariant().Normalize(NormalizationForm.FormC)));

    /// <summary>
    /// Whether the very common words of the text are German ones more often than English ones, by
    /// at least the number of words given, or null where they speak clearly for neither, as where
    /// the text holds none.
    /// </summary>
    public static bool? IsGerman(string text, int least)
    {
        int balance = 0;
        foreach (string word in Split(Fold(text)))
        {
            bool english = Common.Contains(word);
            if (english != GermanCommon.Contains(word) && !InBothLanguages.Contains(word))
                balance += english ? -1 : 1;
        }
        return Math.Abs(balance) < least ? null : balance > 0;
    }

    /// <summary>
    /// Each word of the text that is not a very common one, with where it stands in the text as
    /// given, its stem and, unless it is a very common German word, its German stem, so that an
    /// excerpt can show a word a search found. A word is split from the text as given rather than
    /// from the folded text, whose length can differ, and comes to the same stem as in
    /// <see cref="Stems"/>.
    /// </summary>
    public static IEnumerable<(int Start, int Length, string Stem, string? German)> Spans(string text)
    {
        foreach (var (start, length) in Bounds(text))
        {
            string word = text.Substring(start, length);
            string folded = Fold(word);
            if (folded.Length > 0 && !Common.Contains(folded))
                yield return (start, length, (stemmer ??= new EnglishStemmer()).Stem(folded), GermanCommon.Contains(folded) ? null : GermanStem(word));
        }
    }

    /// <summary>The text in lower case without accents, composed as Snowball's stemmer expects it.</summary>
    static string Fold(string text)
    {
        string decomposed = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        foreach (char c in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                folded.Append(c == '’' ? '\'' : c);
        }
        return folded.ToString().Normalize(NormalizationForm.FormC);
    }

    static IEnumerable<string> Split(string text)
    {
        foreach (var (start, length) in Bounds(text))
            yield return text.Substring(start, length);
    }

    /// <summary>Where each word of the text starts and how long it is, leaving out runs longer than <see cref="LongestWord"/>.</summary>
    static IEnumerable<(int Start, int Length)> Bounds(string text)
    {
        int start = -1;
        for (int index = 0; index <= text.Length; index++)
        {
            // An accent written as a mark of its own stays within its word, which folding drops it from.
            bool inWord = index < text.Length && (char.IsLetterOrDigit(text[index]) || start >= 0 && (Joins(text, index)
                || CharUnicodeInfo.GetUnicodeCategory(text[index]) == UnicodeCategory.NonSpacingMark));
            if (inWord && start < 0)
                start = index;
            else if (!inWord && start >= 0)
            {
                if (index - start <= LongestWord)
                    yield return (start, index - start);
                start = -1;
            }
        }
    }

    /// <summary>
    /// Whether the character at <paramref name="index"/> joins the letters or digits on both its
    /// sides; the typographic apostrophe joins as the plain one does, which folding makes it.
    /// </summary>
    static bool Joins(string text, int index) => index + 1 < text.Length && (
        text[index] is '\'' or '’' && char.IsLetter(text[index - 1]) && char.IsLetter(text[index + 1]) ||
        text[index] == '.' && char.IsDigit(text[index - 1]) && char.IsDigit(text[index + 1]));
}
