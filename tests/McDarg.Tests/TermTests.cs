using System.Net;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// What write_term, read, search, delete, journal and take_back do with the terms of the glossary,
/// called over MCP as a client calls them. Each test has a server and a store of its own, since
/// the store's list of terms is what it checks.
/// </summary>
public sealed class TermTests : IAsyncLifetime
{
    const string Explanation = "The protocol through which AI programs use the tools and data of other programs.";
    const string Time = @"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z";
    const string Minute = @"\d{4}-\d\d-\d\dT\d\d:\d\dZ";

    readonly TestStore folder = new();
    ServerProcess server = null!;
    Writer store = null!;

    public async ValueTask InitializeAsync()
    {
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
    }

    public async ValueTask DisposeAsync()
    {
        await store.Client.DisposeAsync();
        await server.DisposeAsync();
        folder.Dispose();
    }

    async Task<string> Term(string name, string explanation, params string[] names)
    {
        string answer = await store.Write("write_term", new() { ["name"] = name, ["names"] = names.Length == 0 ? null : names, ["explanation"] = explanation });
        return McpCalls.Id(answer);
    }

    [Fact]
    public async Task A_term_is_created_in_the_format_read_in_both_forms_listed_changed_and_deleted()
    {
        string created = await store.Write("write_term", new() { ["name"] = "MCP", ["names"] = new[] { "Model Context Protocol" }, ["explanation"] = Explanation });

        Assert.Matches($"^trm-[0-9a-hjkmnp-tv-z]{{8}} MCP created, sealed {Writer.Sealed}$", created);
        string id = McpCalls.Id(created);
        Assert.Matches($"^---\nname: MCP\nnames: \\[Model Context Protocol\\]\ndescribed: \\{{by: mcdarg-tests/1\\.0, model: claude-opus-5-5, at: {Time}\\}}\n---\n{Regex.Escape(Explanation)}\n$", store.File($"terms/{id}.md"));
        Assert.Equal($"Term: MCP ({id}), also Model Context Protocol\n{Explanation}", await store.Read(id));
        Assert.Matches($"^{id} MCP, sealed {Writer.Sealed}\nOther names: Model Context Protocol\nDescribed \\(claude-opus-5-5, {Minute}\\)\n{Regex.Escape(Explanation)}$", await store.Full(id));

        string mac = await Term("macOS", "The operating system of Apple's computers.", "Mac", "OS X");
        Assert.Equal(
            $"2 terms\nTerm: macOS ({mac}), also Mac and OS X. The operating system of Apple's computers.\nTerm: MCP ({id}), also Model Context Protocol. {Explanation}",
            await store.Client.AnswerAsync("search", new() { ["kind"] = "term" }));
        // A term is a hit by its name, its other names and its explanation.
        Assert.Equal($"1 hit\nTerm: macOS ({mac}), also Mac and OS X. The operating system of Apple's computers.", await store.Client.AnswerAsync("search", new() { ["words"] = "apple", ["kind"] = "term" }));

        string changed = await store.Write("write_term", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id), ["names"] = new[] { "Model Context Protocol", "MCP protocol" } });
        Assert.Matches($"^{id} MCP changed, sealed {Writer.Sealed}$", changed);
        Assert.Contains("\nnames: [Model Context Protocol, MCP protocol]\n", store.File($"terms/{id}.md"));
        Assert.Matches($"^{id} MCP unchanged, sealed {Writer.Sealed}$",
            await store.Write("write_term", new() { ["id"] = id, ["sealed"] = McpCalls.Sealed(changed), ["explanation"] = Explanation }));

        // Nothing refers to a term, so a term can always be deleted.
        Assert.Matches($"^{id} MCP deleted\nChange {Writer.Change}$", await store.Write("delete", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id) }));
        Assert.False(store.Exists($"terms/{id}.md"));
        Assert.Equal($"{id} is no entry of the store. Search for it, or check the identifier.", await store.Client.RefusalAsync("read", new() { ["id"] = id }));
    }

    [Fact]
    public async Task A_name_that_comes_to_the_search_words_of_another_is_refused_with_the_term_that_holds_it()
    {
        string mcp = await Term("MCP", Explanation, "Model Context Protocol");

        Assert.Equal($"The name Protocol of the Model Contexts comes to the same search words as Model Context Protocol, a name of the term MCP ({mcp}). Extend that term rather than creating a second, or choose other words.",
            await store.Refused("write_term", new() { ["name"] = "Protocol of the Model Contexts", ["explanation"] = "The same protocol again." }));
        Assert.Equal($"The name mcp comes to the same search words as MCP, a name of the term MCP ({mcp}). Extend that term rather than creating a second, or choose other words.",
            await store.Refused("write_term", new() { ["name"] = "Anthropic's protocol", ["names"] = new[] { "mcp" }, ["explanation"] = "The same protocol again." }));
        Assert.Equal("The names Mac and mac come to the same search words, so that search cannot tell them apart. Give that name once.",
            await store.Refused("write_term", new() { ["name"] = "Mac", ["names"] = new[] { "mac" }, ["explanation"] = "Apple's computers." }));
        Assert.Equal("The name the of holds no word that search compares: very common words such as the or of count for nothing, and so do punctuation and runs of more than 64 letters and digits. Give a name with a word that search finds.",
            await store.Refused("write_term", new() { ["name"] = "the of", ["explanation"] = "Nothing." }));
        Assert.Equal("explanation is missing, which a new term requires: a sentence or two on what the term denotes.",
            await store.Refused("write_term", new() { ["name"] = "SDK" }));
        Assert.Equal("names[1] holds a line break, where one line belongs.",
            await store.Refused("write_term", new() { ["name"] = "SDK", ["names"] = new[] { "Software\nDevelopment Kit" }, ["explanation"] = "A kit." }));
        // A word that is only part of a name is a name of its own.
        Assert.Matches($"^trm-[0-9a-hjkmnp-tv-z]{{8}} Protocol created, sealed {Writer.Sealed}$",
            await store.Write("write_term", new() { ["name"] = "Protocol", ["explanation"] = "A set of rules for exchanging messages." }));
    }

    static readonly HttpClient Http = new(new HttpClientHandler { UseCookies = false });

    async Task Read(string language) => Assert.Equal(HttpStatusCode.SeeOther, (await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("reading-language", language)))).StatusCode);

    /// <summary>The glossary, asked for by a browser that keeps the language its switch chose, where one is given.</summary>
    async Task<string> Glossary(string? chosen = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{server.Port}/glossary");
        if (chosen is not null)
            request.Headers.Add("Cookie", $"mcdarg-language={chosen}");
        return WebUtility.HtmlDecode(await (await Http.SendAsync(request, TestContext.Current.CancellationToken)).Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    async Task<Dictionary<string, object?>> On(string id, params (string Name, object? Value)[] given)
    {
        var call = new Dictionary<string, object?> { ["id"] = id, ["sealed"] = await store.SealedOf(id) };
        foreach (var (name, value) in given)
            call[name] = value;
        return call;
    }

    [Fact]
    public async Task A_term_has_a_name_and_an_explanation_in_the_reading_language_which_the_glossary_shows_with_the_English_name_beside()
    {
        const string Lacking = "\nNo German version yet, so shown in English. Give it with write_term, translated_name and translated_explanation.";
        const string German = "Das Spiel führt sie im Kolonistenmenü.\n\nSie arbeiten von selbst.";
        string pawn = await Term("pawn", "A person or an animal of the game.\n\nIt works by itself.", "Pawn_Thing", "game character");
        Assert.Contains("The store's reading language is English, so its terms need no translation.", await store.Refused("write_term", await On(pawn, ("translated_name", "Spielfigur"), ("translated_explanation", German))));
        await Read("de");
        Assert.EndsWith("\nIn German, the store's reading language: no version of the name and the explanation yet", await store.Full(pawn));
        Assert.EndsWith(Lacking, await store.Write("write_term", new() { ["name"] = "MCP", ["explanation"] = Explanation }));
        Assert.DoesNotContain("German", await store.Write("write_term", new() { ["name"] = "area", ["explanation"] = "A set of cells.", ["translated_name"] = "Örtlichkeit", ["translated_explanation"] = "Eine Menge von Zellen." }));
        Assert.Contains("translation 2, ", await store.Client.AnswerAsync("waiting_work", new()));
        Assert.Matches($"^2 sections, pages, terms and tasks that wait for a translation, page by page, the pages whose statements have been unchanged the longest first, then the terms by name and the tasks by number\n- trm-[0-9a-z]{{8}} MCP: no German version of the name and the explanation\n- {pawn} pawn: no German version of the name and the explanation$",
            await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "translation" }));
        // A term without a German version stands in English among the page's German words.
        string before = await Glossary();
        Assert.Contains("""<h1><span lang="de">Glossar</span></h1>""", before);
        Assert.Contains($"""<dt id="{pawn}">pawn</dt><dd><p class="muted"><span lang="de">Auch Pawn_Thing und game character</span></p><p>A person or an animal of the game.</p><p>It works by itself.</p></dd>""", before);

        // The translation alone leaves the term as it was described, and other names leave the translation as it is.
        static string Described(string file) => file.Split('\n').Single(line => line.StartsWith("described: ", StringComparison.Ordinal));
        string described = Described(store.File($"terms/{pawn}.md"));
        Assert.Matches($"^{pawn} pawn translated, sealed {Writer.Sealed}$", await store.Write("write_term", await On(pawn, ("translated_name", "Spielfigur"), ("translated_explanation", German))));
        string file = store.File($"terms/{pawn}.md");
        Assert.Equal(described, Described(file));
        Assert.Matches($"\ntranslation:\n  language: de\n  name: Spielfigur\n  written: \\{{by: mcdarg-tests/1\\.0, model: claude-opus-5-5, at: {Time}\\}}\n---\nA person or an animal of the game\\.\n\nIt works by itself\\.\n\n## Translation\n\n{Regex.Escape(German)}\n$", file);
        Assert.Matches($"^{pawn} pawn unchanged, sealed {Writer.Sealed}$", await store.Write("write_term", await On(pawn, ("translated_name", "Spielfigur"), ("translated_explanation", German))));
        Assert.DoesNotContain("German", await store.Write("write_term", await On(pawn, ("names", new[] { "Pawn_Thing" }))));
        Assert.EndsWith($"\nIn German, the store's reading language: Spielfigur\n{German}", await store.Full(pawn));
        // Models read and search the term in English.
        Assert.Equal($"Term: pawn ({pawn}), also Pawn_Thing\nA person or an animal of the game.\n\nIt works by itself.", await store.Read(pawn));
        Assert.DoesNotContain(pawn, await store.Client.AnswerAsync("search", new() { ["words"] = "Spielfigur" }));

        // The terms stand by their German names, an umlaut beside its vowel, each with the English one beside where it is another.
        string german = await Glossary();
        Assert.Contains($"""<dt id="{pawn}"><span lang="de">Spielfigur</span> <span class="english">pawn</span></dt><dd><p class="muted"><span lang="de">Auch Pawn_Thing</span></p><div lang="de"><p>Das Spiel führt sie im Kolonistenmenü.</p><p>Sie arbeiten von selbst.</p></div></dd>""", german);
        Assert.Matches("(?s)>MCP</dt>.*>Örtlichkeit</span>.*>Spielfigur</span>", german);
        string english = await Glossary("en");
        Assert.Contains($"""<dt id="{pawn}">pawn</dt><dd><p class="muted">Also Pawn_Thing</p><p>A person or an animal of the game.</p>""", english);
        Assert.DoesNotContain("Spielfigur", english);

        // A name that is the same in German but for its capitals stands once, and a changed explanation loses the translation unless the call gives it anew.
        string mcp = Regex.Match(await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "translation" }), "- (trm-[0-9a-z]{8}) MCP").Groups[1].Value;
        await store.Write("write_term", await On(mcp, ("translated_name", "Mcp"), ("translated_explanation", "Das Protokoll.")));
        Assert.Contains($"""<dt id="{mcp}"><span lang="de">Mcp</span></dt><dd><div lang="de"><p>Das Protokoll.</p></div></dd>""", await Glossary());
        Assert.EndsWith(Lacking, await store.Write("write_term", await On(pawn, ("explanation", "A person or an animal."))));
        Assert.DoesNotContain("translation:", store.File($"terms/{pawn}.md"));
        string change = Regex.Match(await store.Client.AnswerAsync("journal", new() { ["entry"] = pawn }), $"\n({Writer.Change}) ").Groups[1].Value;
        string shown = await store.Client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.Contains("\n  translation.name: Spielfigur → (none)", shown);
        Assert.Contains($"\n  explanation in German: \"{German.Replace("\n\n", " ")}\" → (none)", shown);
        Assert.Contains("\n  explanation: \"A person or an animal of the game. It works by itself.\" → \"A person or an animal.\"", shown);
        await store.Write("take_back", new() { ["change"] = change });
        Assert.Matches($"^{pawn} pawn changed, sealed {Writer.Sealed}$", await store.Write("write_term", await On(pawn, ("explanation", "A person or an animal."), ("translated_name", "Spielfigur"), ("translated_explanation", "Ein Mensch oder ein Tier."))));

        // A merge keeps the translation of the term that stays, and all of it outlives a restart.
        await store.Write("delete", new() { ["id"] = mcp, ["sealed"] = await store.SealedOf(mcp), ["replacement"] = pawn });
        await server.DisposeAsync();
        await store.Client.DisposeAsync();
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
        Assert.Contains("report 0, translation 0, ", await store.Client.AnswerAsync("waiting_work", new()));
        Assert.Contains("<p>Ein Mensch oder ein Tier.</p>", await Glossary());
    }

    [Fact]
    public async Task A_translation_of_a_term_that_is_not_whole_is_refused()
    {
        await Read("de");
        string id = await Term("pawn", "A person or an animal of the game.");
        Assert.Contains("translated_explanation is missing: a term's name and its explanation are translated together. Where German has no name of its own, translated_name is the English one.", await store.Refused("write_term", await On(id, ("translated_name", "Spielfigur"))));
        Assert.Contains("translated_name is missing", await store.Refused("write_term", await On(id, ("translated_explanation", "Ein Mensch oder ein Tier."))));
        Assert.Contains("translated_name holds a line break", await store.Refused("write_term", await On(id, ("translated_name", "Spiel\nfigur"), ("translated_explanation", "Ein Mensch oder ein Tier."))));
        Assert.Contains("explanation holds the line ## Translation", await store.Refused("write_term", await On(id, ("explanation", "A person.\n## Translation\nAn animal."))));

        // A file that names a translation but holds none is faulty, and so is one that holds one it does not name.
        string file = store.File($"terms/{id}.md");
        await server.DisposeAsync();
        await store.Client.DisposeAsync();
        folder.Write($"terms/{id}.md", file + "\n## Translation\n\nEin Mensch.\n")
            .Write("terms/trm-a1b2c3d4.md", $"---\nname: Mac\ndescribed: {TestStore.Judged()}\ntranslation:\n  language: de\n  name: Mac\n  written: {TestStore.Judged()}\n---\nA computer.\n");
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
        string reports = await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "report" });
        Assert.Contains("The body holds ## Translation, but the front matter names no translation.", reports);
        Assert.Contains("The front matter names a translation, but the body holds no text below ## Translation.", reports);
    }

    [Fact]
    public async Task A_name_that_holds_a_comma_or_the_word_and_stands_in_quotes_among_the_other_names()
    {
        string id = await Term("CRUD", "The four basic operations on stored data.", "Create, Read, Update and Delete", "CRUD operations");

        Assert.Equal($"Term: CRUD ({id}), also \"Create, Read, Update and Delete\" and CRUD operations\nThe four basic operations on stored data.", await store.Read(id));
        Assert.StartsWith($"1 hit; also searched for \"Create, Read, Update and Delete\" and CRUD operations, names of the term CRUD ({id})\n",
            await store.Client.AnswerAsync("search", new() { ["words"] = "CRUD" }));
    }

    [Fact]
    public async Task Two_terms_merge_into_one_that_takes_over_the_names_and_the_merge_is_taken_back_whole()
    {
        string kept = await Term("macOS", "The operating system of Apple's computers.", "OS X");
        string merged = await Term("Mac", "Apple's computers and their system.", "Macintosh");
        string before = store.File($"terms/{kept}.md");

        string answer = await store.Write("delete", new() { ["id"] = merged, ["sealed"] = await store.SealedOf(merged), ["replacement"] = kept });

        Assert.Matches($"^{merged} Mac merged into {kept} macOS: 2 names taken over\n{kept} sealed {Writer.Sealed}\nChange {Writer.Change}$", answer);
        Assert.False(store.Exists($"terms/{merged}.md"));
        Assert.Matches($"^{kept} macOS, sealed {Writer.Sealed}\nOther names: OS X; Mac; Macintosh\n", await store.Full(kept));
        Assert.Equal($"1 hit; also searched for macOS, OS X and Mac, names of the term macOS ({kept})\nTerm: macOS ({kept}), also OS X, Mac and Macintosh. The operating system of Apple's computers.",
            await store.Client.AnswerAsync("search", new() { ["words"] = "Macintosh" }));

        string change = Writer.ChangeOf(answer);
        string shown = await store.Client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.Contains($"\n{kept} macOS\n  names: \"OS X\" → \"OS X\", Mac, Macintosh\n", shown);
        Assert.Contains($"\n{merged} Mac deleted\n  name: Mac\n  names: Macintosh\n", shown);

        Assert.StartsWith($"{change} taken back: ", await store.Write("take_back", new() { ["change"] = change }));
        Assert.Equal(before, store.File($"terms/{kept}.md"));
        Assert.Equal("Term: Mac (" + merged + "), also Macintosh\nApple's computers and their system.", await store.Read(merged));
    }

    [Fact]
    public async Task A_term_s_changes_go_into_the_journal_field_by_field_and_are_taken_back()
    {
        string id = await Term("MCP", "A protocol.", "Model Context Protocol");
        await store.Write("write_term", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id), ["explanation"] = Explanation });
        string list = await store.Client.AnswerAsync("journal", new() { ["entry"] = id });
        var names = Regex.Matches(list, $"\n({Writer.Change}) ").Select(match => match.Groups[1].Value).ToList();

        Assert.Matches($"^2 changes to {id}\n{Writer.Change} mcdarg-tests/1\\.0 claude-opus-5-5: {id} MCP changed\n{Writer.Change} mcdarg-tests/1\\.0 claude-opus-5-5: {id} MCP created$", list);
        Assert.Matches($"\n{id} MCP\n  described: \\([^)]+\\) → \\([^)]+\\)\n  explanation: \"A protocol\\.\" → \"{Regex.Escape(Explanation)}\"$",
            await store.Client.AnswerAsync("journal", new() { ["change"] = names[0] }));

        Assert.Matches($"^{Regex.Escape(names[0])} taken back: {id} MCP restored\n{id} sealed {Writer.Sealed}\nChange {Writer.Change}$", await store.Write("take_back", new() { ["change"] = names[0] }));
        Assert.Equal($"Term: MCP ({id}), also Model Context Protocol\nA protocol.", await store.Read(id));
        Assert.StartsWith($"{names[1]} touches entries that 2 later changes changed: {id} by ", await store.Refused("take_back", new() { ["change"] = names[1] }));

        // Taking back a term's creation deletes it, since nothing refers to it.
        string other = await Term("SDK", "A kit of libraries and tools for building programs.", "Software Development Kit");
        string created = Regex.Match(await store.Client.AnswerAsync("journal", new() { ["entry"] = other }), $"\n({Writer.Change}) ").Groups[1].Value;
        Assert.Matches($"^{Regex.Escape(created)} taken back: {other} deleted\nChange {Writer.Change}$", await store.Write("take_back", new() { ["change"] = created }));
        Assert.False(store.Exists($"terms/{other}.md"));
    }
}
