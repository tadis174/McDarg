using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;

namespace McDarg;

/// <summary>
/// The diagrams of reading texts: SVG that the web view shows as an image and serves with a policy
/// that runs no script. The server takes only a plain drawing: elements of shapes, text, groups,
/// markers and gradients; no script, no element that embeds other content, no handler of events,
/// no link that leaves the drawing and no style sheet, so that even a diagram opened at its own
/// address can neither run code nor load anything. Each element may name the statements it rests
/// on in data-statements, identifiers separated by spaces or commas.
/// </summary>
internal static partial class Diagrams
{
    public const int Largest = 100_000;

    const string SvgNamespace = "http://www.w3.org/2000/svg";

    static readonly HashSet<string> Elements = new(StringComparer.Ordinal)
    {
        "svg", "g", "defs", "title", "desc", "rect", "circle", "ellipse", "line", "polyline", "polygon", "path",
        "text", "tspan", "marker", "linearGradient", "radialGradient", "stop", "clipPath", "mask", "pattern", "symbol", "use",
    };

    [GeneratedRegex(@"url\(\s*(?!['""]?#)", RegexOptions.IgnoreCase)]
    private static partial Regex OutsideUrl();

    [GeneratedRegex(@"^stm-[0-9a-hjkmnp-tv-z]{8}\z")]
    private static partial Regex StatementId();

    /// <summary>
    /// The width a diagram is drawn for, in pixels, from its viewBox, or null where it gives a
    /// width of its own or no viewBox. A browser stretches an image without a width over the whole
    /// page, and the labels of a small drawing would then stand twice as large as the text.
    /// </summary>
    public static int? WidthOf(string svg)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(svg), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            if (reader.MoveToContent() != XmlNodeType.Element || reader.GetAttribute("width") is not null)
                return null;
            var box = (reader.GetAttribute("viewBox") ?? "").Split([' ', ',', '\t', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries);
            return box.Length == 4 && double.TryParse(box[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double width) && width is >= 1 and <= 10_000
                ? (int)Math.Round(width)
                : null;
        }
        catch (XmlException)
        {
            return null;
        }
    }

    /// <summary>
    /// The statements a diagram names in its data-statements, in the order they first appear, or
    /// the problem that keeps the diagram out.
    /// </summary>
    public static (List<string> Statements, string? Problem) Check(string svg)
    {
        var statements = new List<string>();
        if (svg.Length > Largest)
            return (statements, $"diagram holds {svg.Length:N0} characters, more than the {Largest:N0} a diagram may take.");
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true, IgnoreProcessingInstructions = false };
        bool root = true;
        try
        {
            using var reader = XmlReader.Create(new StringReader(svg), settings);
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.ProcessingInstruction)
                    return (statements, "diagram holds a processing instruction, such as a style sheet's, which a diagram does without.");
                if (reader.NodeType != XmlNodeType.Element)
                    continue;
                if (root && (reader.LocalName != "svg" || reader.NamespaceURI != SvgNamespace))
                    return (statements, $"diagram opens with <{reader.Name}>, where an <svg> element in the namespace {SvgNamespace} belongs.");
                root = false;
                if (reader.NamespaceURI != SvgNamespace || !Elements.Contains(reader.LocalName))
                    return (statements, $"diagram holds <{reader.Name}>, which a diagram may not hold; it takes shapes, text, groups, markers and gradients alone, and no script, image, link or style sheet.");
                for (bool more = reader.MoveToFirstAttribute(); more; more = reader.MoveToNextAttribute())
                {
                    string name = reader.LocalName;
                    if (name.StartsWith("on", StringComparison.OrdinalIgnoreCase))
                        return (statements, $"diagram holds the attribute {reader.Name}, a handler of events, which a diagram may not hold.");
                    if (name == "href" && !reader.Value.StartsWith('#'))
                        return (statements, $"diagram holds {reader.Name}=\"{reader.Value}\", which leaves the drawing; a diagram links only within itself, such as #arrow.");
                    if (OutsideUrl().IsMatch(reader.Value))
                        return (statements, $"diagram holds {reader.Name} with a url() that leaves the drawing; a diagram names only its own parts, such as url(#arrow).");
                    if (name == "data-statements")
                    {
                        foreach (string id in reader.Value.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
                        {
                            if (!StatementId().IsMatch(id))
                                return (statements, $"diagram's data-statements holds {id}, where a statement's identifier belongs, such as stm-3fq8wz2k.");
                            if (!statements.Contains(id))
                                statements.Add(id);
                        }
                    }
                }
                reader.MoveToElement();
            }
        }
        catch (XmlException e)
        {
            return (statements, $"diagram is no well-formed XML: {e.Message}");
        }
        if (root)
            return (statements, "diagram is empty, where an <svg> element belongs.");
        if (statements.Count == 0)
            return (statements, "diagram names no statement: give each label and arrow the statements it rests on in data-statements, such as data-statements=\"stm-3fq8wz2k stm-h7m2p4xa\".");
        return (statements, null);
    }
}
