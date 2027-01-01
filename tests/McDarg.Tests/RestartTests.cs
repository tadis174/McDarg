using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>What a restart of the server takes back and what it ends: a change of its own left unfinished, and the sealed values it handed out.</summary>
public sealed class RestartTests : IDisposable
{
    const string Model = "claude-opus-5-5";
    const string Section = "sec-[0-9a-hjkmnp-tv-z]{8}";

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    string Text(string path) => File.ReadAllText(Path.Combine(store.Folder, path));

    /// <summary>The one journal entry that names the file.</summary>
    string EntryNaming(string path) => Assert.Single(
        Directory.GetFiles(Path.Combine(store.Folder, "journal"), "*.md", SearchOption.AllDirectories),
        entry => File.ReadAllText(entry).Contains($"  - path: {path}\n", StringComparison.Ordinal));

    /// <summary>Sets a journal entry back to unfinished, as a crash before the change's end leaves it.</summary>
    static void Unfinish(string entry)
    {
        string text = File.ReadAllText(entry);
        Assert.Single(Regex.Matches(text, "\ndone: true\n"));
        File.WriteAllText(entry, text.Replace("\ndone: true\n", "\ndone: false\n"));
    }

    string Relative(string path) => Path.GetRelativePath(store.Folder, path).Replace('\\', '/');

    [Fact]
    public async Task A_change_of_the_servers_own_whose_journal_entry_is_not_done_is_taken_back_at_the_next_start()
    {
        string page, quotes, scope, statement, pageBefore;
        await using (var server = await ServerProcess.StartAsync(store.Folder))
        await using (var client = await McpCalls.ConnectAsync(server))
        {
            string created = await client.AnswerAsync("write_page", new()
            {
                ["model"] = Model,
                ["title"] = "Quoting in Bash",
                ["description"] = "How Bash reads quotes.",
                ["sections"] = new[] { new Dictionary<string, object?> { ["heading"] = "Double quotes" }, new Dictionary<string, object?> { ["heading"] = "Scope" } },
            });
            page = McpCalls.Id(created);
            quotes = Regex.Match(created, $"New section Double quotes \\(({Section})\\)").Groups[1].Value;
            scope = Regex.Match(created, $"New section Scope \\(({Section})\\)").Groups[1].Value;
            pageBefore = Text($"pages/{page}.md");

            // One change creates the statement's file and changes the page's.
            statement = McpCalls.Id(await client.AnswerAsync("write_statement", new() { ["model"] = Model, ["text"] = "In Bash, double quotes expand variables.", ["place"] = new Dictionary<string, object?> { ["section"] = quotes } }));
            Assert.Contains($"\n- {statement}\n", Text($"pages/{page}.md"));
        }
        string entry = EntryNaming($"statements/{statement}.md");
        Assert.Contains($"  - path: pages/{page}.md\n    existed: true\n", File.ReadAllText(entry));
        Unfinish(entry);

        await using var restarted = await ServerProcess.StartAsync(store.Folder);

        Assert.Equal(pageBefore, Text($"pages/{page}.md"));
        Assert.False(File.Exists(Path.Combine(store.Folder, "statements", $"{statement}.md")));
        Assert.False(File.Exists(entry));
        Assert.Contains($"Took back the change {Relative(entry)}, which a crash had interrupted.", restarted.Log);
        await using var again = await McpCalls.ConnectAsync(restarted);
        Assert.Equal($"Quoting in Bash ({page})\nSections:\n- Double quotes ({quotes}): 0 statements\nScope ({scope}):",
            await again.AnswerAsync("read", new() { ["id"] = page }));
        await again.RefusalAsync("read", new() { ["id"] = statement });
    }

