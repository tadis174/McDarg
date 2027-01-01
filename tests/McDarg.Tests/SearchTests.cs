using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>
/// A store like the example of docs/interface.md: a page on quoting in PowerShell with two
/// statements on double quotes, a statement on two pages, one on no page and one in a faulty file,
/// two origins, two sources and two tags, judged by two models. One server serves it to every test.
/// </summary>
public sealed class ExampleStore : IAsyncLifetime
{
    readonly TestStore store = new();

    public ServerProcess Server { get; private set; } = null!;

    public McpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        string opus = TestStore.Judged("claude-opus-5-5");
        string sonnet = TestStore.Judged("claude-sonnet-5-5");
        store
            .Write("origins/ori-k2m4x7pq.md", $"---\ntitle: Microsoft Learn, PowerShell documentation\nlocation: https://learn.microsoft.com/powershell/\nrating:\n  level: reliable\n  since: 2026-11-27T20:08:03.123Z\n  judged: {opus}\n---\nMicrosoft's documentation of PowerShell, written by the product team.\n")
            .Write("origins/ori-w3k9p2fm.md", $"---\ntitle: The user\nrating:\n  level: untested\n  since: 2026-11-27T20:08:03.123Z\n  judged: {sonnet}\n---\nThe user's own words in a conversation.\n")
            .Write("sources/src-9w4k2m7q.md", $"---\ntitle: PowerShell language specification\nkind: reference\nlocation: https://learn.microsoft.com/powershell/scripting/lang-spec/chapter-01\nmedia-type: text/html\norigin:\n  id: ori-k2m4x7pq\n  judged: {opus}\nread:\n  version: 3\n  at: 2026-11-27T20:08:03.123Z\ninterpretation:\n  version: 3\n  judged: {opus}\n---\n")
            .Write("sources/src-r6t3n8wd.md", $"---\ntitle: Notes on cmd.exe from a session\nkind: copy\nmedia-type: text/plain\norigin:\n  id: ori-w3k9p2fm\n  judged: {sonnet}\nread:\n  version: 1\n  at: 2026-11-27T20:08:03.123Z\n---\nWritten down on 2026-11-27.\n")
            .Write("sources/src-r6t3n8wd.txt", "The caret escapes the next character in cmd.exe; a zeppelin is not named here.\n")
            .Write("tags/tag-c4n7r2ve.md", $"---\nname: powershell\ndescribed: {opus}\n---\nKnowledge about PowerShell, its syntax and its pitfalls, in Windows PowerShell 5.1 and PowerShell 7.\n")
            .Write("tags/tag-g9d3x6sb.md", $"---\nname: strings\ndescribed: {opus}\n---\nKnowledge about text values and their literals in programming languages.\n")
            .Write("statements/stm-3fq8wz2k.md", $"---\nversion: 2\nwritten: {opus}\nevidence:\n  - id: src-9w4k2m7q\n    version: 3\n    derivation: stated\n    relation: supports\n    judged: {opus}\ntags:\n  ids: [tag-c4n7r2ve, tag-g9d3x6sb]\n  judged: {opus}\ntrust:\n  level: probable\n  since: 2026-11-27T20:10:05.913Z\n  inputs-as-of: 2026-11-27T20:10:05.913Z\n  judged: {opus}\n---\nIn PowerShell, a string in double quotes expands variables, while a string in single quotes keeps them as written.\n")
            .Write("statements/stm-h7m2p4xa.md", $"---\nversion: 1\nwritten: {opus}\nevidence:\n  - id: stm-3fq8wz2k\n    version: 1\n    derivation: derived\n    relation: supports\n    judged: {opus}\ntags:\n  ids: [tag-c4n7r2ve]\n  judged: {opus}\ntrust:\n  level: possible\n  since: 2026-11-27T20:10:05.913Z\n  inputs-as-of: 2026-11-27T20:10:05.913Z\n  judged: {opus}\n---\nA backtick before a dollar sign in a double-quoted string keeps the dollar sign as written.\n")
            .Write("statements/stm-5tq2kz8m.md", $"---\nversion: 1\nwritten: {opus}\nevidence:\n  - id: src-9w4k2m7q\n    version: 3\n    derivation: stated\n    relation: supports\n    judged: {sonnet}\ntags:\n  ids: [tag-c4n7r2ve]\n  judged: {sonnet}\n---\nThe backtick is the escape character of PowerShell.\n")
            .Write("statements/stm-8vq2m4kx.md", $"---\nversion: 1\nwritten: {opus}\nevidence:\n  - id: src-r6t3n8wd\n    version: 1\n    derivation: stated\n    relation: supports\n    judged: {opus}\ntrust:\n  level: doubtful\n  since: 2026-11-27T20:10:05.913Z\n  inputs-as-of: 2026-11-27T20:10:05.913Z\n  judged: {opus}\n---\nThe caret escapes the next character in cmd.exe.\n")
            .Write("statements/stm-7k2m9q4t.md", $"---\nversion: 1\nwritten: {opus}\ncolour: red\n---\nA zeppelin floats on a gas lighter than air.\n")
            .Write("pages/pg-h3v8n2qd.md", $"---\ntitle: Quoting in PowerShell\ndescription: How PowerShell reads quotes and escapes in strings, also called quoting rules or string literals.\nbuilt: {opus}\n---\nPowerShell knows two kinds of string literal and an escape character of its own.\n\n## Double quotes {{#sec-b8n3r7tz}}\n\n- stm-3fq8wz2k\n- stm-h7m2p4xa\n\n## Escapes {{#sec-m5q8t2wn}}\n\n- stm-5tq2kz8m\n\n## Scope {{#sec-x4e7p3jd}}\n\nCovers Windows PowerShell 5.1 and PowerShell 7. Calling PowerShell from cmd.exe is covered in [[pg-y6c2w9kt]].\n")
            .Write("pages/pg-y6c2w9kt.md", $"---\ntitle: Calling PowerShell from cmd.exe\ndescription: How cmd.exe hands a command line to PowerShell and which characters it changes on the way.\nbuilt: {sonnet}\n---\ncmd.exe reads a command line before PowerShell does.\n\n## Escapes in cmd.exe {{#sec-p9r4t6vy}}\n\n- stm-5tq2kz8m\n\n## Scope {{#sec-j2h5k8nc}}\n\nCovers cmd.exe on Windows 11.\n");
        Server = await ServerProcess.StartAsync(store.Folder);
        Client = await McpCalls.ConnectAsync(Server);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        store.Dispose();
    }
}

