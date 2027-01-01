using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>What the tool take_back does: it restores the state before a change as a change of its own, marks what rests on it, and refuses what would overwrite later work, remove a copy or leave the store broken.</summary>
public sealed class TakeBackTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    const string Sealed = Writer.Sealed;

    Writer Store => new(empty.Client, empty.Store.Folder);

    /// <summary>The names of the changes that touched the entry, the newest first.</summary>
    async Task<List<string>> ChangesOf(string id)
    {
        string list = await empty.Client.AnswerAsync("journal", new() { ["entry"] = id });
        return list.Split('\n').Skip(1).Select(line => Regex.Match(line, $"^({Writer.Change}) ").Groups[1].Value).Where(name => name.Length > 0).ToList();
    }

    Task<string> TakeBack(string change) => Store.Write("take_back", new() { ["change"] = change });

    Task<string> Refused(string change) => Store.Refused("take_back", new() { ["change"] = change });

    [Fact]
    public async Task A_change_is_taken_back_as_a_change_of_its_own_which_can_be_taken_back_in_turn()
    {
        var (page, sections) = await Store.Page("Escapes in PowerShell", "Backtick", "Scope");
        var statement = await Store.Statement("A backtick before a dollar sign keeps the dollar sign.", trust: null, section: sections["Backtick"]);
        await Store.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = statement.Sealed, ["text"] = "A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written." });
        var changes = await ChangesOf(statement.Id);

        Assert.Equal($"{changes[1]} touches {statement.Id}, which {changes[0]} changed later. Take that change back first, or decide otherwise.", await Refused(changes[1]));

        string taken = await TakeBack(changes[0]);
        Assert.Matches($"^{Regex.Escape(changes[0])} taken back: {statement.Id} restored\n{statement.Id} sealed {Sealed}\n2 sections and pages this change touched have no reading text yet, to be written and checked with write_text: [^\n]+\nChange {Writer.Change}$", taken);
        Assert.StartsWith("---\nversion: 3\n", Store.File($"statements/{statement.Id}.md"));
        Assert.EndsWith("---\nA backtick before a dollar sign keeps the dollar sign.\n", Store.File($"statements/{statement.Id}.md"));

        string again = await TakeBack(Writer.ChangeOf(taken));
        Assert.Matches($"^{Regex.Escape(Writer.ChangeOf(taken))} taken back: {statement.Id} restored\n{statement.Id} sealed {Sealed}\n2 sections and pages this change touched have no reading text yet, to be written and checked with write_text: [^\n]+\nChange {Writer.Change}$", again);
        Assert.EndsWith("---\nA backtick before a dollar sign in a double-quoted string keeps the dollar sign as written.\n", Store.File($"statements/{statement.Id}.md"));
        Assert.StartsWith("---\nversion: 4\n", Store.File($"statements/{statement.Id}.md"));
        Assert.Contains($"\n- {statement.Id}\n", Store.File($"pages/{page}.md"));
    }

    [Fact]
    public async Task Taking_back_a_new_version_marks_the_statements_assessed_on_it()
    {
        var source = await Store.Reference("A manual that changes");
        var input = await Store.Statement("The manual names three options.", [Writer.Supports(source.Id, source.Sealed)]);
        await Store.Write("write_statement", new() { ["id"] = input.Id, ["sealed"] = input.Sealed, ["text"] = "The manual names four options.", ["trust"] = "probable" });
        var resting = await Store.Statement("Every option of the manual has a default.", [Writer.Supports(input.Id, await Store.SealedOf(input.Id), "derived")]);
        Assert.DoesNotContain("Mark:", await Store.Full(resting.Id));

        string taken = await TakeBack((await ChangesOf(input.Id))[0]);

        Assert.Matches($"^{Writer.Change} taken back: {input.Id} restored\n1 statement marked for a check: {resting.Id}\n{input.Id} sealed {Sealed}\nChange {Writer.Change}$", taken);
        Assert.Contains($"Mark: {input.Id} now v3, checked v2", await Store.Full(resting.Id));
        Assert.EndsWith("---\nThe manual names three options.\n", Store.File($"statements/{input.Id}.md"));
    }

    [Fact]
    public async Task Taking_back_a_rating_counts_its_level_as_set_now_and_marks_what_rests_on_its_sources()
    {
        var origin = await Store.Origin("A blog about shells");
        await Store.Write("write_origin", new() { ["id"] = origin.Id, ["sealed"] = origin.Sealed, ["rating"] = "reliable" });
        var source = await Store.Reference("A post about quoting", origin.Id, '3');
        var statement = await Store.Statement("Quoting a path keeps its spaces.", [Writer.Supports(source.Id, source.Sealed)]);

        string taken = await TakeBack((await ChangesOf(origin.Id))[0]);

        Assert.Matches($"^{Writer.Change} taken back: {origin.Id} A blog about shells restored\n1 statement marked for a check: {statement.Id}\n{origin.Id} sealed {Sealed}\nChange {Writer.Change}$", taken);
        Assert.Contains($"Mark: {origin.Id} rated untested since ", await Store.Full(statement.Id));
    }

    [Fact]
    public async Task A_copy_is_not_removed_by_taking_back_its_recording_and_a_deleted_copy_comes_back_whole()
    {
        string content = "Keep every path in quotes.\n";
        var copy = await Store.TextCopy("The user's rule on paths", content);
        string recorded = (await ChangesOf(copy.Id))[0];

        Assert.Equal($"Taking back {recorded} would remove the copy {copy.Id} The user's rule on paths, and a copy goes only with delete, after the user agreed. Ask the user, naming the copy, then delete it with delete and user_agreed, or decide otherwise.",
            await Refused(recorded));

        string deleted = await Store.Write("delete", new() { ["id"] = copy.Id, ["sealed"] = await Store.SealedOf(copy.Id), ["user_agreed"] = true });
        Assert.False(Store.Exists($"sources/{copy.Id}.txt"));
        string taken = await TakeBack(Writer.ChangeOf(deleted));

        Assert.Matches($"^{Regex.Escape(Writer.ChangeOf(deleted))} taken back: {copy.Id} The user's rule on paths restored\n{copy.Id} sealed {Sealed}\nChange {Writer.Change}$", taken);
        Assert.Equal(content, Store.File($"sources/{copy.Id}.txt"));
        Assert.Equal($"The user's rule on paths ({copy.Id}), text/plain:\n{content}", await empty.Client.AnswerAsync("read", new() { ["id"] = copy.Id, ["with_content"] = true }));
    }

    [Fact]
    public async Task Taking_back_what_another_entry_now_names_is_refused()
    {
        var source = await Store.Reference("A source others rest on", digit: '4');
        var statement = await Store.Statement("Something rests on the source.", [Writer.Supports(source.Id, source.Sealed)]);
        string recorded = (await ChangesOf(source.Id))[0];

        Assert.Equal($"Taking back {recorded} would remove {source.Id}, which {statement.Id} names. Change {statement.Id} first, or decide otherwise.", await Refused(recorded));
        Assert.True(Store.Exists($"sources/{source.Id}.md"));
    }

    [Fact]
    public async Task The_refusal_names_every_later_change_of_the_same_entries_the_newest_first()
    {
        var tag = await Store.Tag("often-changed");
        foreach (string description in new[] { "Knowledge changed once.", "Knowledge changed twice." })
            await Store.Write("write_tag", new() { ["id"] = tag.Id, ["sealed"] = await Store.SealedOf(tag.Id), ["description"] = description });
        var changes = await ChangesOf(tag.Id);

        Assert.Equal($"{changes[2]} touches entries that 2 later changes changed: {tag.Id} by {changes[0]}; {tag.Id} by {changes[1]}. Take those changes back first, the newest first, or decide otherwise.",
            await Refused(changes[2]));
    }

    [Fact]
    public async Task Taking_back_what_would_bring_back_a_faulty_file_is_refused()
    {
        using var folder = new TestStore();
        folder.Write("tags/tag-c4n7r2ve.md", $"---\nname: quoting\ncolour: blue\ndescribed: {TestStore.Judged()}\n---\nKnowledge about quoting.\n");
        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var own = new Writer(client, folder.Folder);
        await own.Write("write_tag", new() { ["id"] = "tag-c4n7r2ve", ["sealed"] = await own.SealedOf("tag-c4n7r2ve"), ["name"] = "quoting", ["description"] = "Knowledge about quoting." });
        string list = await client.AnswerAsync("journal", new() { ["entry"] = "tag-c4n7r2ve" });
        string anew = Regex.Match(list, $"\n({Writer.Change}) ").Groups[1].Value;

        Assert.Equal($"Taking back {anew} would bring back a faulty file for tag-c4n7r2ve: Line 3: colour is no field of its kind. Write tag-c4n7r2ve anew instead, or decide otherwise.",
            await own.Refused("take_back", new() { ["change"] = anew }));
    }

    [Fact]
    public async Task A_merge_is_taken_back_whole()
    {
        var (page, sections) = await Store.Page("Merging statements", "Claims", "Scope");
        var kept = await Store.Statement("A merge keeps one of two statements.");
        var duplicate = await Store.Statement("Merging keeps one statement of two.", section: sections["Claims"]);
        var resting = await Store.Statement("Two duplicates become one.", [Writer.Supports(duplicate.Id, duplicate.Sealed, "derived")]);
        string pageBefore = Store.File($"pages/{page}.md"), restingBefore = Store.File($"statements/{resting.Id}.md"), keptBefore = Store.File($"statements/{kept.Id}.md");
        string merged = await Store.Write("delete", new() { ["id"] = duplicate.Id, ["sealed"] = await Store.SealedOf(duplicate.Id), ["replacement"] = kept.Id });

        string taken = await TakeBack(Writer.ChangeOf(merged));

        Assert.Matches($"^{Regex.Escape(Writer.ChangeOf(merged))} taken back: ", taken);
        Assert.True(Store.Exists($"statements/{duplicate.Id}.md"));
        Assert.Equal(pageBefore[pageBefore.IndexOf("\n---\n", StringComparison.Ordinal)..], Store.File($"pages/{page}.md")[Store.File($"pages/{page}.md").IndexOf("\n---\n", StringComparison.Ordinal)..]);
        Assert.Equal(restingBefore, Store.File($"statements/{resting.Id}.md"));
        Assert.Equal(keptBefore, Store.File($"statements/{kept.Id}.md"));
        Assert.DoesNotContain("Mark:", await Store.Full(resting.Id));
    }

    [Fact]
    public async Task Two_sources_that_taking_back_a_deletion_leaves_at_one_location_can_be_changed_merged_and_brought_back()
    {
        string location = "https://example.org/Price-list";
        var first = await Store.Reference("Price list");
        string deleted = await Store.Write("delete", new() { ["id"] = first.Id, ["sealed"] = await Store.SealedOf(first.Id) });
        var second = await Store.Reference("Price list");
        await TakeBack(Writer.ChangeOf(deleted));

        await Store.Write("write_source", new() { ["id"] = first.Id, ["sealed"] = await Store.SealedOf(first.Id), ["location"] = location, ["description"] = "Prices of 2026." });
        string merged = await Store.Write("delete", new() { ["id"] = first.Id, ["sealed"] = await Store.SealedOf(first.Id), ["replacement"] = second.Id });
        await TakeBack(Writer.ChangeOf(merged));

        Assert.Contains($"\nlocation: {location}\n", Store.File($"sources/{first.Id}.md"));
        Assert.Contains($"\nlocation: {location}\n", Store.File($"sources/{second.Id}.md"));
    }

    [Fact]
    public async Task Taking_back_a_new_read_of_a_source_keeps_its_interpretation_with_the_content_it_belongs_to()
    {
        var source = await Store.Reference("A page read again", digit: '9');
        await Store.Write("write_source", new() { ["id"] = source.Id, ["sealed"] = source.Sealed, ["interpreted"] = true, ["hard_to_reread"] = true });
        await Store.Write("write_source", new() { ["id"] = source.Id, ["sealed"] = await Store.SealedOf(source.Id), ["fingerprint"] = "sha256:" + new string('a', 64) });
        Assert.Contains($"- {source.Id} A page read again since ", await empty.Client.AnswerAsync("waiting_work", new() { ["work"] = "uninterpreted", ["limit"] = 100 }));

        await TakeBack((await ChangesOf(source.Id))[0]);

        string full = await Store.Full(source.Id);
        Assert.Contains($"\nRead: version 3, sha256:{new string('9', 64)}, ", full);
        Assert.Contains("\nInterpretation: version 3 ", full);
        Assert.DoesNotContain($"- {source.Id} ", await empty.Client.AnswerAsync("waiting_work", new() { ["work"] = "uninterpreted", ["limit"] = 100 }));
    }

    [Fact]
    public async Task Taking_back_is_refused_while_a_later_journal_entry_cannot_be_read()
    {
        var tag = await Store.Tag("damaged-later");
        await Store.Write("write_tag", new() { ["id"] = tag.Id, ["sealed"] = tag.Sealed, ["description"] = "Knowledge changed later." });
        var changes = await ChangesOf(tag.Id);
        string later = EntryFile(changes[0]);
        File.WriteAllText(later, File.ReadAllText(later).Replace("\ndone: true\n", "\ndone: maybe\n"));

        string refusal = await Refused(changes[1]);

        Assert.StartsWith($"{changes[1]} cannot be taken back while a later journal entry cannot be read, since it may have changed the same entries: journal/", refusal);
        Assert.EndsWith(" Ask the user to check the journal.", refusal);
        Assert.True(Store.Exists($"tags/{tag.Id}.md"));
    }

    /// <summary>The file of a change's journal entry, such as journal/2026-11-28/14-52-07-310.md for 2026-11-28T14:52:07.310Z.</summary>
    string EntryFile(string change) =>
        Path.Combine(empty.Store.Folder, "journal", change[..10], $"{change[11..13]}-{change[14..16]}-{change[17..19]}-{change[20..23]}{change[24..]}.md");

    [Fact]
    public async Task A_name_that_is_no_change_of_the_journal_is_refused()
    {
        Assert.Equal("change is last, where a change's name belongs, such as 2026-11-28T14:52:07.310Z, as journal lists it.", await Refused("last"));
        Assert.Equal("The journal keeps no change named 2020-01-01T00:00:00.000Z; it may lie beyond the journal's reach, where a change can no longer be taken back. List the changes with journal.",
            await Refused("2020-01-01T00:00:00.000Z"));
    }
}
