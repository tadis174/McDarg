using System.Security.Cryptography;
using System.Text;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>
/// A data folder holding faulty files and the entries that depend on them, with a server of its own:
/// a copy with its content beside it, a page whose sections another page links to, two pages naming
/// one section, two tags of one name, a statement and a reference that others rest on, and a
/// reference that nothing rests on.
/// </summary>
public sealed class FaultyStore : IAsyncLifetime
{
    public static readonly byte[] Contract = Encoding.ASCII.GetBytes("%PDF-1.7 a contract");

    public TestStore Store { get; } = new();

    public ServerProcess Server { get; private set; } = null!;

    public McpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        string judged = TestStore.Judged();
        const string At = "2026-11-27T20:08:03.123Z";
        Store
            .Write("sources/src-k2m4x7pq.md", $"---\ntitle: A contract\nkind: copy\ncolour: blue\nmedia-type: application/pdf\nread:\n  version: 1\n  at: {At}\n---\n")
            .Write("pages/pg-q2w3e4r5.md", $"---\ntitle: A broken page\ndescription: A page whose file is faulty.\ncolour: blue\nbuilt: {judged}\n---\nIts introduction.\n\n## One {{#sec-a1b2c3d4}}\n\n## Two {{#sec-e5f6g7h8}}\n\n## Three {{#sec-j9k8m7n6}}\n")
            .Write("pages/pg-t5v6w7x8.md", $"---\ntitle: A linking page\ndescription: A page that links to a section of the broken page.\nbuilt: {judged}\n---\nSee [[sec-e5f6g7h8]].\n")
            .Write("pages/pg-c3d4e5f6.md", $"---\ntitle: First of two\ndescription: One of two pages naming one section.\nbuilt: {judged}\n---\nThe first.\n\n## Shared {{#sec-p2q3r4s5}}\n")
            .Write("pages/pg-g7h8j9k2.md", $"---\ntitle: Second of two\ndescription: The other page naming that section.\nbuilt: {judged}\n---\nThe second.\n\n## Shared {{#sec-p2q3r4s5}}\n\n## Own {{#sec-v6w7x8y9}}\n")
            .Write("tags/tag-m3n4p5q6.md", $"---\nname: twins\ndescribed: {judged}\n---\nThe first of two tags of one name.\n")
            .Write("tags/tag-r7s8t9v2.md", $"---\nname: twins\ndescribed: {judged}\n---\nThe second of two tags of one name.\n")
            .Write("statements/stm-w2x3y4z5.md", $"---\nversion: 3\nwritten: {judged}\ncolour: blue\n---\nA premise whose file is faulty.\n")
            .Write("statements/stm-b5c6d7e8.md", $"---\nversion: 1\nwritten: {judged}\nevidence:\n  - id: stm-w2x3y4z5\n    version: 3\n    derivation: derived\n    relation: supports\n    judged: {judged}\ntrust:\n  level: possible\n  since: {At}\n  inputs-as-of: {At}\n  judged: {judged}\n---\nA conclusion resting on the faulty premise.\n")
            .Write("sources/src-f8g9h2j3.md", $"---\ntitle: A broken reference\nkind: reference\nlocation: https://example.org/broken\ncolour: blue\nread:\n  version: 2\n  at: {At}\n---\n")
            .Write("statements/stm-k4m5n6p7.md", $"---\nversion: 1\nwritten: {judged}\nevidence:\n  - id: src-f8g9h2j3\n    version: 2\n    derivation: stated\n    relation: supports\n    judged: {judged}\ntrust:\n  level: probable\n  since: {At}\n  inputs-as-of: {At}\n  judged: {judged}\n---\nThe broken reference says so.\n");
        Store.Write("sources/src-n5p6q7r8.md", $"---\ntitle: A price list\nkind: reference\nlocation: https://example.org/prices\ncolour: blue\nread:\n  version: 1\n  at: {At}\n---\n");
        File.WriteAllBytes(Path.Combine(Store.Folder, "sources", "src-k2m4x7pq.pdf"), Contract);
        Server = await ServerProcess.StartAsync(Store.Folder);
        Client = await McpCalls.ConnectAsync(Server);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        Store.Dispose();
    }
}

/// <summary>
/// What writing a faulty entry anew keeps and refuses, so that it leaves no state the next start
/// would refuse and marks what rests on the entry: called over MCP as a client calls it.
/// </summary>
public sealed class FaultyEntryTests(FaultyStore faulty) : IClassFixture<FaultyStore>
{
    const string Model = "claude-opus-5-5";
    const string Sealed = "[0-9a-z]{17}";

    McpClient Client => faulty.Client;

