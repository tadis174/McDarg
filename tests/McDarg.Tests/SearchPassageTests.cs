using System.Net;

namespace McDarg.Tests;

/// <summary>
/// What search finds in the content of copies: passages shown after the hits and apart from them,
/// as unchecked material, in the tool and in the web view, kept in step with every change.
/// </summary>
public sealed class SearchPassageTests : IDisposable
{
    const string Header = "Passages in copies, unchecked material: ";
    const string ReadFirst = "; read a copy with with_content and piece, and as_text for a PDF, .docx or mail, before you rely on it";

    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    /// <summary>Writes a copy whose content lies beside its description, without an origin.</summary>
    TestStore Copy(string id, string title, string content, string mediaType = "text/plain", string extension = "txt") => store
        .Write($"sources/{id}.md", $"---\ntitle: {title}\nkind: copy\nmedia-type: {mediaType}\nread:\n  version: 1\n  at: 2026-11-27T20:08:03.123Z\n---\n")
        .Write($"sources/{id}.{extension}", content);

    [Fact]
    public async Task A_word_only_in_a_copys_content_is_found_as_a_passage_after_the_hits()
    {
        store.Statement("stm-b4c5d6e7", "A beacon guides ships at night.");
        Copy("src-k3x7m2p1", "Notes on the harbor", "The harbor keeps a beacon on its pier.\n\nIts lighthouse stands on the cliff to the north.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Equal(
            $"0 hits\n{Header}1 passage in 1 copy{ReadFirst}\n  Notes on the harbor (src-k3x7m2p1), piece 1: The harbor keeps a beacon on its pier. Its lighthouse stands on the cliff to the north.",
            await client.AnswerAsync("search", new() { ["words"] = "lighthouse" }));
        // The statement keeps its place among the hits, which the passage follows and does not join.
        Assert.Equal(
            $"1 hit\nStatement (stm-b4c5d6e7): A beacon guides ships at night. (unassessed)\n{Header}1 passage in 1 copy{ReadFirst}\n  Notes on the harbor (src-k3x7m2p1), piece 1: The harbor keeps a beacon on its pier. Its lighthouse stands on the cliff to the north.",
            await client.AnswerAsync("search", new() { ["words"] = "beacon", ["limit"] = 1 }));
    }

    [Fact]
    public async Task A_passage_names_the_piece_it_stands_in_and_an_excerpt_around_the_word()
    {
        // About 45,000 characters, so that read delivers the content in two pieces.
        string line = "The river runs past the mill and turns its wheel through the long summer days.\n";
        string text = string.Concat(Enumerable.Repeat(line, 540)) + "Far downstream, " + string.Concat(Enumerable.Repeat("where the reeds grow tall and thick, ", 8)) + "a quokka drinks at the bank and looks at the water for a long while before it goes back into the reeds, " + string.Concat(Enumerable.Repeat("where the reeds grow tall and thick, ", 8)) + "\n";
        Copy("src-r2v8n4m6", "A long account of the river", text);
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string quokka = await client.AnswerAsync("search", new() { ["words"] = "quokka" });
        string[] lines = quokka.Split('\n');
        Assert.Equal($"0 hits\n{Header}1 passage in 1 copy{ReadFirst}", $"{lines[0]}\n{lines[1]}");
        Assert.True(lines[2].StartsWith("  A long account of the river (src-r2v8n4m6), piece 2: …", StringComparison.Ordinal), lines[2]);
        Assert.Contains("a quokka drinks at the bank", lines[2]);
        Assert.EndsWith("…", lines[2]);
        Assert.InRange(lines[2].Length, 100, 300);
        Assert.Contains("quokka", await client.AnswerAsync("read", new() { ["id"] = "src-r2v8n4m6", ["with_content"] = true, ["piece"] = 2 }));

        // Every passage holds the mill; the copy is shown once, with how many more passages hold it.
        string mill = await client.AnswerAsync("search", new() { ["words"] = "mill" });
        var passages = System.Text.RegularExpressions.Regex.Match(mill, @"unchecked material: (\d+) passages in 1 copy");
        Assert.True(passages.Success, mill);
        int count = int.Parse(passages.Groups[1].Value);
        Assert.InRange(count, 40, 60);
        Assert.EndsWith($"({count - 1} more in it)", mill);
    }

