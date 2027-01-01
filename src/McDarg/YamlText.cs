using YamlDotNet.Core;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>Reads YAML for every file McDarg keeps in it, so that a damaged text is always the file's fault.</summary>
internal static class YamlText
{
    /// <summary>
    /// The document <paramref name="text"/> holds, or none for comments alone. A text that is not valid
    /// YAML throws <see cref="FaultException"/>, and so does one that the library reads without a word
    /// although it is damaged: a blank text, one with a NUL character, at which the library ends the
    /// text, and one with a second document, which a caller reading the first would pass over.
    /// </summary>
    /// <param name="what">What the message calls the text, such as the front matter.</param>
    /// <param name="lineOffset">What turns a line of the text into a line of the file.</param>
    public static IList<YamlDocument> Read(string text, string what = "file", int lineOffset = 0)
    {
        if (string.IsNullOrWhiteSpace(text))
            throw new FaultException($"The {what} is empty.");
        int nul = text.IndexOf('\0');
        if (nul >= 0)
            throw new FaultException($"Line {text[..nul].ReplaceLineEndings("\n").Count(letter => letter == '\n') + 1 + lineOffset}: the {what} holds a NUL character, which a fault of the disk can leave and no text holds.");

        var yaml = new YamlStream();
        var parser = new Parser(new StringReader(text));
        try
        {
            yaml.Load(parser);
        }
        catch (YamlException e)
        {
            throw new FaultException($"Line {e.Start.Line + lineOffset}: the {what} is not valid YAML: {e.Message}");
        }
        // The library reports some damage with exceptions of other types, which name no line: an
        // InvalidOperationException for a bracket or brace left open before a further field, an
        // ArgumentException for an alias right after a quoted text. Every type is caught, since the
        // text alone decides whether it can be read, and one that passed would end the server.
        catch (Exception e)
        {
            // The last part read ends at the fault for an open bracket, but at the end of the fields
            // around it for a stray alias, which can lie behind the text's last line break.
            long line = Math.Min(parser.Current?.End.Line ?? 1, LastLine(text));
            throw new FaultException($"Line {line + lineOffset}: the {what} is not valid YAML: reading it broke off around this line, and the fault can stand well above it, such as a bracket or brace that is not closed or a * right after a quoted text. The YAML library says: {e.Message.ReplaceLineEndings(" ").TrimEnd('.')}.");
        }
        if (yaml.Documents.Count > 1)
            // An empty second document starts behind the last line break.
            throw new FaultException($"Line {Math.Min(yaml.Documents[1].RootNode.Start.Line, LastLine(text)) + lineOffset}: a second YAML document begins above or on this line, after a line --- or ..., where the {what} holds one alone.");
        return yaml.Documents;
    }

    /// <summary>The number of the last line that holds more than blanks.</summary>
    static long LastLine(string text) => text.ReplaceLineEndings("\n").TrimEnd().Count(letter => letter == '\n') + 1;
}
