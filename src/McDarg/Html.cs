using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;

namespace McDarg;

/// <summary>A piece of HTML that the web view built through <see cref="Html.Of"/>.</summary>
internal readonly record struct Markup(string Value)
{
    public static readonly Markup Empty = new("");

    public override string ToString() => Value;
}

/// <summary>
/// How the web view writes HTML. A text reaches a page only through <see cref="Of"/>, which encodes
/// every value set into its interpolated string, so that a text from the store, such as a mail,
/// never becomes markup: only the string's literal parts and pieces of <see cref="Markup"/> stand
/// as written. A value of a type the handler does not know, such as a date, fails to compile.
/// </summary>
internal static class Html
{
    // Letters of every script stay as they are; only what HTML reads as markup is encoded.
    static readonly HtmlEncoder Encoder = HtmlEncoder.Create(UnicodeRanges.All);

    public static Markup Of(ref HtmlHandler handler) => handler.Done();

    public static Markup Join(IEnumerable<Markup> pieces) => new(string.Concat(pieces.Select(piece => piece.Value)));

    public static string Encode(string text) => Encoder.Encode(text);
}

[InterpolatedStringHandler]
internal ref struct HtmlHandler
{
    readonly StringBuilder text;

    public HtmlHandler(int literalLength, int formattedCount) => text = new StringBuilder(literalLength + formattedCount * 16);

    public readonly void AppendLiteral(string literal) => text.Append(literal);

    public readonly void AppendFormatted(Markup markup) => text.Append(markup.Value);

    public readonly void AppendFormatted(IEnumerable<Markup> pieces)
    {
        foreach (var piece in pieces)
            text.Append(piece.Value);
    }

    public readonly void AppendFormatted(string? value) => text.Append(Html.Encode(value ?? ""));

    public readonly void AppendFormatted(int value) => text.Append(value.ToString(CultureInfo.InvariantCulture));

    public readonly void AppendFormatted(int value, string format) => text.Append(value.ToString(format, CultureInfo.InvariantCulture));

    public readonly void AppendFormatted(long value, string format) => text.Append(value.ToString(format, CultureInfo.InvariantCulture));

    public readonly Markup Done() => new(text.ToString());
}