/// <summary>What search finds in a store and how it answers, called over MCP as a client calls it.</summary>
public sealed class SearchTests(ExampleStore example) : IClassFixture<ExampleStore>
{
    const string DoubleQuotes = "Quoting in PowerShell › Double quotes (sec-b8n3r7tz)";
    const string Expands = "In PowerShell, a string in double quotes expands variables, while a string in single quotes keeps them as written.";
    const string Backtick = "A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written.";
    const string Escape = "The backtick is the escape character of PowerShell.";
    const string CaretPassage = "\nPassages in copies, unchecked material: 1 passage in 1 copy; read a copy with with_content and piece, and as_text for a PDF, .docx or mail, before you rely on it\n  Notes on cmd.exe from a session (src-r6t3n8wd), piece 1: The caret escapes the next character in cmd.exe; a zeppelin is not named here.";

    Task<string> Search(Dictionary<string, object?> arguments) => example.Client.AnswerAsync("search", arguments);

    Task<string> Refusal(Dictionary<string, object?> arguments) => example.Client.RefusalAsync("search", arguments);

    [Fact]
    public async Task The_example_of_the_interface_answers_as_it_shows_in_the_form_for_use()
    {
        Assert.Equal(
            $"3 hits\n{DoubleQuotes}\n  {Expands}\n  {Backtick} (possible, check pending)\nPage: Quoting in PowerShell (pg-h3v8n2qd). How PowerShell reads quotes and escapes in strings, also called quoting rules or string literals.",
            await Search(new() { ["words"] = "double quotes variables" }));
    }

