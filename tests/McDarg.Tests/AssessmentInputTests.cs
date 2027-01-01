using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// From when an assessment counts each of its inputs: from the time the model received that input,
/// the time of the sealed value passed with it, so that what changed before the model read it marks
/// nothing, while a change after it does.
/// </summary>
public sealed class AssessmentInputTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    const string Time = @"\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{3}Z";

    Writer Store => new(empty.Client, empty.Store.Folder);

    /// <summary>Lets the server's clock, which counts milliseconds, move on, so that two steps never share a time.</summary>
    static Task Moment() => Task.Delay(20, TestContext.Current.CancellationToken);

    /// <summary>The marks of a statement in the full form, which stand in one line, parted by semicolons.</summary>
    static string[] Marks(string full) => Regex.Match(full, "\nMark: ([^\n]+)") is { Success: true } line ? line.Groups[1].Value.Split("; ") : [];

    [Fact]
    public async Task A_source_created_after_another_was_read_marks_nothing_since_the_model_read_it_after_its_assignment()
    {
        var older = await Store.Reference("An older page on locks", digit: '2');
        await Moment();
        var publisher = await Store.Origin("A publisher of newer pages on locks");
        var newer = await Store.Reference("A newer page on locks", publisher.Id, '3');

        var statement = await Store.Statement("Two pages on locks agree.", [Writer.Supports(older.Id, older.Sealed), Writer.Supports(newer.Id, newer.Sealed)]);

        Assert.Empty(Marks(await Store.Full(statement.Id)));
        string file = Store.File($"statements/{statement.Id}.md");
        Assert.Equal(2, Regex.Matches(file, $"\n    as-of: {Time}\n").Count);
        Assert.DoesNotContain("inputs-as-of", file);
    }

    [Fact]
    public async Task An_origin_rated_before_its_source_was_read_marks_nothing_while_one_rated_after_marks_the_statement()
    {
        var seen = await Store.Origin("A publisher rated before its page was read");
        var unseen = await Store.Origin("A publisher rated after its page was read");
        var first = await Store.Reference("A page whose publisher is rated after its read", unseen.Id, '4');
        var second = await Store.Reference("A page whose publisher is rated before its read", seen.Id, '5');
        string firstSealed = await Store.SealedOf(first.Id);
        await Moment();
        await Store.Write("write_origin", new() { ["id"] = seen.Id, ["sealed"] = seen.Sealed, ["rating"] = "reliable" });
        await Store.Write("write_origin", new() { ["id"] = unseen.Id, ["sealed"] = unseen.Sealed, ["rating"] = "reliable" });
        await Moment();
        string secondSealed = await Store.SealedOf(second.Id);

        var statement = await Store.Statement("Two rated publishers agree.", [Writer.Supports(first.Id, firstSealed), Writer.Supports(second.Id, secondSealed)]);

        Assert.StartsWith($"{unseen.Id} rated reliable since ", Assert.Single(Marks(await Store.Full(statement.Id))));
    }

    [Fact]
    public async Task An_origin_rated_between_the_reads_of_two_of_its_sources_marks_the_statement_since_a_sealed_value_need_not_show_the_rating()
    {
        var publisher = await Store.Origin("A publisher of two pages on flushing");
        var first = await Store.Reference("A first page on flushing", publisher.Id, '6');
        var second = await Store.Reference("A second page on flushing", publisher.Id, '7');
        string firstSealed = await Store.SealedOf(first.Id);
        await Moment();
        await Store.Write("write_origin", new() { ["id"] = publisher.Id, ["sealed"] = publisher.Sealed, ["rating"] = "reliable" });
        await Moment();
        string secondSealed = await Store.SealedOf(second.Id);

        var statement = await Store.Statement("Two pages of one publisher agree.", [Writer.Supports(first.Id, firstSealed), Writer.Supports(second.Id, secondSealed)]);

        Assert.StartsWith($"{publisher.Id} rated reliable since ", Assert.Single(Marks(await Store.Full(statement.Id))));
    }

    [Fact]
    public async Task Evidence_passed_again_without_an_assessment_keeps_the_times_its_assessment_counts_from()
    {
        var publisher = await Store.Origin("A publisher rated after a statement on its page");
        var page = await Store.Reference("A page on replacing files", publisher.Id, '8');
        var statement = await Store.Statement("A page on replacing files says one thing.", [Writer.Supports(page.Id, page.Sealed)]);
        await Moment();
        await Store.Write("write_origin", new() { ["id"] = publisher.Id, ["sealed"] = publisher.Sealed, ["rating"] = "reliable" });
        string marked = await Store.Full(statement.Id);
        Assert.StartsWith($"{publisher.Id} rated reliable since ", Assert.Single(Marks(marked)));

        await Store.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = McpCalls.Sealed(marked), ["evidence"] = new[] { Writer.Supports(page.Id, await Store.SealedOf(page.Id)) } });

        Assert.StartsWith($"{publisher.Id} rated reliable since ", Assert.Single(Marks(await Store.Full(statement.Id))));
    }

    [Fact]
    public async Task A_statement_file_with_a_single_inputs_as_of_counts_its_inputs_from_it_until_a_model_assesses_it_again()
    {
        using var store = new TestStore();
        store
            .Write("origins/ori-p7q2m4x9.md", $"---\ntitle: A publisher of pages on locks\nlocation: https://locks.example.org/\nrating:\n  level: reliable\n  since: 2026-11-27T20:00:00.000Z\n  judged: {Judged("2026-11-27T20:00:00.000Z")}\n---\nA publisher of pages on file locks.\n")
            .Write("sources/src-e4r1y2a3.md", LockPage("An early page on locks", "2026-11-27T20:01:00.000Z"))
            .Write("sources/src-k8t5n3w6.md", LockPage("A late page on locks", "2026-11-27T20:20:00.000Z"))
            .Write("statements/stm-d2f9h4j7.md", $"---\nversion: 1\nwritten: {Judged("2026-11-27T20:10:12.348Z")}\nevidence:\n  - id: src-e4r1y2a3\n    version: 1\n    derivation: stated\n    relation: supports\n    judged: {Judged("2026-11-27T20:10:12.348Z")}\n  - id: src-k8t5n3w6\n    version: 1\n    derivation: stated\n    relation: supports\n    judged: {Judged("2026-11-27T20:10:12.348Z")}\ntrust:\n  level: probable\n  since: 2026-11-27T20:10:12.348Z\n  inputs-as-of: 2026-11-27T20:10:05.913Z\n  judged: {Judged("2026-11-27T20:10:12.348Z")}\n---\nTwo pages on locks agree.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        // The early page was assigned to its origin before the single time, the late one after it.
        string before = await writer.Full("stm-d2f9h4j7");
        Assert.Contains("\n- src-e4r1y2a3 An early page on locks, checked v1 as of 2026-11-27T20:10Z: stated, supports ", before);
        Assert.Contains("\n- src-k8t5n3w6 A late page on locks, checked v1 as of 2026-11-27T20:10Z: stated, supports ", before);
        Assert.Equal(["src-k8t5n3w6 assigned to ori-p7q2m4x9 at 2026-11-27T20:20Z"], Marks(before));

        await writer.Write("write_statement", new() { ["id"] = "stm-d2f9h4j7", ["sealed"] = McpCalls.Sealed(before), ["trust"] = "probable" });

        Assert.Empty(Marks(await writer.Full("stm-d2f9h4j7")));
        string file = writer.File("statements/stm-d2f9h4j7.md");
        Assert.Equal(2, Regex.Matches(file, $"\n    as-of: {Time}\n").Count);
        Assert.DoesNotContain("inputs-as-of", file);
    }

    static string Judged(string at) => $"{{by: claude-code/2.1.331, model: claude-opus-5-5, at: {at}}}";

    /// <summary>A web page on file locks, read and assigned to ori-p7q2m4x9 at <paramref name="assigned"/>.</summary>
    static string LockPage(string title, string assigned) =>
        $"---\ntitle: {title}\nkind: reference\nlocation: https://locks.example.org/{title.Replace(' ', '-')}\nmedia-type: text/html\norigin:\n  id: ori-p7q2m4x9\n  judged: {Judged(assigned)}\nread:\n  version: 1\n  fingerprint: sha256:{new string('1', 64)}\n  at: {assigned}\n---\n";
}
