using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>What the tool delete does: it deletes what nothing refers to, merges an entry into another, and deletes a copy only with the user's agreement.</summary>
public sealed class DeleteTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    const string Sealed = Writer.Sealed;

    Writer Store => new(empty.Client, empty.Store.Folder);

    async Task<string> Delete(string id, string? replacement = null, bool? userAgreed = null) =>
        await Store.Write("delete", new() { ["id"] = id, ["sealed"] = await Store.SealedOf(id), ["replacement"] = replacement, ["user_agreed"] = userAgreed });

    async Task<string> Refused(string id, string? replacement = null, bool? userAgreed = null) =>
        await Store.Refused("delete", new() { ["id"] = id, ["sealed"] = await Store.SealedOf(id), ["replacement"] = replacement, ["user_agreed"] = userAgreed });

    [Fact]
    public async Task An_entry_nothing_refers_to_is_deleted_with_its_file_and_the_change_is_named()
    {
        var tag = await Store.Tag("obsolete");
        Assert.StartsWith("1 hit\n", await empty.Client.AnswerAsync("search", new() { ["words"] = "obsolete", ["kind"] = "tag" }));

        string answer = await Delete(tag.Id);

        Assert.Matches($"^{tag.Id} obsolete deleted\nChange {Writer.Change}$", answer);
        Assert.False(Store.Exists($"tags/{tag.Id}.md"));
        Assert.Equal($"{tag.Id} is no entry of the store. Search for it, or check the identifier.",
            await empty.Client.RefusalAsync("read", new() { ["id"] = tag.Id }));
        Assert.Equal("0 hits", await empty.Client.AnswerAsync("search", new() { ["words"] = "obsolete", ["kind"] = "tag" }));
    }

    [Fact]
    public async Task An_entry_something_refers_to_is_kept_and_the_refusal_names_what_refers()
    {
        var source = await Store.Reference("A manual still in use");
        var statement = await Store.Statement("The manual is still in use.", [Writer.Supports(source.Id, source.Sealed)]);

        Assert.Equal($"{source.Id} cannot be deleted while 1 entry refers to it: {statement.Id}. Resolve them first, as references lists them, or name a replacement of the same kind.",
            await Refused(source.Id));
        Assert.True(Store.Exists($"sources/{source.Id}.md"));
    }

    [Fact]
    public async Task A_copy_is_deleted_only_with_the_users_agreement_and_the_journal_keeps_its_content()
    {
        var copy = await Store.TextCopy("The user's words on quoting", "Always quote paths.\n");

        Assert.Equal($"{copy.Id} is a copy, which holds what cannot be fetched again, and is deleted only after the user agreed. Ask the user, naming the copy, then pass user_agreed.",
            await Refused(copy.Id));
        string answer = await Delete(copy.Id, userAgreed: true);

        Assert.Matches($"^{copy.Id} The user's words on quoting deleted; the journal keeps its content as long as the store's limit on space allows\nChange {Writer.Change}$", answer);
        Assert.False(Store.Exists($"sources/{copy.Id}.md"));
        Assert.False(Store.Exists($"sources/{copy.Id}.txt"));
        string entry = Assert.Single(Directory.GetFiles(Path.Combine(empty.Store.Folder, "journal"), "*.md", SearchOption.AllDirectories),
            file => File.ReadAllText(file).Contains($"  - path: sources/{copy.Id}.txt\n    existed: true\n", StringComparison.Ordinal));
        Assert.Contains($"## sources/{copy.Id}.txt\n\n```\nAlways quote paths.\n```\n", File.ReadAllText(entry));
    }

    [Fact]
    public async Task A_section_is_refused_with_the_way_write_page_drops_it()
    {
        var (page, sections) = await Store.Page("A page with a section", "Loops", "Scope");

        Assert.Equal($"{sections["Loops"]} is a section of {page}, which write_page drops with remove; its statements stay in the store.",
            await Store.Refused("delete", new() { ["id"] = sections["Loops"], ["sealed"] = await Store.SealedOf(page) }));
    }

    [Fact]
    public async Task Two_statements_merge_as_the_interface_shows_and_what_changes_is_marked()
    {
        var first = await Store.Reference("First manual");
        var second = await Store.Reference("Second manual");
        var third = await Store.Reference("Third manual");
        var kept = await Store.Statement("In PowerShell, double quotes expand variables.", [Writer.Supports(first.Id, first.Sealed)]);
        var (page, sections) = await Store.Page("Quoting in PowerShell", "Double quotes", "Scope");
        var duplicate = await Store.Statement("PowerShell expands variables in double quotes.",
            [Writer.Supports(second.Id, second.Sealed), Writer.Supports(third.Id, third.Sealed, "derived"), Writer.Supports(first.Id, first.Sealed)], section: sections["Double quotes"]);
        var resting = await Store.Statement("A double-quoted path with a variable in it works.", [Writer.Supports(duplicate.Id, duplicate.Sealed, "derived")]);

        string answer = await Delete(duplicate.Id, kept.Id);

        Assert.Matches(
            $"^{duplicate.Id} merged into {kept.Id}: 1 page and 1 statement point at it now; 2 evidence entries taken over\n"
            + $"2 statements marked for a check: {string.Join(", ", new[] { kept.Id, resting.Id }.Order(StringComparer.Ordinal))}\n"
            + $"{kept.Id} sealed {Sealed}; {resting.Id} sealed {Sealed}; {page} sealed {Sealed}\n"
            + $"2 sections and pages this change touched have no reading text yet, to be written and checked with write_text: [^\n]+\n"
            + $"Change {Writer.Change}$", answer);
        Assert.False(Store.Exists($"statements/{duplicate.Id}.md"));
        string keptFile = Store.File($"statements/{kept.Id}.md");
        Assert.Contains($"  - id: {first.Id}\n", keptFile);
        Assert.Matches($"  - id: {second.Id}\n    version: 1\n    as-of: [^\n]+\n    derivation: stated\n", keptFile);
        Assert.Matches($"  - id: {third.Id}\n    version: 1\n    as-of: [^\n]+\n    derivation: derived\n", keptFile);
        Assert.Single(Regex.Matches(keptFile, $"  - id: {first.Id}\n"));
        Assert.Matches($"  - id: {kept.Id}\n    version: 1\n    as-of: [^\n]+\n    derivation: derived\n", Store.File($"statements/{resting.Id}.md"));
        Assert.Contains($"\n- {kept.Id}\n", Store.File($"pages/{page}.md"));
        Assert.DoesNotContain(duplicate.Id, Store.File($"pages/{page}.md"));
        Assert.Contains("Mark: text or evidence changed at ", await Store.Full(kept.Id));
        Assert.Contains("Mark: text or evidence changed at ", await Store.Full(resting.Id));
    }

    [Fact]
    public async Task A_merge_that_would_close_a_cycle_of_supporting_statements_is_refused()
    {
        var kept = await Store.Statement("Variables expand in double quotes.");
        var between = await Store.Statement("A double-quoted variable shows its value.", [Writer.Supports(kept.Id, kept.Sealed, "derived")]);
        var duplicate = await Store.Statement("Double quotes expand variables.", [Writer.Supports(between.Id, between.Sealed, "derived")]);

        string refusal = await Refused(duplicate.Id, kept.Id);

        Assert.Equal($"Merging {duplicate.Id} into {kept.Id} would close a cycle of supporting statements: {string.Join(", ", new[] { kept.Id, between.Id }.Order(StringComparer.Ordinal))}. Change the evidence of one of them first, or decide otherwise.", refusal);
        Assert.True(Store.Exists($"statements/{duplicate.Id}.md"));
    }

    [Fact]
    public async Task A_page_merges_its_sections_before_the_last_section_of_the_other_and_links_follow()
    {
        var (kept, keptSections) = await Store.Page("Loops in Bash", "For loops", "Scope");
        var (merged, mergedSections) = await Store.Page("Bash loops", "While loops", "Until loops");
        var (linking, _) = await Store.Page("Shell scripting", "Scope");
        await Store.Write("write_page", new() { ["id"] = linking, ["sealed"] = await Store.SealedOf(linking), ["introduction"] = $"Loops are covered in [[{merged}]]." });

        string answer = await Delete(merged, kept);

        Assert.Matches($"^{merged} Bash loops merged into {kept} Loops in Bash: 2 sections moved; 1 page links to it now\n{kept} sealed {Sealed}; {linking} sealed {Sealed}\nChange {Writer.Change}$", answer);
        Assert.Equal($"Loops in Bash ({kept})\nSections:\n- For loops ({keptSections["For loops"]}): 0 statements\n- While loops ({mergedSections["While loops"]}): 0 statements\n- Until loops ({mergedSections["Until loops"]}): 0 statements\nScope ({keptSections["Scope"]}):",
            await Store.Read(kept));
        Assert.Contains($"Loops are covered in [[{kept}]].", Store.File($"pages/{linking}.md"));
        Assert.StartsWith($"Shell scripting ({linking})\nLoops are covered in \"Loops in Bash\".\n", await Store.Read(linking));
        Assert.False(Store.Exists($"pages/{merged}.md"));
    }

    [Fact]
    public async Task A_page_that_links_to_itself_counts_no_reference_to_itself_and_goes_when_merged()
    {
        var (alone, _) = await Store.Page("A page alone", "Scope");
        await Store.Write("write_page", new() { ["id"] = alone, ["sealed"] = await Store.SealedOf(alone), ["introduction"] = $"This page is [[{alone}]]." });
        Assert.Equal($"0 references to A page alone ({alone})", await empty.Client.AnswerAsync("references", new() { ["id"] = alone }));
        Assert.Matches($"^{alone} A page alone deleted\nChange {Writer.Change}$", await Delete(alone));

        var (kept, _) = await Store.Page("A page that stays", "Scope");
        var (merged, mergedSections) = await Store.Page("A page that goes", "Loops", "Scope");
        await Store.Write("write_page", new() { ["id"] = merged, ["sealed"] = await Store.SealedOf(merged), ["introduction"] = $"This page is [[{merged}]]." });

        Assert.Matches($"^{merged} A page that goes merged into {kept} A page that stays: 2 sections moved\n{kept} sealed {Sealed}\nChange {Writer.Change}$", await Delete(merged, kept));
        Assert.False(Store.Exists($"pages/{merged}.md"));
        Assert.Contains($"\n## Loops {{#{mergedSections["Loops"]}}}\n", Store.File($"pages/{kept}.md"));
    }

    [Fact]
    public async Task A_faulty_entry_is_deleted_with_the_sealed_value_of_its_full_read_and_leaves_the_reports()
    {
        using var folder = new TestStore();
        folder.Write("tags/tag-c4n7r2ve.md", $"---\nname: quoting\ncolour: blue\ndescribed: {TestStore.Judged()}\n---\nKnowledge about quoting.\n");
        await using var server = await ServerProcess.StartAsync(folder.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var own = new Writer(client, folder.Folder);
        Assert.StartsWith("1 report,", await client.AnswerAsync("waiting_work", new() { ["work"] = "report" }));

        string answer = await own.Write("delete", new() { ["id"] = "tag-c4n7r2ve", ["sealed"] = await own.SealedOf("tag-c4n7r2ve") });

        Assert.Matches($"^tag-c4n7r2ve deleted\nChange {Writer.Change}$", answer);
        Assert.False(own.Exists("tags/tag-c4n7r2ve.md"));
        Assert.Equal("0 reports, the oldest first", await client.AnswerAsync("waiting_work", new() { ["work"] = "report" }));
    }

    [Fact]
    public async Task A_source_an_origin_and_a_tag_merge_into_their_replacements()
    {
        var origin = await Store.Origin("Microsoft Learn", "reliable");
        var twin = await Store.Origin("Microsoft Learn, PowerShell", "reliable");
        var source = await Store.Reference("about_Quoting", twin.Id);
        var copy = await Store.Reference("about_Quoting_Rules", origin.Id, '2');
        var tag = await Store.Tag("pwsh");
        var tagKept = await Store.Tag("powershell");
        var statement = await Store.Statement("PowerShell expands variables in double quotes.", [Writer.Supports(source.Id, source.Sealed)], tags: [tag.Id, tagKept.Id]);

        Assert.Matches($"^{twin.Id} Microsoft Learn, PowerShell merged into {origin.Id} Microsoft Learn: 1 source points at it now\n1 statement marked for a check: {statement.Id}\n{source.Id} sealed {Sealed}\nChange {Writer.Change}$",
            await Delete(twin.Id, origin.Id));
        Assert.Contains($"origin:\n  id: {origin.Id}\n", Store.File($"sources/{source.Id}.md"));
        Assert.Contains($"Mark: {source.Id} assigned to {origin.Id} at ", await Store.Full(statement.Id));

        Assert.Matches($"^{source.Id} about_Quoting merged into {copy.Id} about_Quoting_Rules: 1 statement points at it now\n1 statement marked for a check: {statement.Id}\n{statement.Id} sealed {Sealed}\nChange {Writer.Change}$",
            await Delete(source.Id, copy.Id));
        Assert.Contains($"  - id: {copy.Id}\n", Store.File($"statements/{statement.Id}.md"));

        Assert.Matches($"^{tag.Id} pwsh merged into {tagKept.Id} powershell: 1 statement carries it now\n{statement.Id} sealed {Sealed}\nChange {Writer.Change}$",
            await Delete(tag.Id, tagKept.Id));
        Assert.Contains($"tags:\n  ids: [{tagKept.Id}]\n", Store.File($"statements/{statement.Id}.md"));
    }

    [Fact]
    public async Task A_replacement_of_another_kind_the_entry_itself_and_a_stale_sealed_value_are_refused()
    {
        var tag = await Store.Tag("shells");
        var statement = await Store.Statement("Shells read commands.");

        Assert.Equal($"replacement is {statement.Id}, where a tag belongs: a merge joins two entries of the same kind.", await Refused(tag.Id, statement.Id));
        Assert.Equal($"replacement is {tag.Id} itself; name another tag, which takes over its references.", await Refused(tag.Id, tag.Id));
        string stale = await Store.SealedOf(tag.Id);
        await Store.Write("write_tag", new() { ["id"] = tag.Id, ["sealed"] = stale, ["description"] = "Knowledge about shells and their commands." });
        Assert.StartsWith($"{tag.Id} changed after you read it at ",
            await Store.Refused("delete", new() { ["id"] = tag.Id, ["sealed"] = stale }));
    }
}
