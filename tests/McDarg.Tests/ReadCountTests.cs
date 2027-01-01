using System.Net;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;

namespace McDarg.Tests;

/// <summary>
/// What the server counts as a read of a statement or topic page since the entry's last check,
/// what starts a count anew, when an entry read often waits on the list of work, and how the
/// prompts guide its check and keep the work on the store from counting. Each test has a server
/// and a store of its own, since the counts are what it checks: two topic pages, the first with a
/// section of two statements and a last section of one, and a statement on no page.
/// </summary>
public sealed partial class ReadCountTests : IAsyncLifetime
{
    const string Minute = @"\d{4}-\d\d-\d\dT\d\d:\d\dZ";

    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    static readonly string[] Everything = ["page", "other", "expands", "dollar", "escaping", "alone"];

    readonly TestStore folder = new();

    /// <summary>The identifiers of the entries, by the names the tests give them.</summary>
    readonly Dictionary<string, string> id = new(StringComparer.Ordinal);

    ServerProcess server = null!;
    Writer store = null!;

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);

        var (page, sections) = await store.Page("Quoting in PowerShell", "Double quotes", "Scope");
        var (other, _) = await store.Page("Strings in PowerShell", "Scope");
        id["page"] = page;
        id["other"] = other;
        id["quotes"] = sections["Double quotes"];
        id["expands"] = (await store.Statement("In PowerShell, a string in double quotes expands variables.", section: sections["Double quotes"])).Id;
        id["dollar"] = (await store.Statement("A backtick before a dollar sign keeps the dollar sign as written.", section: sections["Double quotes"])).Id;
        id["escaping"] = (await store.Statement("Escaping differs between PowerShell 5.1 and 7.", section: sections["Scope"])).Id;
        id["alone"] = (await store.Statement("Here-strings keep their line breaks.")).Id;
    }

    public async ValueTask DisposeAsync()
    {
        await store.Client.DisposeAsync();
        await server.DisposeAsync();
        folder.Dispose();
    }

    [GeneratedRegex(@"\n(?:Reads since its last assessment|Reads without an assessment|Checked[ ,][^\n]*; reads since|Not checked yet; reads): (\d+)(?:\n|$)")]
    private static partial Regex ReadsLine();

    /// <summary>The time of an entry's last read for use, as its full form gives it to the minute.</summary>
    static string LastRead(string full)
    {
        var line = Regex.Match(full, $"\nLast read for use: ({Minute})(\n|$)");
        Assert.True(line.Success, $"The full form names no last read: {full}");
        return line.Groups[1].Value;
    }

    /// <summary>
    /// The reads of the entries named, such as page 2, expands 1, as their full form gives them;
    /// the full form counts nothing, so asking changes none of them.
    /// </summary>
    async Task<string> Reads(params string[] names)
    {
        var counts = new List<string>();
        foreach (string name in names)
        {
            string full = await store.Full(id[name]);
            var line = ReadsLine().Match(full);
            Assert.True(line.Success, $"The full form of {name} names no reads: {full}");
            counts.Add($"{name} {line.Groups[1].Value}");
        }
        return string.Join(", ", counts);
    }

    /// <summary>
    /// Fetches a page of the web view as a browser does that names in Sec-Fetch-Site who asked for
    /// it, or as a program that names no one where <paramref name="site"/> is null.
    /// </summary>
    async Task<HttpStatusCode> Visit(string path, string? site = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{server.Port}{path}");
        if (site is not null)
            request.Headers.Add("Sec-Fetch-Site", site);
        using var response = await Http.SendAsync(request, Cancel);
        return response.StatusCode;
    }

    Task<string> Waiting(string? work = null) => store.Client.AnswerAsync("waiting_work", new() { ["work"] = work });

    async Task<string> Prompt(string name)
    {
        var result = await store.Client.GetPromptAsync(name, cancellationToken: Cancel);
        return Assert.IsType<TextContentBlock>(Assert.Single(result.Messages).Content).Text;
    }

    [Fact]
    public async Task The_form_for_use_counts_each_statement_and_page_it_shows()
    {
        await store.Read(id["alone"]);
        // A section shows its page's name and its statements.
        await store.Read(id["quotes"]);
        // An outline shows the page's last section whole, with its statements.
        await store.Read(id["page"]);
        await store.Client.AnswerAsync("search", new() { ["words"] = "dollar sign" });

        Assert.Equal("page 2, other 0, expands 1, dollar 2, escaping 1, alone 1", await Reads(Everything));
    }

    [Fact]
    public async Task The_web_view_counts_a_topic_page_with_its_statements_a_statement_s_page_and_the_hits_of_a_search()
    {
        Assert.Equal(HttpStatusCode.OK, await Visit($"/{id["page"]}"));
        Assert.Equal(HttpStatusCode.OK, await Visit($"/{id["alone"]}"));
        Assert.Equal(HttpStatusCode.OK, await Visit("/search?q=dollar+sign"));
        // The web view's own links and the address bar count as the user's reading.
        Assert.Equal(HttpStatusCode.OK, await Visit($"/{id["other"]}", "same-origin"));
        Assert.Equal(HttpStatusCode.OK, await Visit($"/{id["other"]}", "none"));
        // What another site's page asked for counts nothing, and neither do the start page and a section's way to its page.
        Assert.Equal(HttpStatusCode.OK, await Visit($"/{id["page"]}", "cross-site"));
        Assert.Equal(HttpStatusCode.OK, await Visit($"/{id["alone"]}", "same-site"));
        Assert.Equal(HttpStatusCode.OK, await Visit("/"));
        Assert.Equal(HttpStatusCode.Redirect, await Visit($"/{id["quotes"]}"));

        Assert.Equal("page 1, other 2, expands 1, dollar 2, escaping 1, alone 1", await Reads(Everything));
    }

    [Fact]
    public async Task The_full_form_a_listing_without_words_the_tools_for_maintenance_and_changes_count_nothing()
    {
        await store.Read(id["expands"]);
        await store.Read(id["page"]);

        await store.Full(id["page"]);
        await store.Full(id["quotes"]);
        await store.Full(id["expands"]);
        await store.Client.AnswerAsync("search", new() { ["words"] = "dollar sign", ["full"] = true });
        await store.Client.AnswerAsync("search", new() { ["kind"] = "statement" });
        await store.Client.AnswerAsync("references", new() { ["id"] = id["page"] });
        await store.Client.AnswerAsync("references", new() { ["id"] = id["expands"] });
        await Waiting();
        await Waiting("read_often");
        await store.Client.AnswerAsync("journal", new());
        await store.Client.AnswerAsync("journal", new() { ["entry"] = id["expands"] });
        // A change neither counts nor starts the count anew, since it is no check.
        await store.Write("write_statement", new() { ["id"] = id["expands"], ["sealed"] = await store.SealedOf(id["expands"]), ["text"] = "In PowerShell, a string in double quotes expands variables and expressions." });
        await store.Write("write_page", new() { ["id"] = id["page"], ["sealed"] = await store.SealedOf(id["page"]), ["description"] = "How PowerShell reads quotes." });

        Assert.Equal("page 1, other 0, expands 1, dollar 0, escaping 1, alone 0", await Reads(Everything));
    }

    [Fact]
    public async Task An_assessment_given_again_starts_a_statement_s_count_anew_and_a_recorded_check_a_page_s()
    {
        for (int count = 0; count < 3; count++)
            await store.Read(id["expands"]);
        await store.Read(id["page"]);
        await store.Read(id["page"]);

        // The level given again, the same as before, is a check, which leaves the time of the last read as it is.
        string lastRead = LastRead(await store.Full(id["expands"]));
        await store.Write("write_statement", new() { ["id"] = id["expands"], ["sealed"] = await store.SealedOf(id["expands"]), ["trust"] = "probable" });
        Assert.Equal("page 2, expands 0", await Reads("page", "expands"));
        Assert.Equal(lastRead, LastRead(await store.Full(id["expands"])));
        Assert.DoesNotContain("Last read for use", await store.Full(id["alone"]));

        // A page's build is no judgment, while its check is one, which a search by model finds.
        Assert.Equal("0 pages", await store.Client.AnswerAsync("search", new() { ["kind"] = "page", ["by_model"] = Writer.Model }));
        string answer = await store.Write("write_page", new() { ["id"] = id["page"], ["sealed"] = await store.SealedOf(id["page"]), ["checked"] = true });

        Assert.EndsWith("\nRecorded as checked; the page's reads count anew from now", answer);
        Assert.StartsWith($"1 page\nPage: Quoting in PowerShell ({id["page"]})", await store.Client.AnswerAsync("search", new() { ["kind"] = "page", ["by_model"] = Writer.Model }));
        Assert.Equal("0 pages", await store.Client.AnswerAsync("search", new() { ["kind"] = "page", ["by_model"] = "claude-sonnet-5-5" }));
        Assert.Matches($"\nChecked \\(claude-opus-5-5, {Minute}\\); reads since: 0\nLast read for use: {Minute}\n", await store.Full(id["page"]));
        Assert.Matches(@"\ncheck:\n  judged: \{by: mcdarg-tests/1\.0, model: claude-opus-5-5, at: \d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z\}\n", store.File($"pages/{id["page"]}.md"));
        await store.Read(id["page"]);
        await store.Read(id["expands"]);
        Assert.Equal("page 1, expands 1", await Reads("page", "expands"));

        // A statement never assessed counts from its creation until its first assessment.
        var fresh = await store.Statement("Two single quotes in a row stand for one single quote.", trust: null);
        await store.Read(fresh.Id);
        Assert.Matches("\nReads without an assessment: 1(\n|$)", await store.Full(fresh.Id));
        await store.Write("write_statement", new() { ["id"] = fresh.Id, ["sealed"] = await store.SealedOf(fresh.Id), ["trust"] = "possible" });
        Assert.Matches("\nReads since its last assessment: 0(\n|$)", await store.Full(fresh.Id));

        Assert.Equal("checked records the check of an existing page, so it goes with id; leave it out to create one.",
            await store.Refused("write_page", new() { ["title"] = "Escaping in PowerShell", ["description"] = "How PowerShell escapes characters.", ["checked"] = true }));
    }

    [Fact]
    public async Task An_entry_read_as_often_as_its_threshold_waits_the_pages_first_and_the_thresholds_change_in_the_web_view_at_once()
    {
        // Both thresholds start at 50.
        for (int count = 1; count < 50; count++)
            await store.Read(id["alone"]);
        Assert.Equal("0 entries read often since their last check, the pages first, each the most read first", await Waiting("read_often"));
        await store.Read(id["alone"]);
        Assert.Matches($"^1 entry read often since its last check, the pages first, each the most read first\n- {id["alone"]}: read 50 times since its assessment at {Minute}\n  Here-strings keep their line breaks\\.$",
            await Waiting("read_often"));

        for (int count = 0; count < 3; count++)
            await store.Read(id["page"]);
        await store.Read(id["other"]);
        await store.Read(id["other"]);
        await store.Read(id["expands"]);
        await store.Read(id["expands"]);
        var response = await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("reads-statements", "2"), ("reads-pages", "3")));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        Assert.Equal("Waiting work: marked 0, unassessed 0, uninterpreted 0, origin_record 0, read_often 4, due 0, report 0, text 3", await Waiting());
        // The second page, read twice, stays below the pages' threshold, while a statement read twice reaches the statements'.
        Assert.Matches(
            $"^4 entries read often since their last check, the pages first, each the most read first\n"
            + $"- {id["page"]} Quoting in PowerShell: read 3 times, never checked\n"
            + $"- {id["alone"]}: read 50 times since its assessment at {Minute}\n  Here-strings keep their line breaks\\.\n"
            + $"- {id["escaping"]}: read 3 times since its assessment at {Minute}\n  Escaping differs between PowerShell 5\\.1 and 7\\.\n"
            + $"- {id["expands"]}: read 2 times since its assessment at {Minute}\n  In PowerShell, a string in double quotes expands variables\\.$",
            await Waiting("read_often"));
    }

    [Fact]
    public async Task The_prompts_guide_the_check_of_an_entry_read_often_and_have_the_work_on_the_store_read_in_the_full_form()
    {
        string checkPage = await Prompt("check_page");
        string maintain = await Prompt("maintain");
        string takeIn = await Prompt("take_in");
        string record = await Prompt("record");

        Assert.Contains("\n1. Read the page with read and full set, which lists its sections with their statements; ", checkPage);
        Assert.Contains("\n3. Check each statement at its sources: ", checkPage);
        Assert.Contains("\n4. Where the page's subject ages, such as a program and its versions, search for newer sources, ", checkPage);
        Assert.Contains("\n5. Search with full set for statements that repeat or contradict the page's; ", checkPage);
        Assert.Contains("\n6. Weigh the page's cut against its neighbors, the pages it links to and those that link to it, which references lists. Read them with full set, so that the check does not count as reading them. ", checkPage);
        Assert.Contains("\n8. Bring the page's order, introduction and last section up to date with write_page, and record the check with checked and ages.\n", checkPage);
        Assert.Contains("\n- read_often: check a page as check_page says, which checks its statements as well; read a statement with full set and check it at its sources, search for newer sources where its subject ages, and weigh, searching with full set, whether it stands on the right page, repeats another statement or holds two claims; then correct it, or give its assessment again with write_statement, with ages where its subject ages;\n", maintain);
        // Taking in a source and recording place statements one by one, which would otherwise count a read with each.
        Assert.Contains(" Search for each first with full set, ", takeIn);
        Assert.Contains(": search for the fitting page and read its outline and the section you work in, all with full set, ", takeIn);
        Assert.Contains("\n2. Search the store for each item with full set, ", record);
        Assert.Contains(", searching and reading the pages with full set.\n", record);
        Assert.Contains("\n- While you write or check, search and read in the full form as well: the form for use counts as a read, and entries read often wait for a check.\n", store.Client.ServerInstructions);
    }
}