    [Fact]
    public async Task The_example_of_the_interface_answers_as_it_shows_in_the_full_form()
    {
        Assert.Equal(
            $"3 hits\n{DoubleQuotes}\n  stm-3fq8wz2k probable: {Expands}\n  stm-h7m2p4xa possible, marked: {Backtick}\nPage: Quoting in PowerShell (pg-h3v8n2qd). How PowerShell reads quotes and escapes in strings, also called quoting rules or string literals.",
            await Search(new() { ["words"] = "double quotes variables", ["full"] = true }));
    }

    [Fact]
    public async Task A_word_finds_its_other_forms()
    {
        Assert.Equal($"1 hit\n{DoubleQuotes}\n  {Expands}", await Search(new() { ["words"] = "expanded" }));
    }

    [Fact]
    public async Task A_client_of_the_initialize_handshake_searches_alike()
    {
        await using var client = await McpCalls.ConnectAsync(example.Server, "2025-11-25");

        Assert.Equal(
            "1 hit\nStatement (stm-8vq2m4kx): The caret escapes the next character in cmd.exe. (doubtful)" + CaretPassage,
            await client.AnswerAsync("search", new() { ["words"] = "caret" }));
    }

    [Fact]
    public async Task A_statement_on_no_page_stands_alone_with_its_identifier()
    {
        Assert.Equal(
            "1 hit\nStatement stm-8vq2m4kx doubtful: The caret escapes the next character in cmd.exe." + CaretPassage,
            await Search(new() { ["words"] = "caret", ["full"] = true }));
    }

    [Fact]
    public async Task An_entry_whose_file_is_faulty_is_not_found_while_a_copys_content_is_found_apart()
    {
        Assert.Equal("0 hits" + CaretPassage, await Search(new() { ["words"] = "zeppelin" }));
    }

    [Fact]
    public async Task Kind_narrows_the_hits_to_one_kind()
    {
        Assert.Equal(
            "1 hit\nTag: powershell (tag-c4n7r2ve). Knowledge about PowerShell, its syntax and its pitfalls, in Windows PowerShell 5.1 and PowerShell 7.",
            await Search(new() { ["words"] = "powershell", ["kind"] = "tag" }));
    }

    [Fact]
    public async Task Tag_and_without_tag_narrow_to_the_statements_that_carry_a_tag_or_do_not()
    {
        Assert.Equal($"1 hit\n{DoubleQuotes}\n  {Expands}", await Search(new() { ["words"] = "string", ["tag"] = "tag-g9d3x6sb" }));
        Assert.Equal($"1 hit\n{DoubleQuotes}\n  {Backtick} (possible, check pending)", await Search(new() { ["words"] = "string", ["without_tag"] = "tag-g9d3x6sb" }));
    }

    [Fact]
    public async Task Tag_and_without_tag_take_a_tags_name_in_any_case()
    {
        Assert.Equal($"1 hit\n{DoubleQuotes}\n  {Expands}", await Search(new() { ["words"] = "string", ["tag"] = " strings " }));
        Assert.Equal($"1 hit\n{DoubleQuotes}\n  {Backtick} (possible, check pending)", await Search(new() { ["words"] = "string", ["without_tag"] = "Strings" }));
    }

