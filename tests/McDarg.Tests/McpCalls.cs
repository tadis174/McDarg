using System.Text.RegularExpressions;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace McDarg.Tests;

/// <summary>A client's calls to the server over MCP, as an AI client makes them.</summary>
public static partial class McpCalls
{
    /// <summary>The program the test client names, which the server records with every change.</summary>
    public const string Program = "mcdarg-tests/1.0";

    /// <summary>Connects as a client of <paramref name="protocolVersion"/>, by default the latest revision of MCP, at the common address or at <paramref name="address"/>, such as /mcp/copilot.</summary>
    public static async Task<McpClient> ConnectAsync(ServerProcess server, string protocolVersion = "2026-07-28", string? address = null)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = address is null ? server.Endpoint : new Uri(server.Endpoint, address),
            TransportMode = HttpTransportMode.StreamableHttp,
        });
        var options = new McpClientOptions
        {
            ProtocolVersion = protocolVersion,
            ClientInfo = new Implementation { Name = "mcdarg-tests", Version = "1.0" },
        };
        return await McpClient.CreateAsync(transport, options, cancellationToken: TestContext.Current.CancellationToken);
    }

    [GeneratedRegex(@"sealed ([0-9a-z]{17})")]
    private static partial Regex SealedValue();

    /// <summary>The sealed value an answer gives for <paramref name="id"/>, or else the first it gives.</summary>
    public static string Sealed(string answer, string? id = null)
    {
        if (id is not null)
        {
            var match = Regex.Match(answer, $@"{Regex.Escape(id)}\b[^\n]*?sealed ([0-9a-z]{{17}})");
            Assert.True(match.Success, $"The answer gives no sealed value for {id}: {answer}");
            return match.Groups[1].Value;
        }
        var first = SealedValue().Match(answer);
        Assert.True(first.Success, $"The answer gives no sealed value: {answer}");
        return first.Groups[1].Value;
    }

    /// <summary>The identifier an answer of a writing tool opens with.</summary>
    public static string Id(string answer) => answer[..answer.IndexOf(' ')];

    /// <summary>Calls the tool and returns the text of its answer and whether it is marked as an error.</summary>
    public static async Task<(string Text, bool IsError)> CallAsync(this McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var result = await client.CallToolAsync(tool, arguments, cancellationToken: TestContext.Current.CancellationToken);
        return (string.Join("\n", result.Content.OfType<TextContentBlock>().Select(block => block.Text)), result.IsError == true);
    }

    /// <summary>Calls the tool and returns the text of its answer, which must not be marked as an error.</summary>
    public static async Task<string> AnswerAsync(this McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var (text, isError) = await client.CallAsync(tool, arguments);
        Assert.False(isError, $"The tool refused: {text}");
        return text;
    }

    /// <summary>Calls the tool and returns the text of its refusal, which must be marked as an error.</summary>
    public static async Task<string> RefusalAsync(this McpClient client, string tool, Dictionary<string, object?> arguments)
    {
        var (text, isError) = await client.CallAsync(tool, arguments);
        Assert.True(isError, $"The tool answered without refusing: {text}");
        return text;
    }
}