    /// <summary>The sealed value that read's full form gives for a faulty entry.</summary>
    async Task<string> SealedOf(string id)
    {
        string full = await Client.AnswerAsync("read", new() { ["id"] = id, ["full"] = true });
        Assert.StartsWith($"{id} is faulty, sealed ", full);
        return McpCalls.Sealed(full);
    }

    Task<string> Write(string tool, Dictionary<string, object?> arguments)
    {
        arguments.TryAdd("model", Model);
        return Client.AnswerAsync(tool, arguments);
    }

    Task<string> Refused(string tool, Dictionary<string, object?> arguments)
    {
        arguments.TryAdd("model", Model);
        return Client.RefusalAsync(tool, arguments);
    }

    static Dictionary<string, object?> Section(string id, string heading) => new() { ["id"] = id, ["heading"] = heading };

    [Fact]
    public async Task A_faulty_copy_written_anew_keeps_the_content_beside_it_since_a_copy_never_changes()
    {
        string sealedValue = await SealedOf("src-k2m4x7pq");

        Assert.Equal("A copy never changes: src-k2m4x7pq keeps its content src-k2m4x7pq.pdf, which lies beside it. Write it anew without content and upload.",
            await Refused("write_source", new() { ["id"] = "src-k2m4x7pq", ["sealed"] = sealedValue, ["title"] = "A contract", ["media_type"] = "text/plain", ["content"] = "Other words." }));
        Assert.Equal("src-k2m4x7pq has its content src-k2m4x7pq.pdf beside it, so it is a copy, and location belongs to a reference. Write it anew as a copy, without location.",
            await Refused("write_source", new() { ["id"] = "src-k2m4x7pq", ["sealed"] = sealedValue, ["title"] = "A contract", ["location"] = "https://example.org/contract" }));

        Assert.Matches($"^src-k2m4x7pq A contract written anew, sealed {Sealed}$",
            await Write("write_source", new() { ["id"] = "src-k2m4x7pq", ["sealed"] = sealedValue, ["title"] = "A contract", ["media_type"] = "application/pdf" }));

        Assert.Equal($"A contract (src-k2m4x7pq), application/pdf, {FaultyStore.Contract.Length} bytes, as an embedded file:",
            await Client.AnswerAsync("read", new() { ["id"] = "src-k2m4x7pq", ["with_content"] = true }));
        Assert.Contains($"\nread:\n  version: 1\n  fingerprint: sha256:{Convert.ToHexStringLower(SHA256.HashData(FaultyStore.Contract))}\n",
            File.ReadAllText(Path.Combine(faulty.Store.Folder, "sources", "src-k2m4x7pq.md")));
        Assert.Equal(new[] { "src-k2m4x7pq.md", "src-k2m4x7pq.pdf" },
            Directory.GetFiles(Path.Combine(faulty.Store.Folder, "sources"), "src-k2m4x7pq.*").Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_faulty_page_written_anew_drops_a_left_out_section_only_where_no_other_page_links_to_it()
    {
        string sealedValue = await SealedOf("pg-q2w3e4r5");
        var page = new Dictionary<string, object?> { ["id"] = "pg-q2w3e4r5", ["sealed"] = sealedValue, ["title"] = "A broken page", ["description"] = "A page written anew." };

        Assert.Equal("sec-e5f6g7h8, which the faulty file of pg-q2w3e4r5 names, cannot be dropped while pg-t5v6w7x8 links to it. Name it in sections, or change those links first.",
            await Refused("write_page", new(page) { ["sections"] = new[] { Section("sec-a1b2c3d4", "One") } }));

        Assert.Matches($"^pg-q2w3e4r5 A broken page written anew, sealed {Sealed}\nSection sec-j9k8m7n6, which the faulty file named, dropped; its statements stay in the store$",
            await Write("write_page", new(page) { ["sections"] = new[] { Section("sec-a1b2c3d4", "One"), Section("sec-e5f6g7h8", "Two") } }));
        Assert.Equal("A linking page (pg-t5v6w7x8)\nSee \"A broken page › Two\".", await Client.AnswerAsync("read", new() { ["id"] = "pg-t5v6w7x8" }));
    }

    [Fact]
    public async Task Two_faulty_pages_naming_one_section_cannot_both_keep_it()
    {
        string first = await SealedOf("pg-c3d4e5f6");
        var shared = new[] { Section("sec-p2q3r4s5", "Shared") };

        Assert.Equal("sec-p2q3r4s5 stands in the faulty file of pg-g7h8j9k2 as well, and a section stands on one page. Write pg-g7h8j9k2 anew without it first, or leave it out here.",
            await Refused("write_page", new() { ["id"] = "pg-c3d4e5f6", ["sealed"] = first, ["title"] = "First of two", ["description"] = "The page that keeps the section.", ["sections"] = shared }));

        // The section lives on in the first page's file, so the second page leaves it without dropping it.
        Assert.Matches($"^pg-g7h8j9k2 Second of two written anew, sealed {Sealed}$",
            await Write("write_page", new() { ["id"] = "pg-g7h8j9k2", ["sealed"] = await SealedOf("pg-g7h8j9k2"), ["title"] = "Second of two", ["description"] = "The page that leaves the section.", ["sections"] = new[] { Section("sec-v6w7x8y9", "Own") } }));
        Assert.Matches($"^pg-c3d4e5f6 First of two written anew, sealed {Sealed}$",
            await Write("write_page", new() { ["id"] = "pg-c3d4e5f6", ["sealed"] = first, ["title"] = "First of two", ["description"] = "The page that keeps the section.", ["sections"] = shared }));
        Assert.Equal("First of two › Shared (sec-p2q3r4s5)", await Client.AnswerAsync("read", new() { ["id"] = "sec-p2q3r4s5" }));
    }

    [Fact]
    public async Task Two_faulty_tags_of_one_name_cannot_both_keep_it()
    {
        string first = await SealedOf("tag-m3n4p5q6");

        Assert.Equal("The name twins belongs to tag-r7s8t9v2 as well, whose file is faulty. Choose another name, or write tag-r7s8t9v2 anew with another name first.",
            await Refused("write_tag", new() { ["id"] = "tag-m3n4p5q6", ["sealed"] = first, ["name"] = "twins", ["description"] = "The first twin." }));
        Assert.Equal("The name twins belongs to tag-m3n4p5q6 as well, whose file is faulty. Choose another name, or write tag-m3n4p5q6 anew with another name first.",
            await Refused("write_tag", new() { ["name"] = "twins", ["description"] = "A third tag of the name." }));

        Assert.Matches($"^tag-m3n4p5q6 first-twin written anew, sealed {Sealed}$",
            await Write("write_tag", new() { ["id"] = "tag-m3n4p5q6", ["sealed"] = first, ["name"] = "first-twin", ["description"] = "The first twin." }));
        Assert.Matches($"^tag-r7s8t9v2 twins written anew, sealed {Sealed}$",
            await Write("write_tag", new() { ["id"] = "tag-r7s8t9v2", ["sealed"] = await SealedOf("tag-r7s8t9v2"), ["name"] = "twins", ["description"] = "The second twin." }));
    }

    [Fact]
    public async Task A_faulty_statement_or_reference_written_anew_marks_the_statements_resting_on_it()
    {
        Assert.Matches($"^stm-w2x3y4z5 written anew, version 4, sealed {Sealed}\n1 statement resting on it marked for a check: stm-b5c6d7e8$",
            await Write("write_statement", new() { ["id"] = "stm-w2x3y4z5", ["sealed"] = await SealedOf("stm-w2x3y4z5"), ["text"] = "A premise written anew." }));
        Assert.Contains("\nMark: stm-w2x3y4z5 now v4, checked v3\n", await Client.AnswerAsync("read", new() { ["id"] = "stm-b5c6d7e8", ["full"] = true }));

        Assert.Matches($"^src-f8g9h2j3 A broken reference written anew, sealed {Sealed}\n1 statement marked for a check: stm-k4m5n6p7$",
            await Write("write_source", new() { ["id"] = "src-f8g9h2j3", ["sealed"] = await SealedOf("src-f8g9h2j3"), ["title"] = "A broken reference", ["location"] = "https://example.org/broken" }));
        Assert.Contains("\nMark: src-f8g9h2j3 now v3, checked v2\n", await Client.AnswerAsync("read", new() { ["id"] = "stm-k4m5n6p7", ["full"] = true }));
    }

    [Fact]
    public async Task A_faulty_reference_is_written_anew_at_a_location_recorded_since_and_the_answer_names_the_other()
    {
        // The server does not compare the location of a faulty reference, so it does not know this for a second one.
        string recorded = McpCalls.Id(await Write("write_source", new() { ["title"] = "Prices", ["location"] = "https://example.org/prices" }));

        Assert.Matches($"^src-n5p6q7r8 A price list written anew, sealed {Sealed}\nThe store holds this location already, as {recorded} Prices\\. Where src-n5p6q7r8 is the same source, merge the two: with the id {recorded}, report what you read there now and add what only src-n5p6q7r8 holds, such as topics in its description or its origin, then delete src-n5p6q7r8 with {recorded} as replacement\\. Where they are two sources, one of the locations is wrong: correct that one\\.$",
            await Write("write_source", new() { ["id"] = "src-n5p6q7r8", ["sealed"] = await SealedOf("src-n5p6q7r8"), ["title"] = "A price list", ["location"] = "https://example.org/prices" }));
    }
}
