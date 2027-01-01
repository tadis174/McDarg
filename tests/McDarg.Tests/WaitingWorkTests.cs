using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// What the tool waiting_work counts and lists: the work that waits for a judgment, each kind the
/// oldest first but the marked statements, the most read first, and the entries read often, which
/// ReadCountTests covers.
/// </summary>
public sealed partial class WaitingWorkTests : IAsyncLifetime
{
    const string Minute = @"\d{4}-\d\d-\d\dT\d\d:\d\dZ";

    readonly TestStore folder = new();
    ServerProcess server = null!;
    Writer store = null!;

    public async ValueTask InitializeAsync()
    {
        // A tag whose file holds a field no tag has, which the start reports.
        folder.Write("tags/tag-c4n7r2ve.md", $"---\nname: quoting\ncolour: blue\ndescribed: {TestStore.Judged()}\n---\nKnowledge about quoting.\n");
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
    }

    public async ValueTask DisposeAsync()
    {
        await store.Client.DisposeAsync();
        await server.DisposeAsync();
        folder.Dispose();
    }

    Task<string> Waiting(string? work = null, int? limit = null, params string[] leaveOut) =>
        store.Client.AnswerAsync("waiting_work", new() { ["work"] = work, ["limit"] = limit, ["leave_out"] = leaveOut.Length > 0 ? leaveOut : null });

    [Fact]
    public async Task The_overview_counts_each_kind_and_a_marked_statement_is_listed_with_what_changed()
    {
        var source = await store.Reference("about_Quoting_Rules");
        var statement = await store.Statement("In PowerShell, a string in double quotes expands variables.", [Writer.Supports(source.Id, source.Sealed)]);
        await store.Statement("A here-string keeps its line breaks.", trust: null);
        await store.Write("write_source", new() { ["id"] = source.Id, ["sealed"] = await store.SealedOf(source.Id), ["fingerprint"] = "sha256:" + new string('2', 64) });

        await store.TextCopy("Minutes nobody has read yet", "We met.\n");

        Assert.Equal("Waiting work: marked 1, unassessed 1, uninterpreted 1, origin_record 0, read_often 0, due 0, report 1, text 0", await Waiting());
        Assert.Matches($"^1 marked statement, the most read first, then the oldest\n- {statement.Id} since {Minute}: {source.Id} now v2, checked v1\n  In PowerShell, a string in double quotes expands variables\\.$",
            await Waiting("marked"));
    }

    [Fact]
    public async Task Marked_statements_are_listed_the_most_read_first_and_of_equally_read_ones_the_older_mark_first()
    {
        var first = await store.Reference("about_Quoting_Rules");
        var second = await store.Reference("about_Here_Strings", digit: '3');
        var third = await store.Reference("about_Escapes", digit: '4');
        var older = await store.Statement("A string in double quotes expands variables.", [Writer.Supports(first.Id, first.Sealed)]);
        var newer = await store.Statement("A here-string keeps its line breaks.", [Writer.Supports(second.Id, second.Sealed)]);
        var newest = await store.Statement("A backtick escapes the next character.", [Writer.Supports(third.Id, third.Sealed)]);
        foreach (var source in new[] { first, second, third })
            await store.Write("write_source", new() { ["id"] = source.Id, ["sealed"] = await store.SealedOf(source.Id), ["fingerprint"] = "sha256:" + new string('9', 64) });
        // The newest mark is read twice and the newer once, so that the oldest first would list them the other way round.
        await store.Read(newest.Id);
        await store.Read(newest.Id);
        await store.Read(newer.Id);

        Assert.Matches($"^3 marked statements, the most read first, then the oldest\n- {newest.Id} since [^\n]+\n  [^\n]+\n- {newer.Id} since [^\n]+\n  [^\n]+\n- {older.Id} since ",
            await Waiting("marked"));

        // Of equally often read ones, the older mark comes first.
        await store.Read(older.Id);
        await store.Read(older.Id);
        Assert.Matches($"^3 marked statements, the most read first, then the oldest\n- {older.Id} since [^\n]+\n  [^\n]+\n- {newest.Id} since [^\n]+\n  [^\n]+\n- {newer.Id} since ",
            await Waiting("marked"));
    }

