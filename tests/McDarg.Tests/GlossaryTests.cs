using System.Net;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>
/// A store like the example of a widened search in docs/interface.md: the term MCP, also called
/// Model Context Protocol, the page on the official MCP SDKs with a statement that names only MCP,
/// and statements that name the long form, a word of it, or neither. One server serves it to every
/// test.
/// </summary>
public sealed class GlossaryStore : IAsyncLifetime
{
    public const string Explanation = "The protocol through which AI programs use the tools and data of other programs.";

    readonly TestStore store = new();

    public ServerProcess Server { get; private set; } = null!;

    public McpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        string judged = TestStore.Judged();
        store
            .Write("terms/trm-m8q3x6tp.md", $"---\nname: MCP\nnames: [Model Context Protocol]\ndescribed: {judged}\n---\n{Explanation}\n")
            .Write("pages/pg-7wxh0kyf.md", $"---\ntitle: Official MCP SDKs\ndescription: \"What the official SDKs of the Model Context Protocol offer a server; other terms: MCP libraries, C# SDK, Java SDK.\"\nbuilt: {judged}\n---\nThe official SDKs for several languages.\n\n## The C# SDK {{#sec-wf6w5atn}}\n\n- stm-a1b2c3d4\n\n## Scope {{#sec-x4e7p3jd}}\n\nCovers the C# SDK.\n")
            .Statement("stm-a1b2c3d4", "The official MCP C# SDK serves clients of every MCP revision on one endpoint.")
            .Statement("stm-e5f6g7h8", "A protocol buffer encodes structured data.")
            .Statement("stm-j9k0m1n2", "An MCP server answers each request on its endpoint.")
            .Statement("stm-p3q4r5s6", "The Model Context Protocol names its revisions by date.")
            .Statement("stm-t7v8w9x0", "A web server answers each request on its endpoint.");
        Server = await ServerProcess.StartAsync(store.Folder);
        Client = await McpCalls.ConnectAsync(Server);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        store.Dispose();
    }
}

/// <summary>How a term's names widen the tool search and the web view's search, and how the web view shows the glossary.</summary>
public sealed class GlossaryTests(GlossaryStore example) : IClassFixture<GlossaryStore>
{
    const string TermLine = $"Term: MCP (trm-m8q3x6tp), also Model Context Protocol. {GlossaryStore.Explanation}";

    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    Task<string> Search(Dictionary<string, object?> arguments) => example.Client.AnswerAsync("search", arguments);

    async Task<string> Page(string path, HttpStatusCode status = HttpStatusCode.OK)
    {
        var response = await Http.GetAsync($"http://127.0.0.1:{example.Server.Port}{path}", TestContext.Current.CancellationToken);
        string text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        Assert.True(status == response.StatusCode, $"{path} answered {response.StatusCode}: {text}");
        return text;
    }

    [Fact]
    public async Task A_search_for_a_name_of_a_term_finds_the_texts_that_name_another_and_says_which_names_it_added()
    {
        string answer = await Search(new() { ["words"] = "Model Context Protocol" });

        string[] lines = answer.Split('\n');
        Assert.Equal("5 hits; also searched for MCP, a name of the term MCP (trm-m8q3x6tp)", lines[0]);
        Assert.Contains("\nOfficial MCP SDKs › The C# SDK (sec-wf6w5atn)\n  The official MCP C# SDK serves clients of every MCP revision on one endpoint. (unassessed)\n", answer);
        Assert.Contains("\nStatement (stm-j9k0m1n2): An MCP server answers each request on its endpoint. (unassessed)", answer);
        Assert.Contains("\nStatement (stm-p3q4r5s6): The Model Context Protocol names its revisions by date. (unassessed)", answer);
        Assert.Contains($"\n{TermLine}", answer);
        Assert.Contains("\nPage: Official MCP SDKs (pg-7wxh0kyf). What the official SDKs of the Model Context Protocol offer a server; other terms: MCP libraries, C# SDK, Java SDK.", answer);
        // All names of the term count as one search word, which a text holding only one word of a name does not hold.
        Assert.DoesNotContain("protocol buffer", answer);
    }

