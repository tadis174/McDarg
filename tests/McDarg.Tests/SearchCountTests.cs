using System.Globalization;
using System.Net;

namespace McDarg.Tests;

/// <summary>
/// The numbers on the searches with words, from the tool search in the form for use and from the
/// web view's search, which the server keeps in searches.yaml beside its log and writes into its
/// log once a day in UTC has ended.
/// </summary>
public sealed class SearchCountTests : IDisposable
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    readonly TestStore folder = new();

    public void Dispose() => folder.Dispose();

    static string Today => DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Starts the program with a setup folder that holds <paramref name="numbers"/> as its searches.yaml.</summary>
    Task<ServerProcess> StartWithNumbersAsync(string numbers) =>
        ServerProcess.StartAsync(folder.Folder, setupFiles: new Dictionary<string, string> { ["searches.yaml"] = numbers });

    /// <summary>The text of searches.yaml once it holds <paramref name="expected"/>, which has to come within <paramref name="patience"/>.</summary>
    static async Task<string> NumbersHolding(ServerProcess server, string expected, TimeSpan patience)
    {
        string path = Path.Combine(server.SetupFolder, "searches.yaml");
        var deadline = DateTime.UtcNow + patience;
        string text = "";
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                text = File.Exists(path) ? File.ReadAllText(path) : "";
            }
            catch (IOException)
            {
                // The server may be replacing the file at this moment.
            }
            if (text.Contains(expected, StringComparison.Ordinal))
                return text;
            await Task.Delay(500, TestContext.Current.CancellationToken);
        }
        Assert.Fail($"searches.yaml did not hold {expected.Replace("\n", " ")} within {patience.TotalSeconds} s: {(text.Length == 0 ? "no file" : text)}");
        return "";
    }

    async Task VisitSearch(ServerProcess server, string query, string? site = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{server.Port}/search?q={Uri.EscapeDataString(query)}");
        if (site is not null)
            request.Headers.Add("Sec-Fetch-Site", site);
        using var response = await Http.SendAsync(request, TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task The_server_keeps_the_day_s_numbers_on_searches_in_a_file_without_the_words_searched_for()
    {
        folder
            .Write("terms/trm-m8q3x6tp.md", $"---\nname: MCP\nnames: [Model Context Protocol]\ndescribed: {TestStore.Judged()}\n---\nThe protocol through which AI programs use the tools and data of other programs.\n")
            .Statement("stm-a1b2c3d4", "The official MCP C# SDK serves clients on one endpoint.")
            .Statement("stm-p3q4r5s6", "The Model Context Protocol names its revisions by date.");
        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        // Widened, with the SDK's statement found only through MCP.
        Assert.StartsWith("3 hits; also searched for MCP, ", await client.AnswerAsync("search", new() { ["words"] = "Model Context Protocol" }));
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "zeppelin" }));
        // A search in the full form, which a model runs while it writes or checks, counts nothing,
        // so that a search for a duplicate that comes back empty adds no empty search.
        Assert.Equal("0 hits", await client.AnswerAsync("search", new() { ["words"] = "airship", ["full"] = true }));
        Assert.StartsWith("1 hit\n", await client.AnswerAsync("search", new() { ["words"] = "revisions", ["full"] = true }));
        // Widened in the web view, with the statement on revisions found only through the long form.
        await VisitSearch(server, "MCP");
        // A search that another site's page asked for counts nothing, and neither does a listing without words.
        await VisitSearch(server, "MCP", "cross-site");
        await client.AnswerAsync("search", new() { ["kind"] = "term" });
        // A search that goes on behind an entry was counted at its first call.
        Assert.StartsWith("3 hits; ", await client.AnswerAsync("search", new() { ["words"] = "Model Context Protocol", ["after"] = "stm-a1b2c3d4" }));

        string numbers = await NumbersHolding(server, "searches: 3\n", TimeSpan.FromSeconds(75));
        Assert.Contains($"\nday: {Today}\nsearches: 3\nempty: 1\nwidened: 2\nonly-through-terms: 2\n", numbers);
        // Neither the file nor the log names a word searched for.
        Assert.DoesNotContain("zeppelin", numbers + server.Log);
        Assert.DoesNotContain("airship", numbers + server.Log);
        Assert.DoesNotContain("revisions", numbers + server.Log);
    }

    [Fact]
    public async Task The_numbers_of_a_day_that_ended_while_the_server_was_off_reach_the_log_at_its_next_start()
    {
        await using var server = await StartWithNumbersAsync("day: 2026-12-01\nsearches: 4\nempty: 1\nwidened: 2\nonly-through-terms: 3\n");

        Assert.Contains("Searches on 2026-12-01 in UTC: 4 with words, 1 came back empty, 2 widened by a term, 3 hits found only through a term's other names.\n", server.Log);
        // The new day counts from zero, kept in the file at once, so that no later start writes the ended day's line again.
        string numbers = File.ReadAllText(Path.Combine(server.SetupFolder, "searches.yaml"));
        Assert.Contains($"\nday: {Today}\nsearches: 0\nempty: 0\nwidened: 0\nonly-through-terms: 0\n", numbers);
    }

    [Fact]
    public async Task A_faulty_file_of_numbers_goes_into_the_log_and_the_numbers_count_anew()
    {
        await using var server = await StartWithNumbersAsync("day: 2026-12-01\nsearches: many\n");

        Assert.Contains("searches.yaml could not be read, so the numbers on today's searches count anew: Line 2: searches is many, where a whole number from 0 on belongs.\n", server.Log);
        Assert.DoesNotContain("Searches on 2026-12-01", server.Log);
    }
}