    [Fact]
    public async Task Unassessed_statements_and_uninterpreted_sources_are_listed_the_oldest_first()
    {
        var first = await store.Statement("The first statement waits longest.", trust: null);
        var second = await store.Statement("The second statement waits less long.", trust: null);
        var read = await store.Reference("A page read twice");
        await store.Write("write_source", new() { ["id"] = read.Id, ["sealed"] = read.Sealed, ["interpreted"] = true, ["hard_to_reread"] = true });
        await store.Write("write_source", new() { ["id"] = read.Id, ["sealed"] = await store.SealedOf(read.Id), ["fingerprint"] = "sha256:" + new string('5', 64) });
        var never = await store.TextCopy("A page never read", "Nobody read this.\n");

        Assert.Matches($"^2 unassessed statements, the oldest first\n- {first.Id} since {Minute}\n  The first statement waits longest\\.\n1 more; raise limit to see them$", await Waiting("unassessed", 1));
        Assert.Matches($"^2 uninterpreted sources, the oldest first\n- {read.Id} A page read twice since {Minute}: version 2 read, version 1 interpreted\n- {never.Id} A page never read since {Minute}: never interpreted$",
            await Waiting("uninterpreted"));

        await store.Write("write_source", new() { ["id"] = read.Id, ["sealed"] = await store.SealedOf(read.Id), ["interpreted"] = true });
        Assert.Matches($"^1 uninterpreted source, the oldest first\n- {never.Id} ", await Waiting("uninterpreted"));
        Assert.Matches($"^2 unassessed statements, the oldest first\n- {first.Id} since {Minute}\n  The first statement waits longest\\.\n- {second.Id} since ", await Waiting("unassessed"));
    }

    [Fact]
    public async Task Entries_left_out_make_room_for_those_behind_them_and_are_counted()
    {
        var first = await store.Statement("The first statement waits longest.", trust: null);
        var second = await store.Statement("The second statement waits less long.", trust: null);
        var third = await store.Statement("The third statement waits least.", trust: null);

        Assert.Matches($"^3 unassessed statements, 1 left out, the oldest first\n- {second.Id} since {Minute}\n  The second statement waits less long\\.\n1 more; raise limit to see them$",
            await Waiting("unassessed", 1, first.Id));
        // An entry that does not wait changes nothing.
        Assert.Matches($"^3 unassessed statements, 2 left out, the oldest first\n- {third.Id} since [^\n]+\n  [^\n]+$",
            await Waiting("unassessed", null, second.Id, first.Id, "stm-00000000"));

        Assert.Equal("leave_out leaves entries out of the list of one kind of work. Name the kind in work as well.",
            await store.Client.RefusalAsync("waiting_work", new() { ["leave_out"] = new[] { first.Id } }));
        Assert.Equal("leave_out names entries by their identifier, and a report has none. Call again without it.",
            await store.Client.RefusalAsync("waiting_work", new() { ["work"] = "report", ["leave_out"] = new[] { "tags/tag-c4n7r2ve.md" } }));
    }

    [Fact]
    public async Task A_list_longer_than_an_answer_is_worked_through_to_its_end_although_its_first_entries_stay()
    {
        const int Count = 140;
        // Long texts, of which about a hundred fill an answer.
        string rest = string.Join(' ', Enumerable.Repeat("stays unassessed", 30));
        var ids = new List<string>();
        for (int number = 1; number <= Count; number++)
            ids.Add((await store.Statement($"Statement {number} {rest}.", trust: null)).Id);

        string whole = await Waiting("unassessed", Count);
        Assert.EndsWith("the answer reached its size limit and is cut here; lower limit, or name the entries shown in leave_out to see those behind them.", whole);
        Assert.DoesNotContain(ids[^1], whole);

        // A run that can settle none of them still reaches each one once, portion by portion.
        var left = new List<string>();
        while (Listed().Matches(await Waiting("unassessed", 20, [.. left])) is { Count: > 0 } portion)
        {
            Assert.InRange(portion.Count, 1, 20);
            left.AddRange(portion.Select(match => match.Groups[1].Value));
            Assert.True(left.Count <= Count, "A portion repeated entries that were left out.");
        }
        Assert.Equal(ids.Order(StringComparer.Ordinal), left.Order(StringComparer.Ordinal));
    }

    [GeneratedRegex("^- (stm-[0-9a-z]{8}) ", RegexOptions.Multiline)]
    private static partial Regex Listed();