    [Fact]
    public async Task By_model_narrows_to_the_entries_holding_a_judgment_of_the_model()
    {
        // The statement stands on two pages: it is shown under both sections and counted once.
        Assert.Equal(
            $"1 statement\nCalling PowerShell from cmd.exe › Escapes in cmd.exe (sec-p9r4t6vy)\n  {Escape} (unassessed)\nQuoting in PowerShell › Escapes (sec-m5q8t2wn)\n  {Escape} (unassessed)",
            await Search(new() { ["kind"] = "statement", ["by_model"] = "claude-sonnet-5-5" }));
        Assert.Equal(
            "1 origin\nOrigin: The user (ori-w3k9p2fm). The user's own words in a conversation.",
            await Search(new() { ["kind"] = "origin", ["by_model"] = "claude-sonnet-5-5" }));
        Assert.Equal(
            "1 source\nSource: Notes on cmd.exe from a session (src-r6t3n8wd). Written down on 2026-11-27.",
            await Search(new() { ["kind"] = "source", ["by_model"] = "claude-sonnet-5-5" }));
        // A page's build is a record of an act, not a judgment.
        Assert.Equal("0 pages", await Search(new() { ["kind"] = "page", ["by_model"] = "claude-sonnet-5-5" }));
    }

    [Fact]
    public async Task Location_narrows_to_the_exact_address()
    {
        Assert.Equal(
            "1 source\nSource: PowerShell language specification (src-9w4k2m7q).",
            await Search(new() { ["kind"] = "source", ["location"] = "https://learn.microsoft.com/powershell/scripting/lang-spec/chapter-01" }));
        Assert.Equal("0 sources", await Search(new() { ["kind"] = "source", ["location"] = "https://learn.microsoft.com/powershell/scripting/lang-spec/chapter-0" }));
        Assert.Equal(
            "1 hit\nOrigin: Microsoft Learn, PowerShell documentation (ori-k2m4x7pq). Microsoft's documentation of PowerShell, written by the product team.",
            await Search(new() { ["words"] = "microsoft", ["location"] = "https://learn.microsoft.com/powershell/" }));
    }

    [Fact]
    public async Task Without_words_search_lists_every_entry_of_the_kind()
    {
        Assert.Equal(
            "2 tags\nTag: powershell (tag-c4n7r2ve). Knowledge about PowerShell, its syntax and its pitfalls, in Windows PowerShell 5.1 and PowerShell 7.\nTag: strings (tag-g9d3x6sb). Knowledge about text values and their literals in programming languages.",
            await Search(new() { ["kind"] = "tag" }));
        // Statements follow the pages by title and their sections in order, then those on no page.
        Assert.Equal(
            $"4 statements\nCalling PowerShell from cmd.exe › Escapes in cmd.exe (sec-p9r4t6vy)\n  {Escape} (unassessed)\nQuoting in PowerShell › Escapes (sec-m5q8t2wn)\n  {Escape} (unassessed)\n{DoubleQuotes}\n  {Expands}\n  {Backtick} (possible, check pending)\nStatement (stm-8vq2m4kx): The caret escapes the next character in cmd.exe. (doubtful)",
            await Search(new() { ["kind"] = "statement" }));
    }

    [Fact]
    public async Task A_limit_shows_the_best_hits_and_says_how_many_more_there_are()
    {
        string answer = await Search(new() { ["words"] = "powershell", ["limit"] = 1 });

        string[] lines = answer.Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal("7 hits", lines[0]);
        Assert.Equal("6 more; raise limit to see them", lines[2]);
    }

    [Fact]
    public async Task Very_common_words_and_punctuation_alone_find_nothing_and_the_refusal_says_why()
    {
        const string Nothing = "The words hold nothing a search can find: very common words such as the or of count for nothing, and so do punctuation and runs of more than 64 letters and digits. Search with other words.";
        Assert.Equal(Nothing, await Refusal(new() { ["words"] = "the of" }));
        Assert.Equal(Nothing, await Refusal(new() { ["words"] = "???" }));
        Assert.Equal(Nothing, await Refusal(new() { ["words"] = new string('7', 65) }));
    }

