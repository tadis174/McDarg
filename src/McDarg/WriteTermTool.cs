using System.ComponentModel;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool write_term. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed class WriteTermTool
{
    public const string Description = """
        Creates a term of the glossary or changes it. A term names a thing the store's texts speak of: its name, its other names, such as an acronym, a long form or another spelling, and an explanation of what it denotes. Where the words of a search hold one of its names, search also looks for the others. To create one, leave out id; to change one, pass its id and the sealed value from reading it in the full form. Every call names your exact model name.

        name is the name the store's texts mostly use. names lists the other names; passing names replaces the list. No two names in the store may come to the same search words: search with kind term first, and extend a term the store holds rather than creating a second. explanation says in a sentence or two what the term denotes, so that a reader knows which thing is meant; it claims nothing that needs a source, since a claim about the thing itself is a statement. Merging two terms is delete with the term kept as replacement, which takes over the other's names.

        Where the store's reading language is not English, which reading a term in the full form names, the web view's glossary shows each term in it, with its English name beside: give translated_name and translated_explanation with a new term, and with a new name or explanation. translated_name is the name an author of that language would use, for a program or a game the one its own translation uses, and the English name again where the language has none of its own. translated_explanation translates every sentence, with nothing added or left out; names of programs, types, files and commands stay as they are. A name or an explanation changed without them shows in English until the term has them, which the answer names; a call may give the two alone.
        """;

    [McpServerTool(Name = "write_term", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WriteTerm(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The term to change; left out to create one.")] string? id = null,
        [Description("The term's sealed value; with `id` only.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("The term's name. Required to create.")] string? name = null,
        [Description("The term's other names; replaces the list.")] List<string>? names = null,
        [Description("What the term denotes. Required to create.")] string? explanation = null,
        [Description("The name in the store's reading language, where that is not English; the English name where that language has none of its own.")] string? translated_name = null,
        [Description("With `translated_name`: the explanation in that language.")] string? translated_explanation = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            Term? old = null;
            bool anew = false;
            if (id is not null)
            {
                var (entry, faulty, refusal) = Tools.Target(store, seals, id, @sealed, Kind.Term);
                if (refusal is not null)
                    return refusal;
                (old, anew) = ((Term?)entry, faulty);
            }
            else if (@sealed is not null)
                return Tools.Refuse("sealed goes with id, to change an existing term; leave both out to create one.");

            string? newName = name is null ? null : Tools.Clean(name);
            var newNames = names?.Select(other => Tools.Clean(other ?? "")).ToList();
            string? newExplanation = explanation is null ? null : Tools.Clean(explanation);
            if (old is null && newName is null)
                return Tools.Refuse("name is missing, which a new term requires.");
            if (old is null && newExplanation is null)
                return Tools.Refuse("explanation is missing, which a new term requires: a sentence or two on what the term denotes.");
            bool translates = translated_name is not null || translated_explanation is not null;
            if (old is not null && newName is null && newNames is null && newExplanation is null && !translates)
                return Tools.Refuse("The call changes nothing: give name, names, explanation, or translated_name with translated_explanation.");
            if (newName is not null && Tools.OneLineOnly("name", newName) is { } badName)
                return badName;
            foreach (var (other, index) in (newNames ?? []).Select((other, index) => (other, index + 1)))
            {
                if (Tools.OneLineOnly($"names[{index}]", other) is { } badOther)
                    return badOther;
            }
            if (newExplanation is { Length: 0 })
                return Tools.Refuse("explanation is empty, where a sentence or two on what the term denotes belongs.");
            if (newExplanation is not null && EntryReader.TranslationHeading().IsMatch(newExplanation))
                return Tools.Refuse($"explanation holds the line {EntryReader.TranslationLine}, below which the term's file holds its translation. Write it otherwise.");
            var language = store.Settings.ReadingLanguage;
            if (translates && language == Languages.English)
                return Tools.Refuse("The store's reading language is English, so its terms need no translation. Leave translated_name and translated_explanation out; the user chooses another language in the web view's settings.");
            string nameIn = Tools.Clean(translated_name ?? ""), explanationIn = Tools.Clean(translated_explanation ?? "");
            if (translates && (nameIn.Length == 0 || explanationIn.Length == 0))
                return Tools.Refuse($"{(nameIn.Length == 0 ? "translated_name" : "translated_explanation")} is missing: a term's name and its explanation are translated together. Where {language.Name} has no name of its own, translated_name is the English one.");
            if (translates && Tools.OneLineOnly("translated_name", nameIn) is { } badTranslatedName)
                return badTranslatedName;

            string finalName = newName ?? old!.Name;
            IReadOnlyList<string> finalNames = newNames ?? old?.Names ?? [];
            if (Refusal(store, id, old, [finalName, .. finalNames]) is { } refused)
                return refused;

            var stamp = Tools.StampOf(server, model);
            string finalExplanation = newExplanation ?? old!.Explanation;
            bool described = old is null || old.Name != finalName || !old.Names.SequenceEqual(finalNames, StringComparer.Ordinal) || old.Explanation != finalExplanation;
            // The translation belongs to the name and the explanation, so other names leave it as it is.
            var kept = old is not null && old.Name == finalName && old.Explanation == finalExplanation ? old.Translated : null;
            var translated = !translates ? kept
                : kept is not null && (kept.Language, kept.Name, kept.Explanation) == (language.Code, nameIn, explanationIn) ? kept
                : new TermTranslation(language.Code, stamp, nameIn, explanationIn);
            // A call that gives a translation alone leaves the term as it was described.
            var term = new Term(id ?? Ids.New(Kind.Term, store.Exists), finalName, finalNames, described ? stamp : old!.Described, finalExplanation) { Translated = translated };
            string lacking = term.IsIn(language) ? "" : $"\nNo {language.Name} version yet, so shown in English. Give it with write_term, translated_name and translated_explanation.";
            if (!described && translated == old!.Translated)
                return Tools.Answer($"{term.Id} {term.Name} unchanged, sealed {Tools.SealOf(store, seals, term.Id)}{lacking}");
            var change = new Change(store, stamp);
            change.Put(term);
            change.Commit();
            string done = !described ? "translated" : old is not null ? "changed" : anew ? "written anew" : "created";
            return Tools.Answer($"{term.Id} {term.Name} {done}, sealed {Tools.SealOf(store, seals, term.Id)}{lacking}");
        });

    /// <summary>
    /// The refusal for names that search could not tell apart, or null: a name that holds no word
    /// search compares, two of the term's names that come to the same words, or a name that comes
    /// to the words of another term's name, in use or in a faulty file, which would make both
    /// faulty at the next start. A name that <paramref name="old"/> holds already is no new
    /// collision with a faulty file, since keeping it changes nothing at the next start.
    /// </summary>
    static CallToolResult? Refusal(Store store, string? id, Term? old, IReadOnlyList<string> names)
    {
        var own = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string name in names)
        {
            string key = Glossary.Key(name);
            if (key.Length == 0)
                return Tools.Refuse($"The name {name} holds no word that search compares: very common words such as the or of count for nothing, and so do punctuation and runs of more than 64 letters and digits. Give a name with a word that search finds.");
            if (own.TryGetValue(key, out string? twin))
                return Tools.Refuse($"The names {twin} and {name} come to the same search words, so that search cannot tell them apart. Give that name once.");
            own[key] = name;
        }
        foreach (var other in store.Terms.Values.Where(other => other.Id != id).OrderBy(other => other.Id, StringComparer.Ordinal))
        {
            foreach (string otherName in other.AllNames)
            {
                if (own.TryGetValue(Glossary.Key(otherName), out string? name))
                    return Tools.Refuse($"The name {name} comes to the same search words as {otherName}, a name of the term {other.Name} ({other.Id}). Extend that term rather than creating a second, or choose other words.");
            }
        }
        var held = old is null
            ? new HashSet<string>(StringComparer.Ordinal)
            : old.AllNames.Select(Glossary.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var (faulty, faultyNames) in store.FaultyTermNames.Where(pair => pair.Key != id).OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            foreach (string otherName in faultyNames)
            {
                string key = Glossary.Key(otherName);
                if (!held.Contains(key) && own.TryGetValue(key, out string? name))
                    return Tools.Refuse($"The name {name} comes to the same search words as {otherName}, a name in the file of {faulty}, which is faulty. Choose other words, or write {faulty} anew without that name first.");
            }
        }
        return null;
    }
}
