using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using MimeKit;
using MimeKit.Text;

namespace McDarg;

/// <summary>
/// The text of a mail kept as it was sent, an .eml file, whose parts the MimeKit library decodes:
/// its sender, recipients, date and subject, its body, and then each attachment after a line that
/// names it, with the text of a PDF, a .docx, a text file or a mail and, for any other file or one
/// whose text cannot be read, the reason there is none.
/// </summary>
internal static partial class MailText
{
    // A mail can carry another as an attachment, and so on. Each level takes room on the stack,
    // whose overflow no handler catches, so deeper ones are named without being read.
    const int DeepestMail = 10;

    // The parser cuts the nesting of a mail's parts at the same place for the same reason. A long
    // list of recipients is one header, which the parser's own limit of 32 KB would refuse.
    static readonly ParserOptions Options = new() { MaxMimeDepth = 50, MaxHeaderLength = 1_000_000 };

    // The attachments of a mail can unpack to far more than the mail holds; one that takes the text
    // beyond this many characters is named without its text rather than filling the memory.
    const int LongestText = 100_000_000;

    static MailText() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>
    /// The mail's text without the words this class writes, such as Subject: or why an attachment
    /// has no text, of whose line the file's name stays. Search leaves them out, so that a search
    /// for subject or attachment does not find every mail, and so that these English words do not
    /// make a German mail pass for an English one.
    /// </summary>
    internal static string WithoutLabels(string text) => Label().Replace(AttachmentLine().Replace(text, "$1"), "");

    [GeneratedRegex(@"^(?:From: |To: |Cc: |Date: |Subject: |\[mail attached\]$)", RegexOptions.Multiline)]
    private static partial Regex Label();

    [GeneratedRegex(@"^\[attachment (?:(.*), )?[^\s,/]+/[^\s,/\]]+(?:, not read: .*)?\]$", RegexOptions.Multiline)]
    private static partial Regex AttachmentLine();

    /// <summary>
    /// The text of the mail, or null where the bytes are no mail, such as text handed over under a
    /// mail's type, which holds none of a mail's headers. Line breaks before the first header,
    /// which would end the headers before they begin, are passed over.
    /// </summary>
    internal static string? Of(byte[] bytes) => Of(bytes, 0);

    static string? Of(byte[] bytes, int depth)
    {
        MimeMessage message;
        int start = 0;
        while (start < bytes.Length && bytes[start] is (byte)'\r' or (byte)'\n')
            start++;
        try
        {
            message = MimeMessage.Load(Options, new MemoryStream(bytes, start, bytes.Length - start));
        }
        catch (FormatException)
        {
            return null;
        }
        using (message)
        {
            if (!message.Headers.Contains(HeaderId.From) && !message.Headers.Contains(HeaderId.Date) && !message.Headers.Contains(HeaderId.Subject))
                return null;
            var text = new StringBuilder();
            Append(text, message, depth);
            return text.ToString();
        }
    }