    [Fact]
    public async Task A_call_that_cannot_be_answered_is_refused_with_what_to_do()
    {
        Assert.Equal("Give the words to search for, or a kind to list every entry of it.", await Refusal([]));
        Assert.Equal(
            "tag holds bash, which is neither the name nor the identifier of a tag of the store. Search with kind tag to see the tags.",
            await Refusal(new() { ["words"] = "string", ["tag"] = "bash" }));
        Assert.Equal(
            "tag-zzzzzzzz is no tag of the store. Search with kind tag to see the tags.",
            await Refusal(new() { ["words"] = "string", ["without_tag"] = "tag-zzzzzzzz" }));
        Assert.Equal(
            "tag and without_tag narrow statements and tasks, so they do not go with kind page.",
            await Refusal(new() { ["kind"] = "page", ["tag"] = "tag-c4n7r2ve" }));
        Assert.Equal(
            "location narrows sources and origins, so it does not go with kind statement.",
            await Refusal(new() { ["kind"] = "statement", ["location"] = "https://learn.microsoft.com/powershell/" }));
        Assert.Equal("limit is 0, where a whole number from 1 on belongs.", await Refusal(new() { ["words"] = "string", ["limit"] = 0 }));
        Assert.Equal("kind is planet, where origin, source, statement, page, tag, term or task belongs.", await Refusal(new() { ["kind"] = "planet" }));
    }
}

/// <summary>How search orders its hits, in stores whose numbers decide the order.</summary>
public sealed class SearchOrderTests : IDisposable
{
    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    [Fact]
    public async Task Hits_holding_more_of_the_words_come_first_and_rare_words_weigh_more()
    {
        store
            .Statement("stm-a1b2c3d4", "A column holds values of one kind.")
            .Statement("stm-e5f6g7h8", "A table holds rows.")
            .Statement("stm-j9k0m1n2", "A table lists rows.")
            .Statement("stm-p3q4r5s6", "A table sorts rows.")
            .Statement("stm-t7v8w9x0", "Rows can be sorted.");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        // column stands in one statement and table in three, so the column weighs more.
        Assert.Equal(
            "4 hits\nStatement (stm-a1b2c3d4): A column holds values of one kind. (unassessed)\nStatement (stm-e5f6g7h8): A table holds rows. (unassessed)\nStatement (stm-j9k0m1n2): A table lists rows. (unassessed)\nStatement (stm-p3q4r5s6): A table sorts rows. (unassessed)",
            await client.AnswerAsync("search", new() { ["words"] = "column table" }));
        // The weighting alone would put the rare column ahead of table and row together; the
        // statements holding two of the words come first all the same.
        Assert.Equal(
            "5 hits\nStatement (stm-e5f6g7h8): A table holds rows. (unassessed)\nStatement (stm-j9k0m1n2): A table lists rows. (unassessed)\nStatement (stm-p3q4r5s6): A table sorts rows. (unassessed)\nStatement (stm-a1b2c3d4): A column holds values of one kind. (unassessed)\nStatement (stm-t7v8w9x0): Rows can be sorted. (unassessed)",
            await client.AnswerAsync("search", new() { ["words"] = "column table row" }));
    }
}

/// <summary>An answer that would grow past the size a client takes in one piece.</summary>
public sealed class SearchLongAnswerTests : IDisposable
{
    const string Alphabet = "0123456789abcdefghjkmnpqrstvwxyz";

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    [Fact]
    public async Task An_answer_stops_below_50000_characters_and_says_how_many_more_there_are()
    {
        // 200 statements of about 330 characters each would make an answer of about 66,000.
        string text = "A river carries water to the sea " + string.Concat(Enumerable.Repeat("and every stretch of its bed shapes the land around it, ", 5)).TrimEnd(' ', ',') + ".";
        for (int number = 0; number < 200; number++)
            store.Statement($"stm-{Id(number)}", text);
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string answer = await client.AnswerAsync("search", new() { ["words"] = "river", ["limit"] = 500 });

        Assert.True(answer.Length < 50_000, $"The answer holds {answer.Length} characters.");
        string[] lines = answer.Split('\n');
        Assert.Equal("200 hits", lines[0]);
        string[] shown = Statements(lines);
        Assert.InRange(shown.Length, 100, 199);
        Assert.Equal($"{200 - shown.Length} more; the answer reached its size limit, so call again with after {shown[^1]} to see them", lines[^1]);
    }