/// <summary>
/// How the counts outlast the server: written within a minute of a read and read again at the next
/// start, while a faulty file has them count anew.
/// </summary>
public sealed class ReadCountRestartTests : IDisposable
{
    readonly TestStore folder = new();

    public void Dispose() => folder.Dispose();

    /// <summary>The text of reads.yaml in <paramref name="folder"/> once it holds <paramref name="expected"/>, which has to come within <paramref name="patience"/>.</summary>
    internal static async Task<string> CountsHolding(TestStore folder, string expected, TimeSpan patience)
    {
        string path = Path.Combine(folder.Folder, "reads.yaml");
        var deadline = DateTime.UtcNow + patience;
        string text = "";
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                text = File.ReadAllText(path);
                if (text.Contains(expected, StringComparison.Ordinal))
                    return text;
            }
            catch (IOException)
            {
                // Not written yet, or being replaced this moment.
            }
            await Task.Delay(250, TestContext.Current.CancellationToken);
        }
        Assert.Fail($"reads.yaml did not hold {expected.Replace("\n", " ")} within {patience.TotalSeconds} s of the last read: {(text.Length == 0 ? "no file" : text)}");
        return text;
    }

    [Fact]
    public async Task The_counts_reach_their_file_within_a_minute_of_a_read_and_outlast_a_crash()
    {
        string page, statement;
        await using (var server = await ServerProcess.StartAsync(folder.Folder))
        await using (var client = await McpCalls.ConnectAsync(server))
        {
            var store = new Writer(client, folder.Folder);
            var (created, sections) = await store.Page("Quoting in PowerShell", "Double quotes");
            page = created;
            statement = (await store.Statement("In PowerShell, a string in double quotes expands variables.", section: sections["Double quotes"])).Id;
            // The outline shows the page's last section whole, its statement included.
            for (int count = 0; count < 3; count++)
                await store.Read(page);
            await store.Read(statement);
            await store.Read(statement);

            // A test ends its server as a crash does, so only the write once a minute keeps the counts.
            const string Time = @"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z";
            string counts = await CountsHolding(folder, $"{statement}:\n  reads: 5\n", TimeSpan.FromSeconds(70));
            Assert.Matches(
                "^# The reads of each statement and topic page since its last check and the time of its last read, which McDarg keeps and writes here at most once a minute\\.\n"
                + $"{page}:\n  reads: 3\n  last-read: {Time}\n{statement}:\n  reads: 5\n  checked: {Time}\n  last-read: {Time}\n$",
                counts);
        }

        await using var restarted = await ServerProcess.StartAsync(folder.Folder);
        await using var again = await McpCalls.ConnectAsync(restarted);
        var writer = new Writer(again, folder.Folder);

        Assert.Matches("\nNot checked yet; reads: 3(\n|$)", await writer.Full(page));
        Assert.Matches("\nReads since its last assessment: 5(\n|$)", await writer.Full(statement));
        await writer.Read(statement);
        Assert.Matches("\nReads since its last assessment: 6(\n|$)", await writer.Full(statement));
    }

    [Fact]
    public async Task A_faulty_count_file_goes_into_the_log_and_the_counts_start_anew()
    {
        folder.Statement("stm-a1b2c3d4", "A string in single quotes keeps a dollar sign as written.");
        folder.Write("reads.yaml", "stm-a1b2c3d4:\n  reads: many\n");

        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var store = new Writer(client, folder.Folder);

        string log = server.Log;
        Assert.True(log.Contains("reads.yaml could not be read, so the reads since each entry's check count anew: Line 2: stm-a1b2c3d4.reads is many, where a whole number from 1 on belongs.", StringComparison.Ordinal), log);
        Assert.Matches("\nReads without an assessment: 0(\n|$)", await store.Full("stm-a1b2c3d4"));
        // Nothing but counts is lost, so the file waits for no judgment.
        Assert.Equal("Waiting work: marked 0, unassessed 1, uninterpreted 0, origin_record 0, read_often 0, due 0, report 0, text 0", await client.AnswerAsync("waiting_work", new()));
    }
}

