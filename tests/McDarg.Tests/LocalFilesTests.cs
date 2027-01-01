namespace McDarg.Tests;

/// <summary>
/// The answers of search and read leave a statement's local files to its sources: they name neither
/// the files nor their fingerprints, since clients hardly compared them.
/// </summary>
public sealed class LocalFilesTests
{
    const string Opus = "{by: claude-code/2.1.337, model: claude-opus-5-5, at: 2026-12-15T17:00:00.000Z}";
    const string Digits = "0b3e8f1c27a94d6e5f08c2b71d93a4e6f5c0b8d27e1a94c3f6d80b25e7c19a4d";

    [Fact]
    public async Task The_form_for_use_names_no_local_file_its_statements_rest_on()
    {
        using var store = new TestStore();
        store
            .Write("sources/src-c4r7t2wq.md", $"---\ntitle: Cart\nkind: reference\nlocation: 'C:\\Projects\\Shop\\Cart.cs'\nread:\n  version: 1\n  fingerprint: sha256:{Digits}\n  at: 2026-12-15T16:00:00.000Z\n---\n")
            .Write("statements/stm-a7c3x9rt.md", $"---\nversion: 1\nwritten: {Opus}\nevidence:\n  - id: src-c4r7t2wq\n    version: 1\n    as-of: 2026-12-15T16:30:00.000Z\n    derivation: stated\n    relation: supports\n    judged: {Opus}\ntrust:\n  level: probable\n  since: 2026-12-15T17:00:00.000Z\n  judged: {Opus}\n---\nThe cart holds at most ten items.\n")
            .Write("pages/pg-r5t8w2mn.md", $"---\ntitle: The shop's cart\ndescription: How the shop's cart holds items.\nbuilt: {Opus}\n---\nThe cart of the shop.\n\n## Limits {{#sec-v3x7c9pd}}\n\n- stm-a7c3x9rt\n\n## Scope {{#sec-z8q2m6tb}}\n\nCovers the cart.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        string[] answers =
        [
            await client.AnswerAsync("read", new() { ["id"] = "sec-v3x7c9pd" }),
            await client.AnswerAsync("read", new() { ["id"] = "stm-a7c3x9rt" }),
            await client.AnswerAsync("search", new() { ["words"] = "cart items" }),
        ];

        Assert.All(answers, answer =>
        {
            Assert.Contains("The cart holds at most ten items.", answer);
            Assert.DoesNotContain("Cart.cs", answer);
            Assert.DoesNotContain(Digits, answer);
        });
    }
}