    [Fact]
    public async Task A_list_too_long_for_one_answer_goes_on_behind_the_entry_the_last_line_names()
    {
        for (int number = 0; number < 300; number++)
            store.Write($"pages/pg-{Id(number)}.md", $"---\ntitle: Page {number:000}\ndescription: {string.Concat(Enumerable.Repeat("What this page tells about its subject. ", 12)).TrimEnd()}\nbuilt: {TestStore.Judged()}\n---\nAn introduction.\n\n## Scope {{#sec-{Id(number)}}}\n\nCovers its subject.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        var answers = await ToTheEnd(client, new() { ["kind"] = "page", ["limit"] = 1000 });

        Assert.True(answers.Count > 1, "One answer held the whole list.");
        Assert.All(answers, answer => Assert.Equal("300 pages", answer.Split('\n')[0]));
        Assert.Equal(
            Enumerable.Range(0, 300).Select(number => $"pg-{Id(number)}"),
            answers.SelectMany(answer => Regex.Matches(answer, @"(?m)^Page: .*? \((pg-\w{8})\)").Select(match => match.Groups[1].Value)));

        // The limit counts from where the list goes on.
        string next = await client.AnswerAsync("search", new() { ["kind"] = "page", ["limit"] = 1, ["after"] = $"pg-{Id(9)}" });
        Assert.Contains($"\nPage: Page 010 (pg-{Id(10)}).", next);
        Assert.EndsWith("\n289 more; raise limit to see them", next);
        Assert.Equal("300 pages", await client.AnswerAsync("search", new() { ["kind"] = "page", ["after"] = $"pg-{Id(299)}" }));
    }

    [Fact]
    public async Task A_search_whose_hits_stand_under_sections_goes_on_to_its_end_without_a_gap_or_a_repeat()
    {
        // The ranks alternate between the sections, and the hits of one section alone pass the limit.
        const int Sections = 2, Each = 160;
        string filling = string.Concat(Enumerable.Repeat("and every stretch of its bed shapes the land around it, ", 5)).TrimEnd(' ', ',');
        for (int number = 0; number < Sections * Each; number++)
            store.Statement($"stm-{Id(number)}", $"A river {string.Concat(Enumerable.Repeat("river ", number * 7 % 11))}carries water {filling}.");
        store.Write("pages/pg-00000001.md", $"---\ntitle: Rivers\ndescription: Rivers.\nbuilt: {TestStore.Judged()}\n---\nAn introduction.\n\n"
            + string.Concat(Enumerable.Range(0, Sections).Select(section => $"## Part {section} {{#sec-{Id(section)}}}\n\n{string.Concat(Enumerable.Range(section * Each, Each).Select(number => $"- stm-{Id(number)}\n"))}\n"))
            + $"## Scope {{#sec-{Id(Sections)}}}\n\nCovers rivers.\n");
        // Every second statement stands on a section of another page as well, so an answer shows it twice.
        store.Write("pages/pg-00000002.md", $"---\ntitle: Waters\ndescription: Waters.\nbuilt: {TestStore.Judged()}\n---\nAn introduction.\n\n## All {{#sec-{Id(Sections + 1)}}}\n\n{string.Concat(Enumerable.Range(0, Each).Select(number => $"- stm-{Id(number * 2)}\n"))}\n## Scope {{#sec-{Id(Sections + 2)}}}\n\nCovers waters.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        var answers = await ToTheEnd(client, new() { ["words"] = "river", ["kind"] = "statement", ["limit"] = 1000, ["full"] = true });

        Assert.InRange(answers.Count, 3, 6);
        Assert.Equal(
            Enumerable.Range(0, Sections * Each).Select(number => $"stm-{Id(number)}"),
            answers.SelectMany(answer => Statements(answer.Split('\n')).Distinct()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task An_entry_the_search_does_not_find_is_no_place_to_go_on_from()
    {
        store.Statement("stm-00000001", "A river carries water.").Statement("stm-00000002", "A road carries cars.");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        foreach (string id in new[] { "stm-00000002", "stm-00000003" })
        {
            Assert.Equal($"after is {id}, which this search does not find, so it cannot go on behind it. Keep the rest of the call as it was, or search again without after.",
                await client.RefusalAsync("search", new() { ["words"] = "river", ["after"] = id }));
        }
        // An empty text counts as left out, as with words.
        Assert.StartsWith("1 hit\n", await client.AnswerAsync("search", new() { ["words"] = "river", ["after"] = "" }));
    }

    /// <summary>The answers of a search called again behind the entry each names, until one is not cut; for a search that finds no passages in copies, whose line would follow that entry's.</summary>
    static async Task<List<string>> ToTheEnd(McpClient client, Dictionary<string, object?> arguments)
    {
        var answers = new List<string>();
        while (true)
        {
            string answer = await client.AnswerAsync("search", arguments);
            Assert.True(answer.Length < 50_000, $"The answer holds {answer.Length} characters.");
            answers.Add(answer);
            if (Regex.Match(answer, @"\n\d+ more; the answer reached its size limit, so call again with after (\S+) to see them\z") is not { Success: true } more)
                return answers;
            Assert.True(answers.Count < 20, "The search does not come to its end.");
            arguments["after"] = more.Groups[1].Value;
        }
    }

    /// <summary>The identifiers of the statements an answer shows, alone or in the full form under their section.</summary>
    static string[] Statements(IEnumerable<string> lines) =>
        lines.Select(line => Regex.Match(line, @"^(?:Statement \(|  )(stm-\w{8})")).Where(match => match.Success).Select(match => match.Groups[1].Value).ToArray();

    /// <summary>Eight characters of an identifier, for numbers up to 32 to the eighth power.</summary>
    static string Id(int number)
    {
        var characters = new char[8];
        for (int index = 7; index >= 0; index--, number /= 32)
            characters[index] = Alphabet[number % 32];
        return new string(characters);
    }
}

/// <summary>What search answers while the server cannot use its data folder, and after it can.</summary>
public sealed class SearchWithoutDataFolderTests : IDisposable
{
    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    [Fact]
    public async Task Without_a_data_folder_search_refuses_and_points_to_the_web_view()
    {
        await using var server = await ServerProcess.StartAsync();
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Equal(
            $"McDarg has no data folder yet. Ask the user to choose one in the web view at http://127.0.0.1:{server.Port}/, then repeat the call.",
            await client.RefusalAsync("search", new() { ["words"] = "string" }));
    }

    [Fact]
    public async Task A_missing_data_folder_is_read_from_the_next_call_once_it_is_back()
    {
        string missing = Path.Combine(store.Folder, "gone");
        await using var server = await ServerProcess.StartAsync(missing);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Equal(
            $"The data folder {missing} is missing. McDarg starts reading it again at the next call. Ask the user to make it available, such as by connecting its drive, then repeat the call.",
            await client.RefusalAsync("search", new() { ["kind"] = "tag" }));

        Directory.CreateDirectory(Path.Combine(missing, "tags"));
        File.WriteAllText(Path.Combine(missing, "tags", "tag-c4n7r2ve.md"), $"---\nname: powershell\ndescribed: {TestStore.Judged()}\n---\nKnowledge about PowerShell.\n");

        // The next call starts the reading, which runs in the background, and refuses while it lasts.
        Assert.StartsWith($"McDarg is reading its data folder {missing}, which it began at ",
            await client.RefusalAsync("search", new() { ["kind"] = "tag" }));
        await server.WaitUntilServingAsync();
        Assert.Equal("1 tag\nTag: powershell (tag-c4n7r2ve). Knowledge about PowerShell.", await client.AnswerAsync("search", new() { ["kind"] = "tag" }));
        Assert.True(File.Exists(Path.Combine(missing, "settings.yaml")));
    }
}
