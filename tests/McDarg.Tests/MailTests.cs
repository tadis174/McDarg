using System.Text;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McDarg.Tests;

/// <summary>
/// What search, read and the web view do with a mail kept as an .eml file: its text is decoded
/// whatever form the mail program gave it, its attachments' text included; and how search finds
/// other forms of German words in copies.
/// </summary>
public sealed class MailTests : IDisposable
{
    const string Body = "Hallo Ben,\r\n\r\ndie Kündigungsfrist für den Wartungsvertrag beträgt drei Monate. Der Lieferant erhöht die Preise zum Jahreswechsel, und wir müssen das Budget bis Freitag freigeben.\r\n\r\nGrüße\r\nAnna\r\n";
    const string Heading = "From: Anna Müller <anna@example.com>\r\nTo: ben@example.com\r\nSubject: =?utf-8?Q?Verl=C3=A4ngerung?=\r\nDate: Mon, 14 Dec 2026 09:00:00 +0100\r\nMIME-Version: 1.0\r\n";

    static readonly HttpClient Http = new();

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    void Copy(string id, string title, byte[] content, string mediaType = "message/rfc822", string extension = "eml")
    {
        store.Write($"sources/{id}.md", $"---\ntitle: {title}\nkind: copy\nmedia-type: {mediaType}\nread:\n  version: 1\n  at: 2026-12-14T20:08:03.123Z\n---\n");
        File.WriteAllBytes(Path.Combine(store.Folder, "sources", $"{id}.{extension}"), content);
    }

    static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    static string Base64(byte[] bytes) => Convert.ToBase64String(bytes, Base64FormattingOptions.InsertLineBreaks);

    /// <summary>Each byte that is no plain ASCII letter as its two hexadecimal digits, as quoted-printable writes them.</summary>
    static string Quoted(byte[] bytes) =>
        string.Concat(bytes.Select(value => value is >= 0x80 or (byte)'=' ? $"={value:X2}" : ((char)value).ToString()));

