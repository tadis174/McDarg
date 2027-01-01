using System.Net;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// A server whose store holds a topic page with statements at every level, a marked one among
/// them, a statement on no page, sources of two origins, a copy made of several files and a web
/// page with a script, built once through the tools for the web view's tests.
/// </summary>
public sealed class WebViewStore : IAsyncLifetime
{
    public TestStore Data { get; } = new();

    public ServerProcess Server { get; private set; } = null!;

    /// <summary>The identifiers of the entries, by the names the tests give them.</summary>
    public Dictionary<string, string> Id { get; } = new(StringComparer.Ordinal);

    public async ValueTask InitializeAsync()
    {
        Server = await ServerProcess.StartAsync(Data.Folder);
        await using var client = await McpCalls.ConnectAsync(Server);
        var writer = new Writer(client, Data.Folder);

        var (learn, _) = await writer.Origin("Microsoft Learn");
        var (forum, _) = await writer.Origin("A forum");
        var (manual, manualSealed) = await writer.Reference("about_Quoting_Rules", learn);
        var (answer, answerSealed) = await writer.TextCopy("A forum answer", "Escaping differs between versions.", forum);
        var (mail, _) = await writer.TextCopy("A mail on quoting", "See the attachment.", forum);
        var (attachment, _) = await writer.TextCopy("Notes on quoting", "Notes.", forum, mail, "notes.txt");
        string saved = await writer.Write("write_source", new()
        {
            ["title"] = "A saved web page",
            ["media_type"] = "text/html",
            ["content"] = "<p>Saved.</p><script>document.title = 'ran';</script>",
            ["origin"] = forum,
        });
        string term = McpCalls.Id(await writer.Write("write_term", new() { ["name"] = "Here-string", ["names"] = new[] { "heredoc" }, ["explanation"] = "A string literal that spans several lines." }));
        var (other, otherSections) = await writer.Page("Strings in PowerShell", "Overview", "Scope");
        var (page, sections) = await writer.Page("Quoting in PowerShell", "Double quotes", "Scope");
        string quotes = sections["Double quotes"];

        var (probable, probableSealed) = await writer.Statement("In PowerShell, a string in double quotes expands variables.", [Writer.Supports(manual, manualSealed)], "probable", quotes);
        var (possible, _) = await writer.Statement("A backtick before a dollar sign keeps the dollar sign as written.", [Writer.Supports(manual, manualSealed)], "possible", quotes);
        var (unassessed, _) = await writer.Statement("Here-strings expand variables like double-quoted strings.", [Writer.Supports(manual, manualSealed)], null, quotes);
        var (doubtful, _) = await writer.Statement("Escaping differs between PowerShell 5.1 and 7.", [Writer.Supports(answer, answerSealed)], "doubtful", quotes);
        var (disputed, _) = await writer.Statement("Single quotes expand variables.", [Writer.Supports(answer, answerSealed), Writer.Contradicts(manual, manualSealed)], "disputed", quotes);
        var (marked, markedSealed) = await writer.Statement("A dollar sign starts a variable.", [Writer.Supports(manual, manualSealed)], "confirmed", quotes);
        await writer.Write("write_statement", new() { ["id"] = marked, ["sealed"] = markedSealed, ["text"] = "A dollar sign starts the name of a variable." });
        var (alone, _) = await writer.Statement("Quotes of one kind nest in quotes of the other.", [Writer.Supports(probable, probableSealed, "derived")], "probable");
        await writer.Write("write_page", new()
        {
            ["id"] = page,
            ["sealed"] = await writer.SealedOf(page),
            ["introduction"] = $"PowerShell knows two kinds of string literal, as [[{other}]] says.\n\nIts scope is in [[{otherSections["Scope"]}]].",
        });

        foreach (var (name, id) in new[]
        {
            ("learn", learn), ("forum", forum), ("manual", manual), ("answer", answer), ("mail", mail), ("attachment", attachment),
            ("saved", McpCalls.Id(saved)), ("other", other), ("otherScope", otherSections["Scope"]), ("page", page), ("quotes", quotes),
            ("probable", probable), ("possible", possible), ("unassessed", unassessed), ("doubtful", doubtful), ("disputed", disputed),
            ("marked", marked), ("alone", alone), ("term", term),
        })
        {
            Id[name] = id;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Server.DisposeAsync();
        Data.Dispose();
    }
}

/// <summary>What people read in the web view: the start page, the search, a topic page as an article, and the pages of statements, sources and origins.</summary>
public sealed partial class WebViewTests(WebViewStore shared) : IClassFixture<WebViewStore>
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    string Id(string name) => shared.Id[name];

