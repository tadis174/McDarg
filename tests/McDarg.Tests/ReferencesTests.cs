namespace McDarg.Tests;

/// <summary>What the tool references lists: every entry that names an entry directly, grouped by kind.</summary>
public sealed class ReferencesTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    Writer Store => new(empty.Client, empty.Store.Folder);

    Task<string> References(string id, int? limit = null) =>
        empty.Client.AnswerAsync("references", new() { ["id"] = id, ["limit"] = limit });

    [Fact]
    public async Task The_statements_resting_on_a_source_are_listed_as_the_interface_shows()
    {
        var source = await Store.Reference("about_Quoting_Rules");
        var first = await Store.Statement("In PowerShell, a string in double quotes expands variables.", [Writer.Supports(source.Id, source.Sealed)]);
        var second = await Store.Statement("A backtick before a dollar sign keeps the dollar sign.", [Writer.Supports(source.Id, source.Sealed, "derived")]);
        var lines = new[]
        {
            (first.Id, $"- {first.Id} In PowerShell, a string in double quotes expands variables. (stated, supports)"),
            (second.Id, $"- {second.Id} A backtick before a dollar sign keeps the dollar sign. (derived, supports)"),
        }.OrderBy(line => line.Item1, StringComparer.Ordinal).Select(line => line.Item2);

        Assert.Equal($"2 references to about_Quoting_Rules ({source.Id})\nStatements resting on it:\n{string.Join("\n", lines)}", await References(source.Id));
    }

    [Fact]
    public async Task Each_kind_of_reference_is_grouped_under_its_own_heading()
    {
        var origin = await Store.Origin("Bash manual");
        var mail = await Store.TextCopy("A mail about quoting", "Quotes matter.\n", origin.Id);
        var attachment = await Store.TextCopy("Notes on quoting", "Single quotes keep everything.\n", origin.Id, mail.Id, "attachments/notes.txt");
        var tag = await Store.Tag("bash");
        var (page, sections) = await Store.Page("Quoting in Bash", "Double quotes", "Scope");
        var held = await Store.Statement("In Bash, double quotes expand variables.", [Writer.Supports(mail.Id, mail.Sealed)], section: sections["Double quotes"], tags: [tag.Id]);
        var contradicting = await Store.Statement("In Bash, double quotes keep variables as written.", [Writer.Contradicts(held.Id, held.Sealed)]);
        var (linking, _) = await Store.Page("Shells", "Scope");
        await Store.Write("write_page", new() { ["id"] = linking, ["sealed"] = await Store.SealedOf(linking), ["introduction"] = $"See [[{page}]] and [[{sections["Double quotes"]}]]." });

        Assert.Equal($"2 references to Bash manual ({origin.Id})\nSources of it:\n- {mail.Id} A mail about quoting\n- {attachment.Id} Notes on quoting",
            await References(origin.Id));
        Assert.Equal($"2 references to A mail about quoting ({mail.Id})\nStatements resting on it:\n- {held.Id} In Bash, double quotes expand variables. (stated, supports)\nFiles of it:\n- {attachment.Id} Notes on quoting, path attachments/notes.txt",
            await References(mail.Id));
        Assert.Equal($"1 reference to bash ({tag.Id})\nStatements carrying it:\n- {held.Id} In Bash, double quotes expand variables.",
            await References(tag.Id));
        Assert.Equal($"2 references to \"In Bash, double quotes expand variables.\" ({held.Id})\nStatements it contradicts:\n- {contradicting.Id} In Bash, double quotes keep variables as written. (stated, contradicts)\nPages holding it:\n- {page} Quoting in Bash › Double quotes ({sections["Double quotes"]})",
            await References(held.Id));
        Assert.Equal($"1 reference to Quoting in Bash ({page})\nPages linking to it:\n- {linking} Shells\nPages linking to its sections:\n- {linking} Shells, to Double quotes ({sections["Double quotes"]})",
            await References(page));
        Assert.Equal($"1 reference to Quoting in Bash › Double quotes ({sections["Double quotes"]})\nPages linking to it:\n- {linking} Shells",
            await References(sections["Double quotes"]));
        Assert.Equal($"0 references to Shells ({linking})", await References(linking));
    }

    [Fact]
    public async Task A_limit_lists_that_many_entries_and_says_how_many_more_there_are()
    {
        var source = await Store.Reference("Many statements");
        foreach (string text in new[] { "The first claim.", "The second claim.", "The third claim." })
            await Store.Statement(text, [Writer.Supports(source.Id, source.Sealed)]);

        string answer = await References(source.Id, 2);

        Assert.StartsWith($"3 references to Many statements ({source.Id})\nStatements resting on it:\n- stm-", answer);
        Assert.Equal(4, answer.Split('\n').Length - 1);
        Assert.EndsWith("\n1 more; raise limit to see them", answer);
    }

    [Fact]
    public async Task An_identifier_that_names_nothing_is_refused()
    {
        Assert.Equal("stm-3fq8wz2k is no entry of the store. Search for it, or check the identifier.",
            await empty.Client.RefusalAsync("references", new() { ["id"] = "stm-3fq8wz2k" }));
        Assert.Equal("id is quoting, where an entry's identifier belongs, such as src-9w4k2m7q.",
            await empty.Client.RefusalAsync("references", new() { ["id"] = "quoting" }));
        Assert.Equal("limit is 0, where a whole number from 1 on belongs.",
            await empty.Client.RefusalAsync("references", new() { ["id"] = "stm-3fq8wz2k", ["limit"] = 0 }));
    }
}
