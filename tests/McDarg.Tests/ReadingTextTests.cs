using System.Net;

namespace McDarg.Tests;

/// <summary>
/// The reading texts of topic pages: a section's text and a page's overview, which show in the web
/// view only once another has checked them, go stale when a statement they name changes its text
/// or level but not at a pending check, and go with their section or page; and their diagrams,
/// which the web view shows as images that run no script.
/// </summary>
public sealed class ReadingTextTests : IAsyncLifetime
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    readonly TestStore folder = new();
    ServerProcess server = null!;
    Writer store = null!;
    string page = null!;
    string quotes = null!;
    (string Id, string Sealed) source;
    (string Id, string Sealed) expands;
    (string Id, string Sealed) backtick;

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
        (page, var sections) = await store.Page("Quoting in PowerShell", "Double quotes", "Scope");
        quotes = sections["Double quotes"];
        source = await store.Reference("about_Quoting_Rules");
        expands = await store.Statement("In PowerShell, a string in double quotes expands variables.", [Writer.Supports(source.Id, source.Sealed)], "probable", quotes);
        backtick = await store.Statement("A backtick before a dollar sign keeps the dollar sign as written.", [Writer.Supports(source.Id, source.Sealed)], "possible", quotes);
    }

    public async ValueTask DisposeAsync()
    {
        await store.Client.DisposeAsync();
        await server.DisposeAsync();
        folder.Dispose();
    }

    async Task<HttpResponseMessage> Get(string path) => await Http.GetAsync($"http://127.0.0.1:{server.Port}{path}", Cancel);

    /// <summary>A page of the web view, asked for by a browser that keeps the language its switch chose, where one is given.</summary>
    async Task<string> WebPage(string path, string? chosen = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{server.Port}{path}");
        if (chosen is not null)
            request.Headers.Add("Cookie", $"mcdarg-language={chosen}");
        var response = await Http.SendAsync(request, Cancel);
        string text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {response.StatusCode}: {text}");
        return text;
    }

    string Text => $"Double quotes expand variables [{expands.Id}]. A backtick before a dollar sign keeps it as written [{backtick.Id}].";

    /// <summary>Writes the section's text as its writer, and returns the text's identifier.</summary>
    async Task<string> Written(string? text = null, string? diagram = null) =>
        McpCalls.Id(await store.Write("write_text", new() { ["of"] = quotes, ["text"] = text ?? Text, ["diagram"] = diagram }));

    /// <summary>Records the check of a text as another helper, with what it corrected.</summary>
    async Task<string> Checked(string of, string id, int corrections = 0, string? text = null, string? diagram = null) =>
        await store.Write("write_text", new() { ["of"] = of, ["sealed"] = await store.SealedOf(id), ["checked"] = true, ["corrections"] = corrections, ["text"] = text, ["diagram"] = diagram });

    [Fact]
    public async Task A_section_text_shows_only_once_another_has_checked_it_and_its_statements_fold_beneath()
    {
        var onNoPage = await store.Statement("Quotes of one kind nest in quotes of the other.");
        Assert.Contains("ends without the statements it rests on", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = $"Double quotes expand variables [{expands.Id}]. Single quotes do not." }));
        Assert.Contains($"names {onNoPage.Id}, which the section {quotes} does not hold", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = $"Quotes nest [{onNoPage.Id}]." }));
        Assert.Contains("has no reading text yet", await store.Refused("write_text", new() { ["of"] = quotes, ["checked"] = true, ["corrections"] = 0 }));

        string answer = await store.Write("write_text", new() { ["of"] = quotes, ["text"] = Text });
        Assert.Matches($"^txt-[0-9a-z]{{8}} reading text of Quoting in PowerShell › Double quotes \\({quotes}\\) created, sealed {Writer.Sealed}\nIt shows once another helper, which has not seen the writing, has checked it with write_text and checked\\.$", answer);
        string id = McpCalls.Id(answer);

        // Unchecked, the section keeps its statements as a list.
        string before = await WebPage($"/{page}");
        Assert.Contains($"""<h2 id="{quotes}">Double quotes</h2><ul class="statements"><li>""", before);
        Assert.DoesNotContain("Double quotes expand variables", before);
        Assert.Contains($"Reading text: {id}, not checked yet, so it does not show", await store.Full(quotes));
        Assert.Contains($"- {quotes} Quoting in PowerShell › Double quotes ({quotes}): {id} not checked yet, written ", await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "text" }));

        string corrected = $"Double quotes expand variables [{expands.Id}]. A backtick before a dollar sign keeps the dollar sign as written [{backtick.Id}].";
        Assert.Matches($"^{id} reading text of [^\n]+ checked, sealed {Writer.Sealed}\nIt shows in the web view now\\.$", await Checked(quotes, id, 1, corrected));

        string after = await WebPage($"/{page}");
        Assert.Contains($"""<h2 id="{quotes}">Double quotes</h2><p>Double quotes expand variables. A backtick before a dollar sign keeps the dollar sign as written.</p><p class="uncertain">Of the statements below, <span class="dot possible"></span> 1 statement is possible or not assessed yet.</p><details class="statements"><summary>The section&#x27;s 2 statements</summary><ul><li>""", after);
        Assert.DoesNotContain("[stm-", after);
        Assert.Contains("corrections: 1", store.File($"texts/{id}.md"));
        Assert.Contains($"{id}, checked and current", await store.Full(quotes));
        Assert.DoesNotContain(id, await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "text" }));
        // Models keep reading the statements: the form for use of a section shows them, and search does not look into texts.
        Assert.Contains("A backtick before a dollar sign keeps the dollar sign as written. (possible)", await store.Read(quotes));
        Assert.DoesNotContain(id, await store.Client.AnswerAsync("search", new() { ["words"] = "double quotes expand variables", ["full"] = true }));
    }

    [Fact]
    public async Task A_pending_check_leaves_a_text_current_while_a_changed_text_or_level_makes_it_stale_and_the_change_names_it()
    {
        string id = await Written();
        await Checked(quotes, id);

        // A changed source marks the statements on it for a check, which leaves the text as it is.
        await store.Write("write_source", new() { ["id"] = source.Id, ["sealed"] = await store.SealedOf(source.Id), ["fingerprint"] = "sha256:" + new string('2', 64) });
        Assert.Contains("<details class=\"statements\">", await WebPage($"/{page}"));

        string changed = await store.Write("write_statement", new() { ["id"] = backtick.Id, ["sealed"] = await store.SealedOf(backtick.Id), ["text"] = "A backtick before a dollar sign keeps the dollar sign as it stands." });
        Assert.EndsWith($"\n1 reading text made stale, to be written anew and checked with write_text: {id} of Quoting in PowerShell › Double quotes ({quotes})"
            + $"\n1 section or page this change touched has no reading text yet, to be written and checked with write_text: Quoting in PowerShell ({page}), its overview", changed);
        string stale = await WebPage($"/{page}");
        Assert.DoesNotContain("<details", stale);
        Assert.Contains($"""<h2 id="{quotes}">Double quotes</h2><ul class="statements">""", stale);
        Assert.Contains($"Reading text: {id}, stale, since {backtick.Id} now v2, written on v1", await store.Full(quotes));
        Assert.Contains($"{id} stale, since {backtick.Id} now v2, written on v1", await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "text" }));

        // The writer who finds the same words still faithful writes them again, which records the statements as they stand and waits for a check.
        Assert.Matches($"^{id} reading text of [^\n]+ changed, sealed ", await store.Write("write_text", new() { ["of"] = quotes, ["sealed"] = await store.SealedOf(id), ["text"] = Text }));
        Assert.Contains($"Reading text: {id}, not checked yet", await store.Full(quotes));
        await Checked(quotes, id);
        Assert.Contains("<details class=\"statements\">", await WebPage($"/{page}"));

        string assessed = await store.Write("write_statement", new() { ["id"] = expands.Id, ["sealed"] = await store.SealedOf(expands.Id), ["trust"] = "possible" });
        Assert.Contains($"1 reading text made stale, to be written anew and checked with write_text: {id} of ", assessed);
        Assert.Contains($"stale, since {expands.Id} now possible, written on probable", await store.Full(quotes));
    }

    [Fact]
    public async Task The_overview_opens_the_page_in_place_of_its_introduction_once_checked()
    {
        await store.Write("write_page", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page), ["introduction"] = "An introduction until the overview is checked." });
        var elsewhere = await store.Statement("Quotes of one kind nest in quotes of the other.");
        Assert.Contains($"names {elsewhere.Id}, which stands in no section of {page}", await store.Refused("write_text", new() { ["of"] = page, ["text"] = $"Quotes nest [{elsewhere.Id}]." }));

        string id = McpCalls.Id(await store.Write("write_text", new() { ["of"] = page, ["text"] = $"PowerShell expands variables in double quotes [{expands.Id}]. A backtick keeps a dollar sign as written [{backtick.Id}]." }));
        Assert.Contains("<p>An introduction until the overview is checked.</p>", await WebPage($"/{page}"));

        await Checked(page, id);
        string shown = await WebPage($"/{page}");
        Assert.Contains("<p>PowerShell expands variables in double quotes. A backtick keeps a dollar sign as written.</p>", shown);
        Assert.DoesNotContain("An introduction until the overview is checked.", shown);
        // A model reads the overview with the notes of the statements that are not established.
        Assert.StartsWith($"Quoting in PowerShell ({page})\nPowerShell expands variables in double quotes. A backtick keeps a dollar sign as written (possible).\n", await store.Read(page));
        Assert.Contains($"Overview: {id}, checked and current", await store.Full(page));
    }

    [Fact]
    public async Task A_diagram_shows_as_an_image_that_runs_no_script_and_one_that_could_is_refused()
    {
        const string Svg = "http://www.w3.org/2000/svg";
        Assert.Contains("<script>, which a diagram may not hold", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = $"<svg xmlns=\"{Svg}\"><script>alert(1)</script></svg>" }));
        Assert.Contains("a handler of events", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = $"<svg xmlns=\"{Svg}\" onload=\"alert(1)\"><rect data-statements=\"{expands.Id}\"/></svg>" }));
        Assert.Contains("which leaves the drawing", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = $"<svg xmlns=\"{Svg}\"><use href=\"https://example.org/x.svg#a\" data-statements=\"{expands.Id}\"/></svg>" }));
        Assert.Contains("diagram names no statement", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = $"<svg xmlns=\"{Svg}\"><rect/></svg>" }));

        Assert.Contains("data-statements holds stm-1;stm-2, where", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = $"<svg xmlns=\"{Svg}\"><rect data-statements=\"stm-1;stm-2\"/></svg>" }));
        Assert.Contains("stm-00000000", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = $"<svg xmlns=\"{Svg}\"><rect data-statements=\"{expands.Id},stm-00000000\"/></svg>" }));

        string diagram = $"<svg xmlns=\"{Svg}\" viewBox=\"0 0 100 40\"><rect x=\"5\" y=\"5\" width=\"40\" height=\"30\" data-statements=\"{expands.Id}\"/><text x=\"50\" y=\"25\" data-statements=\"{expands.Id}, {backtick.Id},{expands.Id}\">expands</text></svg>";
        string id = await Written(diagram: diagram);
        Assert.Equal(diagram + "\n", store.File($"texts/{id}.svg"));
        Assert.Contains($"Diagram:\n{diagram}", await store.Full(id));
        await Checked(quotes, id, diagram: "keep");

        Assert.Contains($"""<figure class="diagram"><img src="/{id}/diagram" width="100" alt="Diagram of Quoting in PowerShell › Double quotes ({quotes})"></figure>""", await WebPage($"/{page}"));
        var response = await Get($"/{id}/diagram");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/svg+xml", response.Content.Headers.ContentType?.MediaType);
        string policy = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("sandbox", policy);
        Assert.Contains("default-src 'none'", policy);
        Assert.Equal(diagram + "\n", await response.Content.ReadAsStringAsync(Cancel));

        // The same diagram passed again changes nothing, so the text keeps its check.
        Assert.Matches($"^{id} reading text of [^\n]+ unchanged, sealed ", await store.Write("write_text", new() { ["of"] = quotes, ["sealed"] = await store.SealedOf(id), ["diagram"] = diagram }));
        var address = await Get($"/{id}");
        Assert.Equal(HttpStatusCode.Found, address.StatusCode);
        Assert.Equal($"/{page}#{quotes}", address.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Writing_a_text_with_a_diagram_anew_and_checking_it_each_say_what_becomes_of_the_diagram()
    {
        string Drawing(string label) => $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 40\"><text x=\"5\" y=\"25\" data-statements=\"{expands.Id}\">{label}</text></svg>";
        async Task<Dictionary<string, object?>> Call(string id, params (string Name, object? Value)[] given)
        {
            var call = new Dictionary<string, object?> { ["of"] = quotes, ["sealed"] = await store.SealedOf(id) };
            foreach (var (name, value) in given)
                call[name] = value;
            return call;
        }
        const string Unsaid = "has a diagram, and the call does not say what becomes of it.";

        // Without a diagram nothing is asked, and there is none to keep.
        Assert.Contains($"diagram is keep, but {quotes} has no diagram to keep", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = "keep" }));
        string id = await Written();
        await Checked(quotes, id);
        Assert.Contains($"diagram is keep, but {quotes} has no diagram to keep", await store.Refused("write_text", await Call(id, ("checked", true), ("corrections", 0), ("diagram", "keep"))));
        Assert.Contains("\nIt has a diagram now.\nIt shows once another helper", await store.Write("write_text", await Call(id, ("diagram", Drawing("first")))));

        // The check has to say it, and keep records it without a change of the drawing.
        Assert.Contains($"{id} {Unsaid}", await store.Refused("write_text", await Call(id, ("checked", true), ("corrections", 0))));
        Assert.Contains($"Reading text: {id}, not checked yet", await store.Full(quotes));
        Assert.EndsWith("\nIts diagram stays as it was.\nIt shows in the web view now.", await Checked(quotes, id, diagram: "keep"));
        Assert.Equal(Drawing("first") + "\n", store.File($"texts/{id}.svg"));

        // So does writing the text anew, also in the same words once a statement changed.
        await store.Write("write_statement", new() { ["id"] = expands.Id, ["sealed"] = await store.SealedOf(expands.Id), ["text"] = "In PowerShell, only a string in double quotes expands variables." });
        Assert.Contains($"{id} {Unsaid}", await store.Refused("write_text", await Call(id, ("text", Text))));
        Assert.Contains($"Reading text: {id}, stale", await store.Full(quotes));
        Assert.Contains("The call changes nothing", await store.Refused("write_text", await Call(id, ("diagram", "keep"))));
        Assert.Contains("\nIts diagram stays as it was.\n", await store.Write("write_text", await Call(id, ("text", Text), ("diagram", "keep"))));
        Assert.Contains("\nIts diagram is replaced.\n", await store.Write("write_text", await Call(id, ("text", Text), ("diagram", Drawing("second")))));
        Assert.EndsWith("\nIts diagram is replaced.\nIt shows in the web view now.", await Checked(quotes, id, 1, diagram: Drawing("third")));
        Assert.Equal(Drawing("third") + "\n", store.File($"texts/{id}.svg"));

        // Removed, the diagram is gone, and the next check says nothing of one.
        Assert.Contains("\nIts diagram is removed.\n", await store.Write("write_text", await Call(id, ("text", Text), ("diagram", ""))));
        Assert.False(store.Exists($"texts/{id}.svg"));
        Assert.DoesNotContain("diagram", await Checked(quotes, id));
    }

    [Fact]
    public async Task A_text_goes_with_its_section_and_an_overview_with_its_page()
    {
        string text = await Written();
        string overview = McpCalls.Id(await store.Write("write_text", new() { ["of"] = page, ["text"] = $"Double quotes expand variables [{expands.Id}]." }));

        await store.Write("write_page", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page), ["remove"] = new[] { quotes } });
        Assert.False(store.Exists($"texts/{text}.md"));
        Assert.True(store.Exists($"texts/{overview}.md"));

        Assert.StartsWith($"{page} Quoting in PowerShell deleted", await store.Write("delete", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page) }));
        Assert.False(store.Exists($"texts/{overview}.md"));
        Assert.Contains("Waiting work:", await store.Client.AnswerAsync("waiting_work", new()));
        Assert.Contains("report 0", await store.Client.AnswerAsync("waiting_work", new()));
    }

    [Fact]
    public async Task Taking_back_the_removal_of_a_text_is_refused_while_its_section_has_another()
    {
        string first = await Written();
        await store.Write("write_text", new() { ["of"] = quotes, ["sealed"] = await store.SealedOf(first), ["remove"] = true });
        string changes = await store.Client.AnswerAsync("journal", new() { ["entry"] = first });
        string removal = System.Text.RegularExpressions.Regex.Match(changes, $@"\n({Writer.Change}) ").Groups[1].Value;
        string second = await Written();

        Assert.Contains($"would give {quotes} a second reading text beside {second}", await store.Refused("take_back", new() { ["change"] = removal }));
    }

    [Fact]
    public async Task A_change_names_the_sections_it_touched_that_have_no_text_and_their_page()
    {
        string scope = (await store.Full(page)).Split('\n').Select(line => System.Text.RegularExpressions.Regex.Match(line, @"^Section Scope \((sec-[0-9a-z]{8})\)")).First(match => match.Success).Groups[1].Value;
        string placed = await store.Write("write_statement", new() { ["text"] = "This page covers PowerShell 7.", ["place"] = new Dictionary<string, object?> { ["section"] = scope } });
        Assert.EndsWith($"\n2 sections and pages this change touched have no reading text yet, to be written and checked with write_text: Quoting in PowerShell ({page}), its overview; Quoting in PowerShell › Scope ({scope})", placed);

        // A touched section with a text is named as stale rather than as one without a text, while
        // its page without an overview is still named; a change that touches no section names none.
        string id = await Written();
        await Checked(quotes, id);
        string again = await store.Write("write_statement", new() { ["text"] = "A here-string keeps its line breaks.", ["place"] = new Dictionary<string, object?> { ["section"] = quotes } });
        Assert.Contains($"\n1 reading text made stale, to be written anew and checked with write_text: {id} of Quoting in PowerShell › Double quotes ({quotes})", again);
        Assert.EndsWith($"\n1 section or page this change touched has no reading text yet, to be written and checked with write_text: Quoting in PowerShell ({page}), its overview", again);
        Assert.DoesNotContain("no reading text yet", await store.Write("write_statement", new() { ["text"] = "Quotes of one kind nest in quotes of the other." }));
    }

    /// <summary>Sets the store's reading language as the settings page's form does, with the other settings as they stand.</summary>
    async Task Read(string language)
    {
        var saved = await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("reading-language", language)));
        Assert.Equal(HttpStatusCode.SeeOther, saved.StatusCode);
    }

    async Task<Dictionary<string, object?>> On(string of, string id, params (string Name, object? Value)[] given)
    {
        var call = new Dictionary<string, object?> { ["of"] = of, ["sealed"] = await store.SealedOf(id) };
        foreach (var (name, value) in given)
            call[name] = value;
        return call;
    }

    /// <summary>The name of the newest change that touched the entry, as the journal lists it.</summary>
    async Task<string> NewestChange(string id) =>
        System.Text.RegularExpressions.Regex.Match(await store.Client.AnswerAsync("journal", new() { ["entry"] = id }), $@"\n({Writer.Change}) ").Groups[1].Value;

    string German => $"Doppelte Anführungszeichen setzen Variablen ein [{expands.Id}]. Ein Backtick vor einem Dollarzeichen lässt es stehen [{backtick.Id}].";

    string Drawing(string label, string? also = null) =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 40\"><text x=\"5\" y=\"25\" data-statements=\"{expands.Id}{(also is null ? "" : $" {also}")}\">{label}</text></svg>";

    [Fact]
    public async Task With_English_as_the_reading_language_nothing_asks_for_a_translation_and_none_is_taken()
    {
        Assert.Contains("""<option value="en" selected>English</option><option value="de">Deutsch</option>""", await WebPage("/settings"));
        Assert.Contains("reading-language: en\n", store.File("settings.yaml"));
        string id = await Written();
        Assert.EndsWith("\nIt shows in the web view now.", await Checked(quotes, id));
        Assert.EndsWith($"Reading text: {id}, checked and current", (await store.Full(quotes)).Split('\n')[1]);
        Assert.DoesNotContain("translation", await store.Client.AnswerAsync("waiting_work", new()));
        Assert.Contains("The store's reading language is English, so its texts need no translation", await store.Refused("write_text", await On(quotes, id, ("translation", German))));
        Assert.DoesNotContain("class=\"language\"", await WebPage($"/{page}"));

        var refused = await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("reading-language", "xx")));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("reading-language is xx, where en or de belongs", await refused.Content.ReadAsStringAsync(Cancel));
    }

    [Fact]
    public async Task A_topic_page_opens_in_the_reading_language_where_a_text_is_translated_and_in_English_where_the_reader_chose_it()
    {
        await Read("de");
        Assert.Contains("""<option value="de" selected>Deutsch</option>""", await WebPage("/settings"));
        Assert.Contains("reading-language: de, German, the language titles, headings, checked reading texts and terms are translated", await store.Client.AnswerAsync("read", new() { ["id"] = "settings" }));
        string id = McpCalls.Id(await store.Write("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = Drawing("expands") }));

        // The check asks for the translation, and until it comes the English text shows.
        string check = await Checked(quotes, id, diagram: "keep");
        Assert.EndsWith("\nIt shows in the web view now, in English alone: the store's reading language is German, and the text has no German version yet. Translate it as it stands now and pass it with translation and translated_diagram.", check);
        Assert.Contains($"Reading text: {id}, checked and current, no German version yet", await store.Full(quotes));
        Assert.Contains("report 0, translation 3, text 1", await store.Client.AnswerAsync("waiting_work", new()));
        Assert.StartsWith("3 sections, pages, terms and tasks that wait for a translation, page by page, the pages whose statements have been unchanged the longest first, then the terms by name and the tasks by number"
            + $"\n- {page} Quoting in PowerShell ({page}): no German version of the title\n- {quotes} Quoting in PowerShell › Double quotes ({quotes}): no German version of the heading and {id} with its diagram\n",
            await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "translation" }));
        string english = await WebPage($"/{page}");
        Assert.Contains("<p>Double quotes expand variables. A backtick before a dollar sign keeps it as written.</p>", english);

        string translated = await store.Write("write_text", await On(quotes, id, ("translation", German), ("translated_diagram", Drawing("setzt ein"))));
        Assert.Matches($"^{id} reading text of [^\n]+ translated, sealed {Writer.Sealed}\nIts diagram stays as it was\\.\nIt shows in the web view now, in German and in English\\.$", translated);
        Assert.Equal(Drawing("setzt ein") + "\n", store.File($"texts/{id}.de.svg"));
        Assert.Contains($"{id}, checked and current, with its German version", await store.Full(quotes));
        Assert.Contains("translation 3, text 1", await store.Client.AnswerAsync("waiting_work", new()));
        string full = await store.Full(id);
        Assert.Contains("\nTranslation into German, written ", full);
        Assert.Contains($"\nDiagram in German:\n{Drawing("setzt ein")}\n", full);

        string german = await WebPage($"/{page}");
        Assert.Contains("""<div lang="de"><p>Doppelte Anführungszeichen setzen Variablen ein. Ein Backtick vor einem Dollarzeichen lässt es stehen.</p><figure class="diagram">""", WebUtility.HtmlDecode(german));
        Assert.Contains($"""<img src="/{id}/diagram?lang=de" """, german);
        Assert.DoesNotContain("Double quotes expand variables.", german);
        Assert.Equal(Drawing("setzt ein") + "\n", await WebPage($"/{id}/diagram?lang=de"));

        string back = await WebPage($"/{page}", "en");
        Assert.Contains("<p>Double quotes expand variables. A backtick before a dollar sign keeps it as written.</p>", back);
        Assert.Contains($"""<img src="/{id}/diagram" """, back);
        Assert.Equal(Drawing("expands") + "\n", await WebPage($"/{id}/diagram"));

        // The translation outlives a restart, and a store read in English shows none of it.
        await server.DisposeAsync();
        await store.Client.DisposeAsync();
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
        Assert.Contains("report 0, translation 3, text 1", await store.Client.AnswerAsync("waiting_work", new()));
        Assert.Contains("""<div lang="de">""", await WebPage($"/{page}"));
        await Read("en");
        Assert.DoesNotContain("lang=\"de\"", await WebPage($"/{page}"));
    }

    [Fact]
    public async Task A_translation_that_departs_from_its_text_or_comes_too_early_is_refused()
    {
        await Read("de");
        Assert.Contains("has no reading text to translate yet", await store.Refused("write_text", new() { ["of"] = quotes, ["translation"] = German }));
        Assert.Contains("this call writes the text or its diagram anew", await store.Refused("write_text", new() { ["of"] = quotes, ["text"] = Text, ["translation"] = German }));
        string answer = await store.Write("write_text", new() { ["of"] = quotes, ["text"] = Text });
        Assert.EndsWith("has checked it with write_text and checked; that helper then translates it into German, the store's reading language.", answer);
        string id = McpCalls.Id(answer);
        Assert.Contains($"{id} is not checked yet, and only a checked text is translated", await store.Refused("write_text", await On(quotes, id, ("translation", German))));

        async Task<string> Refused(string translation, string? drawing = null) =>
            await store.Refused("write_text", await On(quotes, id, ("checked", true), ("corrections", 0), ("translation", translation), ("translated_diagram", drawing)));
        Assert.Contains($"in paragraph 1, or in another order: place 2 holds none, where the text has [{backtick.Id}]", await Refused($"Doppelte Anführungszeichen setzen Variablen ein [{expands.Id}]."));
        Assert.Contains($"place 1 holds [{backtick.Id}], where the text has [{expands.Id}]", await Refused($"Ein Backtick lässt es stehen [{backtick.Id}]. Doppelte setzen ein [{expands.Id}]."));
        Assert.Contains("translation has 2 paragraphs, where the text has 1", await Refused(German.Replace("]. Ein", "].\n\nEin")));
        Assert.Contains("A paragraph of translation ends without the statements it rests on", await Refused(German + " Mehr nicht."));
        Assert.Contains("translated_diagram is given, but the text has no diagram", await Refused(German, "same"));
        Assert.Contains($"Reading text: {id}, not checked yet", await store.Full(quotes));

        // A sentence may become two that name the same statements, and the check takes the translation with it.
        string two = $"Doppelte Anführungszeichen setzen ein [{expands.Id}]. Das gilt für Variablen [{expands.Id}]. Ein Backtick lässt das Dollarzeichen stehen [{backtick.Id}].";
        Assert.Matches($"^{id} reading text of [^\n]+ checked, sealed {Writer.Sealed}\nIt shows in the web view now, in German and in English\\.$",
            await store.Write("write_text", await On(quotes, id, ("checked", true), ("corrections", 0), ("translation", two))));

        // With a diagram the call says how it reads in the language, on the same statements.
        await store.Write("write_text", await On(quotes, id, ("diagram", Drawing("expands", backtick.Id))));
        await Checked(quotes, id, diagram: "keep");
        async Task<string> Drawn(string? drawing) => await store.Refused("write_text", await On(quotes, id, ("translation", German), ("translated_diagram", drawing)));
        Assert.Contains("the call does not say how it reads in German", await Drawn(null));
        Assert.Contains("translated_diagram holds <script>, which a diagram may not hold", await Drawn("<svg xmlns=\"http://www.w3.org/2000/svg\"><script>alert(1)</script></svg>"));
        Assert.Contains($"translated_diagram names {source.Id.Replace("src-", "stm-")}, which the text's diagram does not name", await Drawn(Drawing("setzt ein", $"{backtick.Id} {source.Id.Replace("src-", "stm-")}")));
        Assert.Contains($"translated_diagram does not name {backtick.Id}, which the text's diagram names", await Drawn(Drawing("setzt ein")));
        Assert.Contains("translated_diagram goes with translation", await store.Refused("write_text", await On(quotes, id, ("translated_diagram", "same"))));
        Assert.EndsWith("in German and in English.", await store.Write("write_text", await On(quotes, id, ("translation", German), ("translated_diagram", "same"))));
        Assert.False(store.Exists($"texts/{id}.de.svg"));
        Assert.Contains($"""<img src="/{id}/diagram" """, await WebPage($"/{page}"));

        // Of two sentences side by side on the same statements, neither may be left out.
        await store.Write("write_text", await On(quotes, id, ("text", $"Double quotes expand variables [{expands.Id}]. Single quotes do not [{expands.Id}]."), ("diagram", "")));
        Assert.Contains($"translation names [{expands.Id}] after 1 sentence in a row in paragraph 1, where the text has 2.", await Refused($"Doppelte Anführungszeichen setzen Variablen ein [{expands.Id}]."));
        Assert.EndsWith("in German and in English.", await store.Write("write_text", await On(quotes, id, ("checked", true), ("corrections", 0),
            ("translation", $"Doppelte Anführungszeichen setzen Variablen ein [{expands.Id}]. Einfache tun das nicht [{expands.Id}]."))));
    }

    [Fact]
    public async Task An_overview_is_translated_also_where_the_page_has_given_up_a_statement_it_names()
    {
        await Read("de");
        string id = McpCalls.Id(await store.Write("write_text", new() { ["of"] = page, ["text"] = Text }));
        await Checked(page, id);
        await store.Write("write_page", new()
        {
            ["id"] = page, ["sealed"] = await store.SealedOf(page),
            ["sections"] = new[] { new Dictionary<string, object?> { ["id"] = quotes, ["heading"] = "Double quotes", ["statements"] = new[] { expands.Id } } },
        });
        Assert.Contains($"- {page} Quoting in PowerShell ({page}): no German version of the title and {id}", await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "translation" }));

        Assert.EndsWith("in German and in English.", await store.Write("write_text", await On(page, id, ("translation", German))));
        Assert.Contains("which stands in no section of", await store.Refused("write_text", await On(page, id, ("checked", true), ("corrections", 0))));
    }

    [Fact]
    public async Task A_translation_goes_stale_with_its_text_and_goes_when_the_text_or_the_diagram_is_written_anew()
    {
        await Read("de");
        string id = McpCalls.Id(await store.Write("write_text", new() { ["of"] = quotes, ["text"] = Text, ["diagram"] = Drawing("expands") }));
        await store.Write("write_text", await On(quotes, id, ("checked", true), ("corrections", 0), ("diagram", "keep"), ("translation", German), ("translated_diagram", Drawing("setzt ein"))));
        Assert.Contains("""<div lang="de">""", await WebPage($"/{page}"));

        await store.Write("write_statement", new() { ["id"] = expands.Id, ["sealed"] = await store.SealedOf(expands.Id), ["text"] = "In PowerShell, only a string in double quotes expands variables." });
        string stale = await WebPage($"/{page}");
        Assert.DoesNotContain("Anführungszeichen", WebUtility.HtmlDecode(stale));
        Assert.DoesNotContain("Double quotes expand variables", stale);
        Assert.Contains($"{id} is stale, since {expands.Id} now v2, written on v1, so there is no current text to translate", await store.Refused("write_text", await On(quotes, id, ("translation", German), ("translated_diagram", "same"))));

        // A check that finds the same words still faithful leaves the translation as faithful as it was.
        Assert.EndsWith("in German and in English.", await Checked(quotes, id, diagram: "keep"));
        Assert.Contains("""<div lang="de">""", await WebPage($"/{page}"));

        // A corrected text needs its translation anew, and so does a new drawing; the drawing in German goes with it.
        Assert.Contains("the text has no German version yet", await Checked(quotes, id, 1, $"Only double quotes expand variables [{expands.Id}]. A backtick before a dollar sign keeps it as written [{backtick.Id}].", "keep"));
        Assert.False(store.Exists($"texts/{id}.de.svg"));
        Assert.DoesNotContain("## Translation", store.File($"texts/{id}.md"));
        await store.Write("write_text", await On(quotes, id, ("translation", German), ("translated_diagram", Drawing("setzt ein"))));
        Assert.True(store.Exists($"texts/{id}.de.svg"));
        await store.Write("write_text", await On(quotes, id, ("diagram", Drawing("again"))));
        Assert.False(store.Exists($"texts/{id}.de.svg"));
        Assert.DoesNotContain("## Translation", store.File($"texts/{id}.md"));

        // The journal tells the two drawings and the two texts apart.
        string shown = await store.Client.AnswerAsync("journal", new() { ["change"] = await NewestChange(id) });
        Assert.Matches("\n  diagram: [0-9]+ bytes, sha256:[0-9a-f]{64} → [0-9]+ bytes, sha256:[0-9a-f]{64}\n", shown);
        Assert.Matches("\n  diagram in German: [0-9]+ bytes, sha256:[0-9a-f]{64} → \\(none\\)(\n|$)", shown);
        Assert.Contains($"\n  text in German: \"{German}\" → (none)", shown);
        Assert.DoesNotContain("\n  text: ", shown);

        // Taking a change back brings both back, and a text removed takes both along.
        await Checked(quotes, id, diagram: "keep");
        await store.Write("write_text", await On(quotes, id, ("translation", German), ("translated_diagram", Drawing("setzt ein"))));
        await store.Write("write_text", await On(quotes, id, ("remove", true)));
        Assert.False(store.Exists($"texts/{id}.de.svg"));
        await store.Write("take_back", new() { ["change"] = await NewestChange(id) });
        Assert.Equal(Drawing("setzt ein") + "\n", store.File($"texts/{id}.de.svg"));
        Assert.Contains("""<div lang="de">""", await WebPage($"/{page}"));
    }

    /// <summary>A call of write_page on the page with its present sealed value.</summary>
    async Task<Dictionary<string, object?>> OnPage(params (string Name, object? Value)[] given)
    {
        var call = new Dictionary<string, object?> { ["id"] = page, ["sealed"] = await store.SealedOf(page) };
        foreach (var (name, value) in given)
            call[name] = value;
        return call;
    }

    static Dictionary<string, object?> Item(params (string Name, object? Value)[] given) => given.ToDictionary(pair => pair.Name, pair => pair.Value);

    /// <summary>The page with a text under its first heading, which links to itself, and its title and headings in German.</summary>
    async Task<string> Headed()
    {
        await store.Write("write_page", await OnPage(("sections", new[] { Item(("id", quotes), ("heading", "Double quotes"), ("text", $"What double quotes do on [[{page}]]."), ("statements", new[] { expands.Id, backtick.Id })) })));
        await Read("de");
        string scope = System.Text.RegularExpressions.Regex.Match(store.File($"pages/{page}.md"), "## Scope \\{#(sec-[0-9a-z]{8})\\}").Groups[1].Value;
        string answer = await store.Write("write_page", await OnPage(("translated_title", "Anführungszeichen in PowerShell"), ("sections", new[]
        {
            Item(("id", quotes), ("translated_heading", "Doppelte Anführungszeichen"), ("translated_text", $"Was doppelte Anführungszeichen auf [[{page}]] tun.")),
            Item(("id", scope), ("translated_heading", "Umfang")),
        })));
        Assert.Matches($"^{page} Quoting in PowerShell translated, sealed {Writer.Sealed}$", answer);
        return scope;
    }

    [Fact]
    public async Task A_page_shows_its_title_headings_and_own_words_in_the_reading_language_and_a_search_stays_in_English()
    {
        string id = await Written();
        await Checked(quotes, id);
        await Read("de");
        // Without any translation the page stands in English whole, its own words included.
        string before = await WebPage($"/{page}");
        Assert.Contains("<strong>Contents</strong>", before);
        Assert.DoesNotContain("lang=\"de\"", Below(before));
        Assert.Contains("In German, the store's reading language: no version of the title yet", await store.Full(page));
        Assert.Contains($"\nSection Double quotes ({quotes}), reading text: {id}, checked and current, no German version yet; no German version of the heading\n", await store.Full(page));

        await Headed();
        string file = store.File($"pages/{page}.md");
        Assert.Contains("\ntranslation:\n  language: de\n  title: Anführungszeichen in PowerShell\n  written: {by: ", file);
        Assert.Contains($"\n\n## Translation\n\n### Doppelte Anführungszeichen {{#{quotes}}}\n\nWas doppelte Anführungszeichen auf [[{page}]] tun.\n\n### Umfang {{#sec-", file);

        string german = WebUtility.HtmlDecode(await WebPage($"/{page}"));
        Assert.Contains("<title>Anführungszeichen in PowerShell · McDarg</title>", german);
        Assert.Contains("""<h1><span lang="de">Anführungszeichen in PowerShell</span></h1>""", german);
        Assert.Contains("""<nav class="toc" aria-label="Inhalt"><strong><span lang="de">Inhalt</span></strong>""", german);
        Assert.Contains($"""<li><a href="#{quotes}"><span lang="de">Doppelte Anführungszeichen</span></a></li>""", german);
        Assert.Contains($"""<h2 id="{quotes}"><span lang="de">Doppelte Anführungszeichen</span></h2><div class="about" lang="de"><p>Was doppelte Anführungszeichen auf <a href="/{page}"><span lang="de">Anführungszeichen in PowerShell</span></a> tun.</p></div>""", german);
        // The text without a German version stands in English under the German heading.
        Assert.Contains("<p>Double quotes expand variables. A backtick before a dollar sign keeps it as written.</p>", german);
        Assert.Contains("""<p class="uncertain" lang="de">Von den Aussagen darunter ist <span class="dot possible"></span> 1 nur möglich oder noch nicht beurteilt.</p>""", german);
        Assert.Contains("""<summary><span lang="de">Die 2 Aussagen dieses Abschnitts</span></summary>""", german);
        Assert.Contains("""<h2 id="references"><span lang="de">Belege</span></h2>""", german);
        Assert.Contains("""<p class="legend" lang="de">Zeichen: """, german);
        Assert.Contains("""<span lang="de">Zuletzt geändert von</span> """, german);
        Assert.DoesNotContain("Contents", german);

        string english = await WebPage($"/{page}", "en");
        Assert.Contains("<h1>Quoting in PowerShell</h1>", english);
        Assert.Contains("<strong>Contents</strong>", english);
        Assert.Contains($"""<h2 id="{quotes}">Double quotes</h2><div class="about"><p>What double quotes do on <a href="/{page}">Quoting in PowerShell</a>.</p></div>""", english);
        Assert.DoesNotContain("lang=\"de\"", Below(english));

        // The start page names the page in German; a statement's page and a search show it in English, as they stand themselves.
        Assert.Contains($"""<li><a href="/{page}"><span lang="de">Anführungszeichen in PowerShell</span></a>""", WebUtility.HtmlDecode(await WebPage("/")));
        string statement = await WebPage($"/{expands.Id}");
        Assert.Contains($"""<a href="/{page}#{quotes}">Quoting in PowerShell › Double quotes</a>""", statement);
        Assert.DoesNotContain("lang=\"de\"", statement);
        string hits = await WebPage("/search?q=quoting+double+quotes");
        Assert.Contains($"""<a href="/{page}">Quoting in PowerShell</a>""", hits);
        Assert.Contains("Quoting in PowerShell › Double quotes", hits);
        Assert.DoesNotContain("lang=\"de\"", hits);
        // Models read the page in English, and in the full form its title and a section's heading in German as well.
        Assert.DoesNotContain("Anführungszeichen", await store.Read(page));
        Assert.Contains("\nIn German, the store's reading language: Anführungszeichen in PowerShell\n", await store.Full(page));
        Assert.EndsWith($"\nIn German, the store's reading language: Doppelte Anführungszeichen\nWas doppelte Anführungszeichen auf [[{page}]] tun.", await store.Full(quotes));
    }

    [Fact]
    public async Task Translations_alone_leave_the_page_as_it_was_built_and_a_changed_title_or_heading_loses_its_own()
    {
        static string Built(string file) => file.Split('\n').Single(line => line.StartsWith("built: ", StringComparison.Ordinal));
        await Read("de");
        string created = await store.Write("write_page", new() { ["title"] = "Loops", ["description"] = "How loops run.", ["sections"] = new[] { Item(("heading", "For")), Item(("heading", "Scope"), ("translated_heading", "Umfang")) } });
        Assert.Matches("\nNo German version yet, so shown in English: the title; For \\(sec-[0-9a-z]{8}\\)\\. Give them with write_page, translated_title for the title and an item of sections with id, translated_heading and translated_text for a section\\.$", created);
        Assert.Contains("translation 5, ", await store.Client.AnswerAsync("waiting_work", new()));

        string scope = await Headed();
        string before = store.File($"pages/{page}.md");
        Assert.Contains("translation 2, ", await store.Client.AnswerAsync("waiting_work", new()));
        await store.Write("write_page", await OnPage(("translated_title", "Zeichenketten in PowerShell")));
        Assert.Contains("title: Zeichenketten in PowerShell", store.File($"pages/{page}.md"));
        Assert.Contains("### Doppelte Anführungszeichen", store.File($"pages/{page}.md"));
        Assert.Equal(Built(before), Built(store.File($"pages/{page}.md")));

        // New statements leave a heading and its translation alone; a new heading or text without one shows in English.
        string kept = await store.Write("write_page", await OnPage(("sections", new[] { Item(("id", quotes), ("heading", "Double quotes"), ("text", $"What double quotes do on [[{page}]]."), ("statements", new[] { backtick.Id, expands.Id })) })));
        Assert.DoesNotContain("German", kept);
        Assert.NotEqual(Built(before), Built(store.File($"pages/{page}.md")));
        Assert.Contains("### Doppelte Anführungszeichen", store.File($"pages/{page}.md"));
        string dropped = await store.Write("write_page", await OnPage(("title", "Quotes in PowerShell"), ("sections", new[] { Item(("id", quotes), ("heading", "Double quotes"), ("text", "What double quotes do."), ("statements", new[] { expands.Id })) })));
        Assert.Contains($"\nNo German version yet, so shown in English: the title; Double quotes ({quotes}). Give them with write_page, translated_title for the title and an item of sections with id, translated_heading and translated_text for a section.", dropped);
        Assert.DoesNotContain("Zeichenketten", store.File($"pages/{page}.md"));
        Assert.Contains($"### Umfang {{#{scope}}}", store.File($"pages/{page}.md"));
        Assert.Contains($"\n- {quotes} Quotes in PowerShell › Double quotes ({quotes}): no German version of the heading and the text under it\n", await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "translation" }) + "\n");
        string shown = await store.Client.AnswerAsync("journal", new() { ["change"] = await NewestChange(page) });
        Assert.Contains($"\n  {quotes} heading in German: \"Doppelte Anführungszeichen\" → (none)", shown);
        Assert.Contains("translation.title: \"Zeichenketten in PowerShell\" → (none)", shown);

        // Taking the change back brings them back, and a change of the text can carry its translation.
        await store.Write("take_back", new() { ["change"] = await NewestChange(page) });
        Assert.Contains("### Doppelte Anführungszeichen", store.File($"pages/{page}.md"));
        Assert.DoesNotContain("German", await store.Write("write_page", await OnPage(("sections", new[] { Item(("id", quotes), ("heading", "Quotes"), ("statements", new[] { expands.Id }), ("translated_heading", "Zeichen")) }))));

        // A section takes its translation along to another page, and the page left without one records none.
        string loops = McpCalls.Id(created);
        await store.Write("write_page", new() { ["id"] = loops, ["sealed"] = await store.SealedOf(loops), ["sections"] = new[] { Item(("id", quotes), ("heading", "Quotes"), ("statements", new[] { expands.Id })) } });
        Assert.Contains($"### Zeichen {{#{quotes}}}", store.File($"pages/{loops}.md"));
        Assert.DoesNotContain($"{{#{quotes}}}", store.File($"pages/{page}.md"));

        await server.DisposeAsync();
        await store.Client.DisposeAsync();
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
        Assert.Contains("report 0, ", await store.Client.AnswerAsync("waiting_work", new()));
        Assert.Contains("""<span lang="de">Zeichen</span></h2>""", await WebPage($"/{loops}"));
    }

    [Fact]
    public async Task A_translation_of_a_heading_that_does_not_fit_is_refused_and_a_link_in_it_follows_a_merged_page()
    {
        const string English = "The store's reading language is English, so its pages need no translation.";
        Assert.Contains(English, await store.Refused("write_page", await OnPage(("translated_title", "Zeichen"))));
        Assert.Contains(English, await store.Refused("write_page", await OnPage(("sections", new[] { Item(("id", quotes), ("translated_heading", "Zeichen")) }))));
        (string other, var elsewhere) = await store.Page("Strings", "Joining");
        string scope = await Headed();
        async Task<string> Refused(params (string Name, object? Value)[] given) => await store.Refused("write_page", await OnPage(("sections", new[] { Item([("id", quotes), .. given]) })));
        Assert.Contains("sections[1].translated_text lacks the text under the heading, which the section has", await Refused(("translated_heading", "Zeichen")));
        Assert.Contains($"sections[1].translated_text lacks the link [[{page}]] of the section's text", await Refused(("translated_heading", "Zeichen"), ("translated_text", "Was sie tun.")));
        Assert.Contains($"sections[1].translated_text holds the link [[{other}]], which the section's text does not hold", await Refused(("translated_heading", "Zeichen"), ("translated_text", $"Was sie auf [[{page}]] und [[{other}]] tun.")));
        Assert.Contains("sections[1].translated_heading is missing", await Refused(("translated_text", $"Was sie auf [[{page}]] tun.")));
        Assert.Contains("where one line without {# and without links belongs", await Refused(("translated_heading", $"Zeichen [[{page}]]"), ("translated_text", $"Was sie auf [[{page}]] tun.")));
        Assert.Contains("which the page's file would read as the heading of another section's translation", await Refused(("translated_heading", "Zeichen"), ("translated_text", $"Was sie auf [[{page}]] tun.\n### Umfang {{#{scope}}}")));
        Assert.Contains("sections[1].translated_text holds a text, where the section has none of its own", await store.Refused("write_page", await OnPage(("sections", new[] { Item(("id", scope), ("translated_heading", "Umfang"), ("translated_text", "Alles.")) }))));
        Assert.Contains($"a section of {page}", await store.Refused("write_page", await OnPage(("sections", new[] { Item(("id", elsewhere["Joining"]), ("translated_heading", "Verbinden")) }))));
        Assert.Contains("sections[1].heading is missing", await Refused(("statements", new[] { expands.Id }), ("translated_heading", "Zeichen")));
        Assert.Contains("translated_title holds a line break", await store.Refused("write_page", await OnPage(("translated_title", "Zeichen\nin PowerShell"))));

        await store.Write("delete", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page), ["replacement"] = other });
        string merged = store.File($"pages/{other}.md");
        Assert.Contains($"### Doppelte Anführungszeichen {{#{quotes}}}\n\nWas doppelte Anführungszeichen auf [[{other}]] tun.", merged);
        Assert.Contains("\ntranslation:\n  language: de\n  written: ", merged);

        // A file whose translation names a section the page lacks is faulty, and so is one with a section of the page's own below it, which would else be lost unseen.
        async Task<string> ReportOn(string file)
        {
            await server.DisposeAsync();
            await store.Client.DisposeAsync();
            folder.Write($"pages/{other}.md", file);
            server = await ServerProcess.StartAsync(folder.Folder);
            store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
            return await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "report" });
        }
        Assert.Contains("the translation names sec-00000000, which is no section of the page", await ReportOn(merged.Replace($"### Umfang {{#{scope}}}", "### Umfang {#sec-00000000}")));
        Assert.Contains("## Pitfalls {#sec-00000000} stands below ## Translation, where only translations belong", await ReportOn($"{merged}\n## Pitfalls {{#sec-00000000}}\n\n- {expands.Id}\n"));
        Assert.Contains($"- {expands.Id} stands below ## Translation, where only translations belong", await ReportOn($"{merged}\n- {expands.Id}\n"));
    }

    [Fact]
    public async Task A_page_shows_no_search_description_and_sets_the_line_under_a_heading_apart()
    {
        await store.Write("write_page", new()
        {
            ["id"] = page, ["sealed"] = await store.SealedOf(page), ["description"] = "What a search finds the page by.", ["introduction"] = "What the page is about.",
            ["sections"] = new[] { new Dictionary<string, object?> { ["id"] = quotes, ["heading"] = "Double quotes", ["text"] = "What double quotes do.", ["statements"] = new[] { expands.Id, backtick.Id } } },
        });
        string shown = await WebPage($"/{page}");
        Assert.DoesNotContain("What a search finds the page by.", shown);
        Assert.Contains("<p>What the page is about.</p>", shown);
        Assert.Contains($"""<h2 id="{quotes}">Double quotes</h2><div class="about"><p>What double quotes do.</p></div><ul class="statements">""", shown);
        Assert.DoesNotContain("What a search finds the page by.", await WebPage("/"));
    }

    /// <summary>A page below its header, whose switch names both languages.</summary>
    static string Below(string html) => html[html.IndexOf("<main>", StringComparison.Ordinal)..];

    [Fact]
    public async Task The_start_page_stands_in_the_reading_language_with_the_first_sentence_of_each_overview()
    {
        string bare = await WebPage("/");
        Assert.Matches($"""<li><a href="/{page}">Quoting in PowerShell</a><div class="muted">2 statements new or changed in the last 7 days, in <a href="/{page}#{quotes}">Double quotes</a>; last change <time [^>]+>[^<]+</time>\.</div></li>""", bare);
        Assert.Contains("""<p class="muted">2 statements, 1 source and 0 origins in the store.</p>""", bare);
        Assert.DoesNotContain("class=\"language\"", bare);

        async Task Overview(string text, string? translation = null)
        {
            bool first = !(await store.Full(page)).Contains("Overview: txt-");
            string id = first ? "" : System.Text.RegularExpressions.Regex.Match(await store.Full(page), "Overview: (txt-[0-9a-z]{8})").Groups[1].Value;
            id = McpCalls.Id(await store.Write("write_text", first ? new() { ["of"] = page, ["text"] = text } : await On(page, id, ("text", text))));
            await store.Write("write_text", await On(page, id, ("checked", true), ("corrections", 0), ("translation", translation)));
        }
        await Overview($"This page tells what e.g. PowerShell 7.4 does with \"no cost. A price\" in quotes [{expands.Id}]. A backtick keeps a dollar sign [{backtick.Id}].");
        Assert.Contains("""Quoting in PowerShell</a><span class="muted"> – This page tells what e.g. PowerShell 7.4 does with "no cost. A price" in quotes.</span><div""", WebUtility.HtmlDecode(await WebPage("/")));

        await Read("de");
        await Headed();
        // Without a German version the English sentence stands, marked as English by the page itself.
        Assert.Contains("""<span lang="de">Anführungszeichen in PowerShell</span></a><span class="muted"> – This page tells""", WebUtility.HtmlDecode(await WebPage("/")));
        // Where a sentence shares its statements with the next, a capital letter after its full stop ends it, but not one within a quotation or after a number or an abbreviation.
        await Overview($"Double quotes expand variables. A backtick prevents it [{expands.Id}, {backtick.Id}].", $"Diese Seite zeigt, was „Echo. Das“ im 12. Kapitel mit z. B. Variablen bzw. sog. Zeichen tut (kurz). Ein Backtick verhindert es [{expands.Id}, {backtick.Id}].");
        string german = WebUtility.HtmlDecode(await WebPage("/"));
        Assert.Contains("""<span class="muted" lang="de"> – Diese Seite zeigt, was „Echo. Das“ im 12. Kapitel mit z. B. Variablen bzw. sog. Zeichen tut (kurz).</span>""", german);
        Assert.Contains("""<h2><span lang="de">Zuletzt geändert</span></h2>""", german);
        Assert.Contains($"""<span lang="de">2 Aussagen in den letzten 7 Tagen neu oder geändert, in</span> <a href="/{page}#{quotes}"><span lang="de">Doppelte Anführungszeichen</span></a>; <span lang="de">letzte Änderung</span> <time""", german);
        Assert.Contains("""<p lang="de"><a href="/glossary">Das Glossar</a> erklärt die Begriffe""", german);
        Assert.Contains("""<span lang="de">2 Aussagen, 1 Quelle und 0 Herkünfte im Speicher.</span>""", german);
        string english = Below(await WebPage("/", "en"));
        Assert.Contains("""<span class="muted"> – Double quotes expand variables.</span>""", english);
        Assert.Contains("<h2>Recently changed</h2>", english);
        Assert.DoesNotContain("lang=\"de\"", english);
        // A sentence of any length is cut at a word, as a description in a list is.
        await Overview($"A string {string.Concat(Enumerable.Repeat("in double quotes ", 20))}expands [{expands.Id}].");
        Assert.Matches("– A string [a-z ]{280,291} …</span>", await WebPage("/", "en"));
    }

    [Fact]
    public async Task The_switch_in_the_header_shows_the_pages_for_reading_in_the_language_chosen_and_the_browser_keeps_the_choice()
    {
        await Read("de");
        await Headed();
        string Switch(string at, string pressed) => $"""<form class="language" method="post" action="/language" role="group" aria-label="Language"><input type="hidden" name="page" value="{at}"><button type="submit" name="lang" value="de" title="Deutsch" lang="de" aria-pressed="{(pressed == "de" ? "true" : "false")}">DE</button> | <button type="submit" name="lang" value="en" title="English" lang="en" aria-pressed="{(pressed == "en" ? "true" : "false")}">EN</button></form><form class="search" """;
        foreach (string at in new[] { "/", "/glossary", $"/{page}" })
        {
            Assert.Contains(Switch(at, "de"), await WebPage(at));
            Assert.Contains("lang=\"de\"", Below(await WebPage(at)));
            Assert.Contains(Switch(at, "en"), await WebPage(at, "en"));
            Assert.DoesNotContain("lang=\"de\"", Below(await WebPage(at, "en")));
        }
        foreach (string at in new[] { "/search?q=quotes", "/settings", "/status", $"/{expands.Id}", $"/{source.Id}" })
        {
            Assert.DoesNotContain("class=\"language\"", await WebPage(at));
            Assert.DoesNotContain("lang=\"de\"", Below(await WebPage(at)));
        }

        // A click keeps the choice in a cookie that outlives the browser and leads back to the page it was made on.
        using var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = new Uri($"http://127.0.0.1:{server.Port}") };
        async Task<HttpResponseMessage> Choose(string language, string at, string? origin = null)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, "/language") { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["page"] = at, ["lang"] = language }) };
            if (origin is not null)
                request.Headers.Add("Origin", origin);
            return await browser.SendAsync(request, TestContext.Current.CancellationToken);
        }
        var chosen = await Choose("en", $"/{page}", $"http://127.0.0.1:{server.Port}");
        Assert.Equal((HttpStatusCode.SeeOther, $"/{page}"), (chosen.StatusCode, chosen.Headers.Location?.OriginalString));
        Assert.Equal("mcdarg-language=en; max-age=34560000; path=/; samesite=lax; httponly", Assert.Single(chosen.Headers.GetValues("Set-Cookie")));
        Assert.Equal("/glossary", (await Choose("de", "/glossary")).Headers.Location?.OriginalString);
        Assert.Equal("/", (await Choose("de", "//example.org/")).Headers.Location?.OriginalString);
        Assert.Equal("/", (await Choose("de", "https://example.org/")).Headers.Location?.OriginalString);
        Assert.Equal(HttpStatusCode.BadRequest, (await Choose("fr", "/")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Choose("en", "/", "https://example.org")).StatusCode);

        // The choice leaves the setting as it is, and in a store read in English there is nothing to switch.
        Assert.Contains("""<option value="de" selected>Deutsch</option>""", await WebPage("/settings", "en"));
        await Read("en");
        Assert.DoesNotContain("class=\"language\"", await WebPage("/", "de"));
        Assert.DoesNotContain("lang=\"de\"", await WebPage($"/{page}", "de"));
    }

    [Fact]
    public async Task Texts_wait_page_by_page_the_page_whose_statements_stand_unchanged_the_longest_first()
    {
        (string second, var sections) = await store.Page("Running scripts", "Policies");
        await store.Statement("PowerShell refuses unsigned scripts under AllSigned.", [Writer.Supports(source.Id, source.Sealed)], "probable", sections["Policies"]);
        async Task<List<string>> Waiting() => [.. (await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "text" })).Split('\n').Skip(1).Select(line => line.Split(' ')[1])];
        Assert.Equal([page, quotes, second, sections["Policies"]], await Waiting());

        await store.Write("write_statement", new() { ["id"] = expands.Id, ["sealed"] = await store.SealedOf(expands.Id), ["text"] = "Only a string in double quotes expands variables." });
        Assert.Equal([second, sections["Policies"], page, quotes], await Waiting());
    }
}
