using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace McDarg;

/// <summary>
/// The text of a copy's content: a text copy's own text, or the text read from a PDF, a Word
/// document in the .docx format or a mail, which search cuts into passages and read with as_text
/// delivers in pieces. Either the text or the reason there is none.
/// </summary>
internal static partial class CopyText
{
    internal const string Pdf = "application/pdf";
    internal const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    internal const string Mail = "message/rfc822";

    // A .docx is a ZIP archive whose parts can unpack to far more than the file holds; text parts
    // beyond this many unpacked bytes are refused rather than filling the memory.
    const long LargestUnpacked = 256_000_000;

    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>The media type without its parameters, in lowercase.</summary>
    internal static string TypeOf(string mediaType) => mediaType.Split(';')[0].Trim().ToLowerInvariant();

    /// <summary>Whether the text of a copy of this type is read from its file rather than being the file.</summary>
    internal static bool IsDocument(string type) => type is Pdf or Docx or Mail;

    /// <summary>
    /// The text read from a file of this type without what McDarg added to it: the lines that
    /// name a PDF's pages, such as [page 12], also of a PDF attached to a mail, and a mail's
    /// labels. Search leaves them out, so that a search for page or a number does not find every PDF.
    /// </summary>
    internal static string WithoutAdditions(string text, string type)
    {
        text = PageLine().Replace(text, "");
        return type == Mail ? MailText.WithoutLabels(text) : text;
    }

    [GeneratedRegex(@"^\[page \d+\]$", RegexOptions.Multiline)]
    private static partial Regex PageLine();

    /// <summary>
    /// The text of the content file at the path: the file itself for a text type that reads as
    /// UTF-8, the text read from it for a PDF, .docx or mail, otherwise none, with the reason. Throws
    /// an IOException or UnauthorizedAccessException where the file itself cannot be read; an
    /// error while its content is parsed is a reason.
    /// </summary>
    internal static (string? Text, string? Reason) Of(string path, string type) =>
        // The file is read whole first, so that only reading it counts as a fault of the file
        // system; a copy is at most the upload limit.
        ReadTool.IsText(type) || IsDocument(type)
            ? Of(File.ReadAllBytes(path), type)
            : (null, $"it is {type}, from which McDarg reads no text");

    /// <summary>The text of a file's bytes, a copy's or those of a file attached to a mail, whose type is a text's or a document's.</summary>
    internal static (string? Text, string? Reason) Of(byte[] bytes, string type)
    {
        if (ReadTool.IsText(type))
            return Utf8(bytes) is { } own ? (own, null) : (null, "its text is no UTF-8");
        string text;
        try
        {
            // Text that a client handed over under a mail's type without a mail's headers stands
            // for itself.
            text = type switch
            {
                Pdf => FromPdf(bytes),
                Docx => FromDocx(bytes),
                _ => MailText.Of(bytes) ?? Utf8(bytes) ?? throw new InvalidDataException("it is no mail"),
            };
        }
        catch (Exception e)
        {
            // A damaged, encrypted or hostile file is the client's content, not a fault of the
            // server, whatever its parser throws, an end of stream or a lack of memory for a
            // stream that unpacks without bound included: the copy stays readable as a file, the
            // start goes on, and the reason says why it has no text.
            return (null, $"its text could not be read: {e.Message.TrimEnd('.')}");
        }
        return string.IsNullOrWhiteSpace(text)
            ? (null, type == Pdf ? "the PDF holds no text, such as a scan without a text layer" : "the document holds no text")
            : (text, null);
    }

    static string? Utf8(byte[] bytes)
    {
        try
        {
            return StrictUtf8.GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return null;
        }
    }

    /// <summary>
    /// A PDF's text page by page, in the order the page draws it, each page after a line such as
    /// [page 12], so that a passage can be found again on its page.
    /// </summary>
    static string FromPdf(byte[] bytes)
    {
        using var document = PdfDocument.Open(bytes);
        var text = new StringBuilder();
        bool any = false;
        foreach (var page in document.GetPages())
        {
            string pageText = ContentOrderTextExtractor.GetText(page);
            if (!string.IsNullOrWhiteSpace(pageText))
                any = true;
            if (text.Length > 0)
                text.Append("\n\n");
            text.Append($"[page {page.Number}]\n").Append(pageText.Trim());
        }
        return any ? text.Append('\n').ToString() : "";
    }

