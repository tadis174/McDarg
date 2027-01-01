using System.ComponentModel;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>
/// The server instructions and the four prompts. Their texts stand in the skill files of the
/// package for the local clients, package/skills/&lt;name&gt;/SKILL.md, which the build embeds, so
/// that each text stands once in the repository; the server sends a file's body, below its front
/// matter. They stand word for word in docs/interface.md as well, except where this version of
/// McDarg departs from it, as a comment says. A prompt declares no arguments, since a client
/// splits arguments at spaces, while the model sees the whole line the user typed after the command.
/// </summary>
[McpServerPromptType]
internal sealed class Prompts
{
    public static readonly string Instructions = Skill("mcdarg");

    static readonly string TakeInText = Skill("take-in");
    static readonly string RecordText = Skill("record");
    static readonly string CheckPageText = Skill("check-page");
    static readonly string MaintainText = Skill("maintain");

    [McpServerPrompt(Name = "take_in")]
    [Description("Take in a source: record it and its origin, draw its statements and place them on pages.")]
    public static string TakeIn() => TakeInText;

    [McpServerPrompt(Name = "record")]
    [Description("Record what this conversation learned that is worth keeping.")]
    public static string Record() => RecordText;

    [McpServerPrompt(Name = "check_page")]
    [Description("Check a topic page as a whole: its statements at their sources, newer sources and its cut against the pages beside it.")]
    public static string CheckPage() => CheckPageText;

    [McpServerPrompt(Name = "maintain")]
    [Description("Work off the work that waits for a judgment.")]
    public static string Maintain() => MaintainText;

    /// <summary>
    /// The steps of the workflow with this name, as its prompt sends them, or null where none has it.
    /// A model reads them with the tool read, since only the user can start a prompt.
    /// </summary>
    public static string? Steps(string name) => name switch
    {
        "take_in" => TakeInText,
        "record" => RecordText,
        "check_page" => CheckPageText,
        "maintain" => MaintainText,
        _ => null,
    };

    /// <summary>
    /// The body of an embedded skill file: the text below its front matter and the one blank line
    /// after it, without the file's last line end. Line ends are read as LF whatever the checkout
    /// wrote.
    /// </summary>
    static string Skill(string name)
    {
        var assembly = typeof(Prompts).Assembly;
        // The build names each file by its folder below package/skills, with the separator of the
        // system the build ran on, which need not be the one the program runs on.
        string resource = assembly.GetManifestResourceNames().Single(r => r.Replace('\\', '/') == name + "/SKILL.md");
        using var stream = assembly.GetManifestResourceStream(resource)!;
        string text = new StreamReader(stream).ReadToEnd().ReplaceLineEndings("\n");
        const string fence = "---\n";
        if (!text.StartsWith(fence, StringComparison.Ordinal))
            throw new InvalidOperationException($"The skill file of {name} has no front matter.");
        int end = text.IndexOf("\n" + fence, fence.Length - 1, StringComparison.Ordinal);
        if (end < 0)
            throw new InvalidOperationException($"The front matter of the skill file of {name} has no end.");
        string body = text[(end + 1 + fence.Length)..];
        if (!body.StartsWith('\n') || body.StartsWith("\n\n", StringComparison.Ordinal))
            throw new InvalidOperationException($"The skill file of {name} needs exactly one blank line below its front matter.");
        return body.EndsWith('\n') ? body[1..^1] : body[1..];
    }
}
