using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// The package for the local clients in package/: its skill files hold the texts the server sends,
/// and its manifest and the marketplace file name it as clients read it.
/// </summary>
public sealed partial class PackageTests(SharedServer shared) : IClassFixture<SharedServer>
{
    static readonly Dictionary<string, string> PromptSkills = new()
    {
        ["take_in"] = "take-in",
        ["record"] = "record",
        ["check_page"] = "check-page",
        ["maintain"] = "maintain",
    };

    [Fact]
    public async Task The_server_sends_the_instructions_and_each_prompt_as_its_skill_file_holds_it()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);

        Assert.Equal(SkillBody("mcdarg"), client.ServerInstructions);
        // Claude Code cuts server instructions at 4,096 characters, without a word.
        Assert.True(client.ServerInstructions!.Length < 4096, $"The server instructions hold {client.ServerInstructions.Length:N0} characters, where fewer than 4,096 belong.");
        foreach (var (prompt, skill) in PromptSkills)
        {
            var result = await client.GetPromptAsync(prompt, cancellationToken: TestContext.Current.CancellationToken);
            var message = Assert.Single(result.Messages);
            Assert.Equal(SkillBody(skill), Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(message.Content).Text);
        }
    }

    [Fact]
    public void The_server_code_holds_none_of_the_texts()
    {
        string[] code = Directory.GetFiles(Path.Combine(Repository(), "src", "McDarg"), "*.cs", SearchOption.AllDirectories)
            .Select(File.ReadAllText).ToArray();
        foreach (string skill in SkillNames())
        {
            // A text's first line is long enough that no other text of the code repeats it.
            string firstLine = SkillBody(skill).Split('\n')[0];
            Assert.DoesNotContain(code, file => file.Contains(firstLine, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task The_package_and_its_marketplace_name_the_server_version_and_five_skills_by_their_folders()
    {
        await using var client = await McpCalls.ConnectAsync(shared.Server);
        string version = client.ServerInfo!.Version;

        using var manifest = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository(), "package", "plugin.json")));
        Assert.Equal("https://agent-plugins.org/schemas/1.0.0/plugin.schema.json", manifest.RootElement.GetProperty("$schema").GetString());
        Assert.Equal("mcdarg", manifest.RootElement.GetProperty("name").GetString());
        Assert.Equal(version, manifest.RootElement.GetProperty("version").GetString());
        Assert.False(File.Exists(Path.Combine(Repository(), "package", "mcp.json")), "The package declares no MCP server.");

        using var marketplace = JsonDocument.Parse(File.ReadAllText(Path.Combine(Repository(), ".github", "plugin", "marketplace.json")));
        var entry = Assert.Single(marketplace.RootElement.GetProperty("plugins").EnumerateArray());
        Assert.Equal("mcdarg", entry.GetProperty("name").GetString());
        Assert.Equal("./package", entry.GetProperty("source").GetString());
        Assert.Equal(version, entry.GetProperty("version").GetString());

        Assert.Equal(["check-page", "maintain", "mcdarg", "record", "take-in"], SkillNames().Order(StringComparer.Ordinal));
        foreach (string skill in SkillNames())
        {
            var (name, description) = FrontMatter(skill);
            Assert.Equal(skill, name);
            Assert.Matches(SkillName(), name);
            Assert.InRange(description.Length, 1, 1024);
        }
    }

    static string Repository() => typeof(PackageTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "RepositoryFolder").Value!;

    static string[] SkillNames() => Directory.GetDirectories(Path.Combine(Repository(), "package", "skills"))
        .Select(Path.GetFileName).ToArray()!;

    static string SkillFile(string skill) =>
        File.ReadAllText(Path.Combine(Repository(), "package", "skills", skill, "SKILL.md")).Replace("\r\n", "\n");

    /// <summary>A skill file's body: below the front matter and the blank line after it, without the last line end.</summary>
    static string SkillBody(string skill)
    {
        string text = SkillFile(skill);
        Assert.StartsWith("---\n", text);
        int end = text.IndexOf("\n---\n", 3, StringComparison.Ordinal);
        Assert.True(end > 0, $"The skill file of {skill} has no end of its front matter.");
        string body = text[(end + 5)..];
        Assert.StartsWith("\n", body);
        Assert.EndsWith("\n", body);
        return body[1..^1];
    }

    /// <summary>The name and description of a skill file's front matter, a description in double quotes read as JSON.</summary>
    static (string Name, string Description) FrontMatter(string skill)
    {
        string text = SkillFile(skill);
        string[] lines = text[4..text.IndexOf("\n---\n", 3, StringComparison.Ordinal)].Split('\n');
        string name = lines.Single(line => line.StartsWith("name: ", StringComparison.Ordinal))["name: ".Length..];
        string value = lines.Single(line => line.StartsWith("description: ", StringComparison.Ordinal))["description: ".Length..];
        string description = value.StartsWith('"') ? JsonSerializer.Deserialize<string>(value)! : value;
        return (name, description);
    }

    // The Agent Skills specification: lowercase letters, digits and single hyphens, neither first nor last.
    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SkillName();
}
