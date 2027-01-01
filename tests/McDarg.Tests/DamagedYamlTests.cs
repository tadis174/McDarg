namespace McDarg.Tests;

/// <summary>
/// Damage of a file's YAML that the YAML library reports with an exception of another type than its
/// own: each file so damaged is reported as faulty like any other, and the server starts without it.
/// </summary>
public sealed class DamagedYamlTests : IDisposable
{
    /// <summary>A bracket left open before a further field.</summary>
    public const string OpenBracket = "broken: [\nmore: 1\n";

    /// <summary>An alias right after a quoted text.</summary>
    public const string StrayAlias = "plain: 'x '*'quoted'''\n";

    const string Fault = "is not valid YAML: reading it broke off around this line, and the fault can stand well above it, such as a bracket or brace that is not closed or a * right after a quoted text. The YAML library says: ";

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    [Theory]
    [InlineData(OpenBracket)]
    [InlineData(StrayAlias)]
    public async Task A_damaged_page_and_damaged_counts_are_reported_and_the_rest_is_served(string damage)
    {
        store.Statement("stm-a1b2c3d4", "A string in single quotes keeps a dollar sign as written.")
            .Write("pages/pg-q2w3e4r5.md", $"---\ntitle: A page\ndescription: A damaged page.\nbuilt: {TestStore.Judged()}\n{damage}---\nIts introduction.\n")
            .Write("reads.yaml", damage)
            .Write("history.yaml", damage);

        await using var server = await ServerProcess.StartAsync(store.Folder, setupFiles: new Dictionary<string, string> { ["searches.yaml"] = damage });
        await using var client = await McpCalls.ConnectAsync(server);

        string reports = await client.AnswerAsync("waiting_work", new() { ["work"] = "report" });
        Assert.StartsWith("1 report,", reports);
        Assert.Contains("pg-q2w3e4r5", reports);
        Assert.Contains($"Line 5: the front matter {Fault}", reports);
        Assert.Contains("A string in single quotes keeps a dollar sign as written.", await client.AnswerAsync("read", new() { ["id"] = "stm-a1b2c3d4" }));

        string log = server.Log;
        Assert.Contains($"reads.yaml could not be read, so the reads since each entry's check count anew: Line 1: the file {Fault}", log);
        Assert.Contains($"history.yaml could not be read, so the history of the header's figures starts anew: Line 1: the file {Fault}", log);
        Assert.Contains($"searches.yaml could not be read, so the numbers on today's searches count anew: Line 1: the file {Fault}", log);
    }

    [Theory]
    [InlineData("", "The file is empty.")]
    [InlineData("# Counts\n\0\0\0\0", "Line 2: the file holds a NUL character, which a fault of the disk can leave and no text holds.")]
    [InlineData("# Counts\n--- {}\n--- {}\n", "Line 3: a second YAML document begins above or on this line, after a line --- or ..., where the file holds one alone.")]
    public async Task Counts_damaged_without_a_fault_of_their_YAML_are_named_in_the_log(string damage, string reason)
    {
        store.Write("reads.yaml", damage).Write("history.yaml", damage);

        await using var server = await ServerProcess.StartAsync(store.Folder, setupFiles: new Dictionary<string, string> { ["searches.yaml"] = damage });

        string log = server.Log;
        Assert.Contains($"reads.yaml could not be read, so the reads since each entry's check count anew: {reason}", log);
        Assert.Contains($"history.yaml could not be read, so the history of the header's figures starts anew: {reason}", log);
        Assert.Contains($"searches.yaml could not be read, so the numbers on today's searches count anew: {reason}", log);
    }

    [Theory]
    [InlineData(OpenBracket, 1)]
    [InlineData(StrayAlias, 1)]
    [InlineData(StrayAlias + "b: 1\nc: 2\n", 3)]
    public async Task Damaged_settings_leave_the_starting_values_and_are_reported(string damage, int line)
    {
        store.Write("settings.yaml", damage);

        await using var server = await ServerProcess.StartAsync(store.Folder);

        string report = server.Log.Split('\n').Single(entry => entry.Contains("Reported on settings.yaml: "));
        Assert.Contains($"Reported on settings.yaml: Line {line}: the file {Fault}", report);
        Assert.Contains(". The starting values apply.", report);
        Assert.Equal(damage, File.ReadAllText(Path.Combine(store.Folder, "settings.yaml")));
    }
}