    [Fact]
    public async Task A_faulty_entry_is_written_anew_with_the_sealed_value_of_its_full_read_and_taking_that_back_restores_its_bytes()
    {
        // A field no tag has, and no line break at the end, so that the journal keeps the file byte for byte beside its entry.
        string faulty = $"---\nname: quoting\ncolour: blue\ndescribed: {TestStore.Judged()}\n---\nKnowledge about quoting.";
        store.Write("tags/tag-c4n7r2ve.md", faulty);

        await using (var server = await ServerProcess.StartAsync(store.Folder))
        await using (var client = await McpCalls.ConnectAsync(server))
        {
            string full = await client.AnswerAsync("read", new() { ["id"] = "tag-c4n7r2ve", ["full"] = true });
            Assert.Matches("^tag-c4n7r2ve is faulty, sealed [0-9a-z]{17}: Line 3: colour is no field of its kind\\.\nIts file tags/tag-c4n7r2ve\\.md:\n", full);
            string sealedValue = McpCalls.Sealed(full);

            // Written anew, the tag needs every field a new tag needs.
            Assert.Equal("name is missing, which a new tag requires.",
                await client.RefusalAsync("write_tag", new() { ["model"] = Model, ["id"] = "tag-c4n7r2ve", ["sealed"] = sealedValue, ["description"] = "Knowledge about quoting in shells." }));
            string anew = await client.AnswerAsync("write_tag", new() { ["model"] = Model, ["id"] = "tag-c4n7r2ve", ["sealed"] = sealedValue, ["name"] = "quoting", ["description"] = "Knowledge about quoting in shells." });
            Assert.Matches("^tag-c4n7r2ve quoting written anew, sealed [0-9a-z]{17}$", anew);
            Assert.Equal("Tag: quoting (tag-c4n7r2ve)\nKnowledge about quoting in shells.", await client.AnswerAsync("read", new() { ["id"] = "tag-c4n7r2ve" }));
        }
        string entry = EntryNaming("tags/tag-c4n7r2ve.md");
        string changeFolder = Path.ChangeExtension(entry, null);
        Assert.EndsWith("    existed: true\n---\n## tags/tag-c4n7r2ve.md\n", File.ReadAllText(entry));
        Assert.Equal(faulty, File.ReadAllText(Path.Combine(changeFolder, "tags", "tag-c4n7r2ve.md")));
        Unfinish(entry);

        await using var restarted = await ServerProcess.StartAsync(store.Folder);

        Assert.Equal(faulty, Text("tags/tag-c4n7r2ve.md"));
        Assert.False(File.Exists(entry));
        Assert.False(Directory.Exists(changeFolder));
        await using var again = await McpCalls.ConnectAsync(restarted);
        Assert.Equal("tag-c4n7r2ve is faulty: Line 3: colour is no field of its kind. Read it with full set to see its file.",
            await again.AnswerAsync("read", new() { ["id"] = "tag-c4n7r2ve" }));
    }

    [Fact]
    public async Task A_change_whose_taking_back_failed_is_taken_back_before_the_next_change_so_that_the_start_keeps_that_one()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a file that another program holds open from being replaced.");
        string id;
        await using (var server = await ServerProcess.StartAsync(store.Folder))
        await using (var client = await McpCalls.ConnectAsync(server))
        {
            string created = await client.AnswerAsync("write_statement", new() { ["model"] = Model, ["text"] = "The first text." });
            id = McpCalls.Id(created);
            string sealedValue = McpCalls.Sealed(created);

            // Another program holds the file open, so that neither the change nor taking it back can replace it.
            using (new FileStream(Path.Combine(store.Folder, "statements", $"{id}.md"), FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                string failed = await client.RefusalAsync("write_statement", new() { ["model"] = Model, ["id"] = id, ["sealed"] = sealedValue, ["text"] = "The second text." });
                Assert.StartsWith("The change could not be written: ", failed);
                Assert.EndsWith(" McDarg tries again before the next change and at its next start.", failed);
            }

            Assert.Matches($"^{id} changed, version 2, sealed [0-9a-z]{{17}}$",
                await client.AnswerAsync("write_statement", new() { ["model"] = Model, ["id"] = id, ["sealed"] = sealedValue, ["text"] = "The third text." }));
        }

        await using var restarted = await ServerProcess.StartAsync(store.Folder);

        Assert.EndsWith("---\nThe third text.\n", Text($"statements/{id}.md"));
        Assert.DoesNotContain("Took back the change", restarted.Log);
    }

    [Fact]
    public async Task A_sealed_value_from_before_a_restart_is_refused_and_a_new_read_gives_one_that_holds()
    {
        string id, before;
        await using (var server = await ServerProcess.StartAsync(store.Folder))
        await using (var client = await McpCalls.ConnectAsync(server))
        {
            string created = await client.AnswerAsync("write_tag", new() { ["model"] = Model, ["name"] = "regex", ["description"] = "Knowledge about regular expressions." });
            (id, before) = (McpCalls.Id(created), McpCalls.Sealed(created));
        }

        await using var restarted = await ServerProcess.StartAsync(store.Folder);
        await using var again = await McpCalls.ConnectAsync(restarted);

        Assert.Equal($"The sealed value of {id} is from before McDarg restarted, which ends every sealed value. Read it again with read and full set, and repeat the change.",
            await again.RefusalAsync("write_tag", new() { ["model"] = Model, ["id"] = id, ["sealed"] = before, ["description"] = "Knowledge about patterns." }));
        string full = await again.AnswerAsync("read", new() { ["id"] = id, ["full"] = true });
        Assert.Matches($"^{id} regex changed, sealed [0-9a-z]{{17}}$",
            await again.AnswerAsync("write_tag", new() { ["model"] = Model, ["id"] = id, ["sealed"] = McpCalls.Sealed(full), ["description"] = "Knowledge about patterns." }));
    }
}
