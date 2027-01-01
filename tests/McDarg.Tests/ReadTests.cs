using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McDarg.Tests;

/// <summary>
/// A store like the examples of read in docs/interface.md: the page on quoting in PowerShell with
/// its outline, the statement on double quotes whose source changed since its assessment, and
/// copies of each kind of content. One server serves it to every test.
/// </summary>
public sealed class ReadStore : IAsyncLifetime
{
    const string Opus = "{by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:10:12.348Z}";
    const string Earlier = "{by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:08:03.123Z}";

    readonly TestStore store = new();

    public ServerProcess Server { get; private set; } = null!;

    public McpClient Client { get; private set; } = null!;

    /// <summary>A long text copy's content: 2,500 numbered lines of 40 characters, 100,000 characters.</summary>
    public static readonly string LongText = string.Concat(Enumerable.Range(1, 2500).Select(line => $"Line {line,5} of the long text copy, here.\n"));

    public static readonly byte[] Image = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 1, 2, 3];

    public async ValueTask InitializeAsync()
    {
        store
            .Write("origins/ori-k2m4x7pq.md", $"---\ntitle: Microsoft Learn, PowerShell documentation\nlocation: https://learn.microsoft.com/powershell/\nrating:\n  level: reliable\n  since: 2026-11-27T20:08:03.123Z\n  judged: {Earlier}\n---\nMicrosoft's documentation of PowerShell, written by the product team.\n")
            .Write("sources/src-9w4k2m7q.md", $"---\ntitle: about_Quoting_Rules\nkind: reference\nlocation: https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_quoting_rules\nmedia-type: text/html\norigin:\n  id: ori-k2m4x7pq\n  judged: {Earlier}\nread:\n  version: 4\n  fingerprint: sha256:0b3e8f1c27a94d6e5f08c2b71d93a4e6f5c0b8d27e1a94c3f6d80b25e7c19a4d\n  at: 2026-11-28T09:14:00.000Z\ninterpretation:\n  version: 3\n  judged: {Earlier}\n---\n")
            .Write("tags/tag-c4n7r2ve.md", $"---\nname: powershell\ndescribed: {Earlier}\n---\nKnowledge about PowerShell, its syntax and its pitfalls, in Windows PowerShell 5.1 and PowerShell 7.\n")
            .Write("tags/tag-g9d3x6sb.md", $"---\nname: strings\ndescribed: {Earlier}\n---\nKnowledge about text values and their literals in programming languages.\n")
            .Write("statements/stm-5tq2kz8m.md", $"---\nversion: 1\nwritten: {Earlier}\ntrust:\n  level: probable\n  since: 2026-11-27T20:08:03.123Z\n  inputs-as-of: 2026-11-27T20:08:03.123Z\n  judged: {Earlier}\n---\nPowerShell expands a variable only in an expandable string.\n")
            .Write("statements/stm-3fq8wz2k.md", $"---\nversion: 2\nwritten: {Opus}\nevidence:\n  - id: src-9w4k2m7q\n    version: 3\n    as-of: 2026-11-27T20:09:14.502Z\n    derivation: stated\n    relation: supports\n    judged: {Opus}\n  - id: stm-5tq2kz8m\n    version: 1\n    as-of: 2026-11-27T20:10:05.913Z\n    derivation: derived\n    relation: supports\n    judged: {Opus}\ntags:\n  ids: [tag-c4n7r2ve, tag-g9d3x6sb]\n  judged: {Opus}\ntrust:\n  level: probable\n  since: 2026-11-27T20:10:12.348Z\n  ages: slow\n  judged: {Opus}\n---\nIn PowerShell, a string in double quotes expands variables, while a string in single quotes keeps them as written.\n")
            // The slow pace takes a century here, so that the example's statement, assessed on
            // 2026-11-27, shows as the interface shows it however long the tests are in use.
            .Write("settings.yaml", "ages:\n  slow: 36500\n")
            .Statement("stm-h7m2p4xa", "A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written.")
            .Statement("stm-a1b2c3d4", "A string in single quotes keeps a dollar sign as written.")
            .Statement("stm-e5f6g7h8", "Two single quotes in a row stand for one single quote.")
            .Statement("stm-j9k0m1n2", "A single-quoted string ignores the backtick.")
            .Write("statements/stm-y6c2w9kt.md", "---\nversion: [1\n---\nBroken.\n")
            .Write("pages/pg-h3v8n2qd.md", $"---\ntitle: Quoting in PowerShell\ndescription: How PowerShell reads quotes and escapes in strings, also called quoting rules or string literals.\nbuilt: {Earlier}\n---\nPowerShell knows two kinds of string literal and an escape character of its own.\n\n## Double quotes {{#sec-b8n3r7tz}}\n\n- stm-3fq8wz2k\n- stm-h7m2p4xa\n\n## Single quotes {{#sec-m5q8t2wn}}\n\n- stm-a1b2c3d4\n- stm-e5f6g7h8\n- stm-j9k0m1n2\n\n## Scope {{#sec-x4e7p3jd}}\n\nCovers Windows PowerShell 5.1 and PowerShell 7. Calling PowerShell from cmd.exe is covered in [[pg-y6c2w9kt]]. Open: escaping inside here-strings.\n")
            .Write("pages/pg-y6c2w9kt.md", $"---\ntitle: Calling PowerShell from cmd.exe\ndescription: How cmd.exe hands a command line to PowerShell.\nbuilt: {Earlier}\n---\ncmd.exe reads a command line before PowerShell does.\n")
            .Write("sources/src-r6t3n8wd.md", Copy("Notes from a session", "text/plain"))
            .Write("sources/src-r6t3n8wd.txt", "Line one.\nLine two.\n")
            .Write("sources/src-t7v8w9x0.md", Copy("A long log", "text/plain"))
            .Write("sources/src-t7v8w9x0.txt", LongText)
            .Write("sources/src-p3q4r5s6.md", Copy("A screenshot", "image/png"))
            .Write("sources/src-w3k9p2fm.md", Copy("Draft of the service contract", "application/pdf"))
            .Write("sources/src-d6w3q9m2.md", Copy("A folder of drafts", "inode/directory"))
            .Write("reads.yaml", "stm-3fq8wz2k:\n  reads: 37\n  checked: 2026-11-27T20:10:12.348Z\n  last-read: 2026-12-02T08:41:15.220Z\n");
        File.WriteAllBytes(Path.Combine(store.Folder, "sources", "src-p3q4r5s6.png"), Image);
        File.WriteAllBytes(Path.Combine(store.Folder, "sources", "src-w3k9p2fm.pdf"), Encoding.ASCII.GetBytes("%PDF-1.7 a contract"));
        Server = await ServerProcess.StartAsync(store.Folder);
        Client = await McpCalls.ConnectAsync(Server);
    }

    static string Copy(string title, string mediaType) =>
        $"---\ntitle: {title}\nkind: copy\nmedia-type: {mediaType}\nread:\n  version: 1\n  at: 2026-11-27T20:08:03.123Z\n---\n";

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        store.Dispose();
    }
}

