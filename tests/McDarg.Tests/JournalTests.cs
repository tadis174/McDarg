using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>What the tool journal shows: the changes the server keeps, the newest first, and one change field by field.</summary>
public sealed class JournalTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    const string Program = "mcdarg-tests/1.0";
    const string Minute = @"\d{4}-\d\d-\d\dT\d\d:\d\dZ";

    Writer Store => new(empty.Client, empty.Store.Folder);

    Task<string> Journal(Dictionary<string, object?> arguments) => empty.Client.AnswerAsync("journal", arguments);

    /// <summary>The names of the changes a list shows, the newest first.</summary>
    static List<string> Names(string list) =>
        list.Split('\n').Skip(1).Select(line => Regex.Match(line, $"^({Writer.Change}) ").Groups[1].Value).Where(name => name.Length > 0).ToList();

    [Fact]
    public async Task The_changes_of_a_statement_are_listed_and_shown_field_by_field_as_the_interface_shows()
    {
        var (page, sections) = await Store.Page("Quoting in PowerShell", "Double quotes", "Scope");
        var statement = await Store.Statement("A backtick before a dollar sign keeps the dollar sign.", trust: null, section: sections["Double quotes"]);
        await Store.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = statement.Sealed, ["text"] = "A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written." });

        string list = await Journal(new() { ["entry"] = statement.Id });

        var names = Names(list);
        Assert.Equal(2, names.Count);
        Assert.Equal($"2 changes to {statement.Id}\n{names[0]} {Program} {Writer.Model}: {statement.Id} changed\n{names[1]} {Program} {Writer.Model}: {statement.Id} created; {page} Quoting in PowerShell changed", list);

        string shown = await Journal(new() { ["change"] = names[0] });
        Assert.Matches(
            $"^{Regex.Escape(names[0])} {Regex.Escape(Program)} {Writer.Model}\n{statement.Id}\n  version: 1 → 2\n"
            + $"  written: \\(.*\\) → \\(.*\\)\n"
            + "  text: \"A backtick before a dollar sign keeps the dollar sign.\" → \"A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written.\"$",
            shown);

        string created = await Journal(new() { ["change"] = names[1] });
        Assert.Matches(
            $"^{Regex.Escape(names[1])} {Regex.Escape(Program)} {Writer.Model}\n{statement.Id} created\n  version: 1\n  written: \\({Writer.Model}, {Minute}\\)\n  text: \"A backtick before a dollar sign keeps the dollar sign.\"\n"
            + $"{page} Quoting in PowerShell\n  built: \\(.*\\) → \\(.*\\)\n  {sections["Double quotes"]} statements: \\(none\\) → {statement.Id}$",
            created);
    }

    [Fact]
    public async Task A_deleted_entry_appears_whole_with_a_copys_content_by_size_and_fingerprint()
    {
        string content = "The user said to quote every path.\n";
        var copy = await Store.TextCopy("The user's words on paths", content);
        string deleted = await Store.Write("delete", new() { ["id"] = copy.Id, ["sealed"] = await Store.SealedOf(copy.Id), ["user_agreed"] = true });

        string shown = await Journal(new() { ["change"] = Writer.ChangeOf(deleted) });

        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(content)));
        Assert.Matches(
            $"^{Regex.Escape(Writer.ChangeOf(deleted))} {Regex.Escape(Program)} {Writer.Model}\n{copy.Id} The user's words on paths deleted\n"
            + "  title: \"The user's words on paths\"\n  kind: copy\n  media-type: text/plain\n"
            + $"  read.version: 1\n  read.fingerprint: sha256:{fingerprint}\n  read.at: {Minute}\n"
            + $"  content: {content.Length} bytes, sha256:{fingerprint}$",
            shown);
    }

    [Fact]
    public async Task The_list_narrows_to_a_model_and_names_how_many_changes_it_leaves_out()
    {
        var tag = await Store.Tag("narrowing");
        await Store.Write("write_tag", new() { ["id"] = tag.Id, ["sealed"] = tag.Sealed, ["description"] = "Knowledge about narrowing lists.", ["model"] = "claude-sonnet-5-5" });

        string bySonnet = await Journal(new() { ["by_model"] = "claude-sonnet-5-5" });
        Assert.Matches($"^1 change by claude-sonnet-5-5\n{Writer.Change} {Regex.Escape(Program)} claude-sonnet-5-5: {tag.Id} narrowing changed$", bySonnet);

        string limited = await Journal(new() { ["entry"] = tag.Id, ["limit"] = 1 });
        Assert.Matches($"^2 changes to {tag.Id}\n{Writer.Change} {Regex.Escape(Program)} claude-sonnet-5-5: {tag.Id} narrowing changed\n1 more; raise limit to see them$", limited);
        Assert.Equal("0 changes by claude-haiku-5-5", await Journal(new() { ["by_model"] = "claude-haiku-5-5" }));
    }

    [Fact]
    public async Task A_text_that_looks_like_a_record_is_shown_as_it_stands()
    {
        var statement = await Store.Statement("The pattern {a|b|c} matches one of three letters.", trust: null);

        string shown = await Journal(new() { ["change"] = Names(await Journal(new() { ["entry"] = statement.Id }))[0] });

        Assert.EndsWith("\n  text: \"The pattern {a|b|c} matches one of three letters.\"", shown);
    }

    [Fact]
    public async Task A_change_after_the_journal_was_read_in_the_background_is_listed_and_counts_for_take_back()
    {
        using var folder = new TestStore();
        string tag;
        await using (var first = await ServerProcess.StartAsync(folder.Folder))
        await using (var client = await McpCalls.ConnectAsync(first))
            tag = (await new Writer(client, folder.Folder).Tag("caching")).Id;

        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var again = await McpCalls.ConnectAsync(server);
        var writer = new Writer(again, folder.Folder);
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (!server.Log.Contains("Read the journal's 1 change in the background in "))
        {
            Assert.True(DateTime.UtcNow < deadline, $"The journal was not read in the background. The log:\n{server.Log}");
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
        await writer.Write("write_tag", new() { ["id"] = tag, ["sealed"] = await writer.SealedOf(tag), ["description"] = "Knowledge about caches." });

        var names = Names(await again.AnswerAsync("journal", new() { ["entry"] = tag }));
        Assert.Equal(2, names.Count);
        Assert.Equal($"{names[1]} touches {tag}, which {names[0]} changed later. Take that change back first, or decide otherwise.",
            await writer.Refused("take_back", new() { ["change"] = names[1] }));
        await writer.Write("take_back", new() { ["change"] = names[0] });
        Assert.Equal(3, Names(await again.AnswerAsync("journal", new() { ["entry"] = tag })).Count);
    }

    [Fact]
    public async Task An_entry_whose_name_is_no_time_is_left_out_and_the_server_starts()
    {
        using var folder = new TestStore();
        folder.Write("journal/2026-11-30/25-61-00-000.md", $"---\nchanged: {TestStore.Judged()}\ndone: true\nfiles:\n  - path: tags/tag-c4n7r2ve.md\n    existed: false\n---\n");
        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.Equal("0 changes\n1 journal entry could not be read and is left out; McDarg's log names it.", await client.AnswerAsync("journal", new()));
        Assert.Contains("journal/2026-11-30/25-61-00-000.md: The entry's file name is no change's time.", server.Log);
    }

    [Fact]
    public async Task A_name_that_is_no_change_and_a_section_are_refused()
    {
        var (page, sections) = await Store.Page("A page for the journal", "Scope");

        Assert.Equal("change is yesterday, where a change's name belongs, such as 2026-11-28T14:52:07.310Z, as journal lists it.",
            await empty.Client.RefusalAsync("journal", new() { ["change"] = "yesterday" }));
        Assert.Equal("The journal keeps no change named 2020-01-01T00:00:00.000Z; it may lie beyond the journal's reach. List the changes with journal.",
            await empty.Client.RefusalAsync("journal", new() { ["change"] = "2020-01-01T00:00:00.000Z" }));
        Assert.Equal($"{sections["Scope"]} is a section, which lies in the file of its page {page}; list the changes of the page.",
            await empty.Client.RefusalAsync("journal", new() { ["entry"] = sections["Scope"] }));
        Assert.Equal("change shows one change whole; leave out entry and by_model, which narrow the list.",
            await empty.Client.RefusalAsync("journal", new() { ["change"] = "2020-01-01T00:00:00.000Z", ["entry"] = page }));
    }
}