    [Fact]
    public async Task A_text_that_names_a_term_by_another_name_ranks_as_if_it_held_the_name_searched_for()
    {
        string answer = await Search(new() { ["words"] = "Model Context Protocol endpoint", ["full"] = true });

        // Each of the first two holds the term and endpoint, while the one holding the searched
        // name holds the term alone, as does the web server's statement with endpoint alone.
        Assert.StartsWith("6 hits; also searched for MCP, a name of the term MCP (trm-m8q3x6tp)\n", answer);
        int longForm = answer.IndexOf("stm-p3q4r5s6", StringComparison.Ordinal);
        Assert.True(answer.IndexOf("stm-a1b2c3d4", StringComparison.Ordinal) < longForm, answer);
        Assert.True(answer.IndexOf("stm-j9k0m1n2", StringComparison.Ordinal) < longForm, answer);
        Assert.True(answer.IndexOf("stm-j9k0m1n2", StringComparison.Ordinal) < answer.IndexOf("stm-t7v8w9x0", StringComparison.Ordinal), answer);
    }

    [Fact]
    public async Task A_term_counts_as_one_word_whichever_of_its_names_a_text_holds()
    {
        string answer = await Search(new() { ["words"] = "Model Context Protocol", ["full"] = true });

        // Both statements hold the term once among six words that search compares, so they score
        // alike and the identifier decides. Were the long form weighed as three words, the
        // statement holding it would come first.
        int shortName = answer.IndexOf("stm-j9k0m1n2", StringComparison.Ordinal);
        int longForm = answer.IndexOf("stm-p3q4r5s6", StringComparison.Ordinal);
        Assert.True(shortName >= 0 && longForm >= 0 && shortName < longForm, answer);
    }

    [Fact]
    public async Task A_search_for_the_short_name_looks_for_the_long_one_and_a_word_that_is_only_part_of_a_name_widens_nothing()
    {
        string shortName = await Search(new() { ["words"] = "MCP", ["limit"] = 20 });
        string word = await Search(new() { ["words"] = "protocol", ["limit"] = 20 });

        Assert.StartsWith("5 hits; also searched for Model Context Protocol, a name of the term MCP (trm-m8q3x6tp)\n", shortName);
        Assert.Contains("The Model Context Protocol names its revisions by date.", shortName);
        Assert.StartsWith("4 hits\n", word);
        Assert.Contains("A protocol buffer encodes structured data.", word);
        Assert.DoesNotContain("The official MCP C# SDK", word);
    }