    static string Part(string type, string encoding, string content, string? file = null) =>
        $"Content-Type: {type}\r\nContent-Transfer-Encoding: {encoding}\r\n{(file is null ? "" : $"Content-Disposition: attachment; filename=\"{file}\"\r\n")}\r\n{content}\r\n";

    static string Multipart(string kind, string boundary, params string[] parts) =>
        $"Content-Type: multipart/{kind}; boundary=\"{boundary}\"\r\n\r\n{string.Concat(parts.Select(part => $"--{boundary}\r\n{part}\r\n"))}--{boundary}--\r\n";

    static Task<string> Text(McpClient client, string id) =>
        client.AnswerAsync("read", new() { ["id"] = id, ["with_content"] = true, ["as_text"] = true });

    [Fact]
    public async Task A_mail_is_found_by_its_words_in_whatever_form_the_mail_program_wrote_them()
    {
        Copy("src-q5p7r2n1", "Quoted-printable", Bytes(Heading + Part("text/plain; charset=utf-8", "quoted-printable", Quoted(Bytes(Body)))));
        Copy("src-b6s4x8m2", "Base64", Bytes(Heading + Multipart("mixed", "outer",
            Part("text/plain; charset=utf-8", "base64", Base64(Bytes(Body))),
            Part("image/png", "base64", Base64(new byte[60_000]), "logo.png"))));
        // € and the typographic quotation marks stand in windows-1252 alone, which .NET knows only once it is told.
        byte[] western = [0x8B, 0x80, .. Encoding.Latin1.GetBytes(Body)];
        Copy("src-w1n2d5h3", "Western Windows", Bytes(Heading + Part("text/plain; charset=windows-1252", "quoted-printable", Quoted(western))));
        Copy("src-h7t3m9k4", "HTML alone", Bytes(Heading + Part("text/html; charset=utf-8", "base64",
            Base64(Bytes("<html><head><style>p {color: red}</style></head><body><p>Die K&uuml;ndigungsfrist betr&auml;gt drei Monate.</p><p>Das Budget steht.</p></body></html>")))));
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string found = await client.AnswerAsync("search", new() { ["words"] = "Kündigungsfrist" });
        Assert.Contains("4 passages in 4 copies", found);
        Assert.Contains("Base64 (src-b6s4x8m2), piece 1 with as_text: ", found);
        Assert.Contains("die Kündigungsfrist für den Wartungsvertrag beträgt drei Monate", found);
        Assert.Contains("3 copies", await client.AnswerAsync("search", new() { ["words"] = "Jahreswechsel" }));

        string text = await Text(client, "src-b6s4x8m2");
        Assert.Equal("Base64 (src-b6s4x8m2), message/rfc822, its text:\n"
            + "From: \"Anna Müller\" <anna@example.com>\nTo: ben@example.com\nDate: 2026-12-14 09:00 +01:00\nSubject: Verlängerung\n\n"
            + Body.Replace("\r\n", "\n").Trim()
            + "\n\n[attachment logo.png, image/png, not read: McDarg reads no text from this type]\n", text);
        Assert.Contains("\n‹€Hallo Ben,\n", await Text(client, "src-w1n2d5h3"));
        string html = await Text(client, "src-h7t3m9k4");
        Assert.Contains("Die Kündigungsfrist beträgt drei Monate.\n", html);
        Assert.DoesNotContain("color", html);

        // The labels the text adds are no words of the mail.
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "attachment subject date image reads type" }));
        Assert.Contains("(src-b6s4x8m2)", await client.AnswerAsync("search", new() { ["words"] = "logo" }));

        // Without as_text the file comes as it was handed over.
        var file = await client.CallToolAsync("read", new Dictionary<string, object?> { ["id"] = "src-q5p7r2n1", ["with_content"] = true }, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal("message/rfc822", Assert.IsType<BlobResourceContents>(Assert.Single(file.Content.OfType<EmbeddedResourceBlock>()).Resource).MimeType);

        // The web view shows the text, and its download is the file.
        string address = $"http://127.0.0.1:{server.Port}/src-b6s4x8m2/copy";
        Assert.Contains("die Kündigungsfrist für den Wartungsvertrag", await Http.GetStringAsync(address, TestContext.Current.CancellationToken));
        Assert.Equal(File.ReadAllBytes(Path.Combine(store.Folder, "sources", "src-b6s4x8m2.eml")), await Http.GetByteArrayAsync(address + "?download", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_word_in_an_attachment_or_an_attached_mail_is_found_with_the_mail()
    {
        byte[] pdf = SearchDocumentTests.Pdf(["The narwhal offer stands until May."]);
        byte[] docx = SearchDocumentTests.Docx("<w:p><w:r><w:t>The walrus clause applies.</w:t></w:r></w:p>", "None.", "Draft");
        string Forwarded(string animal) => Heading.Replace("=?utf-8?Q?Verl=C3=A4ngerung?=", "Older mail") + Part("text/plain; charset=utf-8", "base64", Base64(Bytes($"The {animal} was mentioned first here.")));
        Copy("src-a4t7c2h1", "With attachments", Bytes(Heading + Multipart("mixed", "outer",
            Part("text/plain; charset=utf-8", "7bit", "See the files."),
            Part("application/pdf", "base64", Base64(pdf), "offer.pdf"),
            // Many mail programs name no more than that it is a file.
            Part("application/octet-stream", "base64", Base64(docx), "contract.docx"),
            Part("application/octet-stream", "base64", Base64(Bytes(Forwarded("gannet"))), "saved.eml"),
            Part("application/pdf", "base64", Base64(Bytes("%PDF-1.7 the rest was lost")), "damaged.pdf"),
            "Content-Type: message/rfc822\r\n\r\n" + Forwarded("ibex"))));
        // Apple's Mail puts a file into the HTML form of a mail alone, beside the plain one.
        Copy("src-a5p6m8e2", "In one form alone", Bytes(Heading + Multipart("alternative", "forms",
            Part("text/plain; charset=utf-8", "7bit", "The plain form."),
            Multipart("mixed", "inner", Part("text/html; charset=utf-8", "7bit", "<p>The HTML form.</p>"), Part("application/pdf", "base64", Base64(SearchDocumentTests.Pdf(["A puffin nests here."])), "nest.pdf")))));
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        foreach (string word in new[] { "narwhal", "walrus", "ibex", "gannet" })
            Assert.True((await client.AnswerAsync("search", new() { ["words"] = word })).Contains("With attachments (src-a4t7c2h1), piece 1 with as_text: "), $"{word} is not found in: {await Text(client, "src-a4t7c2h1")}");
        Assert.Contains("In one form alone (src-a5p6m8e2)", await client.AnswerAsync("search", new() { ["words"] = "puffin" }));

        string text = await Text(client, "src-a4t7c2h1");
        Assert.Contains("\nSee the files.\n\n[attachment offer.pdf, application/pdf]\n[page 1]\nThe narwhal offer stands until May.\n", text);
        Assert.Contains("\n[attachment contract.docx, application/octet-stream]\nThe walrus clause applies.\n", text);
        Assert.Contains("\n[attachment damaged.pdf, application/pdf, not read: its text could not be read: ", text);
        Assert.Contains("\n[mail attached]\nFrom: ", text);
        Assert.Contains("Subject: Older mail\n\nThe ibex was mentioned first here.\n", text);
        string forms = await Text(client, "src-a5p6m8e2");
        Assert.Contains("The plain form.", forms);
        Assert.DoesNotContain("The HTML form.", forms);
    }

    [Fact]
    public async Task A_mail_is_read_where_its_plain_form_is_only_a_hint_or_a_line_break_stands_before_it()
    {
        Copy("src-h2n4t6s8", "A hint alone", Bytes(Heading + Multipart("alternative", "forms",
            Part("text/plain; charset=utf-8", "7bit", "This mail needs an HTML viewer."),
            Part("text/html; charset=utf-8", "7bit", "<p>The axolotl is delivered on Friday, together with the tank, the filter and the food that were ordered in November.</p>"))));
        Copy("src-b3r5k7f9", "A break before it", Bytes("\r\n" + Heading + Part("text/plain; charset=utf-8", "base64", Base64(Bytes("The capybara bathes at noon.")))));
        Copy("src-n4d6h8t2", "Nested HTML", Bytes(Heading + Part("text/html", "7bit", string.Concat(Enumerable.Repeat("<div>\r\n", 20_000)) + "A tapir sleeps.")));
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        foreach (var (word, copy) in new[] { ("axolotl", "src-h2n4t6s8"), ("capybara", "src-b3r5k7f9"), ("tapir", "src-n4d6h8t2") })
            Assert.Contains($"({copy}), piece ", await client.AnswerAsync("search", new() { ["words"] = word }));
    }

    [Fact]
    public async Task Mails_within_mails_are_read_to_a_depth_that_harms_nothing_and_what_is_no_mail_stands_for_itself()
    {
        // Each mail holds the next as a file, as deep as a hostile one might go within the upload limit.
        string nested = Heading + "\r\nThe innermost quokka.\r\n";
        for (int level = 0; level < 14; level++)
            nested = Heading + Part("application/octet-stream", "7bit", nested, $"level{level}.eml");
        Copy("src-d3e8p5n1", "Nested mails", Bytes(nested));
        string parts = Part("text/plain", "7bit", "Deep within.");
        for (int level = 0; level < 3_000; level++)
            parts = Multipart("mixed", $"b{level}", parts);
        Copy("src-d4e9p6n2", "Nested parts", Bytes(Heading + parts));
        Copy("src-p1k2a3n4", "Pasted words", Bytes("Only the words of a mail about a pelican, without its headers.\n"));
        Copy("src-b7r8q9k5", "No mail at all", [0xff, 0xfe, 0x00, 0x81]);
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Contains("not read: it lies too deep in mails attached to mails]", await Text(client, "src-d3e8p5n1"));
        Assert.StartsWith("Nested parts (src-d4e9p6n2), message/rfc822, its text", await Text(client, "src-d4e9p6n2"));
        Assert.Contains("Pasted words (src-p1k2a3n4)", await client.AnswerAsync("search", new() { ["words"] = "pelican" }));
        Assert.StartsWith("src-b7r8q9k5 gives no text, since ", await client.RefusalAsync("read", new() { ["id"] = "src-b7r8q9k5", ["with_content"] = true, ["as_text"] = true }));
    }

    [Fact]
    public async Task A_search_finds_other_forms_of_a_German_word_in_a_copy_and_English_ones_as_before()
    {
        Copy("src-g1r2m3n4", "Notiz", Bytes(Body), "text/plain", "txt");
        Copy("src-e5n6g7k8", "Note", Bytes("The supplier quotes the prices of all services in the contract, and we have to agree with it.\n"), "text/plain", "txt");
        // Why an attachment has no text is said in English, which does not make the mail an English one.
        Copy("src-r3d6m9t2", "Kurze Mail", Bytes(Heading + Multipart("mixed", "outer",
            Part("text/plain; charset=utf-8", "7bit", "Hier ist die Rechnung."), Part("application/pdf", "base64", Base64(Bytes("%PDF-1.7 the rest was lost")), "Rechnung.pdf"))));
        Copy("src-a7p9s2t4", "Zitat", Bytes("Das ist Andrea’s Angebot, und wir nehmen es an.\n"), "text/plain", "txt");
        // A single German word does not make a passage of an English copy a German one.
        Copy("src-n5m7s9g2", "Names", Bytes(string.Concat(Enumerable.Repeat("This is the list of the people who wrote the papers that we quote in the report.\n", 14)) + "\n"
            + string.Concat(Enumerable.Repeat("Turing, machines, 1936; Shannon, channels, 1948; Hopper, compilers, 1952; ", 8)) + "von Neumann, architectures, tapestries, 1945.\n"), "text/plain", "txt");
        // The entries stay English: a statement is found by the English forms of its words alone.
        store.Statement("stm-k1f2r3n4", "The word Lieferant names a supplier.");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        foreach (string words in new[] { "Lieferanten", "Kündigungsfristen", "Kundigungsfrist", "Preis", "Wartungsverträge", "Budgets", "freigeben" })
            Assert.Contains("\n  Notiz (src-g1r2m3n4), piece 1: ", await client.AnswerAsync("search", new() { ["words"] = words }));
        foreach (string words in new[] { "quoting", "price", "service", "suppliers" })
            Assert.Contains("\n  Note (src-e5n6g7k8), piece 1: ", await client.AnswerAsync("search", new() { ["words"] = words }));
        Assert.StartsWith("0 hits\n", await client.AnswerAsync("search", new() { ["words"] = "Lieferanten" }));
        Assert.StartsWith("1 hit\n", await client.AnswerAsync("search", new() { ["words"] = "Lieferant" }));
        Assert.Contains("\n  Kurze Mail (src-r3d6m9t2), piece 1 with as_text: ", await client.AnswerAsync("search", new() { ["words"] = "Rechnungen" }));
        foreach (string words in new[] { "Andrea", "Andrea's", "Andrea’s" })
            Assert.Contains("\n  Zitat (src-a7p9s2t4), piece 1: ", await client.AnswerAsync("search", new() { ["words"] = words }));
        Assert.Contains("\n  Names (src-n5m7s9g2), piece 1: ", await client.AnswerAsync("search", new() { ["words"] = "tapestry" }));
        // A word within a compound is none of its own.
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "Vertrag" }));

        // The excerpt shows the word found in its German form, far from the passage's start.
        string page = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/search?q=Lieferanten", TestContext.Current.CancellationToken);
        Assert.Contains("Lieferant erhöht", System.Net.WebUtility.HtmlDecode(page));
    }

    [Fact]
    public async Task A_terms_name_finds_a_German_copy_only_where_the_copy_holds_the_whole_name()
    {
        store.Write("terms/trm-m8q3x6tp.md", $"---\nname: target concept\nnames: [Soll-Konzept]\ndescribed: {TestStore.Judged()}\n---\nThe state a project works toward.\n");
        Copy("src-s3k5z7t9", "Mit dem Namen", Bytes("Das Soll-Konzept ist fertig, und wir schicken es euch.\n"), "text/plain", "txt");
        Copy("src-k4n6z8t2", "Mit einem Wort", Bytes("Das Konzept ist fertig, und wir schicken es euch.\n"), "text/plain", "txt");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string found = await client.AnswerAsync("search", new() { ["words"] = "target concept" });
        Assert.Contains("(src-s3k5z7t9)", found);
        Assert.DoesNotContain("(src-k4n6z8t2)", found);
    }

    [Fact]
    public async Task A_copy_kept_only_to_be_searched_is_found_and_waits_for_no_interpretation_until_that_is_taken_back()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        string id = McpCalls.Id(await writer.Write("write_source", new()
        {
            ["title"] = "A mail kept in case",
            ["media_type"] = "message/rfc822",
            ["content"] = Heading + Part("text/plain; charset=utf-8", "base64", Base64(Bytes("The okapi waits."))),
            ["only_to_search"] = true,
        }));
        Assert.Contains("\nonly-to-search: true\nread:\n", writer.File($"sources/{id}.md"));
        Assert.Contains("\nKept only to be searched, so it does not wait for an interpretation", await writer.Full(id));
        Assert.Contains($"A mail kept in case ({id})", await client.AnswerAsync("search", new() { ["words"] = "okapi" }));
        Assert.Contains("uninterpreted 0,", await client.AnswerAsync("waiting_work", []));
        Assert.Contains("Kept only to be searched", await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/{id}", TestContext.Current.CancellationToken));

        await writer.Write("write_source", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["only_to_search"] = false });
        Assert.Contains("uninterpreted 1,", await client.AnswerAsync("waiting_work", []));
        await writer.Write("write_source", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["only_to_search"] = true });
        await writer.Write("write_source", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["interpreted"] = true });
        Assert.DoesNotContain("only-to-search", writer.File($"sources/{id}.md"));

        Assert.Equal($"only_to_search keeps a copy from waiting for an interpretation, and {id} has one already. Leave it out.",
            await writer.Refused("write_source", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["only_to_search"] = true }));
        Assert.StartsWith("only_to_search keeps a copy from waiting", await writer.Refused("write_source", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["only_to_search"] = true, ["interpreted"] = true }));
        var reference = await writer.Reference("Cart.cs");
        Assert.Equal($"only_to_search belongs to a copy, and {reference.Id} is a reference, whose content no search looks into. Leave it out.",
            await writer.Refused("write_source", new() { ["id"] = reference.Id, ["sealed"] = reference.Sealed, ["only_to_search"] = true }));
    }

    [Fact]
    public async Task A_search_that_calls_its_words_query_is_answered_like_one_with_words()
    {
        store.Statement("stm-b4c5d6e7", "A beacon guides ships at night.");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string answer = await client.AnswerAsync("search", new() { ["words"] = "beacon", ["limit"] = 3 });
        Assert.StartsWith("1 hit\n", answer);
        Assert.Equal(answer, await client.AnswerAsync("search", new() { ["query"] = "beacon", ["limit"] = 3 }));
        // Given both, neither can be told to be the one meant; and no other tool takes query.
        Assert.StartsWith("query is no parameter of search, which takes words, ", await client.RefusalAsync("search", new() { ["words"] = "beacon", ["query"] = "ships" }));
        Assert.StartsWith("query is no parameter of read, ", await client.RefusalAsync("read", new() { ["id"] = "stm-b4c5d6e7", ["query"] = "ships" }));
    }
}
