using System.ComponentModel;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool write_text. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed partial class WriteTextTool
{
    public const string Description = """
        Writes the reading text of a section or the overview of a page, records its check, or removes it. A reading text is what a person reads in the web view: plain words that connect a section's statements, which stand folded beneath; the overview opens the page. Every call names your exact model name.

        of names the section or the page. Where it has a text already, pass its sealed value, from the full form of the text itself, whose identifier the full form of the section or page names.

        text is plain paragraphs. After each sentence stand the statements it rests on in square brackets, such as [stm-3fq8wz2k, stm-h7m2p4xa], and every paragraph ends with them. A sentence claims nothing its statements do not say: no number, condition or reason they lack. A section's text names only the section's statements and refers to no other section; it explains its terms itself, unless the page opens with a section of basics for terms that several sections share. It opens with how the section's parts work together, such as that either of two tests is enough. The overview names statements of the page and says in a few sentences what the page covers and how its parts hang together. No links and no headings.

        The text tells what holds now. It leaves out dates, versions, counts of cases and what held before, which stay readable in the statements beneath: of a past observation it says what follows for today, or nothing, and a finding under one version counts as holding now unless another statement says otherwise. A version stands in it only where the reader needs it to act. A section wholly about a former state gets one to three sentences and no diagram. The checker counts none of this as an error.

        diagram is an SVG drawing shown below the text. Draw one wherever a section describes steps, a choice between cases, a spatial arrangement or parts that work together. It shows one single thought, with at most about 20 words in short labels. Every label and arrow names the statements it rests on, as in data-statements="stm-3fq8wz2k stm-h7m2p4xa". It holds shapes, text, groups, markers and gradients alone, at most 100,000 characters. Where the text has a diagram already, writing the text anew and checking it each need diagram as well: a new drawing, empty, or the word keep, once you have seen that every label and arrow still fits its statements and the text.

        A text shows only once another than its writer has checked it: a helper with a context of its own that has not seen the writing reads the text with read and full set, and each statement it names; corrects every sentence, label and arrow that says more or something else than its statements; and calls write_text with checked and corrections, how many it corrected, passing text only where it changed it and, where there is a diagram, the corrected drawing or keep.

        translation is the checked text in the store's reading language, where that is not English; the answer to a check asks for it. The checker translates, with the check or in the next call: every sentence, with nothing added, left out or changed, in the plain words an author of that language would choose, and with names of programs, types, files and commands as they are. Its paragraphs, and the statements after its sentences, stand as in the text; a sentence may become two, each followed by the same statements. Where the text has a diagram, translated_diagram goes with it: the same drawing with its labels translated, moved only where they need more room, or the word same. A text or drawing written anew loses its translation.

        A text goes stale when a statement it names changes its text or its trust level or leaves the store, or its section's list of statements changes; a pending check alone does not. A stale text no longer shows. The answer of a change names the texts it made stale and the sections and pages it touched that have none: have each written by one helper and checked by another, where your program offers helpers; otherwise they wait on the list of work. remove deletes a text; a text goes with its section or page.
        """;

    // The value of diagram that leaves the present diagram as it is.
    const string Keep = "keep";

    // The value of translated_diagram that lets the text's own diagram serve the translation as well.
    const string Same = "same";

    // The statements a sentence rests on, as the text names them after it.
    [GeneratedRegex(@"\[(?<ids>stm-[0-9a-hjkmnp-tv-z]{8}(?:,\s*stm-[0-9a-hjkmnp-tv-z]{8})*)\]")]
    internal static partial Regex Anchor();

    // A sentence's full stop may stand before its statements or after them.
    [GeneratedRegex(@"\[(?:stm-[0-9a-hjkmnp-tv-z]{8}(?:,\s*stm-[0-9a-hjkmnp-tv-z]{8})*)\][.!?:;]?\s*\z")]
    private static partial Regex AnchorAtEnd();

    [GeneratedRegex(@"\n[ \t]*\n\s*")]
    private static partial Regex Paragraph();

    [GeneratedRegex(@"\s*\[(?:stm-[0-9a-hjkmnp-tv-z]{8}(?:,\s*stm-[0-9a-hjkmnp-tv-z]{8})*)\]")]
    private static partial Regex AnchorWithSpace();

    /// <summary>A reading text as a person reads it, without the statements each sentence names.</summary>
    public static string Plain(string body) => AnchorWithSpace().Replace(body, "");

    // Where a sentence ends: at the statements it names, which stand before its full stop or after
    // it, or, where the next one names them for both, at a full stop with a capital letter behind it.
    // Such a full stop after a number or an abbreviation can stand within a sentence, above all in
    // German, whose nouns have capitals, so it counts for none: a second sentence shown does less
    // harm than one cut in its middle.
    [GeneratedRegex(@"[.!?][""”“»«)`]*\s*\[stm-[^\]]*\]|\[stm-[^\]]*\][.!?]|(?<=\p{L}{2}[""”“»«)`]*[.!?][""”“»«)`]*)(?<!\b(?:Abb|Abs|allg|approx|bspw|bzw|ca|Dr|engl|etc|evtl|exkl|ggf|incl|inkl|insb|Kap|max|min|Mio|Mr|Mrd|Mrs|Nr|Prof|sog|St|Std|usw|vgl|vs|zzgl)\.)(?=\s+\p{Lu})")]
    private static partial Regex SentenceEnd();

    /// <summary>
    /// The first sentence of a reading text as a person reads it, or its first paragraph where no
    /// sentence ends within it. A sentence quoted within another does not end it.
    /// </summary>
    public static string FirstSentence(string body)
    {
        string paragraph = Paragraph().Split(body)[0];
        var end = SentenceEnd().Matches(paragraph).FirstOrDefault(end => !EndsInQuotation(paragraph[..(end.Index + end.Length)]));
        return Plain(end is null ? paragraph : paragraph[..(end.Index + end.Length)]);
    }

    /// <summary>Whether a quotation, in the marks of English, German or French, still stands open at the end of the text.</summary>
    static bool EndsInQuotation(string text)
    {
        string? closing = null;
        foreach (char character in text)
        {
            if (closing is not null)
                closing = closing.Contains(character) ? null : closing;
            else
                closing = character switch { '"' => "\"", '„' => "“”", '“' => "”", '«' => "»", '»' => "«", _ => null };
        }
        return closing is not null;
    }

    /// <summary>
    /// A reading text as a model reads it for use: each sentence's statements give way to the
    /// notes of those not established or waiting for a check, such as (possible), so that a model
    /// does not take a sentence on an uncertain statement for established knowledge.
    /// </summary>
    public static string WithNotes(Store store, string body) => AnchorWithSpace().Replace(body, anchor =>
    {
        var notes = Anchor().Match(anchor.Value).Groups["ids"].Value.Split(',', StringSplitOptions.TrimEntries)
            .Select(id => store.Statements.TryGetValue(id, out var statement) ? Tools.Note(store, statement).Trim() : "")
            .Where(note => note.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return notes.Count == 0 ? "" : " " + string.Join(" ", notes);
    });

    [McpServerTool(Name = "write_text", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WriteText(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        McpServer server,
        [Description("The section or page the text belongs to.")] string of,
        [Description("The text's sealed value, where the section or page has a text already.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("The text, each sentence followed by the statements it rests on in square brackets. Required to create.")] string? text = null,
        [Description("An SVG drawing shown below the text; keep leaves the present one, empty removes it. Required to write a text anew or check it where it has a diagram.")] string? diagram = null,
        [Description("Records that you checked the text, as another than its writer. Default false.")] bool @checked = false,
        [Description("With `checked`: how many sentences, labels and arrows you corrected.")] int? corrections = null,
        [Description("The checked text in the store's reading language, each sentence followed by the same statements as in the text.")] string? translation = null,
        [Description("With `translation`, where the text has a diagram: the drawing with translated labels, or the word same where none needs translating.")] string? translated_diagram = null,
        [Description("Deletes the text. Default false.")] bool remove = false) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            bool isPage = store.Pages.TryGetValue(of ?? "", out var page);
            bool isSection = store.Sections.TryGetValue(of ?? "", out var place);
            if (!isPage && !isSection)
                return Tools.NoEntry("of", of, "a section or a page");
            ReadingText? old = store.TextOf.TryGetValue(of!, out var oldId) ? store.Texts[oldId] : null;
            if (old is not null)
            {
                if (Tools.Unsealed(store, seals, old.Id, @sealed) is { } unsealed)
                    return unsealed;
            }
            else if (@sealed is not null)
                return Tools.Refuse($"{of} has no reading text yet, so there is no sealed value to pass; leave sealed out to create one.");
            if (store.Real.TextOf.TryGetValue(of!, out var hiddenText) && store.IsHidden(hiddenText))
                return Tools.Refuse($"{of} has a reading text already, {hiddenText}, which restates protected statements or what a statement said before and is not shown to this application, so it cannot change it either. An application that sees everything can.");
            if (FaultyTextOf(store, of!) is { } faulty)
                return Tools.Refuse($"The faulty file of {faulty} names {of} already. Delete {faulty} with delete first, or repair it.");

            var stamp = Tools.StampOf(server, model);
            if (remove)
            {
                if (old is null)
                    return Tools.Refuse($"{of} has no reading text to remove.");
                if (text is not null || diagram is not null || @checked || translation is not null || translated_diagram is not null)
                    return Tools.Refuse("remove deletes the text and goes alone: leave out text, diagram, checked and translation.");
                var removal = new Change(store, stamp);
                removal.Remove(old.Id);
                removal.Commit();
                return Tools.Answer($"{old.Id} reading text of {Subject(store, of!)} removed");
            }

            if (corrections is not null && !@checked)
                return Tools.Refuse("corrections goes with checked: it counts what the checker corrected.");
            if (@checked && old is null)
                return Tools.Refuse($"checked records the check of a text another wrote, and {of} has no reading text yet. Write it first, and have another helper check it.");
            if (@checked && corrections is null)
                return Tools.Refuse("corrections is missing, which checked requires: the number of sentences, labels and arrows you corrected, 0 where you corrected nothing.");
            if (corrections is < 0)
                return Tools.Refuse($"corrections is {corrections}, where a whole number from 0 on belongs.");
            var language = store.Settings.ReadingLanguage;
            if (translation is null && translated_diagram is not null)
                return Tools.Refuse("translated_diagram goes with translation: give the translated text whole in the same call.");
            if (translation is not null && language == Languages.English)
                return Tools.Refuse("The store's reading language is English, so its texts need no translation. The user chooses another language in the web view's settings.");
            bool keep = diagram?.Trim() == Keep;
            if (translation is not null && !@checked)
            {
                // Writer and checker may still change the text, so only one that shows is translated.
                if (text is not null || (diagram is not null && !keep))
                    return Tools.Refuse("translation goes with a checked text, and this call writes the text or its diagram anew. Leave translation out; the helper that checks the text translates it.");
                if (old is null)
                    return Tools.Refuse($"{of} has no reading text to translate yet. Write it first, and have another helper check it.");
                if (store.Staleness(old) is { Count: > 0 } reasons)
                    return Tools.Refuse($"{old.Id} is stale, since {string.Join("; ", reasons)}, so there is no current text to translate. Have it written anew and checked first.");
                if (old.Check is null)
                    return Tools.Refuse($"{old.Id} is not checked yet, and only a checked text is translated. Check it first, or pass translation with checked.");
            }
            if (old is null && text is null)
                return Tools.Refuse("text is missing, which a new reading text requires.");
            if (old is not null && text is null && (diagram is null || keep) && !@checked && translation is null)
                return Tools.Refuse("The call changes nothing: give text, diagram, checked, translation or remove.");

            string body = text is null ? old!.Body : Tools.Clean(text);
            if (text is not null && Unfit(body, "text") is { } badText)
                return Tools.Refuse(badText);

            string? oldDiagram = null;
            if (old is not null && store.HasDiagram(old.Id))
            {
                try
                {
                    // The file ends in a line break, which the diagram as passed does not hold.
                    oldDiagram = File.ReadAllText(Path.Combine(store.Folder, Store.DiagramOf(old.Id))).Trim();
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    return Tools.Refuse($"The diagram of {old.Id} cannot be read: {e.Message} Repeat the call in a moment.");
                }
            }
            if (keep && oldDiagram is null)
                return Tools.Refuse($"diagram is {Keep}, but {of} has no diagram to keep. Leave diagram out, or pass a drawing.");
            // A diagram the call says nothing of would stay unseen beside the new text and count as
            // resting on the statements as they stand now, so writer and checker each say what becomes of it.
            if (oldDiagram is not null && diagram is null && (text is not null || @checked))
                return Tools.Refuse($"{old!.Id} has a diagram, and the call does not say what becomes of it. Look at it beside the text, as read shows it with full set, and pass diagram: a new drawing, an empty value to remove it, or {Keep} where every label and arrow still says what its statements say and still fits the text.");
            string? finalDiagram = diagram is null || keep ? oldDiagram : diagram.Trim().Length == 0 ? null : diagram.Trim();
            var named = Named(body);
            if (finalDiagram is not null)
            {
                var (drawn, problem) = Diagrams.Check(finalDiagram);
                if (problem is not null)
                    return Tools.Refuse(problem);
                named.AddRange(drawn.Where(id => !named.Contains(id)));
            }

            var allowed = isSection
                ? place.Section.Statements.ToHashSet(StringComparer.Ordinal)
                : page!.Sections.SelectMany(section => section.Statements).ToHashSet(StringComparer.Ordinal);
            foreach (string id in named)
            {
                if (store.IsHidden(id))
                    return Tools.Refuse($"The text or its diagram names {id}, which is protected and not shown to this application. Name only statements it sees.");
                if (!store.Statements.ContainsKey(id))
                    return Tools.Refuse($"The text or its diagram names {id}, which is no statement in use. Name only statements the {(isSection ? "section" : "page")} holds.");
                // A translation alone names nothing new, so it also serves an overview that names a statement the page has given up since.
                if (!allowed.Contains(id) && (translation is null || @checked))
                    return Tools.Refuse(isSection
                        ? $"The text or its diagram names {id}, which the section {of} does not hold. A section's text claims only what its own statements say; place the statement in the section with write_page first, or leave it out."
                        : $"The overview or its diagram names {id}, which stands in no section of {of}. Name only the page's statements.");
            }

            bool textChanged = old is null || body != old.Body;
            bool diagramChanged = finalDiagram != oldDiagram;
            Translation? translated = null;
            string? translatedDrawing = null;
            if (translation is not null)
            {
                string translatedBody = Tools.Clean(translation);
                if (Unfit(translatedBody, "translation") is { } badTranslation)
                    return Tools.Refuse(badTranslation);
                if (Unlike(body, translatedBody) is { } unlike)
                    return Tools.Refuse(unlike);
                if (UnlikeDrawing(finalDiagram, translated_diagram, language) is { } unlikeDrawing)
                    return Tools.Refuse(unlikeDrawing);
                translated = new Translation(language.Code, stamp, translatedBody);
                translatedDrawing = translated_diagram?.Trim() is { } drawn && drawn != Same ? drawn : null;
            }
            if (@checked && corrections > 0 && !textChanged && !diagramChanged)
                return Tools.Refuse($"corrections is {corrections}, but the call changes neither text nor diagram. Pass what you corrected, or give corrections 0.");
            var restsOn = named.Select(id => store.BasisNow(id)!).ToList();
            var reading = new ReadingText(
                old?.Id ?? Ids.New(Kind.Text, store.Exists),
                of!,
                // A check keeps the writer's record; the checker's corrections stand in the check.
                @checked || translated is not null ? old!.Written : stamp,
                restsOn,
                isSection ? place.Section.Statements.ToList() : null,
                @checked ? new TextCheck(corrections!.Value, stamp) : translated is not null ? old!.Check : null,
                body,
                // A check that changed nothing leaves the translation as true to the text as it was.
                translated ?? (@checked && !textChanged && !diagramChanged ? old!.Translation : null));
            // A stale text written again in the same words records the statements as they stand and waits for a check.
            if (old is not null && !@checked && translated is null && !textChanged && !diagramChanged && store.Staleness(old).Count == 0)
                return Tools.Answer($"{old.Id} reading text of {Subject(store, of!)} unchanged, sealed {Tools.SealOf(store, seals, old.Id)}");

            var change = new Change(store, stamp);
            change.Put(reading);
            if (diagramChanged)
            {
                if (finalDiagram is null)
                    change.Delete(Store.DiagramOf(reading.Id));
                else
                    change.WriteFile(Store.DiagramOf(reading.Id), Encoding.UTF8.GetBytes(finalDiagram + "\n"));
            }
            if (reading.Translation is null || translated is not null)
            {
                foreach (var other in Languages.All.Where(other => other != Languages.English && store.HasDiagram(reading.Id, other)))
                    change.Delete(Store.DiagramOf(reading.Id, other));
            }
            if (translatedDrawing is not null)
                change.WriteFile(Store.DiagramOf(reading.Id, language), Encoding.UTF8.GetBytes(translatedDrawing + "\n"));
            change.Commit();

            string done = @checked ? "checked" : translated is not null ? "translated" : old is null ? "created" : "changed";
            string shows = (reading.Check is not null, language == Languages.English) switch
            {
                (true, true) => "It shows in the web view now.",
                (true, false) => Store.TranslationOf(reading, language) is null
                    ? $"It shows in the web view now, in English alone: the store's reading language is {language.Name}, and the text has no {language.Name} version yet. Translate it as it stands now and pass it with translation{(finalDiagram is null ? "" : " and translated_diagram")}."
                    : $"It shows in the web view now, in {language.Name} and in English.",
                (false, true) => "It shows once another helper, which has not seen the writing, has checked it with write_text and checked.",
                (false, false) => $"It shows once another helper, which has not seen the writing, has checked it with write_text and checked; that helper then translates it into {language.Name}, the store's reading language.",
            };
            string drawing = (oldDiagram, finalDiagram) switch
            {
                (null, null) => "",
                (null, _) => "It has a diagram now.\n",
                (_, null) => "Its diagram is removed.\n",
                _ => diagramChanged ? "Its diagram is replaced.\n" : "Its diagram stays as it was.\n",
            };
            return Tools.Answer($"{reading.Id} reading text of {Subject(store, of!)} {done}, sealed {Tools.SealOf(store, seals, reading.Id)}\n{drawing}{shows}");
        });

    /// <summary>The statements a text names after its sentences, in the order they first appear.</summary>
    static List<string> Named(string body) => Anchor().Matches(body)
        .SelectMany(anchor => anchor.Groups["ids"].Value.Split(',', StringSplitOptions.TrimEntries))
        .Distinct(StringComparer.Ordinal)
        .ToList();

    /// <summary>
    /// Where a translation departs from its text, or null: each paragraph has its counterpart, and
    /// the statements after its sentences follow each other as in the text, which a sentence left
    /// out or moved would break. A sentence may become two that name the same statements, so
    /// sentences side by side on the same ones may be more than in the text but not fewer. Whether
    /// the words are right, the server cannot tell.
    /// </summary>
    static string? Unlike(string body, string translation)
    {
        var from = Paragraph().Split(body).Where(paragraph => paragraph.Trim().Length > 0).Select(Anchors).ToList();
        var into = Paragraph().Split(translation).Where(paragraph => paragraph.Trim().Length > 0).Select(Anchors).ToList();
        if (from.Count != into.Count)
            return $"translation has {Tools.Count(into.Count, "paragraph")}, where the text has {from.Count}. Translate paragraph by paragraph and sentence by sentence.";
        for (int index = 0; index < from.Count; index++)
        {
            if (from[index].Select(run => run.Named).SequenceEqual(into[index].Select(run => run.Named), StringComparer.Ordinal))
            {
                if (from[index].Zip(into[index]).FirstOrDefault(pair => pair.Second.Sentences < pair.First.Sentences) is { First.Sentences: > 0 } fewer)
                    return $"translation names [{fewer.First.Named}] after {Tools.Count(fewer.Second.Sentences, "sentence")} in a row in paragraph {index + 1}, where the text has {fewer.First.Sentences}. Translate every sentence on its own: one may become two, but not two one.";
                continue;
            }
            int at = from[index].Zip(into[index]).TakeWhile(pair => pair.First.Named == pair.Second.Named).Count();
            string Named(List<(string Named, int Sentences)> runs) => at < runs.Count ? $"[{runs[at].Named}]" : "none";
            return $"translation names other statements than the text in paragraph {index + 1}, or in another order: place {at + 1} holds {Named(into[index])}, where the text has {Named(from[index])}. Translate every sentence and keep the statements after it as they stand.";
        }
        return null;
    }

    /// <summary>The statements named after a paragraph's sentences, in order, each with how many sentences in a row name the same ones.</summary>
    static List<(string Named, int Sentences)> Anchors(string paragraph)
    {
        var runs = new List<(string Named, int Sentences)>();
        foreach (Match anchor in Anchor().Matches(paragraph))
        {
            string named = string.Join(", ", anchor.Groups["ids"].Value.Split(',', StringSplitOptions.TrimEntries));
            if (runs.Count > 0 && runs[^1].Named == named)
                runs[^1] = (named, runs[^1].Sentences + 1);
            else
                runs.Add((named, 1));
        }
        return runs;
    }

    /// <summary>Where the drawing of a translation departs from the text's diagram, or null: it names the same statements.</summary>
    static string? UnlikeDrawing(string? diagram, string? translated, Language language)
    {
        if (diagram is null)
            return translated is null ? null : "translated_diagram is given, but the text has no diagram. Leave it out.";
        if (string.IsNullOrWhiteSpace(translated))
            return $"The text has a diagram, and the call does not say how it reads in {language.Name}. Pass translated_diagram: the same drawing with its labels translated, or the word {Same} where none needs translating.";
        if (translated.Trim() == Same)
            return null;
        var (named, problem) = Diagrams.Check(translated.Trim());
        // Each problem names the parameter diagram first.
        if (problem is not null)
            return $"translated_{problem}";
        var original = Diagrams.Check(diagram).Statements;
        if (named.Except(original, StringComparer.Ordinal).FirstOrDefault() is { } added)
            return $"translated_diagram names {added}, which the text's diagram does not name. Change only its labels, and where they stand.";
        return original.Except(named, StringComparer.Ordinal).FirstOrDefault() is { } missing
            ? $"translated_diagram does not name {missing}, which the text's diagram names. Change only its labels, and where they stand."
            : null;
    }

    /// <summary>The problem of a text or a translation that does not keep the form of a reading text, or null; it names the <paramref name="field"/>.</summary>
    static string? Unfit(string body, string field)
    {
        if (body.Length == 0)
            return $"{field} is empty, where paragraphs with the statements each sentence rests on belong.";
        if (body.Contains("[[", StringComparison.Ordinal))
            return $"{field} holds a link, which a reading text does without: it refers to no other section or page, and a page's links stand in its last section.";
        if (body.Split('\n').FirstOrDefault(line => line.TrimStart().StartsWith('#')) is { } heading)
            return $"{field} holds the line {heading.Trim()}, which reads as a heading; a reading text is plain paragraphs under the section's own heading.";
        foreach (string paragraph in Paragraph().Split(body))
        {
            if (paragraph.Trim().Length > 0 && !AnchorAtEnd().IsMatch(paragraph))
                return $"A paragraph{(field == "text" ? "" : $" of {field}")} ends without the statements it rests on: \"{Tail(paragraph)}\". After each sentence stand its statements in square brackets, such as [stm-3fq8wz2k].";
        }
        return null;
    }

    static string Tail(string paragraph)
    {
        string trimmed = paragraph.Trim();
        return trimmed.Length <= 80 ? trimmed : "…" + trimmed[^80..];
    }

    /// <summary>The faulty reading text whose file names the section or page, which a new text would join, or null.</summary>
    static string? FaultyTextOf(Store store, string of) => store.FaultyContents
        .Where(pair => Ids.KindOf(pair.Key) == Kind.Text && Encoding.UTF8.GetString(pair.Value).Contains($"\nof: {of}\n", StringComparison.Ordinal))
        .Select(pair => pair.Key)
        .Order(StringComparer.Ordinal)
        .FirstOrDefault();

    /// <summary>
    /// What a reading text belongs to: a section by its page and heading, a page by its title, in
    /// English, as an answer names it, or in the language of the page that shows its diagram.
    /// </summary>
    public static string Subject(Store store, string of, Language? language = null)
    {
        language ??= Languages.English;
        return store.Sections.TryGetValue(of, out var place) ? $"{place.Page.TitleIn(language)} › {place.Section.In(language).Heading} ({of})"
            : store.Pages.TryGetValue(of, out var page) ? $"{page.TitleIn(language)} ({of})"
            : of;
    }
}