    [Fact]
    public async Task An_origin_waits_while_its_record_crosses_a_threshold_until_its_rating_is_given_again()
    {
        var origin = await store.Origin("A careful blog");
        var other = await store.Origin("A second blog");
        var own = await store.Reference("A post of the careful blog", origin.Id, '7');
        var confirming = await store.Reference("A post of the second blog", other.Id, '8');
        // The second blog only lets the claims be derived, so that it states none itself and has no record of its own.
        for (int count = 1; count <= 3; count++)
            await store.Statement($"Claim {count} of the careful blog holds.", [Writer.Supports(own.Id, own.Sealed), Writer.Supports(confirming.Id, confirming.Sealed, "derived")]);

        Assert.Matches($"^1 origin whose record no longer fits its rating, the oldest first\n- {origin.Id} A careful blog since {Minute}: rated untested; of 3 statements its sources state or contradict, sources of other origins confirm 3 and contradict 0$",
            await Waiting("origin_record"));

        Assert.Contains("rating untested confirmed", await store.Write("write_origin", new() { ["id"] = origin.Id, ["sealed"] = await store.SealedOf(origin.Id), ["rating"] = "untested" }));
        Assert.Equal("0 origins whose record no longer fits their rating, the oldest first", await Waiting("origin_record"));

        await store.Statement("Claim 4 of the careful blog holds.", [Writer.Supports(own.Id, own.Sealed), Writer.Supports(confirming.Id, confirming.Sealed, "derived")]);
        Assert.Matches($"^1 origin whose record no longer fits its rating, the oldest first\n- {origin.Id} A careful blog since {Minute}: rated untested; of 4 statements its sources state or contradict, sources of other origins confirm 4 and contradict 0$",
            await Waiting("origin_record"));
    }

    [Fact]
    public async Task A_contradicted_origin_whose_rating_was_given_again_waits_only_for_a_new_or_changed_contradiction()
    {
        var origin = await store.Origin("A trusted blog", "reliable");
        var other = await store.Origin("A second blog");
        var own = await store.Reference("A post of the trusted blog", origin.Id, '7');
        var second = await store.Reference("A post of the second blog", other.Id, '8');
        // The second blog's claims are derived, so that it has no record of its own.
        Task<(string Id, string Sealed)> Contradicted(int number) =>
            store.Statement($"Disputed claim {number} holds.", [Writer.Supports(own.Id, own.Sealed), Writer.Contradicts(second.Id, second.Sealed, "derived")]);
        Task Change(string id, string sealedValue, string text) =>
            store.Write("write_statement", new() { ["id"] = id, ["sealed"] = sealedValue, ["text"] = text });
        async Task Confirm() =>
            Assert.Contains("rating reliable confirmed", await store.Write("write_origin", new() { ["id"] = origin.Id, ["sealed"] = await store.SealedOf(origin.Id), ["rating"] = "reliable" }));
        async Task Waits(int statements, int confirmed, int contradicted) =>
            Assert.Matches($"^1 origin whose record no longer fits its rating, the oldest first\n- {origin.Id} A trusted blog since {Minute}: rated reliable; of {statements} statements its sources state or contradict, sources of other origins confirm {confirmed} and contradict {contradicted}$",
                await Waiting("origin_record"));
        const string None = "0 origins whose record no longer fits their rating, the oldest first";

        var plain = await store.Statement("An undisputed claim holds.", [Writer.Supports(own.Id, own.Sealed)]);
        await Contradicted(1);
        Assert.Equal(None, await Waiting("origin_record"));
        var disputed = await Contradicted(2);
        await Waits(3, 0, 2);
        await Confirm();
        Assert.Equal(None, await Waiting("origin_record"));

        // A statement changed, one created and one confirmed say nothing new against the origin.
        await Change(plain.Id, await store.SealedOf(plain.Id), "An undisputed claim still holds.");
        await store.Statement("Another undisputed claim holds.", [Writer.Supports(own.Id, own.Sealed)]);
        await store.Statement("A shared claim holds.", [Writer.Supports(own.Id, own.Sealed), Writer.Supports(second.Id, second.Sealed, "derived")]);
        Assert.Equal(None, await Waiting("origin_record"));

        await Change(disputed.Id, await store.SealedOf(disputed.Id), "Disputed claim 2 holds in part.");
        await Waits(5, 1, 2);
        await Confirm();
        Assert.Equal(None, await Waiting("origin_record"));

        await Contradicted(3);
        await Waits(6, 1, 3);
    }

    [Fact]
    public async Task A_faulty_file_is_reported_with_its_error_and_its_content()
    {
        Assert.Equal(
            "1 report, the oldest first\n- tags/tag-c4n7r2ve.md: Line 3: colour is no field of its kind.\n```\n"
            + $"---\nname: quoting\ncolour: blue\ndescribed: {TestStore.Judged()}\n---\nKnowledge about quoting.\n```",
            await Waiting("report"));

        string anew = await store.Write("write_tag", new() { ["id"] = "tag-c4n7r2ve", ["sealed"] = await store.SealedOf("tag-c4n7r2ve"), ["name"] = "quoting", ["description"] = "Knowledge about quoting." });
        Assert.Matches("^tag-c4n7r2ve quoting written anew", anew);
        Assert.Equal("0 reports, the oldest first", await Waiting("report"));
    }
}
