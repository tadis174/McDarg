using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>A client that writes entries as claude-opus-5-5, with shortcuts for the entries a test builds on.</summary>
public sealed partial class Writer(McpClient client, string folder)
{
    public const string Model = "claude-opus-5-5";
    public const string Sealed = "[0-9a-z]{17}";
    public const string Change = @"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z(-\d+)?";

    public McpClient Client => client;

    /// <summary>Calls a writing tool as claude-opus-5-5 and returns its answer, which must not be a refusal.</summary>
    public Task<string> Write(string tool, Dictionary<string, object?> arguments)
    {
        arguments.TryAdd("model", Model);
        return client.AnswerAsync(tool, arguments);
    }

    /// <summary>Calls a writing tool as claude-opus-5-5 and returns its refusal.</summary>
    public Task<string> Refused(string tool, Dictionary<string, object?> arguments)
    {
        arguments.TryAdd("model", Model);
        return client.RefusalAsync(tool, arguments);
    }

    public Task<string> Read(string id) => client.AnswerAsync("read", new() { ["id"] = id });

    public Task<string> Full(string id) => client.AnswerAsync("read", new() { ["id"] = id, ["full"] = true });

    public async Task<string> SealedOf(string id) => McpCalls.Sealed(await Full(id), id);

    /// <summary>The text of a file in the data folder.</summary>
    public string File(string path) => System.IO.File.ReadAllText(Path.Combine(folder, path));

    public bool Exists(string path) => System.IO.File.Exists(Path.Combine(folder, path));

    /// <summary>The name of the change an answer of delete or take_back closes with.</summary>
    public static string ChangeOf(string answer) => Assert.Single(ChangeLine().Matches(answer)).Groups[1].Value;

    [GeneratedRegex(@"\nChange (\S+)$")]
    private static partial Regex ChangeLine();

    public async Task<(string Id, string Sealed)> Tag(string name)
    {
        string answer = await Write("write_tag", new() { ["name"] = name, ["description"] = $"Knowledge about {name}." });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer));
    }

    public async Task<(string Id, string Sealed)> Origin(string title, string rating = "untested")
    {
        string answer = await Write("write_origin", new() { ["title"] = title, ["rating"] = rating });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer));
    }

    public async Task<(string Id, string Sealed)> Reference(string title, string? origin = null, char digit = '1')
    {
        string answer = await Write("write_source", new()
        {
            ["title"] = title,
            ["location"] = $"https://example.org/{title.Replace(' ', '-')}",
            ["fingerprint"] = "sha256:" + new string(digit, 64),
            ["origin"] = origin,
        });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer));
    }

    public async Task<(string Id, string Sealed)> TextCopy(string title, string content, string? origin = null, string? partOf = null, string? path = null)
    {
        string answer = await Write("write_source", new()
        {
            ["title"] = title,
            ["media_type"] = "text/plain",
            ["content"] = content,
            ["origin"] = origin,
            ["part_of"] = partOf,
            ["path"] = path,
        });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer));
    }

    /// <summary>A statement with its evidence, assessed as probable unless <paramref name="trust"/> says otherwise.</summary>
    public async Task<(string Id, string Sealed)> Statement(string text, object[]? evidence = null, string? trust = "probable", string? section = null, string[]? tags = null)
    {
        string answer = await Write("write_statement", new()
        {
            ["text"] = text,
            ["evidence"] = evidence,
            ["trust"] = trust,
            ["tags"] = tags,
            ["place"] = section is null ? null : new Dictionary<string, object?> { ["section"] = section },
        });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer, McpCalls.Id(answer)));
    }

    /// <summary>A page with sections of the headings given, each by its heading's identifier.</summary>
    public async Task<(string Id, Dictionary<string, string> Sections)> Page(string title, params string[] headings)
    {
        string answer = await Write("write_page", new()
        {
            ["title"] = title,
            ["description"] = $"What {title} covers.",
            ["sections"] = headings.Select(heading => new Dictionary<string, object?> { ["heading"] = heading }).ToArray(),
        });
        var sections = NewSection().Matches(answer).ToDictionary(match => match.Groups["heading"].Value, match => match.Groups["id"].Value);
        return (McpCalls.Id(answer), sections);
    }

    [GeneratedRegex(@"New section (?<heading>.+) \((?<id>sec-[0-9a-hjkmnp-tv-z]{8})\)")]
    private static partial Regex NewSection();

    public static object Supports(string id, string sealedValue, string derivation = "stated") =>
        new Dictionary<string, object?> { ["id"] = id, ["sealed"] = sealedValue, ["derivation"] = derivation, ["relation"] = "supports" };

    public static object Contradicts(string id, string sealedValue, string derivation = "stated") =>
        new Dictionary<string, object?> { ["id"] = id, ["sealed"] = sealedValue, ["derivation"] = derivation, ["relation"] = "contradicts" };
}