/// <summary>What read shows of each kind of entry in both forms, and of a copy's content, called over MCP as a client calls it.</summary>
public sealed partial class ReadTests(ReadStore example) : IClassFixture<ReadStore>
{
    Task<string> Read(Dictionary<string, object?> arguments) => example.Client.AnswerAsync("read", arguments);

    [GeneratedRegex("sealed [0-9a-z]{17}")]
    private static partial Regex AnySealed();

    [Fact]
    public async Task A_page_shows_its_outline_as_the_interface_shows_it()
    {
        Assert.Equal(
            "Quoting in PowerShell (pg-h3v8n2qd)\nPowerShell knows two kinds of string literal and an escape character of its own.\nSections:\n- Double quotes (sec-b8n3r7tz): 2 statements\n- Single quotes (sec-m5q8t2wn): 3 statements\nScope (sec-x4e7p3jd):\nCovers Windows PowerShell 5.1 and PowerShell 7. Calling PowerShell from cmd.exe is covered in \"Calling PowerShell from cmd.exe\". Open: escaping inside here-strings.",
            await Read(new() { ["id"] = "pg-h3v8n2qd" }));
    }

    [Fact]
    public async Task A_statement_in_the_full_form_shows_what_the_interface_shows()
    {
        string answer = await Read(new() { ["id"] = "stm-3fq8wz2k", ["full"] = true });

        // reads.yaml gives the statement 37 reads since its assessment and the time of the last;
        // another test of this class may read its section for use before this one runs, which
        // counts as well and moves that time.
        var reads = Regex.Match(answer, @"\nReads since its last assessment: (\d+)\nLast read for use: \d{4}-\d{2}-\d{2}T\d{2}:\d{2}Z\n");
        Assert.True(reads.Success && int.Parse(reads.Groups[1].Value) >= 37, answer);
        Assert.Equal(
            "stm-3fq8wz2k version 2, sealed q7m2k9x4tb3w8n5rd\nIn PowerShell, a string in double quotes expands variables, while a string in single quotes keeps them as written.\nWritten (claude-opus-5-5, 2026-11-27T20:10Z)\nEvidence:\n- src-9w4k2m7q about_Quoting_Rules, checked v3 as of 2026-11-27T20:09Z: stated, supports (claude-opus-5-5, 2026-11-27T20:10Z)\n- stm-5tq2kz8m \"PowerShell expands a variable only in an expandable string.\", checked v1 as of 2026-11-27T20:10Z: derived, supports (claude-opus-5-5, 2026-11-27T20:10Z)\nTags: powershell (tag-c4n7r2ve), strings (tag-g9d3x6sb) (claude-opus-5-5, 2026-11-27T20:10Z)\nTrust: probable since 2026-11-27T20:10Z, ages slow (claude-opus-5-5, 2026-11-27T20:10Z)\nReads since its last assessment: 37\nLast read for use: 2026-12-02T08:41Z\nMark: src-9w4k2m7q now v4, checked v3\nOn pages: Quoting in PowerShell › Double quotes (sec-b8n3r7tz)",
            AnySealed().Replace(answer.Replace(reads.Value, "\nReads since its last assessment: 37\nLast read for use: 2026-12-02T08:41Z\n"), "sealed q7m2k9x4tb3w8n5rd"));
    }