    static void Append(StringBuilder text, MimeMessage message, int depth)
    {
        Line(text, "From", message.From.ToString());
        Line(text, "To", message.To.ToString());
        Line(text, "Cc", message.Cc.ToString());
        if (message.Headers.Contains(HeaderId.Date) && message.Date != DateTimeOffset.MinValue)
            Line(text, "Date", message.Date.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture));
        Line(text, "Subject", message.Subject);
        var attachments = new List<MimeEntity>();
        string body = message.Body is null ? "" : Body(message.Body, attachments).Trim();
        if (body.Length > 0)
            text.Append('\n').Append(body).Append('\n');
        foreach (var attachment in attachments)
        {
            int before = text.Length;
            Attached(text, attachment, depth);
            if (text.Length > LongestText)
            {
                text.Length = before;
                text.Append($"\n[attachment {Named(attachment)}, not read: with it the mail's text would pass {LongestText / 1_000_000} million characters]\n");
            }
        }
    }

    static void Line(StringBuilder text, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
            text.Append(label).Append(": ").Append(string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))).Append('\n');
    }

    /// <summary>The text a reader of the mail sees in it, from the parts that are no attachments, which go into the list.</summary>
    static string Body(MimeEntity entity, List<MimeEntity> attachments)
    {
        switch (entity)
        {
            case MultipartAlternative alternatives:
                // The same text in several forms, of which the plain one is read unless another
                // holds more than twice as much, since some senders fill the plain form with no
                // more than a hint that the mail needs an HTML viewer. Some mail programs put
                // attachments into one of the forms, so the files of each form are listed.
                string chosen = "";
                foreach (var form in alternatives.OrderBy(form => form is TextPart { IsPlain: true } ? 0 : 1))
                {
                    string read = Body(form, attachments).Trim();
                    if (read.Length > 2 * chosen.Length)
                        chosen = read;
                }
                return chosen;
            case Multipart parts:
                return string.Join('\n', parts.Select(part => Body(part, attachments)).Where(read => !string.IsNullOrWhiteSpace(read)));
            case TextPart part when !part.IsAttachment && string.IsNullOrEmpty(part.FileName):
                return Plain(part);
            default:
                attachments.Add(entity);
                return "";
        }
    }

    /// <summary>A text part in the character set it names, an HTML one as the text it shows, with \n as the line break.</summary>
    static string Plain(TextPart part) => (part.IsHtml ? FromHtml(part.Text) : part.Text).ReplaceLineEndings("\n");

    /// <summary>The text an HTML text shows, or the HTML itself where it passes the converter's limits on size and nesting.</summary>
    static string FromHtml(string html)
    {
        try
        {
            return new HtmlToText().Convert(html);
        }
        catch (FormatException)
        {
            return html;
        }
    }

    static void Attached(StringBuilder text, MimeEntity attachment, int depth)
    {
        text.Append('\n');
        if (attachment is MessagePart { Message: { } forwarded })
        {
            if (depth + 1 >= DeepestMail)
            {
                text.Append("[attachment, message/rfc822, not read: it lies too deep in mails attached to mails]\n");
                return;
            }
            text.Append("[mail attached]\n");
            Append(text, forwarded, depth + 1);
            return;
        }
        var (read, reason) = Read(attachment, TypeOf(attachment.ContentType.MimeType.ToLowerInvariant(), (attachment as MimePart)?.FileName), depth);
        text.Append($"[attachment {Named(attachment)}{(read is null ? $", not read: {reason}" : "")}]\n");
        if (read is not null)
            text.Append(read.Trim()).Append('\n');
    }

    /// <summary>An attachment's file name, where it has one, and its type, as the mail gives them.</summary>
    static string Named(MimeEntity attachment)
    {
        string type = attachment.ContentType.MimeType.ToLowerInvariant();
        return attachment is MimePart { FileName: { } file } && !string.IsNullOrWhiteSpace(file)
            ? $"{string.Join(' ', file.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))}, {type}"
            : type;
    }

    /// <summary>
    /// The type of an attached file: the one the mail names or, where that says only that it is a
    /// file, as many mail programs do, the one its name's ending stands for.
    /// </summary>
    static string TypeOf(string type, string? file) => type is not ("application/octet-stream" or "application/x-zip-compressed" or "application/zip") ? type
        : Path.GetExtension(file ?? "").ToLowerInvariant() switch
        {
            ".pdf" => CopyText.Pdf,
            ".docx" => CopyText.Docx,
            ".eml" => CopyText.Mail,
            ".txt" or ".md" or ".csv" or ".log" => "text/plain",
            ".htm" or ".html" => "text/html",
            ".json" => "application/json",
            ".xml" => "application/xml",
            _ => type,
        };

    static (string? Text, string? Reason) Read(MimeEntity attachment, string type, int depth)
    {
        if (attachment is TextPart part)
            return (Plain(part), null);
        if (attachment is not MimePart { Content: { } content })
            return (null, "it holds no content");
        if (!ReadTool.IsText(type) && !CopyText.IsDocument(type))
            return (null, "McDarg reads no text from this type");
        using var decoded = new MemoryStream();
        content.DecodeTo(decoded);
        byte[] bytes = decoded.ToArray();
        if (type == CopyText.Mail)
        {
            return depth + 1 >= DeepestMail ? (null, "it lies too deep in mails attached to mails")
                : Of(bytes, depth + 1) is { } mail ? (mail, null)
                : (null, "it is no mail");
        }
        var (text, reason) = CopyText.Of(bytes, type);
        if (text is not null && type == "text/html")
            text = FromHtml(text);
        return (text?.ReplaceLineEndings("\n"), reason);
    }
}
