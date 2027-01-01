using System.Net.Http;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// Which sources wait for an interpretation, by how hard they are to read again, and what follows
/// when a new source names the one it replaces: the mark on the statements resting on that one, the
/// note wherever it shows, and how the replacement is taken back, merged and refused.
/// </summary>
public sealed class SourceVersionTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    const string Minute = @"\d{4}-\d\d-\d\dT\d\d:\d\dZ";

    static readonly HttpClient Http = new();

    Writer Store => new(empty.Client, empty.Store.Folder);

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The list of the sources that wait for an interpretation, those of every test of this class.</summary>
    Task<string> Uninterpreted() => empty.Client.AnswerAsync("waiting_work", new() { ["work"] = "uninterpreted", ["limit"] = 100 });

    /// <summary>Changes the source <paramref name="id"/> with its present sealed value.</summary>
    async Task<string> Change(string id, params (string Name, object? Value)[] fields)
    {
        var arguments = new Dictionary<string, object?> { ["id"] = id, ["sealed"] = await Store.SealedOf(id) };
        foreach (var (name, value) in fields)
            arguments[name] = value;
        return await Store.Write("write_source", arguments);
    }

    async Task<string> Refused(string id, params (string Name, object? Value)[] fields)
    {
        var arguments = new Dictionary<string, object?> { ["id"] = id, ["sealed"] = await Store.SealedOf(id) };
        foreach (var (name, value) in fields)
            arguments[name] = value;
        return await Store.Refused("write_source", arguments);
    }

    static string Print(char digit) => "sha256:" + new string(digit, 64);

    [Fact]
    public async Task A_reference_waits_for_an_interpretation_only_where_it_is_hard_to_read_again_and_then_after_every_change()
    {
        var code = await Store.Reference("Cart.cs of the shop");
        string created = await Store.Write("write_source", new()
        {
            ["title"] = "Specification of the protocol",
            ["location"] = "https://example.org/specification",
            ["fingerprint"] = Print('1'),
            ["hard_to_reread"] = true,
        });
        string hard = McpCalls.Id(created);
        var copy = await Store.TextCopy("Minutes nobody has read yet", "We met.\n");

        string first = await Uninterpreted();
        Assert.DoesNotContain(code.Id, first);
        Assert.Matches($"\n- {hard} Specification of the protocol since {Minute}: never interpreted(\n|$)", first);
        Assert.Matches($"\n- {copy.Id} Minutes nobody has read yet since {Minute}: never interpreted(\n|$)", first);
        Assert.Contains("\nhard-to-reread: true\nread:\n", Store.File($"sources/{hard}.md"));
        Assert.Contains("\nHard to read again, so it waits for an interpretation when it is new and after every change", await Store.Full(hard));

        foreach (string id in new[] { code.Id, hard, copy.Id })
            await Change(id, ("interpreted", true));
        string interpreted = await Uninterpreted();
        foreach (string id in new[] { code.Id, hard, copy.Id })
            Assert.DoesNotContain(id, interpreted);

        // Both references change, one by write_source and one by a report of many.
        await Change(code.Id, ("fingerprint", Print('2')));
        await Store.Write("check_references", new()
        {
            ["references"] = new[] { new Dictionary<string, object?> { ["location"] = "https://example.org/specification", ["fingerprint"] = Print('2') } },
        });
        string changed = await Uninterpreted();
        Assert.DoesNotContain(code.Id, changed);
        Assert.Matches($"\n- {hard} Specification of the protocol since {Minute}: version 2 read, version 1 interpreted(\n|$)", changed);

        // One found missing cannot be read, and one no longer said to be hard waits no more.
        await Change(hard, ("missing", true));
        Assert.DoesNotContain(hard, await Uninterpreted());
        await Change(hard, ("missing", false));
        Assert.Contains(hard, await Uninterpreted());
        Assert.Matches($"^{hard} Specification of the protocol changed, sealed ", await Change(hard, ("hard_to_reread", false)));
        Assert.DoesNotContain(hard, await Uninterpreted());
        Assert.DoesNotContain("hard-to-reread", Store.File($"sources/{hard}.md"));

        Assert.Equal($"hard_to_reread belongs to a reference, and {copy.Id} is a copy, which waits for its first interpretation without it. Leave it out.",
            await Refused(copy.Id, ("hard_to_reread", true)));
    }

    [Fact]
    public async Task A_new_source_that_names_the_one_it_replaces_marks_the_statements_resting_on_that_one_whose_text_stays()
    {
        var former = await Store.TextCopy("Minutes of the budget meeting", "The budget is 100.\n");
        var statement = await Store.Statement("The budget of the project is 100.", [Writer.Supports(former.Id, former.Sealed)]);

        string answer = await Store.Write("write_source", new()
        {
            ["title"] = "Minutes of the budget meeting, corrected",
            ["media_type"] = "text/plain",
            ["content"] = "The budget is 120.\n",
            ["replaces"] = former.Id,
        });
        string corrected = McpCalls.Id(answer);

        Assert.Matches($"^{corrected} Minutes of the budget meeting, corrected created, copy of 19 bytes, sealed {Writer.Sealed}\n"
            + $"It replaces {former.Id} Minutes of the budget meeting, which stays in the store\n1 statement marked for a check: {statement.Id}$", answer);
        Assert.Matches($"\nreplaced-by:\n  id: {corrected}\n  judged: {{by: mcdarg-tests/1\\.0, model: claude-opus-5-5, at: [^}}]+}}\n---\n", Store.File($"sources/{former.Id}.md"));
        Assert.DoesNotContain(former.Id, Store.File($"sources/{corrected}.md"));
        Assert.Matches($"\nMark: {former.Id} replaced by {corrected} at {Minute}\n", await Store.Full(statement.Id));
        Assert.EndsWith(" (check pending)", await Store.Read(statement.Id));
        Assert.EndsWith(":\nThe budget is 100.\n", await empty.Client.AnswerAsync("read", new() { ["id"] = former.Id, ["with_content"] = true }));

        // The former one is read in the new one's place no more, wherever it shows.
        string waiting = await Uninterpreted();
        Assert.Contains(corrected, waiting);
        Assert.DoesNotContain(former.Id, waiting);
        string note = $"({former.Id}), replaced by Minutes of the budget meeting, corrected ({corrected})";
        Assert.Equal($"Source: Minutes of the budget meeting {note}", await Store.Read(former.Id));
        string found = await empty.Client.AnswerAsync("search", new() { ["words"] = "budget meeting", ["kind"] = "source" });
        Assert.Contains($"\nSource: Minutes of the budget meeting {note}.", found);
        Assert.Contains($"\n  Minutes of the budget meeting {note}, piece 1: ", found);
        Assert.Matches($"\nReplaced by {corrected} Minutes of the budget meeting, corrected \\(claude-opus-5-5, {Minute}\\)(\n|$)", await Store.Full(former.Id));
        Assert.Contains($"\nReplaces {former.Id} Minutes of the budget meeting", await Store.Full(corrected));
        Assert.Equal($"1 reference to Minutes of the budget meeting, corrected ({corrected})\nSources it replaces:\n- {former.Id} Minutes of the budget meeting",
            await empty.Client.AnswerAsync("references", new() { ["id"] = corrected }));
        string page = await Http.GetStringAsync($"http://127.0.0.1:{empty.Server.Port}/{former.Id}", Cancel);
        Assert.Contains($"""<dt>Replaced by</dt><dd><a href="/{corrected}">Minutes of the budget meeting, corrected</a>; recorded by """, page);
        Assert.Contains($"""<dt>Replaces</dt><dd><a href="/{former.Id}">Minutes of the budget meeting</a></dd>""",
            await Http.GetStringAsync($"http://127.0.0.1:{empty.Server.Port}/{corrected}", Cancel));

        string hits = await Http.GetStringAsync($"http://127.0.0.1:{empty.Server.Port}/search?q=budget+meeting", Cancel);
        Assert.Equal(2, Regex.Count(hits, $"""<a href="/{former.Id}">Minutes of the budget meeting</a><span class="muted">, replaced by <a href="/{corrected}">Minutes of the budget meeting, corrected</a></span>"""));

        // Checked against the new one, the statement rests on it, and the former one can go.
        await Store.Write("write_statement", new()
        {
            ["id"] = statement.Id,
            ["sealed"] = await Store.SealedOf(statement.Id),
            ["text"] = "The budget of the project is 120.",
            ["evidence"] = new[] { Writer.Supports(corrected, await Store.SealedOf(corrected)) },
            ["trust"] = "probable",
        });
        Assert.DoesNotContain("Mark:", await Store.Full(statement.Id));
        Assert.StartsWith($"{former.Id} Minutes of the budget meeting deleted; ",
            await Store.Write("delete", new() { ["id"] = former.Id, ["sealed"] = await Store.SealedOf(former.Id), ["user_agreed"] = true }));
        Assert.DoesNotContain("Replaces", await Store.Full(corrected));
    }

    [Fact]
    public async Task An_assessment_given_again_after_the_replacement_ends_the_mark_and_a_replacement_taken_back_leaves_none()
    {
        var former = await Store.Reference("First edition of the handbook");
        var kept = await Store.Statement("The first edition of the handbook has nine chapters.", [Writer.Supports(former.Id, former.Sealed)]);
        var other = await Store.Statement("The handbook asks for a yearly review.", [Writer.Supports(former.Id, former.Sealed)]);
        var second = await Store.Reference("Second edition of the handbook", digit: '2');

        // A source already recorded can name the one it replaces, which changes that one alone.
        string before = Store.File($"sources/{second.Id}.md");
        Assert.Matches($"^{second.Id} Second edition of the handbook unchanged, sealed {second.Sealed[..9]}[^\n]+\nIt replaces {former.Id} First edition of the handbook, which stays in the store\n2 statements marked for a check: ",
            Regex.Replace(await Change(second.Id, ("replaces", former.Id)), "sealed .{9}", $"sealed {second.Sealed[..9]}"));
        Assert.Equal(before, Store.File($"sources/{second.Id}.md"));
        Assert.StartsWith($"{second.Id} Second edition of the handbook unchanged, sealed ", await Change(second.Id, ("replaces", former.Id)));

        // What a statement says of the former edition itself stays true, and a check says so.
        await Store.Write("write_statement", new() { ["id"] = kept.Id, ["sealed"] = await Store.SealedOf(kept.Id), ["trust"] = "probable" });
        Assert.DoesNotContain("Mark:", await Store.Full(kept.Id));
        Assert.Contains($"\nMark: {former.Id} replaced by {second.Id} at ", await Store.Full(other.Id));

        Assert.EndsWith($"\nIt no longer replaces {former.Id} First edition of the handbook", await Change(second.Id, ("replaces", "")));
        Assert.DoesNotContain("Mark:", await Store.Full(other.Id));
        Assert.DoesNotContain("replaced-by", Store.File($"sources/{former.Id}.md"));

        // Restoring the replacement counts as made now, so both statements wait for a check again.
        string list = await empty.Client.AnswerAsync("journal", new() { ["entry"] = former.Id, ["limit"] = 1 });
        string change = Regex.Match(list, $"\n({Writer.Change}) ").Groups[1].Value;
        Assert.Contains($"{(kept.Id.CompareTo(other.Id) < 0 ? $"{kept.Id}, {other.Id}" : $"{other.Id}, {kept.Id}")}\n", await Store.Write("take_back", new() { ["change"] = change }));
        Assert.Contains($"\nMark: {former.Id} replaced by {second.Id} at ", await Store.Full(kept.Id));
    }

    [Fact]
    public async Task A_replacement_that_names_itself_no_source_a_replaced_one_or_its_own_replacement_is_refused()
    {
        var first = await Store.Reference("Draft one of the plan");
        var second = await Store.Reference("Draft two of the plan", digit: '2');
        var third = await Store.Reference("Draft three of the plan", digit: '3');
        await Change(second.Id, ("replaces", first.Id));

        Assert.Equal("A source cannot replace itself.", await Refused(first.Id, ("replaces", first.Id)));
        Assert.Equal("src-00000000 is not a source of the store. Search for it, or check the identifier.", await Refused(third.Id, ("replaces", "src-00000000")));
        Assert.Equal($"{first.Id} is replaced already, by {second.Id} Draft two of the plan. Name {second.Id} in replaces where this source takes the place of that one; where that one never replaced {first.Id}, take it back first with replaces left empty in a change of {second.Id}.",
            await Refused(third.Id, ("replaces", first.Id)));

        await Change(third.Id, ("replaces", second.Id));
        Assert.StartsWith($"{third.Id} itself replaces {first.Id}, directly or over other sources, so {first.Id} cannot replace it.", await Refused(first.Id, ("replaces", third.Id)));
        Assert.Equal($"{third.Id} cannot be deleted while 1 entry refers to it: {second.Id}. Resolve them first, as references lists them, or name a replacement of the same kind.",
            await Store.Refused("delete", new() { ["id"] = third.Id, ["sealed"] = await Store.SealedOf(third.Id) }));
    }

    [Fact]
    public async Task A_merge_passes_a_replacement_on_and_refuses_one_that_would_have_two_sources_replace_each_other()
    {
        async Task<string> Merge(string id, string replacement) =>
            await Store.Write("delete", new() { ["id"] = id, ["sealed"] = await Store.SealedOf(id), ["replacement"] = replacement });

        // The new edition recorded twice: what its twin replaced, the one that stays replaces.
        var former = await Store.Reference("Edition of 2024");
        var twin = await Store.Reference("Edition of 2025, recorded twice", digit: '2');
        var current = await Store.Reference("Edition of 2025", digit: '3');
        var statement = await Store.Statement("The edition of 2024 has a glossary.", [Writer.Supports(former.Id, former.Sealed)]);
        await Change(twin.Id, ("replaces", former.Id));

        Assert.StartsWith($"{twin.Id} Edition of 2025, recorded twice merged into {current.Id} Edition of 2025: 1 former source points at it now\n", await Merge(twin.Id, current.Id));
        Assert.Contains($"\nreplaced-by:\n  id: {current.Id}\n", Store.File($"sources/{former.Id}.md"));
        Assert.Contains($"\nMark: {former.Id} replaced by {current.Id} at ", await Store.Full(statement.Id));

        // The former edition recorded twice: the one that stays is replaced as well.
        var twinOfFormer = await Store.Reference("Edition of 2024, recorded twice", digit: '4');
        var resting = await Store.Statement("The edition of 2024 has an index.", [Writer.Supports(twinOfFormer.Id, twinOfFormer.Sealed)]);
        Assert.Matches($"^{former.Id} Edition of 2024 merged into {twinOfFormer.Id} Edition of 2024, recorded twice: 1 statement points at it now; {twinOfFormer.Id} is replaced by {current.Id} Edition of 2025 now\n2 statements marked for a check: ",
            await Merge(former.Id, twinOfFormer.Id));
        Assert.Contains($"\nreplaced-by:\n  id: {current.Id}\n", Store.File($"sources/{twinOfFormer.Id}.md"));
        Assert.Contains($"\nMark: {twinOfFormer.Id} replaced by {current.Id} at ", await Store.Full(resting.Id));

        // A former edition merged into the one that replaced it leaves no replacement behind.
        await Merge(twinOfFormer.Id, current.Id);
        Assert.DoesNotContain("replaced-by", Store.File($"sources/{current.Id}.md"));
        Assert.DoesNotContain("Replace", await Store.Full(current.Id));

        var next = await Store.Reference("Edition of 2026", digit: '5');
        var last = await Store.Reference("Edition of 2027", digit: '6');
        await Change(next.Id, ("replaces", current.Id));
        await Change(last.Id, ("replaces", next.Id));
        Assert.StartsWith($"{next.Id} is replaced by {last.Id} and itself replaces {current.Id}, directly or over other sources, so the merge would have the two replace each other.",
            await Store.Refused("delete", new() { ["id"] = last.Id, ["sealed"] = await Store.SealedOf(last.Id), ["replacement"] = current.Id }));

        // The oldest of three editions merged into the newest, which replaces it over the one between.
        await Merge(current.Id, last.Id);
        Assert.DoesNotContain("replaced-by", Store.File($"sources/{last.Id}.md"));
        Assert.Contains($"\nreplaced-by:\n  id: {last.Id}\n", Store.File($"sources/{next.Id}.md"));

        // A new edition merged into the former one, which nothing replaces any more.
        Assert.StartsWith($"{last.Id} Edition of 2027 merged into {next.Id} Edition of 2026: 2 statements point at it now; {next.Id} is no longer replaced\n", await Merge(last.Id, next.Id));
        Assert.DoesNotContain("replaced-by", Store.File($"sources/{next.Id}.md"));
    }

    [Fact]
    public async Task Taking_back_a_change_is_refused_where_two_sources_would_then_replace_each_other()
    {
        var printed = await Store.Reference("Handbook, printed");
        var web = await Store.Reference("Handbook, on the web", digit: '2');
        await Change(web.Id, ("replaces", printed.Id));
        await Change(web.Id, ("replaces", ""));
        string list = await empty.Client.AnswerAsync("journal", new() { ["entry"] = printed.Id, ["limit"] = 1 });
        string freed = Regex.Match(list, $"\n({Writer.Change}) ").Groups[1].Value;
        await Change(printed.Id, ("replaces", web.Id));

        Assert.StartsWith($"Taking back {freed} would have {printed.Id} and {web.Id} replace each other, directly or over other sources.",
            await Store.Refused("take_back", new() { ["change"] = freed }));

        await Change(printed.Id, ("replaces", ""));
        await Store.Write("take_back", new() { ["change"] = freed });
        Assert.Contains($"\nreplaced-by:\n  id: {web.Id}\n", Store.File($"sources/{printed.Id}.md"));
    }

    [Fact]
    public async Task A_file_whose_new_fields_do_not_fit_is_reported_at_the_start()
    {
        using var folder = new TestStore();
        const string At = "2026-11-27T20:08:03.123Z";
        folder.Write("sources/src-k2m4x7pq.md", $"---\ntitle: A copy\nkind: copy\nmedia-type: text/plain\nhard-to-reread: true\nread:\n  version: 1\n  at: {At}\n---\n")
            .Write("sources/src-f8g9h2j3.md", $"---\ntitle: A reference\nkind: reference\nlocation: https://example.org/one\nread:\n  version: 1\n  at: {At}\nreplaced-by:\n  id: src-00000000\n  judged: {TestStore.Judged()}\n---\n")
            .Write("sources/src-w3k9p2fm.md", $"---\ntitle: Its own replacement\nkind: reference\nlocation: https://example.org/two\nread:\n  version: 1\n  at: {At}\nreplaced-by:\n  id: src-w3k9p2fm\n  judged: {TestStore.Judged()}\n---\n");
        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string reports = await client.AnswerAsync("waiting_work", new() { ["work"] = "report" });

        Assert.StartsWith("3 reports,", reports);
        Assert.Contains("\n- sources/src-k2m4x7pq.md: A copy waits for its first interpretation without it; hard-to-reread belongs to a reference.\n", reports);
        Assert.Contains("\n- sources/src-f8g9h2j3.md: It names src-00000000, which does not exist.\n", reports);
        Assert.Contains("\n- sources/src-w3k9p2fm.md: A source cannot be replaced by itself.\n", reports);
    }
}