    async Task<string> Page(string path, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = await Http.GetAsync($"http://127.0.0.1:{shared.Server.Port}{path}", Cancel);
        string text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(status == response.StatusCode, $"{path} answered {response.StatusCode}: {text}");
        return text;
    }

    /// <summary>What follows a statement in a section's list up to the end of its item: its mark, its footnotes and its arrow.</summary>
    static string After(string page, string id)
    {
        var match = Regex.Match(page, $"""<a class="statement" href="/{id}"(?: title="[^"]*")?>[^<]*</a>(?<after>.*?)(?=</li>)""");
        Assert.True(match.Success, $"The page holds no statement {id}: {page}");
        return match.Groups["after"].Value;
    }

    /// <summary>The opening of an assessed statement's link, which names the time of its last check under the pointer, as a pattern.</summary>
    static string Checked(string id) => $$"""<a class="statement" href="/{{id}}" title="Last checked \d{4}-\d\d-\d\d \d\d:\d\d UTC">""";

    [Fact]
    public async Task The_start_page_shows_what_is_new_on_each_topic_page_and_searches_through_the_header_alone()
    {
        string start = await Page("/");

        Assert.Single(Regex.Matches(start, "<input type=\"search\""));
        Assert.Contains("""<header>""", start[..start.IndexOf("<input type=\"search\"", StringComparison.Ordinal)]);
        Assert.Matches($"""<li><a href="/{Id("page")}">Quoting in PowerShell</a><div class="muted">6 statements new or changed in the last 7 days, in <a href="/{Id("page")}#{Id("quotes")}">Double quotes</a>; last change <time [^>]+>[^<]+</time>.</div></li>""", start);
        Assert.Matches($"""<li><a href="/{Id("other")}">Strings in PowerShell</a><div class="muted">Changed <time [^>]+>[^<]+</time>.</div></li>""", start);
    }