    [Fact]
    public async Task The_web_view_s_search_widens_as_the_tool_search_does_and_a_term_leads_to_its_place_in_the_glossary()
    {
        string tool = await Search(new() { ["words"] = "Model Context Protocol", ["limit"] = 100 });

        string hits = await Page("/search?q=Model+Context+Protocol");

        Assert.Contains("""<p class="muted">5 hits; also searched for MCP, a name of the term <a href="/glossary#trm-m8q3x6tp">MCP</a></p>""", hits);
        Assert.StartsWith("5 hits; ", tool);
        Assert.Contains($"""<h2>Terms</h2><ol class="hits"><li><a href="/glossary#trm-m8q3x6tp">MCP</a><span class="muted"> – Also Model Context Protocol. {GlossaryStore.Explanation}</span></li></ol>""", hits);
        Assert.Contains("""<a class="statement" href="/stm-a1b2c3d4">The official MCP """, hits);
        // The hits stand by kind, the terms and the topic pages above the statements, as the search field suggests them.
        Assert.Matches("""(?s)<h2>Terms</h2>.*<h2>Topic pages</h2>.*<h2>Statements</h2>""", hits);
        var response = await Http.GetAsync($"http://127.0.0.1:{example.Server.Port}/trm-m8q3x6tp", TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/glossary#trm-m8q3x6tp", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task The_glossary_page_lists_the_terms_with_their_other_names_and_explanations_and_the_start_page_leads_to_it()
    {
        string start = await Page("/");
        string glossary = await Page("/glossary");

        Assert.Contains("""<h2>Glossary</h2>""", start);
        Assert.Contains("""<a href="/glossary">The glossary</a>""", start);
        Assert.Contains("<h1>Glossary</h1>", glossary);
        Assert.Contains($"""<dl class="glossary"><dt id="trm-m8q3x6tp">MCP</dt><dd><p class="muted">Also Model Context Protocol</p><p>{GlossaryStore.Explanation}</p></dd></dl>""", glossary);
        Assert.Contains("frame-ancestors 'none'", string.Join(";", (await Http.GetAsync($"http://127.0.0.1:{example.Server.Port}/glossary", TestContext.Current.CancellationToken)).Headers.GetValues("Content-Security-Policy")));
    }
}

/// <summary>The checks of term files at start, and how write_term keeps a faulty file's names from a second term while the term in use keeps its own.</summary>
public sealed class GlossaryFileTests : IDisposable
{
    readonly TestStore folder = new();

    public void Dispose() => folder.Dispose();

    [Fact]
    public async Task Of_two_terms_whose_names_come_to_the_same_search_words_the_later_identifier_fails_and_so_does_a_term_whose_own_names_do()
    {
        string judged = TestStore.Judged();
        folder
            .Write("terms/trm-a1b2c3d4.md", $"---\nname: MCP\nnames: [Model Context Protocol]\ndescribed: {judged}\n---\nThe protocol.\n")
            .Write("terms/trm-e5f6g7h8.md", $"---\nname: Protocol of the Model Contexts\nnames: [MCP spec]\ndescribed: {judged}\n---\nThe same protocol again.\n")
            .Write("terms/trm-j9k0m1n2.md", $"---\nname: Mac\nnames: [mac]\ndescribed: {judged}\n---\nApple's computers.\n")
            .Write("terms/trm-p3q4r5s6.md", $"---\nname: the\ndescribed: {judged}\n---\nNothing a search finds.\n");
        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var store = new Writer(client, folder.Folder);

        string log = server.Log;
        Assert.Contains("Reported on terms/trm-e5f6g7h8.md: Its name Protocol of the Model Contexts comes to the same search words as Model Context Protocol, a name of trm-a1b2c3d4, whose identifier sorts first.", log);
        Assert.Contains("Reported on terms/trm-j9k0m1n2.md: The names Mac and mac come to the same search words.", log);
        Assert.Contains("Reported on terms/trm-p3q4r5s6.md: The name the holds no word that search compares.", log);
        Assert.Equal("1 term\nTerm: MCP (trm-a1b2c3d4), also Model Context Protocol. The protocol.", await client.AnswerAsync("search", new() { ["kind"] = "term" }));
        Assert.Equal("Waiting work: marked 0, unassessed 0, uninterpreted 0, origin_record 0, read_often 0, due 0, report 3, text 0", await client.AnswerAsync("waiting_work", new()));

        // A faulty file's names stay its own, or the next start would find a later term faulty as well.
        Assert.Equal("The name MCP spec comes to the same search words as MCP spec, a name in the file of trm-e5f6g7h8, which is faulty. Choose other words, or write trm-e5f6g7h8 anew without that name first.",
            await store.Refused("write_term", new() { ["name"] = "MCP spec", ["explanation"] = "The specification of the protocol." }));
        // The term in use keeps the names it holds, though the faulty file holds one of them as
        // well, since keeping them changes nothing at the next start; so does taking its change back.
        Assert.Matches($"^trm-a1b2c3d4 MCP changed, sealed {Writer.Sealed}$",
            await store.Write("write_term", new() { ["id"] = "trm-a1b2c3d4", ["sealed"] = McpCalls.Sealed(await store.Full("trm-a1b2c3d4")), ["explanation"] = "The protocol through which AI programs use other programs." }));
        string change = Regex.Match(await client.AnswerAsync("journal", new() { ["entry"] = "trm-a1b2c3d4" }), $"\n({Writer.Change}) ").Groups[1].Value;
        Assert.StartsWith($"{change} taken back: trm-a1b2c3d4 MCP restored\n", await store.Write("take_back", new() { ["change"] = change }));
        string sealedValue = McpCalls.Sealed(await store.Full("trm-e5f6g7h8"));
        Assert.Matches($"^trm-e5f6g7h8 MCP spec written anew, sealed {Writer.Sealed}$",
            await store.Write("write_term", new() { ["id"] = "trm-e5f6g7h8", ["sealed"] = sealedValue, ["name"] = "MCP spec", ["explanation"] = "The specification of the protocol." }));
        Assert.Equal("Waiting work: marked 0, unassessed 0, uninterpreted 0, origin_record 0, read_often 0, due 0, report 2, text 0", await client.AnswerAsync("waiting_work", new()));
    }
}