/// <summary>
/// How a count kept from before its entry's last check counts nothing after the next start and
/// leaves the file at the next write. The test waits up to a minute for that write, as one of
/// <see cref="ReadCountRestartTests"/> does, and stands in a class of its own since the tests of
/// one class run one after the other.
/// </summary>
public sealed class ReadCountBeforeCheckTests : IDisposable
{
    const string Judged = "{by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:08:03.123Z}";

    readonly TestStore folder = new();

    public void Dispose() => folder.Dispose();

    /// <summary>A statement assessed as probable by the judgment of <see cref="Judged"/>.</summary>
    TestStore Assessed(string id, string text) => folder.Write($"statements/{id}.md",
        $"---\nversion: 1\nwritten: {Judged}\ntrust:\n  level: probable\n  since: 2026-11-27T20:08:03.123Z\n  inputs-as-of: 2026-11-27T20:08:03.123Z\n  judged: {Judged}\n---\n{text}\n");

    [Fact]
    public async Task A_count_kept_from_before_its_entry_s_last_check_counts_no_more()
    {
        Assessed("stm-5tq2kz8m", "PowerShell expands a variable only in an expandable string.");
        Assessed("stm-h7m2p4xa", "A backtick before a dollar sign keeps the dollar sign as written.");
        folder.Statement("stm-a1b2c3d4", "A string in single quotes keeps a dollar sign as written.");
        // The first count runs from an assessment that a later one replaced before the counts were written again.
        // The first two hold the time of a last read, and the other two are written as counts without one.
        folder.Write("reads.yaml", "stm-5tq2kz8m:\n  reads: 40\n  checked: 2026-11-20T08:00:00.000Z\n  last-read: 2026-11-26T17:02:31.055Z\nstm-e5f6g7h8:\n  last-read: 2026-11-26T18:02:31.055Z\nstm-h7m2p4xa:\n  reads: 12\n  checked: 2026-11-27T20:08:03.123Z\nstm-a1b2c3d4:\n  reads: 4\n");
        Assessed("stm-e5f6g7h8", "Two single quotes in a row stand for one single quote.");

        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var store = new Writer(client, folder.Folder);

        Assert.DoesNotContain("reads.yaml could not be read", server.Log);
        Assert.Matches("\nReads since its last assessment: 0\nLast read for use: 2026-11-26T17:02Z(\n|$)", await store.Full("stm-5tq2kz8m"));
        Assert.Matches("\nReads since its last assessment: 0\nLast read for use: 2026-11-26T18:02Z(\n|$)", await store.Full("stm-e5f6g7h8"));
        Assert.Matches("\nReads since its last assessment: 12\nOn no page", await store.Full("stm-h7m2p4xa"));
        Assert.Matches("\nReads without an assessment: 4\nOn no page", await store.Full("stm-a1b2c3d4"));

        // The next write keeps the time of a last read whose count no longer counts, and drops only the count.
        await store.Read("stm-a1b2c3d4");
        string counts = await ReadCountRestartTests.CountsHolding(folder, "stm-a1b2c3d4:\n  reads: 5\n  last-read: ", TimeSpan.FromSeconds(70));
        Assert.Contains("\nstm-5tq2kz8m:\n  last-read: 2026-11-26T17:02:31.055Z\nstm-", counts);
        Assert.Contains("\nstm-e5f6g7h8:\n  last-read: 2026-11-26T18:02:31.055Z\nstm-", counts);
        Assert.Contains("\nstm-h7m2p4xa:\n  reads: 12\n  checked: 2026-11-27T20:08:03.123Z\n", counts);
    }
}