    [Fact]
    public async Task A_section_shows_its_statements_with_their_notes()
    {
        Assert.Equal(
            "Quoting in PowerShell › Double quotes (sec-b8n3r7tz)\n- In PowerShell, a string in double quotes expands variables, while a string in single quotes keeps them as written. (check pending)\n- A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written. (unassessed)",
            await Read(new() { ["id"] = "sec-b8n3r7tz" }));
    }

    [Fact]
    public async Task A_section_in_the_full_form_gives_its_page_sealed_value_and_its_statements_with_identifiers()
    {
        string answer = await Read(new() { ["id"] = "sec-x4e7p3jd", ["full"] = true });

        Assert.Matches(@"^sec-x4e7p3jd Scope, a section of Quoting in PowerShell \(pg-h3v8n2qd\); pg-h3v8n2qd sealed [0-9a-z]{17}\n", answer);
        Assert.EndsWith("Covers Windows PowerShell 5.1 and PowerShell 7. Calling PowerShell from cmd.exe is covered in [[pg-y6c2w9kt]]. Open: escaping inside here-strings.\nLinks: [[pg-y6c2w9kt]] Calling PowerShell from cmd.exe", answer);
    }

    [Fact]
    public async Task Sources_origins_and_tags_show_title_and_description_and_in_the_full_form_their_fields()
    {
        Assert.Equal("Tag: powershell (tag-c4n7r2ve)\nKnowledge about PowerShell, its syntax and its pitfalls, in Windows PowerShell 5.1 and PowerShell 7.",
            await Read(new() { ["id"] = "tag-c4n7r2ve" }));
        Assert.Equal("Origin: Microsoft Learn, PowerShell documentation (ori-k2m4x7pq)\nMicrosoft's documentation of PowerShell, written by the product team.",
            await Read(new() { ["id"] = "ori-k2m4x7pq" }));

        string source = AnySealed().Replace(await Read(new() { ["id"] = "src-9w4k2m7q", ["full"] = true }), "sealed s");
        Assert.Equal(
            "src-9w4k2m7q about_Quoting_Rules, sealed s\nReference at https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_quoting_rules\nMedia type: text/html\nOrigin: Microsoft Learn, PowerShell documentation (ori-k2m4x7pq), rated reliable (claude-opus-5-5, 2026-11-27T20:08Z)\nRead: version 4, sha256:0b3e8f1c27a94d6e5f08c2b71d93a4e6f5c0b8d27e1a94c3f6d80b25e7c19a4d, 2026-11-28T09:14Z\nInterpretation: version 3 (claude-opus-5-5, 2026-11-27T20:08Z)",
            source);

        string origin = AnySealed().Replace(await Read(new() { ["id"] = "ori-k2m4x7pq", ["full"] = true }), "sealed s");
        Assert.Equal(
            "ori-k2m4x7pq Microsoft Learn, PowerShell documentation, sealed s\nLocation: https://learn.microsoft.com/powershell/\nRating: reliable since 2026-11-27T20:08Z (claude-opus-5-5, 2026-11-27T20:08Z)\nRecord: of 1 statement its sources state or contradict, sources of other origins confirm 0 and contradict 0\nDescription:\nMicrosoft's documentation of PowerShell, written by the product team.",
            origin);
    }