    [Fact]
    public async Task The_best_five_copies_are_shown_and_the_rest_are_counted()
    {
        for (int number = 1; number <= 7; number++)
            Copy($"src-w0a1r00{number}", $"Sighting {number}", $"A walrus lay on the ice floe number {number}.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string[] lines = (await client.AnswerAsync("search", new() { ["words"] = "walrus floe" })).Split('\n');

        Assert.Equal("0 hits", lines[0]);
        Assert.Equal($"{Header}7 passages in 7 copies{ReadFirst}", lines[1]);
        Assert.Equal(5, lines.Count(text => text.StartsWith("  Sighting ", StringComparison.Ordinal)));
        Assert.Equal("2 more copies; search with more words to narrow them", lines[^1]);
    }

    [Fact]
    public async Task Passages_appear_only_where_a_search_could_find_sources()
    {
        store.Write("tags/tag-c4n7r2ve.md", $"---\nname: harbors\ndescribed: {TestStore.Judged()}\n---\nKnowledge about harbors.\n");
        Copy("src-k3x7m2p1", "Notes on the harbor", "Its lighthouse stands on the cliff.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Contains(Header, await client.AnswerAsync("search", new() { ["words"] = "lighthouse", ["kind"] = "source" }));
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "lighthouse", ["kind"] = "statement" }));
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "lighthouse", ["tag"] = "tag-c4n7r2ve" }));
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "lighthouse", ["by_model"] = "claude-opus-5-5" }));
        // A copy has no location, so a search at a location shows no passages.
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "lighthouse", ["location"] = "https://example.org/harbor" }));
    }

    [Fact]
    public async Task Content_that_is_no_text_and_a_reference_are_not_searched()
    {
        Copy("src-p4d7f2h9", "A scanned letter", "%PDF-1.7 albatross\n", "application/pdf", "pdf");
        Copy("src-n6b3x8q1", "Bytes that are no UTF-8", "albatross ÿ", "text/plain", "txt");
        File.WriteAllBytes(Path.Combine(store.Folder, "sources", "src-n6b3x8q1.txt"), [0x61, 0x6c, 0x62, 0x61, 0x74, 0x72, 0x6f, 0x73, 0x73, 0x20, 0xff, 0xfe]);
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "albatross" }));
    }

    [Fact]
    public async Task A_copy_written_or_deleted_through_the_tools_is_searched_as_it_stands()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        var (id, _) = await writer.TextCopy("The user's words", "The pelican nests by the lake.");
        Assert.Contains($"The user's words ({id}), piece 1: The pelican nests by the lake.", await client.AnswerAsync("search", new() { ["words"] = "pelican" }));

        await writer.Write("delete", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["user_agreed"] = true });
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "pelican" }));
    }

    [Fact]
    public async Task The_web_views_search_shows_the_passages_apart_from_the_hits()
    {
        store.Statement("stm-b4c5d6e7", "A beacon guides ships at night.");
        Copy("src-k3x7m2p1", "Notes on the harbor", "The harbor keeps a beacon on its pier.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);

        var response = await Http.GetAsync($"http://127.0.0.1:{server.Port}/search?q=beacon", TestContext.Current.CancellationToken);
        string page = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("""<p class="muted">1 hit</p>""", page);
        int hits = page.IndexOf("href=\"/stm-b4c5d6e7\"", StringComparison.Ordinal);
        int passages = page.IndexOf("<h2>Passages in copies</h2>", StringComparison.Ordinal);
        Assert.True(hits >= 0 && passages > hits, page);
        Assert.Contains("Unchecked material: 1 passage in 1 copy. Read a copy before you rely on it.", page);
        Assert.Contains("""<li><a href="/src-k3x7m2p1">Notes on the harbor</a><br><span class="muted">The harbor keeps a beacon on its pier.</span></li>""", page);
    }
}
