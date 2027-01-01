using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>What the server offers its clients against docs/interface.md, which it is built from word for word.</summary>
public sealed partial class InterfaceTests(SharedServer shared) : IClassFixture<SharedServer>
{
    [Theory]
    [InlineData("search")]
    [InlineData("read")]
    [InlineData("write_statement")]
    [InlineData("classify")]
    [InlineData("write_page")]
    [InlineData("write_text")]
    [InlineData("write_source")]
    [InlineData("check_references")]
    [InlineData("write_origin")]
    [InlineData("write_tag")]
    [InlineData("write_term")]
    [InlineData("references")]
    [InlineData("waiting_work")]
    [InlineData("journal")]
    [InlineData("delete")]
    [InlineData("take_back")]
    [InlineData("tasks")]
    [InlineData("read_task")]
    [InlineData("write_task")]
    [InlineData("write_area")]
    public async Task A_tool_carries_the_description_and_parameters_of_the_interface(string name)
    {
        var (description, parameters) = Documented(name);
        await using var client = await McpCalls.ConnectAsync(shared.Server);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);
        var tool = Assert.Single(tools, candidate => candidate.Name == name).ProtocolTool;

        Assert.Equal(description, tool.Description);
        // Claude Code cuts the description of a tool loaded at a session's start at 4,096 characters, without a word.
        Assert.True(tool.Description!.Length < 4096, $"{name}'s description holds {tool.Description.Length:N0} characters, where fewer than 4,096 belong.");
        var properties = tool.InputSchema.GetProperty("properties");
        Assert.Equal(parameters.Select(parameter => parameter.Name).Order(), properties.EnumerateObject().Select(property => property.Name).Order());
        foreach (var (parameter, type, meaning) in parameters)
        {
            var property = properties.GetProperty(parameter);
            Assert.Equal(meaning, property.GetProperty("description").GetString());
            // A type that lists values, such as `origin`, `source` or `tag`, stands in the schema as
            // its values; a type such as identifier or `settings` lists none.
            if (ValueList().IsMatch(type))
            {
                string[] values = [.. Backticked().Matches(type).Select(match => match.Groups[1].Value)];
                Assert.Equal(values, property.GetProperty("enum").EnumerateArray().Where(value => value.ValueKind == JsonValueKind.String).Select(value => value.GetString()));
            }
        }
    }

    [Fact]
    public async Task The_writing_tools_keep_the_default_that_they_can_replace_or_remove()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(20, tools.Count);
        foreach (var tool in tools.Select(tool => tool.ProtocolTool).Where(tool => tool.Name.StartsWith("write_", StringComparison.Ordinal) || tool.Name is "check_references" or "classify" or "delete" or "take_back"))
        {
            Assert.NotEqual(true, tool.Annotations?.ReadOnlyHint);
            Assert.NotEqual(false, tool.Annotations?.DestructiveHint);
        }
    }

    [GeneratedRegex(@"^`[\w-]+`(, `[\w-]+`)*( or `[\w-]+`)?$")]
    private static partial Regex ValueList();

    [Fact]
    public async Task The_reading_tools_are_marked_as_reading_and_none_reaches_outside_the_store()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);

        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.NotEmpty(tools);
        foreach (var tool in tools.Select(tool => tool.ProtocolTool))
        {
            Assert.False(tool.Annotations?.OpenWorldHint ?? true, $"{tool.Name} does not say that it reaches nothing outside the store.");
            if (tool.Name is "search" or "read" or "references" or "waiting_work" or "journal" or "tasks" or "read_task")
                Assert.True(tool.Annotations?.ReadOnlyHint, $"{tool.Name} does not say that it only reads.");
        }
    }

    [Theory]
    [InlineData("2026-07-28")]
    [InlineData("2025-11-25")]
    public async Task The_server_sends_the_instructions_of_the_interface_to_clients_of_both_eras(string protocolVersion)
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server, protocolVersion);

        Assert.Equal(Block("## Server instructions"), client.ServerInstructions);
    }

    [Fact]
    public async Task The_four_prompts_carry_the_descriptions_and_texts_of_the_interface_and_declare_no_arguments()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);

        var prompts = await client.ListPromptsAsync(cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal(["check_page", "maintain", "record", "take_in"], prompts.Select(prompt => prompt.Name).Order(StringComparer.Ordinal));
        foreach (var prompt in prompts)
        {
            Assert.Equal(PromptDescription(prompt.Name), prompt.Description);
            Assert.Empty(prompt.ProtocolPrompt.Arguments ?? []);
            var result = await client.GetPromptAsync(prompt.Name, cancellationToken: TestContext.Current.CancellationToken);
            var message = Assert.Single(result.Messages);
            Assert.Equal(ModelContextProtocol.Protocol.Role.User, message.Role);
            Assert.Equal(Block($"### {prompt.Name}"), Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(message.Content).Text);
        }
    }

    [Fact]
    public async Task A_model_reads_a_workflows_steps_itself()
    {
        using var store = new TestStore();
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        foreach (string workflow in new[] { "take_in", "record", "check_page", "maintain" })
            Assert.Equal(Block($"### {workflow}"), await client.AnswerAsync("read", new() { ["id"] = workflow }));
    }

    [Fact]
    public async Task The_reference_describes_every_tool_with_its_parameters()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);
        var tools = await client.ListToolsAsync(cancellationToken: TestContext.Current.CancellationToken);

        string folder = typeof(InterfaceTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryFolder").Value!;
        string reference = File.ReadAllText(Path.Combine(folder, "docs", "reference.html"));
        // A tool's part runs from its heading to the next heading of the same or a higher level.
        var parts = ToolPart().Matches(reference).ToDictionary(match => match.Groups["tool"].Value, match => match.Groups["part"].Value);

        Assert.Equal(tools.Select(tool => tool.Name).Order(StringComparer.Ordinal), parts.Keys.Order(StringComparer.Ordinal));
        foreach (var tool in tools)
        {
            var taken = tool.JsonSchema.GetProperty("properties").EnumerateObject().Select(property => $"{tool.Name}: {property.Name}");
            var described = ParameterTerm().Matches(parts[tool.Name]).Select(match => $"{tool.Name}: {match.Groups["name"].Value}");
            Assert.Equal(taken.Order(StringComparer.Ordinal), described.Order(StringComparer.Ordinal));
        }
    }

    [GeneratedRegex("""<h3 id="tool-(?<tool>[a-z_]+)">(?<part>.*?)(?=<h[23][ >])""", RegexOptions.Singleline)]
    private static partial Regex ToolPart();

    [GeneratedRegex("""<dt><code>(?<name>[a-z_]+)</code>""")]
    private static partial Regex ParameterTerm();

    /// <summary>The lines of docs/interface.md, with LF line ends.</summary>
    static string[] Lines()
    {
        string folder = typeof(InterfaceTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryFolder").Value!;
        return File.ReadAllText(Path.Combine(folder, "docs", "interface.md")).Replace("\r\n", "\n").Split('\n');
    }

    /// <summary>The first block of text below a heading of docs/interface.md.</summary>
    static string Block(string heading)
    {
        string[] lines = Lines();
        int start = Array.IndexOf(lines, heading);
        Assert.True(start >= 0, $"docs/interface.md has no heading {heading}.");
        int opening = Array.IndexOf(lines, "```text", start);
        int closing = Array.IndexOf(lines, "```", opening + 1);
        return string.Join('\n', lines[(opening + 1)..closing]);
    }

    /// <summary>The description docs/interface.md gives a prompt, on its line below the prompt's heading.</summary>
    static string PromptDescription(string prompt)
    {
        string[] lines = Lines();
        int start = Array.IndexOf(lines, $"### {prompt}");
        return lines.Skip(start).First(line => line.StartsWith("Description: ", StringComparison.Ordinal))["Description: ".Length..];
    }

    [GeneratedRegex("`([^`]+)`")]
    private static partial Regex Backticked();

    /// <summary>A tool's description and its parameters with their types and meanings, as docs/interface.md gives them.</summary>
    static (string Description, List<(string Name, string Type, string Meaning)> Parameters) Documented(string tool)
    {
        string folder = typeof(InterfaceTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "RepositoryFolder").Value!;
        string[] lines = File.ReadAllText(Path.Combine(folder, "docs", "interface.md")).Replace("\r\n", "\n").Split('\n');

        int heading = Array.IndexOf(lines, $"### {tool}");
        Assert.True(heading >= 0, $"docs/interface.md has no section ### {tool}.");
        int opening = Array.IndexOf(lines, "```text", heading);
        int closing = Array.IndexOf(lines, "```", opening + 1);
        string description = string.Join('\n', lines[(opening + 1)..closing]);

        var parameters = new List<(string, string, string)>();
        int row = Array.FindIndex(lines, closing, line => line.StartsWith("| `", StringComparison.Ordinal));
        for (; row >= 0 && row < lines.Length && lines[row].StartsWith("| `", StringComparison.Ordinal); row++)
        {
            string[] cells = lines[row].Trim().Trim('|').Split('|').Select(cell => cell.Trim()).ToArray();
            parameters.Add((cells[0].Trim('`'), cells[1], cells[2]));
        }
        return (description, parameters);
    }
}