    [Fact]
    public async Task A_text_copy_comes_whole_and_a_long_one_in_pieces()
    {
        Assert.Equal("Notes from a session (src-r6t3n8wd), text/plain:\nLine one.\nLine two.\n",
            await Read(new() { ["id"] = "src-r6t3n8wd", ["with_content"] = true }));

        var pieces = new List<string>();
        for (int piece = 1; piece <= 3; piece++)
        {
            string answer = await Read(new() { ["id"] = "src-t7v8w9x0", ["with_content"] = true, ["piece"] = piece });
            Assert.True(answer.Length < 50_000, $"Piece {piece} holds {answer.Length} characters.");
            string heading = $"A long log (src-t7v8w9x0), text/plain, piece {piece} of 3:\n";
            Assert.StartsWith(heading, answer);
            string next = piece < 3 ? $"\nPiece {piece + 1} of 3 follows; read it with piece {piece + 1}." : "";
            Assert.EndsWith(next, answer);
            pieces.Add(answer[heading.Length..(answer.Length - next.Length)]);
        }
        Assert.Equal(ReadStore.LongText, string.Concat(pieces));
        Assert.Equal("piece is 4, but the content of src-t7v8w9x0 has 3 pieces.",
            await example.Client.RefusalAsync("read", new() { ["id"] = "src-t7v8w9x0", ["with_content"] = true, ["piece"] = 4 }));
    }

    [Fact]
    public async Task An_image_comes_as_an_image_and_any_other_file_as_an_embedded_file()
    {
        var image = await example.Client.CallToolAsync("read", new Dictionary<string, object?> { ["id"] = "src-p3q4r5s6", ["with_content"] = true }, cancellationToken: TestContext.Current.CancellationToken);
        var picture = Assert.Single(image.Content.OfType<ImageContentBlock>());
        Assert.Equal("image/png", picture.MimeType);
        Assert.Equal(ReadStore.Image, picture.DecodedData.ToArray());

        var pdf = await example.Client.CallToolAsync("read", new Dictionary<string, object?> { ["id"] = "src-w3k9p2fm", ["with_content"] = true }, cancellationToken: TestContext.Current.CancellationToken);
        var embedded = Assert.Single(pdf.Content.OfType<EmbeddedResourceBlock>());
        var blob = Assert.IsType<BlobResourceContents>(embedded.Resource);
        Assert.Equal("application/pdf", blob.MimeType);
        Assert.Equal("%PDF-1.7 a contract", Encoding.ASCII.GetString(blob.DecodedData.ToArray()));
    }

    [Fact]
    public async Task What_holds_no_content_in_the_store_is_refused_with_the_reason()
    {
        Assert.Equal("src-9w4k2m7q is a reference, whose content is not in the store. Read it where its location says: https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_quoting_rules",
            await example.Client.RefusalAsync("read", new() { ["id"] = "src-9w4k2m7q", ["with_content"] = true }));
        Assert.Equal("src-d6w3q9m2 is a copy without content of its own, such as a folder, which holds only its description.",
            await example.Client.RefusalAsync("read", new() { ["id"] = "src-d6w3q9m2", ["with_content"] = true }));
        Assert.Equal("with_content reads the content of a copy or an attachment, and stm-3fq8wz2k is a statement.",
            await example.Client.RefusalAsync("read", new() { ["id"] = "stm-3fq8wz2k", ["with_content"] = true }));
        Assert.Equal("stm-zzzzzzzz is no entry of the store. Search for it, or check the identifier.",
            await example.Client.RefusalAsync("read", new() { ["id"] = "stm-zzzzzzzz" }));
        Assert.Equal("id is stm-3fq8, where an entry's identifier belongs, such as stm-3fq8wz2k, the word settings, or a workflow's name: take_in, record, check_page or maintain.",
            await example.Client.RefusalAsync("read", new() { ["id"] = "stm-3fq8" }));
    }

    [Fact]
    public async Task A_faulty_entry_shows_its_fault_and_in_the_full_form_its_file_and_a_sealed_value()
    {
        Assert.StartsWith("stm-y6c2w9kt is faulty: Line 3: the front matter is not valid YAML",
            await Read(new() { ["id"] = "stm-y6c2w9kt" }));

        string full = await Read(new() { ["id"] = "stm-y6c2w9kt", ["full"] = true });
        Assert.Matches(@"^stm-y6c2w9kt is faulty, sealed [0-9a-z]{17}: Line 3: ", full);
        Assert.Contains("\nIts file statements/stm-y6c2w9kt.md:\n---\nversion: [1\n---\nBroken.\n", full);
        Assert.EndsWith("To repair it, write it anew with write_statement, its id and this sealed value, giving every field as for a new statement.", full);
    }

    [Fact]
    public async Task An_argument_of_the_wrong_kind_or_name_is_refused_with_what_the_tool_takes()
    {
        Assert.Equal("full is \"yes\", where true or false belongs. piece is \"two\", where a whole number belongs.",
            await example.Client.RefusalAsync("read", new() { ["id"] = "settings", ["full"] = "yes", ["piece"] = "two" }));
        Assert.Equal("identifier is no parameter of read, which takes id, full, with_content, piece and as_text. id is missing, which read requires.",
            await example.Client.RefusalAsync("read", new() { ["identifier"] = "settings" }));
    }
}