    [Fact]
    public async Task The_search_finds_what_the_tool_search_finds_and_links_each_hit()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);
        string tool = await client.AnswerAsync("search", new() { ["words"] = "dollar sign", ["limit"] = 100, ["full"] = true });

        string hits = await Page("/search?q=dollar+sign");

        string total = tool[..tool.IndexOf('\n')];
        Assert.Contains($"""<p class="muted">{total}</p>""", hits);
        var shown = StatementLink().Matches(hits).Select(match => match.Groups[1].Value).ToList();
        var listed = StatementId().Matches(tool).Select(match => match.Value).ToList();
        Assert.Equal(listed.Order(StringComparer.Ordinal), shown.Order(StringComparer.Ordinal));
        Assert.Contains($"""<a href="/{Id("page")}#{Id("quotes")}">Quoting in PowerShell › Double quotes</a>""", hits);
        // The header's field holds the words, and the page has no field of its own.
        Assert.Single(Regex.Matches(hits, "<input type=\"search\""));
        Assert.Contains("""<input type="search" name="q" value="dollar sign" """, hits);
    }

    /// <summary>The suggestions for what is typed, as the search field's script receives them: each page's and each term's link and text, and a term's other name that matched.</summary>
    async Task<(List<string> Pages, List<string> Terms)> Suggested(string typed)
    {
        var response = await Http.GetAsync($"http://127.0.0.1:{shared.Server.Port}/suggest?q={Uri.EscapeDataString(typed)}", Cancel);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        using var answer = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync(Cancel));
        static List<string> Items(System.Text.Json.JsonElement list) => list.EnumerateArray()
            .Select(item => $"{item.GetProperty("href").GetString()} {item.GetProperty("text").GetString()}" +
                (item.TryGetProperty("also", out var also) && also.ValueKind == System.Text.Json.JsonValueKind.String ? $" also {also.GetString()}" : ""))
            .ToList();
        return (Items(answer.RootElement.GetProperty("pages")), Items(answer.RootElement.GetProperty("terms")));
    }

    [GeneratedRegex(@"\n(?:Reads since its last assessment|Reads without an assessment|Checked[ ,][^\n]*; reads since|Not checked yet; reads): (\d+)(?:\n|$)")]
    private static partial Regex ReadsLine();

    [Fact]
    public async Task The_search_field_suggests_the_pages_and_terms_whose_words_begin_with_what_is_typed_and_counts_no_read()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);
        async Task<string> Reads() => ReadsLine().Match(await client.AnswerAsync("read", new() { ["id"] = Id("page"), ["full"] = true })).Groups[1].Value;
        string before = await Reads();

        var quot = await Suggested("quot");
        Assert.Equal([$"/{Id("page")} Quoting in PowerShell"], quot.Pages);
        Assert.Empty(quot.Terms);
        Assert.Equal([$"/{Id("other")} Strings in PowerShell"], (await Suggested("Str")).Pages);
        // Where no title begins with what is typed, the pages follow by title.
        Assert.Equal([$"/{Id("page")} Quoting in PowerShell", $"/{Id("other")} Strings in PowerShell"], (await Suggested("power")).Pages);
        Assert.Equal([$"/{Id("page")} Quoting in PowerShell"], (await Suggested("power quo")).Pages);
        // A term is found under its name and under its other names, case and accents ignored.
        Assert.Equal([$"/glossary#{Id("term")} Here-string"], (await Suggested("STRING")).Terms);
        Assert.Equal([$"/glossary#{Id("term")} Here-string also heredoc"], (await Suggested("hérédoc")).Terms);
        // One letter matches too much to suggest anything, and words found nowhere suggest nothing.
        foreach (string nothing in new[] { "q", "zebra" })
        {
            var none = await Suggested(nothing);
            Assert.Empty(none.Pages);
            Assert.Empty(none.Terms);
        }

        Assert.NotEqual("", before);
        Assert.Equal(before, await Reads());
    }

    [GeneratedRegex(@"<a class=""statement"" href=""/(stm-[0-9a-z]{8})""[ >]")]
    private static partial Regex StatementLink();

    [GeneratedRegex(@"stm-[0-9a-hjkmnp-tv-z]{8}")]
    private static partial Regex StatementId();

    [Fact]
    public async Task A_topic_page_reads_as_an_article_with_contents_footnotes_and_references()
    {
        string page = await Page($"/{Id("page")}");

        Assert.Contains("<h1>Quoting in PowerShell</h1>", page);
        Assert.Contains($"""<nav class="toc" aria-label="Contents"><strong>Contents</strong><ol><li><a href="#{Id("quotes")}">Double quotes</a></li>""", page);
        Assert.Matches($"""<h2 id="{Id("quotes")}">Double quotes</h2><ul class="statements"><li>{Checked(Id("probable"))}In PowerShell, a string in double quotes expands variables\.</a><sup><a href="#ref-1">\[1\]</a></sup></li><li>{Checked(Id("possible"))}""", page);
        // The same evidence keeps its number, and the references name each source's origin.
        Assert.StartsWith("""<span class="dot possible" title="possible" role="img" aria-label="possible"></span><sup><a href="#ref-1">[1]</a></sup>""", After(page, Id("possible")));
        Assert.Contains($"""<li id="ref-1"><a href="/{Id("manual")}">about_Quoting_Rules</a> · <a href="/{Id("learn")}">Microsoft Learn</a></li>""", page);
        Assert.Contains($"""<li id="ref-2"><a href="/{Id("answer")}">A forum answer</a> · <a href="/{Id("forum")}">A forum</a></li>""", page);
        // Links show titles in place of identifiers.
        Assert.Contains($"""<p>PowerShell knows two kinds of string literal, as <a href="/{Id("other")}">Strings in PowerShell</a> says.</p>""", page);
        Assert.Contains($"""<p>Its scope is in <a href="/{Id("other")}#{Id("otherScope")}">Strings in PowerShell › Scope</a>.</p>""", page);
        Assert.DoesNotContain("[[", page);
    }

    [Fact]
    public async Task A_statement_carries_the_mark_of_its_level_and_a_legend_explains_the_marks()
    {
        string page = await Page($"/{Id("page")}");

        Assert.Equal("""<sup><a href="#ref-1">[1]</a></sup>""", After(page, Id("probable")));
        Assert.StartsWith("""<span class="dot possible" title="possible" """, After(page, Id("possible")));
        Assert.StartsWith("""<span class="dot unassessed" title="not assessed yet" """, After(page, Id("unassessed")));
        Assert.StartsWith("""<span class="dot doubtful" title="doubtful" """, After(page, Id("doubtful")));
        Assert.StartsWith("""<span class="dot disputed" title="disputed" """, After(page, Id("disputed")));
        Assert.Contains("""<a href="#ref-1" class="against" title="Contradicts the statement">[1]</a>""", After(page, Id("disputed")));
        // A confirmed statement whose text changed after its assessment carries the arrow alone.
        Assert.Matches("""^<sup><a href="#ref-1">\[1\]</a></sup><span class="check" title="Check pending: text or evidence changed at \d{4}-\d\d-\d\d \d\d:\d\d UTC" role="img" aria-label="[^"]+">↻</span>$""", After(page, Id("marked")));
        Assert.Matches("""<dt>Check pending</dt><dd>text or evidence changed at <time datetime="[^"]+" title="[^"]+ UTC">[^<]+ UTC</time></dd>""", await Page($"/{Id("marked")}"));
        Assert.Contains("""<p class="legend">Marks: <span class="dot possible"></span> possible, or not assessed yet; <span class="dot doubtful"></span> doubtful or disputed; <span class="check">↻</span> a check is pending""", page);
    }

    [Fact]
    public async Task A_statement_shows_its_level_its_evidence_and_where_it_stands()
    {
        string possible = await Page($"/{Id("possible")}");
        string alone = await Page($"/{Id("alone")}");

        Assert.Matches("<dt>Trust</dt><dd>possible since <time [^>]+>[^<]+</time>, judged by claude-opus-5-5, <time ", possible);
        Assert.Contains($"""<li><a href="/{Id("manual")}">about_Quoting_Rules</a> · <a href="/{Id("learn")}">Microsoft Learn</a>: stated, supports, as of its version 1; judged by claude-opus-5-5, <time """, possible);
        Assert.Contains($"""<dt>Place</dt><dd>On <a href="/{Id("page")}#{Id("quotes")}">Quoting in PowerShell › Double quotes</a></dd>""", possible);
        Assert.Contains("<dt>Place</dt><dd>On no topic page</dd>", alone);
        Assert.Matches($"""<li>Statement: {Checked(Id("probable"))}In PowerShell, a string in double quotes expands variables\.</a>: derived, supports""", alone);
        Assert.Matches($"""<h2>Statements resting on it</h2><ul><li>{Checked(Id("alone"))}""", await Page($"/{Id("probable")}"));
    }

    [Fact]
    public async Task A_source_shows_its_origin_its_copy_and_the_statements_resting_on_it()
    {
        string manual = await Page($"/{Id("manual")}");
        string mail = await Page($"/{Id("mail")}");
        string attachment = await Page($"/{Id("attachment")}");
        string saved = await Page($"/{Id("saved")}");

        Assert.Contains($"""<dt>Origin</dt><dd><a href="/{Id("learn")}">Microsoft Learn</a>, rated untested; assigned by claude-opus-5-5, <time """, manual);
        Assert.Contains("""<dt>Location</dt><dd><a href="https://example.org/about_Quoting_Rules" rel="noreferrer noopener">https://example.org/about_Quoting_Rules</a></dd>""", manual);
        Assert.Matches(Checked(Id("possible")), manual);
        Assert.Contains($"""<h2>Files of this copy</h2><ul><li><a href="/{Id("attachment")}">Notes on quoting</a> <span class="muted">notes.txt</span></li></ul>""", mail);
        Assert.Contains($"""<dt>Part of</dt><dd><a href="/{Id("mail")}">A mail on quoting</a>, as notes.txt</dd>""", attachment);
        Assert.Contains($"""<iframe class="copy" sandbox="allow-same-origin" src="/{Id("saved")}/copy" title="The copy&#x27;s content"></iframe>""", saved);
    }

    [Fact]
    public async Task An_origin_shows_its_rating_its_record_and_its_sources()
    {
        string learn = await Page($"/{Id("learn")}");

        Assert.Matches("<dt>Rating</dt><dd>untested since <time [^>]+>[^<]+</time>, judged by claude-opus-5-5, <time ", learn);
        Assert.Matches(@"<dt>Record</dt><dd>Of \d+ statements its sources state or contradict, sources of other origins confirm \d+ and contradict \d+\.</dd>", learn);
        Assert.Contains($"""<h2>Sources</h2>""", learn);
        Assert.Contains($"""<li><a href="/{Id("manual")}">about_Quoting_Rules</a></li>""", learn);
    }

    [Fact]
    public async Task A_section_leads_to_its_page_and_an_unknown_identifier_to_a_page_that_says_so()
    {
        var response = await Http.GetAsync($"http://127.0.0.1:{shared.Server.Port}/{Id("quotes")}", Cancel);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal($"/{Id("page")}#{Id("quotes")}", response.Headers.Location?.OriginalString);
        Assert.Contains("The store holds no entry stm-00000000.", await Page("/stm-00000000", HttpStatusCode.NotFound));
    }

    [Fact]
    public async Task Times_stand_in_UTC_for_the_page_s_script_to_write_in_local_time()
    {
        string page = await Page($"/{Id("probable")}");
        string script = await Page("/view.js");

        Assert.Matches("""<time datetime="\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z" title="(\d{4}-\d\d-\d\d \d\d:\d\d) UTC">\1 UTC</time>""", page);
        Assert.Contains("""<script src="/view.js" defer></script>""", page);
        Assert.Contains("""document.querySelectorAll("time[datetime]")""", script);
        Assert.Contains("at.getHours()", script);
    }

    [Fact]
    public async Task Every_page_runs_only_the_web_view_s_own_script_and_refuses_to_be_framed()
    {
        var response = await Http.GetAsync($"http://127.0.0.1:{shared.Server.Port}/{Id("page")}", Cancel);

        string policy = string.Join(";", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("script-src 'self'", policy);
        // The search field's script fetches its suggestions from the server itself.
        Assert.Contains("connect-src 'self'", policy);
        Assert.Contains("frame-ancestors 'none'", policy);
        Assert.Contains("form-action 'self'", policy);
        Assert.Equal("DENY", Assert.Single(response.Headers.GetValues("X-Frame-Options")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        // Under no-referrer, a browser sends the Origin null with the page's own form, which the Origin check refuses.
        Assert.Equal("same-origin", Assert.Single(response.Headers.GetValues("Referrer-Policy")));
    }

    [Fact]
    public async Task A_copy_shows_in_a_sandbox_where_no_script_runs()
    {
        string port = shared.Server.Port.ToString();
        var html = await Http.GetAsync($"http://127.0.0.1:{port}/{Id("saved")}/copy", Cancel);
        var text = await Http.GetAsync($"http://127.0.0.1:{port}/{Id("answer")}/copy", Cancel);
        var download = await Http.GetAsync($"http://127.0.0.1:{port}/{Id("answer")}/copy?download", Cancel);

        Assert.Equal("text/html", html.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("sandbox;", string.Join(";", html.Headers.GetValues("Content-Security-Policy")));
        Assert.Equal("nosniff", Assert.Single(html.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("<p>Saved.</p><script>document.title = 'ran';</script>", await html.Content.ReadAsStringAsync(Cancel));
        Assert.Equal("text/plain; charset=utf-8", text.Content.Headers.ContentType?.ToString());
        Assert.Equal("inline", text.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("A forum answer.txt", download.Content.Headers.ContentDisposition?.FileNameStar);
    }
}

/// <summary>The settings page, the choice of the data folder and the start page's order of the topic pages, each test with a server of its own, since they change what they show or need a store of their own.</summary>
public sealed class WebViewChangeTests : IDisposable
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    readonly TestStore store = new();

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => store.Dispose();

    /// <summary>The settings form with the starting values, and <paramref name="changes"/> in their place.</summary>
    internal static Dictionary<string, string> Form(params (string Name, string Value)[] changes)
    {
        var form = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["space-percent"] = "1", ["journal-reach-days"] = "30", ["upload-mb"] = "12",
            ["observation-entries"] = "75000", ["observation-start-seconds"] = "120", ["observation-memory-percent"] = "10",
            ["record-confirmations"] = "3", ["record-contradictions"] = "2",
            ["reads-statements"] = "50", ["reads-pages"] = "50",
            ["ages-fast"] = "30", ["ages-slow"] = "365",
        };
        foreach (var (name, value) in changes)
            form[name] = value;
        return form;
    }

    internal static Task<HttpResponseMessage> Post(ServerProcess server, string path, Dictionary<string, string> form, string? origin = "own")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}{path}") { Content = new FormUrlEncodedContent(form) };
        if (origin is not null)
            request.Headers.Add("Origin", origin == "own" ? $"http://127.0.0.1:{server.Port}" : origin);
        return Http.SendAsync(request, Cancel);
    }

    string Settings => File.ReadAllText(Path.Combine(store.Folder, "settings.yaml"));

    [Fact]
    public async Task The_start_page_shows_the_20_topic_pages_changed_last_and_links_the_section_with_most_that_is_new()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        var (origin, _) = await writer.Origin("Microsoft Learn");
        var (manual, manualSealed) = await writer.Reference("about_Quoting_Rules", origin);
        var (oldest, _) = await writer.Page("Aardvark");
        for (int number = 1; number <= 19; number++)
            await writer.Page($"Filler {number:D2}");
        var (last, sections) = await writer.Page("Zebra", "One", "Two");
        await writer.Statement("The first statement.", [Writer.Supports(manual, manualSealed)], "probable", sections["One"]);
        await writer.Statement("The second statement.", [Writer.Supports(manual, manualSealed)], "probable", sections["Two"]);
        await writer.Statement("The third statement.", [Writer.Supports(manual, manualSealed)], "probable", sections["Two"]);

        string start = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/", Cancel);

        Assert.DoesNotContain($"""href="/{oldest}">""", start);
        Assert.Equal(20, Regex.Matches(start, "<li><a href=\"/pg-").Count);
        Assert.True(start.IndexOf("Zebra</a>", StringComparison.Ordinal) < start.IndexOf("Filler 19</a>", StringComparison.Ordinal));
        Assert.True(start.IndexOf("Filler 19</a>", StringComparison.Ordinal) < start.IndexOf("Filler 01</a>", StringComparison.Ordinal));
        Assert.Contains($"""3 statements new or changed in the last 7 days, 2 of them in <a href="/{last}#{sections["Two"]}">Two</a>; last change <time""", start);
    }

    [Fact]
    public async Task The_start_page_links_the_section_with_the_newer_change_where_two_hold_equally_many_new_statements()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        var (origin, _) = await writer.Origin("Microsoft Learn");
        var (manual, manualSealed) = await writer.Reference("about_Quoting_Rules", origin);
        var (page, sections) = await writer.Page("Quoting", "Older", "Newer");
        await writer.Statement("The older statement.", [Writer.Supports(manual, manualSealed)], "probable", sections["Older"]);
        await writer.Statement("The newer statement.", [Writer.Supports(manual, manualSealed)], "probable", sections["Newer"]);

        string start = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/", Cancel);

        Assert.Contains($"""2 statements new or changed in the last 7 days, 1 of them in <a href="/{page}#{sections["Newer"]}">Newer</a>; last change <time""", start);
    }

    [Fact]
    public async Task A_page_that_an_existing_statement_is_placed_on_rises_to_the_top_of_the_start_page()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        var (origin, _) = await writer.Origin("Microsoft Learn");
        var (manual, manualSealed) = await writer.Reference("about_Quoting_Rules", origin);
        var (statement, statementSealed) = await writer.Statement("A statement on no page yet.", [Writer.Supports(manual, manualSealed)]);
        var (_, sections) = await writer.Page("Alpha", "Scope");
        await writer.Page("Beta");

        await writer.Write("write_statement", new() { ["id"] = statement, ["sealed"] = statementSealed, ["place"] = new Dictionary<string, object?> { ["section"] = sections["Scope"] } });
        string start = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/", Cancel);

        Assert.True(start.IndexOf("Alpha</a>", StringComparison.Ordinal) < start.IndexOf("Beta</a>", StringComparison.Ordinal), start);
    }

    [Fact]
    public async Task The_settings_page_shows_every_setting_with_its_explanation()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);

        string page = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/settings", Cancel);

        Assert.Contains("""<label for="space-percent">space-percent</label><p class="explanation">The space the data folder may take on disk, in percent of its drive.""", page);
        Assert.Contains("""<input type="text" inputmode="decimal" id="space-percent" name="space-percent" value="1">""", page);
        Assert.Contains("""<fieldset><legend>observation</legend><p class="explanation">Thresholds of the observation at start. A number above its threshold goes on the list of waiting work.</p>""", page);
        Assert.Contains("""<label for="record-contradictions">contradictions</label><p class="explanation">an origin not rated not-reliable with this many contradictions goes on the list</p><input type="text" inputmode="decimal" id="record-contradictions" name="record-contradictions" value="2">""", page);
    }

    [Fact]
    public async Task A_valid_change_is_in_force_at_once_and_the_journal_records_it_as_the_web_view_s()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        string starting = Settings;

        var response = await Post(server, "/settings", Form(("upload-mb", "0.5"), ("record-confirmations", "4")));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("/settings?saved", response.Headers.Location?.OriginalString);
        Assert.Equal(starting.Replace("upload-mb: 12", "upload-mb: 0.5").Replace("confirmations: 3 ", "confirmations: 4 "), Settings);
        Assert.Contains("upload-mb: 0.5, the largest file a client may upload", await client.AnswerAsync("read", new() { ["id"] = "settings" }));
        string journal = await client.AnswerAsync("journal", new());
        Assert.Matches($@"\n{Writer.Change} web-view: settings\.yaml changed", journal);
        Assert.Contains("The settings are saved and in force.", await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/settings?saved", Cancel));
        // A tool cannot take the change back; the user enters the old value again, which the journal shows.
        string change = Regex.Match(journal, $@"\n({Writer.Change}) web-view:").Groups[1].Value;
        Assert.Equal(
            $"{change} changed the store's settings, which only the user changes, in the web view at http://127.0.0.1:{server.Port}/settings.",
            await client.RefusalAsync("take_back", new() { ["change"] = change, ["model"] = Writer.Model }));
        string shown = await client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.Contains("\n  upload-mb: 12 → 0.5", shown);
        Assert.Contains("\n  record.confirmations: 3 → 4", shown);
    }

    [Fact]
    public async Task A_lower_space_limit_trims_the_journal_at_once()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        await new Writer(client, store.Folder).Origin("A forum");
        Assert.StartsWith("1 change\n", await client.AnswerAsync("journal", new()));

        var response = await Post(server, "/settings", Form(("space-percent", "0")));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("0 changes", await client.AnswerAsync("journal", new()));
        Assert.Contains("The journal reaches back 0 days, fewer than the 30 of journal-reach-days", await client.AnswerAsync("waiting_work", new() { ["work"] = "report" }));
    }

    [Fact]
    public async Task A_raised_threshold_takes_its_report_off_the_waiting_work_at_once()
    {
        store.Write("settings.yaml", "observation:\n  start-seconds: 0\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        Assert.Contains("- the observation at start: Reading the data folder and building the search index took", await client.AnswerAsync("waiting_work", new() { ["work"] = "report" }));

        var response = await Post(server, "/settings", Form());

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Contains(", report 0, text ", await client.AnswerAsync("waiting_work", new()));
    }

    [Theory]
    [InlineData("10")]
    [InlineData("[many]")]
    public async Task A_line_check_percent_in_the_file_sets_nothing_and_goes_with_the_next_save(string value)
    {
        store.Write("settings.yaml", $"space-percent: 2\ncheck-percent: {value}\nupload-mb: 16\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Contains(", report 0, text ", await client.AnswerAsync("waiting_work", new()));
        string settings = await client.AnswerAsync("read", new() { ["id"] = "settings" });
        Assert.Contains("\nspace-percent: 2, ", settings);
        Assert.Contains("\nupload-mb: 16, ", settings);
        Assert.DoesNotContain("check-percent", settings);
        Assert.DoesNotContain("check-percent", await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/settings", Cancel));

        var response = await Post(server, "/settings", Form(("space-percent", "2")));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.DoesNotContain("check-percent", Settings);
    }

    [Theory]
    [InlineData("upload-mb", "abc", "upload-mb is abc, where a number belongs.")]
    [InlineData("journal-reach-days", "", "journal-reach-days is empty, where a number belongs.")]
    [InlineData("space-percent", "200", "space-percent is 200, where a number from 0 to 100 belongs.")]
    [InlineData("ages-fast", "0", "ages.fast is 0, where a whole number from 1 to 36500 belongs.")]
    [InlineData("record-confirmations", "2.5", "record.confirmations is 2.5, where a whole number from 0 to 2147483647 belongs.")]
    public async Task An_invalid_value_is_refused_with_its_reason_and_changes_nothing(string name, string value, string reason)
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        string starting = Settings;

        var response = await Post(server, "/settings", Form((name, value)));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        string page = await response.Content.ReadAsStringAsync(Cancel);
        Assert.Contains($"""<p class="problem">{System.Net.WebUtility.HtmlEncode(reason)}</p>""", page);
        Assert.Contains($"""name="{name}" value="{value}">""", page);
        Assert.Equal(starting, Settings);
    }

    [Fact]
    public async Task A_page_of_another_site_changes_nothing_and_neither_does_a_mere_visit()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        string starting = Settings;

        var foreign = await Post(server, "/settings", Form(("upload-mb", "1")), "http://example.com");
        var sandboxed = await Post(server, "/settings", Form(("upload-mb", "1")), "null");
        var visit = await Http.GetAsync($"http://127.0.0.1:{server.Port}/settings?upload-mb=1&space-percent=50", Cancel);

        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, sandboxed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, visit.StatusCode);
        Assert.Equal(starting, Settings);
    }

    [Fact]
    public async Task Without_a_data_folder_every_page_leads_to_its_choice_and_the_chosen_folder_serves_at_once()
    {
        await using var server = await ServerProcess.StartAsync();
        await using var client = await McpCalls.ConnectAsync(server);
        string chosen = Path.Combine(store.Folder, "chosen");

        var start = await Http.GetAsync($"http://127.0.0.1:{server.Port}/", Cancel);
        var choice = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/setup", Cancel);
        var relative = await Post(server, "/setup", new() { ["folder"] = "McDarg" });
        var chosenResponse = await Post(server, "/setup", new() { ["folder"] = chosen });

        Assert.Equal(HttpStatusCode.Redirect, start.StatusCode);
        Assert.Equal("/setup", start.Headers.Location?.OriginalString);
        Assert.Contains("""<form method="post" action="/setup"><label for="folder">Data folder</label>""", choice);
        Assert.Equal(HttpStatusCode.BadRequest, relative.StatusCode);
        Assert.Contains("McDarg is no full path", await relative.Content.ReadAsStringAsync(Cancel));
        Assert.Equal(HttpStatusCode.SeeOther, chosenResponse.StatusCode);
        Assert.Equal($"data-folder: '{chosen}'\nport: {server.Port}\n", File.ReadAllText(Path.Combine(server.SetupFolder, "setup.yaml")));
        Assert.True(File.Exists(Path.Combine(chosen, "settings.yaml")));
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "quoting" }));
        Assert.Contains("<h1>McDarg</h1>", await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/", Cancel));
        Assert.Equal(HttpStatusCode.Redirect, (await Http.GetAsync($"http://127.0.0.1:{server.Port}/setup", Cancel)).StatusCode);
    }

    [Fact]
    public async Task A_folder_the_installer_warns_of_needs_a_confirmation()
    {
        await using var server = await ServerProcess.StartAsync();
        Directory.CreateDirectory(Path.Combine(store.Folder, ".stfolder"));
        string mirrored = Path.Combine(store.Folder, "store");

        var warned = await Post(server, "/setup", new() { ["folder"] = mirrored });

        Assert.Equal(HttpStatusCode.OK, warned.StatusCode);
        Assert.Contains("Use this folder all the same", await warned.Content.ReadAsStringAsync(Cancel));
        Assert.False(Directory.Exists(mirrored));

        var confirmed = await Post(server, "/setup", new() { ["folder"] = mirrored, ["confirmed"] = "yes" });

        Assert.Equal(HttpStatusCode.SeeOther, confirmed.StatusCode);
        Assert.True(File.Exists(Path.Combine(mirrored, "settings.yaml")));
    }
}