    /// <summary>
    /// A .docx's text: the main document, then its footnotes, endnotes, headers and footers, each
    /// paragraph on a line of its own. Both forms of the format are read, the transitional and
    /// the strict, which differ in their namespaces.
    /// </summary>
    static string FromDocx(byte[] bytes)
    {
        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        string main = Target(archive, "_rels/.rels", "", "/officeDocument").FirstOrDefault()
            ?? throw new InvalidDataException("it names no main document");
        string folder = main.Contains('/') ? main[..(main.LastIndexOf('/') + 1)] : "";
        string relations = $"{folder}_rels/{main[folder.Length..]}.rels";
        List<string> parts = [main];
        foreach (string kind in (string[])["/footnotes", "/endnotes", "/header", "/footer"])
            parts.AddRange(Target(archive, relations, folder, kind));
        // Only the parts that hold text count, so that the pictures of a document do not.
        if (parts.Sum(part => archive.GetEntry(part)?.Length ?? 0) > LargestUnpacked)
            throw new InvalidDataException($"its text parts unpack to more than {LargestUnpacked / 1_000_000} MB");
        var text = new StringBuilder();
        foreach (string part in parts)
            Paragraphs(archive, part, text);
        return text.ToString();
    }

    /// <summary>The parts a relationships part points to whose type ends as given, in the order it names them.</summary>
    static IEnumerable<string> Target(ZipArchive archive, string relationsPart, string folder, string typeEnd)
    {
        if (archive.GetEntry(relationsPart) is not { } entry)
            yield break;
        using var reader = XmlReader.Create(entry.Open(), Settings);
        while (reader.Read())
        {
            if (reader.NodeType != XmlNodeType.Element || reader.LocalName != "Relationship"
                || reader.GetAttribute("TargetMode") == "External"
                || reader.GetAttribute("Type") is not { } type || !type.EndsWith(typeEnd, StringComparison.Ordinal)
                || reader.GetAttribute("Target") is not { } target)
            {
                continue;
            }
            yield return target.StartsWith('/') ? target[1..] : Normalized(folder + target);
        }
    }

    /// <summary>A path within the archive with its . and .. steps resolved.</summary>
    static string Normalized(string path)
    {
        var steps = new List<string>();
        foreach (string step in path.Split('/'))
        {
            if (step == "..")
            {
                if (steps.Count > 0)
                    steps.RemoveAt(steps.Count - 1);
            }
            else if (step is not ("." or ""))
            {
                steps.Add(step);
            }
        }
        return string.Join('/', steps);
    }

    static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true };

    const string Transitional = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    const string Strict = "http://purl.oclc.org/ooxml/wordprocessingml/main";
    const string Compatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";

    /// <summary>
    /// Appends a part's visible text: its text runs, tabs and breaks, each paragraph ending a line.
    /// Deleted text and field codes stand in elements of their own and are passed over, text that
    /// tracked changes moved elsewhere is read only at its new place, and of content given twice
    /// for older programs, the fallback is skipped.
    /// </summary>
    static void Paragraphs(ZipArchive archive, string part, StringBuilder text)
    {
        if (archive.GetEntry(part) is not { } entry)
            return;
        using var reader = XmlReader.Create(entry.Open(), Settings);
        reader.MoveToContent();
        while (!reader.EOF)
        {
            if (reader.NodeType == XmlNodeType.Element && reader.NamespaceURI == Compatibility && reader.LocalName == "Fallback")
            {
                reader.Skip();
                continue;
            }
            bool word = reader.NamespaceURI is Transitional or Strict;
            if (word && reader.NodeType == XmlNodeType.Element)
            {
                switch (reader.LocalName)
                {
                    // A paragraph's and a run's properties hold elements named like content, such
                    // as the tab stops, which are no text.
                    case "pPr" or "rPr" or "moveFrom":
                        reader.Skip();
                        continue;
                    case "p" when reader.IsEmptyElement:
                        text.Append('\n');
                        break;
                    case "t":
                        text.Append(reader.ReadElementContentAsString());
                        continue;
                    case "tab":
                        text.Append('\t');
                        break;
                    case "br" or "cr":
                        text.Append('\n');
                        break;
                    case "noBreakHyphen":
                        text.Append('-');
                        break;
                }
            }
            else if (word && reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "p")
            {
                text.Append('\n');
            }
            reader.Read();
        }
    }
}
