using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>An empty data folder with a server of its own, which every test of a class writes into.</summary>
public sealed class EmptyStore : IAsyncLifetime
{
    public TestStore Store { get; } = new();

    public ServerProcess Server { get; private set; } = null!;

    public McpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = await ServerProcess.StartAsync(Store.Folder);
        Client = await McpCalls.ConnectAsync(Server);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        Store.Dispose();
    }
}

/// <summary>What the five writing tools of this version do, called over MCP as a client calls them, and what they leave in the data folder.</summary>
public sealed partial class WriteTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    const string Model = "claude-opus-5-5";
    const string Id = "[0-9a-hjkmnp-tv-z]{8}";
    const string Sealed = "[0-9a-z]{17}";
    const string Time = @"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z";

    McpClient Client => empty.Client;

    /// <summary>Calls a writing tool as claude-opus-5-5 and returns its answer, which must not be a refusal.</summary>
    Task<string> Write(string tool, Dictionary<string, object?> arguments)
    {
        arguments.TryAdd("model", Model);
        return Client.AnswerAsync(tool, arguments);
    }

    Task<string> Refused(string tool, Dictionary<string, object?> arguments)
    {
        arguments.TryAdd("model", Model);
        return Client.RefusalAsync(tool, arguments);
    }

    Task<string> Full(string id) => Client.AnswerAsync("read", new() { ["id"] = id, ["full"] = true });

    string File(string path) => System.IO.File.ReadAllText(Path.Combine(empty.Store.Folder, path));

    /// <summary>The journal's entries that name the file, the newest last.</summary>
    List<string> JournalOf(string path) => Directory.GetFiles(Path.Combine(empty.Store.Folder, "journal"), "*.md", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal)
        .Select(System.IO.File.ReadAllText)
        .Where(entry => entry.Contains($"  - path: {path}\n", StringComparison.Ordinal))
        .ToList();

    async Task<(string Id, string Sealed)> Tag(string name)
    {
        string answer = await Write("write_tag", new() { ["name"] = name, ["description"] = $"Knowledge about {name}." });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer));
    }

    async Task<(string Id, string Sealed)> Reference(string title, string fingerprint, string? origin = null)
    {
        string answer = await Write("write_source", new() { ["title"] = title, ["location"] = $"https://example.org/{title.Replace(' ', '-')}", ["fingerprint"] = fingerprint, ["origin"] = origin });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer));
    }

    async Task<(string Id, string Sealed)> Statement(string text, params object[] evidence)
    {
        string answer = await Write("write_statement", new() { ["text"] = text, ["evidence"] = evidence, ["trust"] = "probable" });
        return (McpCalls.Id(answer), McpCalls.Sealed(answer));
    }

    const string Unfingerprinted = "No fingerprint is recorded. Where this is a file or a part of one, give its SHA-256 now, a part's over the part as your tool delivers it, before a statement rests on it: a first fingerprint given later counts as a change and marks the statements resting on it for a check.";

    [Theory]
    [InlineData(@"D:\Shop\Cart.cs", true)]
    [InlineData("d:/Shop/Shop.dll#Shop.Cart", true)]
    [InlineData("/home/ada/shop/cart.py", true)]
    [InlineData(@"\\server\share\cart.py", true)]
    [InlineData("https://example.org/cart", false)]
    public async Task A_new_reference_to_a_file_without_a_fingerprint_is_answered_with_the_request_for_it(string location, bool asked)
    {
        string without = await Write("write_source", new() { ["title"] = "Cart", ["location"] = location });
        string with = await Write("write_source", new() { ["title"] = "Cart before the change", ["location"] = $"{location}.old", ["fingerprint"] = Fingerprint('1') });

        Assert.Matches($"^src-{Id} Cart created, reference, sealed {Sealed}{(asked ? "\n" + Regex.Escape(Unfingerprinted) : "")}$", without);
        Assert.DoesNotContain("fingerprint", with);
    }

    [Theory]
    [InlineData(@"D:\Shop\Till.cs", "D:/Shop/Till.cs", "D:/Shop/Till.cs.old")]
    [InlineData("D:/Shop/Till.dll#Shop.Till", @"D:\Shop\Till.dll#Shop.Till", "D:/Shop/Till.dll")]
    [InlineData("https://example.org/till", "https://example.org/till", "https://example.org/till#prices")]
    public async Task A_second_reference_at_a_location_is_refused_with_the_name_of_the_first(string location, string again, string other)
    {
        string first = McpCalls.Id(await Write("write_source", new() { ["title"] = "Till", ["location"] = location, ["fingerprint"] = Fingerprint('1') }));
        int held = SourceFiles();

        Assert.Equal($"The store holds this location already, as {first} Till. Use that source rather than recording a second: read it in the full form, and report with its id what you read now.",
            await Refused("write_source", new() { ["title"] = "Till again", ["location"] = again, ["fingerprint"] = Fingerprint('2') }));
        Assert.Equal(held, SourceFiles());

        Assert.Contains("created, reference", await Write("write_source", new() { ["title"] = "Beside the till", ["location"] = other, ["fingerprint"] = Fingerprint('2') }));

        int SourceFiles() => Directory.GetFiles(Path.Combine(empty.Store.Folder, "sources")).Length;
    }

    [Fact]
    public async Task A_change_gives_no_reference_the_location_of_another_and_the_refusal_says_how_to_merge_the_two()
    {
        var (kept, _) = await Reference("Page after its move", Fingerprint('1'));
        var (moved, movedSealed) = await Reference("Page before its move", Fingerprint('1'));

        Assert.Equal($"The store holds this location already, as {kept} Page after its move. Where {moved} is the same source, merge the two: with the id {kept}, report what you read there now and add what only {moved} holds, such as topics in its description or its origin, then delete {moved} with {kept} as replacement. Where they are two sources, one of the locations is wrong: correct that one.",
            await Refused("write_source", new() { ["id"] = moved, ["sealed"] = movedSealed, ["location"] = "https://example.org/Page-after-its-move" }));
        Assert.Contains("\nlocation: https://example.org/Page-before-its-move\n", File($"sources/{moved}.md"));

        Assert.Equal("location is empty.", await Refused("write_source", new() { ["id"] = moved, ["sealed"] = movedSealed, ["location"] = " " }));

        // Its own location is no other's, and one that no reference has is free.
        string same = await Write("write_source", new() { ["id"] = moved, ["sealed"] = movedSealed, ["location"] = "https://example.org/Page-before-its-move", ["description"] = "A page." });
        await Write("write_source", new() { ["id"] = moved, ["sealed"] = McpCalls.Sealed(same), ["location"] = "https://example.org/elsewhere" });
        Assert.Contains("\nlocation: https://example.org/elsewhere\n", File($"sources/{moved}.md"));
    }

    [Fact]
    public async Task An_interpreted_specification_given_its_first_fingerprint_as_asked_does_not_wait_for_an_interpretation()
    {
        string created = await Write("write_source", new() { ["title"] = "A long specification", ["location"] = "/home/ada/protocol.pdf", ["hard_to_reread"] = true, ["interpreted"] = true });
        string id = McpCalls.Id(created);
        Assert.EndsWith($"{Unfingerprinted} Give interpreted again with it, or the source waits for an interpretation.", created);

        await Write("write_source", new() { ["id"] = id, ["sealed"] = McpCalls.Sealed(created), ["fingerprint"] = Fingerprint('1'), ["interpreted"] = true });

        Assert.DoesNotContain(id, await Client.AnswerAsync("waiting_work", new() { ["work"] = "uninterpreted", ["limit"] = 100 }));
    }

    static string Fingerprint(char digit) => "sha256:" + new string(digit, 64);

    static object Supports(string id, string sealedValue, string derivation = "stated") =>
        new Dictionary<string, object?> { ["id"] = id, ["sealed"] = sealedValue, ["derivation"] = derivation, ["relation"] = "supports" };

    [Fact]
    public async Task A_new_tag_is_written_in_the_format_and_its_change_goes_into_the_journal_first()
    {
        string answer = await Write("write_tag", new() { ["name"] = "powershell", ["description"] = "Knowledge about PowerShell, its syntax and its pitfalls." });

        Assert.Matches($"^tag-{Id} powershell created, sealed {Sealed}$", answer);
        string id = McpCalls.Id(answer);
        Assert.Matches($"^---\nname: powershell\ndescribed: {{by: {Regex.Escape(McpCalls.Program)}, model: {Model}, at: {Time}}}\n---\nKnowledge about PowerShell, its syntax and its pitfalls.\n$", File($"tags/{id}.md"));
        string entry = Assert.Single(JournalOf($"tags/{id}.md"));
        Assert.Matches($"^---\nchanged: {{by: {Regex.Escape(McpCalls.Program)}, model: {Model}, at: {Time}}}\ndone: true\nfiles:\n  - path: tags/{id}.md\n    existed: false\n---\n$", entry);
    }

    [Fact]
    public async Task A_change_passes_the_sealed_value_of_the_entry_as_it_stands()
    {
        var (id, first) = await Tag("regex");
        string before = File($"tags/{id}.md");

        string changed = await Write("write_tag", new() { ["id"] = id, ["sealed"] = first, ["description"] = "Knowledge about regular expressions." });
        Assert.Matches($"^{id} regex changed, sealed {Sealed}$", changed);
        // The journal keeps the file's previous content.
        Assert.EndsWith($"---\n## tags/{id}.md\n\n```\n{before}```\n", JournalOf($"tags/{id}.md")[^1]);

        string stale = await Refused("write_tag", new() { ["id"] = id, ["sealed"] = first, ["description"] = "Something else." });
        Assert.Matches($"^{id} changed after you read it at \\d{{4}}-\\d\\d-\\d\\dT\\d\\d:\\d\\dZ\\. Read it again with read and full set, and repeat the change\\.$", stale);
        Assert.Equal($"The sealed value does not fit {id}: it belongs to another entry or is miscopied. Read {id} again with read and full set, and repeat the change.",
            await Refused("write_tag", new() { ["id"] = id, ["sealed"] = "abcdefghjkmnpqrst", ["description"] = "Something else." }));
        Assert.Equal($"sealed is 12345, which is no sealed value: a sealed value is 17 letters and digits, as read with full set gives it. Read {id} again with read and full set, and repeat the change.",
            await Refused("write_tag", new() { ["id"] = id, ["sealed"] = "12345", ["description"] = "Something else." }));
        Assert.Contains("Knowledge about regular expressions.", File($"tags/{id}.md"));
    }

    [Fact]
    public async Task A_change_names_the_model_and_takes_only_the_parameters_the_tool_has()
    {
        Assert.Equal("model is missing. Every change names your exact model name as your program states it, such as claude-opus-5-5.",
            await Client.RefusalAsync("write_tag", new() { ["name"] = "nameless", ["description"] = "Without a model." }));
        Assert.Equal("title is no parameter of write_tag, which takes id, sealed, model, name, description, protects and covers_more.",
            await Refused("write_tag", new() { ["name"] = "titled", ["description"] = "A tag.", ["title"] = "Titled" }));
        Assert.Equal("evidence[1] holds level, which it does not take; it takes id, sealed, derivation and relation. evidence[1].derivation is guessed, where stated, derived or assumed belongs.",
            await Refused("write_statement", new() { ["text"] = "A statement.", ["evidence"] = new object[] { new Dictionary<string, object?> { ["id"] = "src-9w4k2m7q", ["sealed"] = "abcdefghjkmnpqrst", ["derivation"] = "guessed", ["relation"] = "supports", ["level"] = "high" } } }));
        Assert.Equal("name is Shout, where a name in lowercase belongs, such as shout.",
            await Refused("write_tag", new() { ["name"] = "Shout", ["description"] = "A tag." }));
        var (taken, _) = await Tag("taken");
        Assert.Equal($"The name taken belongs to {taken} already. Assign that tag, or choose another name.",
            await Refused("write_tag", new() { ["name"] = "taken", ["description"] = "A tag again." }));
    }

    [Fact]
    public async Task A_client_of_an_earlier_revision_of_MCP_is_recorded_as_unknown()
    {
        await using var earlier = await McpCalls.ConnectAsync(empty.Server, "2025-11-25");

        string answer = await earlier.AnswerAsync("write_tag", new() { ["model"] = Model, ["name"] = "earlier", ["description"] = "Written by a client of 2025-11-25." });

        Assert.Contains($"described: {{by: unknown, model: {Model}, at: ", File($"tags/{McpCalls.Id(answer)}.md"));
    }

    [Fact]
    public async Task A_confirmed_rating_keeps_the_time_its_level_was_set_while_a_new_level_takes_a_new_one()
    {
        string answer = await Write("write_origin", new() { ["title"] = "A wiki", ["location"] = "https://wiki.example.org/" });
        Assert.Matches($"^ori-{Id} A wiki created, rated untested, sealed {Sealed}$", answer);
        string id = McpCalls.Id(answer);
        string since = Regex.Match(File($"origins/{id}.md"), $"since: ({Time})").Groups[1].Value;

        string confirmed = await Write("write_origin", new() { ["id"] = id, ["sealed"] = McpCalls.Sealed(answer), ["rating"] = "untested" });
        Assert.Matches($"^{id} A wiki changed, rating untested confirmed, sealed {Sealed}$", confirmed);
        Assert.Contains($"  since: {since}\n", File($"origins/{id}.md"));

        string rated = await Write("write_origin", new() { ["id"] = id, ["sealed"] = McpCalls.Sealed(confirmed), ["rating"] = "reliable" });
        Assert.Matches($"^{id} A wiki changed, rated reliable, sealed {Sealed}$", rated);
        Assert.DoesNotContain($"  since: {since}\n", File($"origins/{id}.md"));
    }

    [Fact]
    public async Task A_source_is_a_reference_or_a_copy_kept_exactly_as_handed_over()
    {
        string reference = await Write("write_source", new() { ["title"] = "about_Quoting_Rules", ["location"] = "https://learn.microsoft.com/powershell/", ["media_type"] = "text/html", ["fingerprint"] = Fingerprint('a') });
        Assert.Matches($"^src-{Id} about_Quoting_Rules created, reference, sealed {Sealed}$", reference);
        Assert.Matches($"^---\ntitle: about_Quoting_Rules\nkind: reference\nlocation: https://learn.microsoft.com/powershell/\nmedia-type: text/html\nread:\n  version: 1\n  fingerprint: {Fingerprint('a')}\n  at: {Time}\n---\n$", File($"sources/{McpCalls.Id(reference)}.md"));

        const string Words = "The user said: quote the path.\r\nTwice.\n";
        string copy = await Write("write_source", new() { ["title"] = "The user's words", ["media_type"] = "text/plain", ["content"] = Words, ["description"] = "From the conversation of 2026-11-30." });
        Assert.Matches($"^src-{Id} The user's words created, copy of 39 bytes, sealed {Sealed}$", copy);
        string id = McpCalls.Id(copy);
        Assert.Equal(Encoding.UTF8.GetBytes(Words), System.IO.File.ReadAllBytes(Path.Combine(empty.Store.Folder, "sources", $"{id}.txt")));
        Assert.Contains($"  fingerprint: sha256:{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Words)))}\n", File($"sources/{id}.md"));
        Assert.Equal($"The user's words ({id}), text/plain:\n{Words}", await Client.AnswerAsync("read", new() { ["id"] = id, ["with_content"] = true }));

        string folder = await Write("write_source", new() { ["title"] = "Drafts", ["media_type"] = "inode/directory" });
        Assert.Matches($"^src-{Id} Drafts created, copy without content of its own, sealed {Sealed}$", folder);

        Assert.Equal("A source is a copy, with content or upload, or a reference, with location; this call names both.",
            await Refused("write_source", new() { ["title"] = "Both", ["content"] = "x", ["media_type"] = "text/plain", ["location"] = "https://example.org/" }));
        Assert.Equal($"A copy never changes, and a reference has no content in the store. Record a new source for new content.",
            await Refused("write_source", new() { ["id"] = id, ["sealed"] = McpCalls.Sealed(copy), ["content"] = "New words." }));
    }

    [Fact]
    public async Task A_new_fingerprint_raises_the_version_and_marks_the_statements_until_they_are_assessed_again()
    {
        var (source, sourceSealed) = await Reference("A changing page", Fingerprint('b'));
        var (statement, _) = await Statement("A changing page says one thing.", Supports(source, sourceSealed));
        Assert.DoesNotContain("\nMark:", await Full(statement));

        string same = await Write("write_source", new() { ["id"] = source, ["sealed"] = sourceSealed, ["fingerprint"] = Fingerprint('b') });
        Assert.Matches($"^{source} A changing page unchanged, sealed {Sealed}$", same);
        string raised = await Write("write_source", new() { ["id"] = source, ["sealed"] = McpCalls.Sealed(same), ["fingerprint"] = Fingerprint('c') });
        Assert.Matches($"^{source} A changing page now version 2, sealed {Sealed}\n1 statement marked for a check: {statement}$", raised);

        string marked = await Full(statement);
        Assert.Contains($"\nMark: {source} now v2, checked v1\n", marked);
        Assert.Contains("A changing page says one thing. (check pending)", await Client.AnswerAsync("search", new() { ["words"] = "changing page" }));

        // The assessment alone, with the statement's sealed value, records the version the model saw.
        await Write("write_statement", new() { ["id"] = statement, ["sealed"] = McpCalls.Sealed(marked), ["trust"] = "probable" });
        string checkedAgain = await Full(statement);
        Assert.DoesNotContain("\nMark:", checkedAgain);
        Assert.Matches($"- {source} A changing page, checked v2 as of \\d{{4}}-\\d\\d-\\d\\dT\\d\\d:\\d\\dZ: stated, supports", checkedAgain);
    }

    [Fact]
    public async Task A_sealed_value_covers_the_versions_of_what_a_statement_rests_on()
    {
        var (source, sourceSealed) = await Reference("A moving page", Fingerprint('d'));
        var (statement, statementSealed) = await Statement("A moving page says something.", Supports(source, sourceSealed));

        await Write("write_source", new() { ["id"] = source, ["sealed"] = sourceSealed, ["fingerprint"] = Fingerprint('e') });

        Assert.Matches($"^What {statement} rests on changed after you read it at .+Z\\. Read {statement} again with read and full set, and repeat the change\\.$",
            await Refused("write_statement", new() { ["id"] = statement, ["sealed"] = statementSealed, ["trust"] = "probable" }));
    }

    [Fact]
    public async Task A_tag_is_given_by_its_name_in_any_case_or_by_its_identifier_and_stored_by_its_identifier()
    {
        var (named, _) = await Tag("gardening");
        var (other, _) = await Tag("dotnet");
        var (source, sourceSealed) = await Reference("A tagged page", Fingerprint('f'));

        string answer = await Write("write_statement", new()
        {
            ["text"] = "A tagged page says something.",
            ["evidence"] = new[] { Supports(source, sourceSealed) },
            ["trust"] = "probable",
            ["tags"] = new[] { "Gardening", named, other },
        });

        Assert.Contains($"tags:\n  ids: [{named}, {other}]\n", File($"statements/{McpCalls.Id(answer)}.md"));
        Assert.Equal("tags holds sailing, which is neither the name nor the identifier of a tag of the store. Search with kind tag to see the tags, and create a new one with write_tag first.",
            await Refused("write_statement", new() { ["text"] = "An untagged page says something.", ["tags"] = new[] { "sailing" } }));
        Assert.Equal("tags[2] is missing: a tag's name or identifier.",
            await Refused("write_statement", new() { ["text"] = "An untagged page says something.", ["tags"] = new[] { named, " " } }));
    }

    [Fact]
    public async Task A_change_of_text_without_an_assessment_marks_the_statement_and_those_resting_on_it()
    {
        var (source, sourceSealed) = await Reference("A manual", Fingerprint('f'));
        var (premise, premiseSealed) = await Statement("A manual describes a switch.", Supports(source, sourceSealed));
        var (conclusion, _) = await Statement("The switch can be used.", Supports(premise, premiseSealed, "derived"));

        string changed = await Write("write_statement", new() { ["id"] = premise, ["sealed"] = premiseSealed, ["text"] = "A manual describes a switch and its default." });

        Assert.Matches($"^{premise} changed, version 2, sealed {Sealed}\nMarked for a check, since its text or evidence changed without a new assessment\\.\n1 statement resting on it marked for a check: {conclusion}$", changed);
        Assert.Matches("\nMark: text or evidence changed at .+Z\n", await Full(premise));
        Assert.Contains($"\nMark: {premise} now v2, checked v1\n", await Full(conclusion));
    }

    [Fact]
    public async Task A_confirmed_level_marks_nothing_resting_on_it_while_a_new_level_does()
    {
        var (source, sourceSealed) = await Reference("A survey", Fingerprint('1'));
        var (premise, premiseSealed) = await Statement("A survey counts the users.", Supports(source, sourceSealed));
        var (conclusion, _) = await Statement("The users are many.", Supports(premise, premiseSealed, "derived"));

        string confirmed = await Write("write_statement", new() { ["id"] = premise, ["sealed"] = premiseSealed, ["trust"] = "probable" });
        Assert.DoesNotContain("marked", confirmed);
        Assert.DoesNotContain("\nMark:", await Full(conclusion));

        string lowered = await Write("write_statement", new() { ["id"] = premise, ["sealed"] = McpCalls.Sealed(confirmed), ["trust"] = "doubtful" });
        Assert.EndsWith($"\n1 statement resting on it marked for a check: {conclusion}", lowered);
        Assert.Matches($"\nMark: {premise} now doubtful since .+Z\n", await Full(conclusion));
    }

    [Fact]
    public async Task Supporting_evidence_must_not_close_a_cycle_while_contradicting_evidence_may()
    {
        var (first, firstSealed) = await Statement("The first half.");
        var (second, secondSealed) = await Statement("The second half.", Supports(first, firstSealed));
        string firstNow = McpCalls.Sealed(await Full(first));

        Assert.Equal($"{second} rests on {first} through its supporting evidence, so {first} cannot rest on it in turn; it may contradict it.",
            await Refused("write_statement", new() { ["id"] = first, ["sealed"] = firstNow, ["evidence"] = new[] { Supports(second, secondSealed) } }));
        Assert.Equal("A statement cannot rest on itself.",
            await Refused("write_statement", new() { ["id"] = first, ["sealed"] = firstNow, ["evidence"] = new[] { Supports(first, firstNow) } }));
        var contradicts = new Dictionary<string, object?> { ["id"] = second, ["sealed"] = secondSealed, ["derivation"] = "stated", ["relation"] = "contradicts" };
        Assert.Matches($"^{first} changed, version 1, sealed {Sealed}$", await Write("write_statement", new() { ["id"] = first, ["sealed"] = firstNow, ["evidence"] = new[] { contradicts }, ["trust"] = "probable" }));
    }

    [Fact]
    public async Task Statements_are_placed_in_sections_and_a_page_lists_them_in_its_outline()
    {
        string created = await Write("write_page", new()
        {
            ["title"] = "Quoting in Bash",
            ["description"] = "How Bash reads quotes, also called quoting rules.",
            ["introduction"] = "Bash knows three kinds of quoting.",
            ["sections"] = new[]
            {
                new Dictionary<string, object?> { ["heading"] = "Double quotes" },
                new Dictionary<string, object?> { ["heading"] = "Scope", ["text"] = "Covers Bash 5." },
            },
        });
        var match = Regex.Match(created, $"^(pg-{Id}) Quoting in Bash created, sealed {Sealed}\nNew section Double quotes \\((sec-{Id})\\)\nNew section Scope \\((sec-{Id})\\)$");
        Assert.True(match.Success, created);
        string page = match.Groups[1].Value, quotes = match.Groups[2].Value, scope = match.Groups[3].Value;

        string first = await Write("write_statement", new() { ["text"] = "In Bash, double quotes expand variables.", ["place"] = new Dictionary<string, object?> { ["section"] = quotes } });
        Assert.Matches($"^stm-{Id} created, version 1, sealed {Sealed}\nPlaced in Quoting in Bash › Double quotes \\({quotes}\\); {page} sealed {Sealed}\n2 sections and pages this change touched have no reading text yet, to be written and checked with write_text: Quoting in Bash \\({page}\\), its overview; Quoting in Bash › Double quotes \\({quotes}\\)$", first);
        string second = await Write("write_statement", new() { ["text"] = "In Bash, a backslash in double quotes escapes a dollar sign.", ["place"] = new Dictionary<string, object?> { ["section"] = quotes } });
        string between = await Write("write_statement", new() { ["text"] = "In Bash, double quotes keep spaces.", ["place"] = new Dictionary<string, object?> { ["section"] = quotes, ["after"] = McpCalls.Id(first) } });
        Assert.Contains($", after {McpCalls.Id(first)}; {page} sealed ", between);

        Assert.Equal(
            $"Quoting in Bash ({page})\nBash knows three kinds of quoting.\nSections:\n- Double quotes ({quotes}): 3 statements\nScope ({scope}):\nCovers Bash 5.",
            await Client.AnswerAsync("read", new() { ["id"] = page }));
        Assert.Contains($"\n## Double quotes {{#{quotes}}}\n\n- {McpCalls.Id(first)}\n- {McpCalls.Id(between)}\n- {McpCalls.Id(second)}\n\n## Scope {{#{scope}}}\n\nCovers Bash 5.\n", File($"pages/{page}.md"));
        Assert.Contains($"Quoting in Bash › Double quotes ({quotes})\n  In Bash, double quotes keep spaces. (unassessed)",
            await Client.AnswerAsync("search", new() { ["words"] = "spaces" }));
    }

    [Fact]
    public async Task A_page_orders_adds_moves_and_removes_sections()
    {
        string other = await Write("write_page", new() { ["title"] = "Other topics", ["description"] = "A page to split.", ["sections"] = new[] { new Dictionary<string, object?> { ["heading"] = "Loops" } } });
        string loops = Regex.Match(other, $"New section Loops \\((sec-{Id})\\)").Groups[1].Value;
        string created = await Write("write_page", new()
        {
            ["title"] = "Shell basics",
            ["description"] = "The basics of shells.",
            ["sections"] = new[] { new Dictionary<string, object?> { ["heading"] = "Words" }, new Dictionary<string, object?> { ["heading"] = "Scope" } },
        });
        string page = McpCalls.Id(created);
        string words = Regex.Match(created, $"New section Words \\((sec-{Id})\\)").Groups[1].Value;
        string scope = Regex.Match(created, $"New section Scope \\((sec-{Id})\\)").Groups[1].Value;

        // Without order, a new section stands before the last one, which says what the page covers.
        string added = await Write("write_page", new() { ["id"] = page, ["sealed"] = McpCalls.Sealed(created), ["sections"] = new[] { new Dictionary<string, object?> { ["heading"] = "Variables" } } });
        string variables = Regex.Match(added, $"New section Variables \\((sec-{Id})\\)").Groups[1].Value;
        string ordered = await Write("write_page", new()
        {
            ["id"] = page,
            ["sealed"] = McpCalls.Sealed(added),
            ["sections"] = new[] { new Dictionary<string, object?> { ["heading"] = "Pipes" }, new Dictionary<string, object?> { ["id"] = loops, ["heading"] = "Loops", ["text"] = "Repeating commands." } },
            ["order"] = new[] { "new", variables, words, loops, scope },
        });
        Assert.Contains($"\nSection Loops ({loops}) moved from Other topics ({McpCalls.Id(other)}); {McpCalls.Id(other)} sealed ", ordered);
        string pipes = Regex.Match(ordered, $"New section Pipes \\((sec-{Id})\\)").Groups[1].Value;
        // The moved section belongs to this page now: it is read as this page's, and a statement is placed in it.
        Assert.Equal($"Shell basics › Loops ({loops})\nRepeating commands.", await Client.AnswerAsync("read", new() { ["id"] = loops }));
        string placed = await Write("write_statement", new() { ["text"] = "A loop repeats commands.", ["place"] = new Dictionary<string, object?> { ["section"] = loops } });
        string removed = await Write("write_page", new() { ["id"] = page, ["sealed"] = McpCalls.Sealed(placed, page), ["remove"] = new[] { words } });
        Assert.EndsWith($"\nSection Words ({words}) removed; its statements stay in the store", removed);

        Assert.Equal(
            $"Shell basics ({page})\nSections:\n- Pipes ({pipes}): 0 statements\n- Variables ({variables}): 0 statements\n- Loops ({loops}): 1 statement\nScope ({scope}):",
            await Client.AnswerAsync("read", new() { ["id"] = page }));
        Assert.DoesNotContain(loops, File($"pages/{McpCalls.Id(other)}.md"));
    }

    [Fact]
    public async Task An_identifier_that_names_nothing_of_the_kind_a_call_takes_is_refused_with_that_kind()
    {
        Assert.Equal("sec-zzzzzzzz is not a section of the store. Search for it, or check the identifier.",
            await Refused("write_statement", new() { ["text"] = "Placed nowhere.", ["place"] = new Dictionary<string, object?> { ["section"] = "sec-zzzzzzzz" } }));
        Assert.Equal("src-zzzzzzzz is not a source or a statement of the store. Search for it, or check the identifier.",
            await Refused("write_statement", new() { ["text"] = "Resting on nothing.", ["evidence"] = new[] { Supports("src-zzzzzzzz", "abcdefghjkmnpqrst") } }));
        var (tag, tagSealed) = await Tag("kinds");
        Assert.Equal($"{tag} is not a statement of the store. Search for it, or check the identifier.",
            await Refused("write_statement", new() { ["id"] = tag, ["sealed"] = tagSealed, ["text"] = "A tag is no statement." }));
    }

    [Fact]
    public async Task An_answer_at_the_size_limit_is_cut_with_a_last_line_that_fits_what_was_read()
    {
        string description = string.Concat(Enumerable.Range(1, 1_200).Select(line => $"Line {line,4} of a long description, which runs on.\n")).TrimEnd();
        string tag = McpCalls.Id(await Write("write_tag", new() { ["name"] = "long", ["description"] = description }));

        string answer = await Client.AnswerAsync("read", new() { ["id"] = tag });

        Assert.True(answer.Length < 50_000, $"The answer holds {answer.Length:N0} characters.");
        Assert.StartsWith($"Tag: long ({tag})\nLine    1 of a long description, which runs on.\n", answer);
        Assert.EndsWith(" of a long description, which runs on.\n… the answer reached its size limit and is cut here.", answer);
    }

    [Fact]
    public async Task A_page_text_that_its_file_could_not_hold_or_a_link_to_nothing_is_refused()
    {
        Assert.Equal("The link [[pg-zzzzzzzz]] names no page or section of the store. Search for the page's title to find its identifier.",
            await Refused("write_page", new() { ["title"] = "Links", ["description"] = "Links.", ["introduction"] = "See [[pg-zzzzzzzz]]." }));
        Assert.Equal("introduction holds a line beginning with ##, which the page's file would read as a section's heading. Make it a section of its own, or write it otherwise.",
            await Refused("write_page", new() { ["title"] = "Headings", ["description"] = "Headings.", ["introduction"] = "Text.\n## A heading" }));
        Assert.Equal("sections[1].text holds the line - stm-3fq8wz2k, which the page's file would read as a statement of the section. List statements in statements.",
            await Refused("write_page", new() { ["title"] = "Lists", ["description"] = "Lists.", ["sections"] = new[] { new Dictionary<string, object?> { ["heading"] = "A list", ["text"] = "- stm-3fq8wz2k" } } }));

        string target = await Write("write_page", new() { ["title"] = "Target", ["description"] = "A page others link to.", ["sections"] = new[] { new Dictionary<string, object?> { ["heading"] = "Linked" } } });
        string linked = Regex.Match(target, $"New section Linked \\((sec-{Id})\\)").Groups[1].Value;
        string linking = await Write("write_page", new() { ["title"] = "Linking", ["description"] = "A page that links.", ["introduction"] = $"See [[{linked}]]." });
        Assert.Equal($"{linked} cannot be dropped while {McpCalls.Id(linking)} links to it. Change those links first.",
            await Refused("write_page", new() { ["id"] = McpCalls.Id(target), ["sealed"] = McpCalls.Sealed(target), ["remove"] = new[] { linked } }));
        Assert.Contains($"See \"Target › Linked\".", await Client.AnswerAsync("read", new() { ["id"] = McpCalls.Id(linking) }));
    }
}
