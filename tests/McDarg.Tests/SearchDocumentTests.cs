using System.IO.Compression;
using System.Text;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McDarg.Tests;

/// <summary>
/// What search and read do with the text of PDF and .docx copies: the text read from them is cut
/// into passages as a text copy's is, a passage names its piece with as_text, read with as_text
/// delivers that text in pieces, and a file without text that can be read leaves no passage.
/// </summary>
public sealed class SearchDocumentTests : IDisposable
{
    const string Header = "Passages in copies, unchecked material: ";
    const string ReadFirst = "; read a copy with with_content and piece, and as_text for a PDF, .docx or mail, before you rely on it";
    const string DocxType = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    /// <summary>Writes a copy whose content, the bytes given, lies beside its description, without an origin.</summary>
    void Copy(string id, string title, byte[] content, string mediaType, string extension)
    {
        store.Write($"sources/{id}.md", $"---\ntitle: {title}\nkind: copy\nmedia-type: {mediaType}\nread:\n  version: 1\n  at: 2026-11-27T20:08:03.123Z\n---\n");
        File.WriteAllBytes(Path.Combine(store.Folder, "sources", $"{id}.{extension}"), content);
    }

    /// <summary>
    /// A PDF written by hand, with no library, one page for each list of lines, each line drawn in
    /// Helvetica; a page without lines draws nothing, as a scan without a text layer.
    /// </summary>
    internal static byte[] Pdf(params string[][] pages)
    {
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            $"<< /Type /Pages /Kids [{string.Join(' ', pages.Select((_, index) => $"{4 + 2 * index} 0 R"))}] /Count {pages.Length} >>",
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>",
        };
        foreach (string[] lines in pages)
        {
            string stream = lines.Length == 0 ? "" : "BT /F1 10 Tf 12 TL 50 750 Td " + string.Join(" T* ", lines.Select(line => $"({line.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)")}) Tj")) + " ET";
            objects.Add($"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources << /Font << /F1 3 0 R >> >> /Contents {objects.Count + 2} 0 R >>");
            objects.Add($"<< /Length {Encoding.ASCII.GetByteCount(stream)} >>\nstream\n{stream}\nendstream");
        }
        var pdf = new StringBuilder("%PDF-1.4\n");
        var offsets = new List<int>();
        for (int index = 0; index < objects.Count; index++)
        {
            offsets.Add(Encoding.ASCII.GetByteCount(pdf.ToString()));
            pdf.Append($"{index + 1} 0 obj\n{objects[index]}\nendobj\n");
        }
        int xref = Encoding.ASCII.GetByteCount(pdf.ToString());
        pdf.Append($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (int offset in offsets)
            pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(pdf.ToString());
    }

    /// <summary>
    /// A .docx written by hand, with no library: a main document, a footnote and a header, in the
    /// transitional form of the format or, with strict, the strict one.
    /// </summary>
    internal static byte[] Docx(string body, string footnote, string header, bool strict = false)
    {
        string w = strict ? "http://purl.oclc.org/ooxml/wordprocessingml/main" : "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        string relations = strict ? "http://purl.oclc.org/ooxml/officeDocument/relationships" : "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var parts = new Dictionary<string, string>
        {
            ["[Content_Types].xml"] = """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/></Types>""",
            ["_rels/.rels"] = $"""<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{relations}/officeDocument" Target="word/document.xml"/></Relationships>""",
            ["word/_rels/document.xml.rels"] = $"""<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="{relations}/footnotes" Target="footnotes.xml"/><Relationship Id="rId2" Type="{relations}/header" Target="header1.xml"/><Relationship Id="rId3" Type="{relations}/hyperlink" Target="https://example.org/" TargetMode="External"/></Relationships>""",
            ["word/document.xml"] = $"""<?xml version="1.0" encoding="UTF-8"?><w:document xmlns:w="{w}"><w:body>{body}</w:body></w:document>""",
            ["word/footnotes.xml"] = $"""<?xml version="1.0" encoding="UTF-8"?><w:footnotes xmlns:w="{w}"><w:footnote w:id="1"><w:p><w:r><w:t>{footnote}</w:t></w:r></w:p></w:footnote></w:footnotes>""",
            ["word/header1.xml"] = $"""<?xml version="1.0" encoding="UTF-8"?><w:hdr xmlns:w="{w}"><w:p><w:r><w:t>{header}</w:t></w:r></w:p></w:hdr>""",
        };
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create))
        {
            foreach (var (name, text) in parts)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
        }
        return memory.ToArray();
    }

    /// <summary>Lines of filler that hold none of the words the tests search for.</summary>
    static string[] Filler(int page) =>
        Enumerable.Range(1, 10).Select(line => $"Line {line}: the clerk copied the ledger into the book of accounts by hand.").ToArray();

    [Fact]
    public async Task A_word_in_a_PDF_is_found_as_a_passage_that_names_its_piece_with_as_text()
    {
        // 60 pages of about 850 characters, so that the text comes in two pieces of read.
        var pages = Enumerable.Range(1, 60).Select(Filler).ToArray();
        pages[1] = [.. pages[1], "A narwhal surfaced beside the boat."];
        pages[58] = [.. pages[58], "The lantern of the harbor master burned all night."];
        Copy("src-p4d7f2k9", "The harbor ledger", Pdf(pages), "application/pdf", "pdf");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string narwhal = await client.AnswerAsync("search", new() { ["words"] = "narwhal" });
        string[] lines = narwhal.Split('\n');
        Assert.Equal($"0 hits\n{Header}1 passage in 1 copy{ReadFirst}", $"{lines[0]}\n{lines[1]}");
        Assert.StartsWith("  The harbor ledger (src-p4d7f2k9), piece 1 with as_text: ", lines[2]);
        Assert.Contains("A narwhal surfaced beside the boat.", lines[2]);
        string lantern = (await client.AnswerAsync("search", new() { ["words"] = "lantern" })).Split('\n')[2];
        Assert.StartsWith("  The harbor ledger (src-p4d7f2k9), piece 2 with as_text: ", lantern);
        // The lines that name the pages are no words of the text: only those lines hold page or 37.
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "page" }));
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "37" }));

        string first = await client.AnswerAsync("read", new() { ["id"] = "src-p4d7f2k9", ["with_content"] = true, ["as_text"] = true });
        Assert.StartsWith("The harbor ledger (src-p4d7f2k9), application/pdf, its text, piece 1 of 2:\n[page 1]\nLine 1: the clerk copied", first);
        Assert.Contains("[page 2]\n", first);
        Assert.Contains("A narwhal surfaced beside the boat.", first);
        Assert.EndsWith("\nPiece 2 of 2 follows; read it with piece 2.", first);
        string second = await client.AnswerAsync("read", new() { ["id"] = "src-p4d7f2k9", ["with_content"] = true, ["as_text"] = true, ["piece"] = 2 });
        Assert.Contains("[page 59]\n", second);
        Assert.Contains("The lantern of the harbor master burned all night.", second);

        // Without as_text the file comes as before, and its pieces exist only as text.
        var file = await client.CallToolAsync("read", new Dictionary<string, object?> { ["id"] = "src-p4d7f2k9", ["with_content"] = true }, cancellationToken: TestContext.Current.CancellationToken);
        var blob = Assert.IsType<BlobResourceContents>(Assert.Single(file.Content.OfType<EmbeddedResourceBlock>()).Resource);
        Assert.Equal("application/pdf", blob.MimeType);
        Assert.Equal("piece is 2, but src-p4d7f2k9 is application/pdf, which comes in pieces only with as_text.",
            await client.RefusalAsync("read", new() { ["id"] = "src-p4d7f2k9", ["with_content"] = true, ["piece"] = 2 }));
        Assert.Equal("as_text goes with with_content: it chooses the text read from a PDF, .docx or mail over the file.",
            await client.RefusalAsync("read", new() { ["id"] = "src-p4d7f2k9", ["as_text"] = true }));
    }

    [Fact]
    public async Task A_docx_gives_the_text_of_its_paragraphs_tables_footnotes_and_headers_and_no_other()
    {
        string body =
            "<w:p><w:pPr><w:tabs><w:tab w:val=\"left\" w:pos=\"720\"/></w:tabs></w:pPr><w:r><w:t>The otter swims in the bay.</w:t></w:r><w:moveFrom><w:r><w:t xml:space=\"preserve\"> Gannets nest here.</w:t></w:r></w:moveFrom></w:p>"
            + "<w:tbl><w:tr><w:tc><w:p><w:r><w:t>Puffin</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>12 sightings</w:t></w:r></w:p></w:tc></w:tr></w:tbl>"
            + "<w:p><w:del><w:r><w:delText>Cormorant</w:delText></w:r></w:del><w:r><w:t xml:space=\"preserve\">Seals </w:t></w:r><w:r><w:t>rest</w:t></w:r><w:r><w:tab/><w:t>on rocks.</w:t></w:r><w:moveTo><w:r><w:t xml:space=\"preserve\"> Gannets nest here.</w:t></w:r></w:moveTo></w:p>"
            + "<w:p/>";
        Copy("src-d6x2c8w4", "Survey of the bay", Docx(body, "Counted by the warden at dawn.", "Bay survey, draft"), DocxType, "docx");
        Copy("src-s9t3r5k7", "Survey in the strict form", Docx("<w:p><w:r><w:t>A heron waits in the shallows.</w:t></w:r></w:p>", "None.", "Strict"), DocxType, "docx");
        File.WriteAllBytes(Path.Combine(store.Folder, "sources", "src-s9t3r5k7.docx"), Docx("<w:p><w:r><w:t>A heron waits in the shallows.</w:t></w:r></w:p>", "None.", "Strict", strict: true));
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        foreach (string word in (string[])["otter", "puffin", "warden", "survey", "heron"])
            Assert.Contains($"{Header}1 passage in 1 copy", await client.AnswerAsync("search", new() { ["words"] = word }));
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "cormorant" }));

        Assert.Equal(
            "Survey of the bay (src-d6x2c8w4), application/vnd.openxmlformats-officedocument.wordprocessingml.document, its text:\n"
            + "The otter swims in the bay.\nPuffin\n12 sightings\nSeals rest\ton rocks. Gannets nest here.\n\nCounted by the warden at dawn.\nBay survey, draft\n",
            await client.AnswerAsync("read", new() { ["id"] = "src-d6x2c8w4", ["with_content"] = true, ["as_text"] = true }));
    }

    [Fact]
    public async Task A_file_without_text_that_can_be_read_leaves_no_passage_and_read_says_why()
    {
        Copy("src-n2m8b4v6", "A scanned letter", Pdf(new string[0], new string[0]), "application/pdf", "pdf");
        Copy("src-q7w3e9r1", "A damaged report", Encoding.ASCII.GetBytes("%PDF-1.7 the rest of this file was lost, an ibex among it"), "application/pdf", "pdf");
        byte[] whole = Pdf(["An ibex grazes on the slope."]);
        Copy("src-c3v9b5n1", "A report cut short", whole[..(whole.Length / 2)], "application/pdf", "pdf");
        Copy("src-z5x1c7v3", "A damaged memo", Encoding.ASCII.GetBytes("PK no archive here, an ibex among it"), DocxType, "docx");
        Copy("src-g8m4g2e6", "A photo", [0x89, 0x50, 0x4E, 0x47], "image/png", "png");
        store.Statement("stm-h3j7k1z5", "An ibex climbs the cliff.");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Equal("1 hit\nStatement (stm-h3j7k1z5): An ibex climbs the cliff. (unassessed)", await client.AnswerAsync("search", new() { ["words"] = "ibex" }));

        Assert.Equal("src-n2m8b4v6 gives no text, since the PDF holds no text, such as a scan without a text layer; read it without as_text to receive the file.",
            await client.RefusalAsync("read", new() { ["id"] = "src-n2m8b4v6", ["with_content"] = true, ["as_text"] = true }));
        Assert.StartsWith("src-q7w3e9r1 gives no text, since its text could not be read: ",
            await client.RefusalAsync("read", new() { ["id"] = "src-q7w3e9r1", ["with_content"] = true, ["as_text"] = true }));
        Assert.StartsWith("src-c3v9b5n1 gives no text, since its text could not be read: ",
            await client.RefusalAsync("read", new() { ["id"] = "src-c3v9b5n1", ["with_content"] = true, ["as_text"] = true }));
        Assert.StartsWith("src-z5x1c7v3 gives no text, since its text could not be read: ",
            await client.RefusalAsync("read", new() { ["id"] = "src-z5x1c7v3", ["with_content"] = true, ["as_text"] = true }));
        Assert.Equal("as_text reads the text of a PDF, a .docx or a mail, and src-g8m4g2e6 is image/png; read it without as_text.",
            await client.RefusalAsync("read", new() { ["id"] = "src-g8m4g2e6", ["with_content"] = true, ["as_text"] = true }));
    }
}
