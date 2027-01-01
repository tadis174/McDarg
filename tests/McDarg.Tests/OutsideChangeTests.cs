using System.Net;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// What a change does with a file that something outside the server changed, deleted or created
/// since the server last read or wrote it: it goes on from the server's own state, names the file
/// in its answer and on the list of waiting work, and the journal keeps the content found, which
/// taking the change back does not bring back.
/// </summary>
public sealed class OutsideChangeTests(EmptyStore empty) : IClassFixture<EmptyStore>
{
    const string TellTheUser = "Tell the user; where a content found holds something worth keeping, write it anew with your own judgment.";

    Writer Store => new(empty.Client, empty.Store.Folder);

    string Full(string path) => Path.Combine(empty.Store.Folder, path);

    /// <summary>The change an answer names as the one that found a file changed outside.</summary>
    static string ChangeFinding(string answer) => Regex.Match(answer, $" outside McDarg before the change ({Writer.Change}), ").Groups[1].Value;

    static string Line(string path, string what, string change) => what == "deleted"
        ? $"{path} was deleted outside McDarg before the change {change}, which went on from McDarg's own state."
        : $"{path} was {what} outside McDarg before the change {change}, which went on from McDarg's own state; journal with change {change} shows the content found.";

    Task<string> Reports() => empty.Client.AnswerAsync("waiting_work", new() { ["work"] = "report", ["limit"] = 100 });

    [Fact]
    public async Task A_change_over_a_file_changed_outside_goes_on_from_the_servers_state_and_names_the_file()
    {
        var statement = await Store.Statement("A backtick before a dollar sign keeps the dollar sign.", trust: null);
        string path = $"statements/{statement.Id}.md";
        File.WriteAllText(Full(path), Store.File(path).Replace("A backtick before a dollar sign keeps the dollar sign.", "Written outside."));

        string answer = await Store.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = statement.Sealed, ["text"] = "A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written." });

        string change = ChangeFinding(answer);
        Assert.EndsWith($"\n{Line(path, "changed", change)}\n{TellTheUser}", answer);
        Assert.StartsWith("---\nversion: 2\n", Store.File(path));
        Assert.EndsWith("---\nA backtick before a dollar sign in a double-quoted string keeps the dollar sign as written.\n", Store.File(path));

        string list = await empty.Client.AnswerAsync("journal", new() { ["entry"] = statement.Id });
        Assert.Contains($"\n{change} {McpCalls.Program} {Writer.Model}: {statement.Id} changed (its file found changed outside)", list);
        string shown = await empty.Client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.Contains("\n  text: \"A backtick before a dollar sign keeps the dollar sign.\" → \"A backtick before a dollar sign in a double-quoted string keeps the dollar sign as written.\"", shown);
        Assert.EndsWith("\n  its file was found changed outside McDarg, and the change went on from McDarg's own state; the content found, against that state:"
            + "\n    text: \"A backtick before a dollar sign keeps the dollar sign.\" → \"Written outside.\"", shown);

        string reports = await Reports();
        Assert.Contains($"\n- {path}: It was changed outside McDarg before the change {change}, which went on from McDarg's own state; journal with change {change} shows the content found.\n", reports + "\n");
        Assert.DoesNotContain($"shows the content found.\n```", reports);

        string taken = await Store.Write("take_back", new() { ["change"] = change });
        Assert.DoesNotContain("outside", taken);
        Assert.StartsWith("---\nversion: 3\n", Store.File(path));
        Assert.EndsWith("---\nA backtick before a dollar sign keeps the dollar sign.\n", Store.File(path));
    }

    [Fact]
    public async Task A_change_over_a_file_deleted_outside_writes_it_from_the_servers_state()
    {
        var statement = await Store.Statement("Single quotes keep a dollar sign as written.", trust: null);
        string path = $"statements/{statement.Id}.md";
        File.Delete(Full(path));

        string answer = await Store.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = statement.Sealed, ["text"] = "Single quotes keep every character as written." });

        string change = ChangeFinding(answer);
        Assert.EndsWith($"\n{Line(path, "deleted", change)}\n{TellTheUser}", answer);
        Assert.EndsWith("---\nSingle quotes keep every character as written.\n", Store.File(path));
        string shown = await empty.Client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.EndsWith("\n  its file was found deleted outside McDarg, and the change went on from McDarg's own state.", shown);

        await Store.Write("take_back", new() { ["change"] = change });
        Assert.EndsWith("---\nSingle quotes keep a dollar sign as written.\n", Store.File(path));
    }

    [Fact]
    public async Task A_change_over_a_file_created_outside_where_the_server_holds_none_goes_on_from_the_servers_state()
    {
        var tag = await Store.Tag("escaping");
        string path = $"tags/{tag.Id}.md";
        string deleted = await Store.Write("delete", new() { ["id"] = tag.Id, ["sealed"] = tag.Sealed });
        File.WriteAllText(Full(path), "Written outside.\n");

        string answer = await Store.Write("take_back", new() { ["change"] = Writer.ChangeOf(deleted) });

        string change = ChangeFinding(answer);
        Assert.EndsWith($"\n{Line(path, "created", change)}\n{TellTheUser}", answer);
        Assert.Contains("\nname: escaping\n", Store.File(path));
        string shown = await empty.Client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.Contains("\n  its file was found created outside McDarg, and the change went on from McDarg's own state; the content found, against that state:\n    file: (none) → ", shown);
        Assert.Contains("Written outside.", shown);

        // Taking back the change that wrote over the content found deletes the tag again, since the server held none.
        await Store.Write("take_back", new() { ["change"] = change });
        Assert.False(Store.Exists(path));
    }

    [Fact]
    public async Task A_change_whose_files_nothing_changed_outside_names_none()
    {
        var statement = await Store.Statement("Double quotes expand a variable.", trust: null);

        string answer = await Store.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = statement.Sealed, ["text"] = "Double quotes expand a variable and a command." });

        Assert.DoesNotContain("outside", answer);
        Assert.DoesNotContain("(its file found", await empty.Client.AnswerAsync("journal", new() { ["entry"] = statement.Id }));
        Assert.DoesNotContain($"statements/{statement.Id}.md", await Reports());
    }
}

/// <summary>A file changed outside the settings that the web view saves over, and a crash in the middle of a change over a file changed outside, each with a server of its own.</summary>
public sealed class OutsideChangeRestartTests : IDisposable
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    readonly TestStore store = new();

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    public void Dispose() => store.Dispose();

    [Fact]
    public async Task Settings_changed_outside_are_named_when_the_web_view_saves_over_them()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        string settings = Path.Combine(store.Folder, "settings.yaml");
        string starting = File.ReadAllText(settings);
        File.WriteAllText(settings, starting.Replace("upload-mb: 12", "upload-mb: 7"));

        var response = await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("upload-mb", "5")));

        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
        string location = response.Headers.Location!.OriginalString;
        var match = Regex.Match(location, "^/settings\\?saved&outside=(.+)$");
        Assert.True(match.Success, location);
        string change = Uri.UnescapeDataString(match.Groups[1].Value);
        Assert.Matches($"^{Writer.Change}$", change);
        Assert.Equal(starting.Replace("upload-mb: 12", "upload-mb: 5"), File.ReadAllText(settings));

        string page = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}{location}", Cancel);
        Assert.Contains($"settings.yaml: It was changed outside McDarg before the change {change}, which went on from McDarg", page);
        Assert.DoesNotContain("settings.yaml: It was changed outside", await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/settings?saved", Cancel));
        string shown = await client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.Contains("\n  upload-mb: 12 → 5", shown);
        Assert.EndsWith("\n  its file was found changed outside McDarg, and the change went on from McDarg's own state; the content found, against that state:\n    upload-mb: 12 → 7", shown);
        Assert.Contains($"\n- settings.yaml: It was changed outside McDarg before the change {change}", await client.AnswerAsync("waiting_work", new() { ["work"] = "report" }));
    }

    [Fact]
    public async Task A_crash_in_the_middle_of_a_change_over_a_file_changed_outside_leaves_the_file_as_it_was_found()
    {
        string path, found;
        await using (var server = await ServerProcess.StartAsync(store.Folder))
        await using (var client = await McpCalls.ConnectAsync(server))
        {
            var writer = new Writer(client, store.Folder);
            var statement = await writer.Statement("Escaping a quote doubles it.", trust: null);
            path = Path.Combine(store.Folder, "statements", $"{statement.Id}.md");
            found = File.ReadAllText(path).Replace("Escaping a quote doubles it.", "Written outside.");
            File.WriteAllText(path, found);
            await writer.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = statement.Sealed, ["text"] = "Escaping a single quote doubles it." });
            Assert.EndsWith("---\nEscaping a single quote doubles it.\n", File.ReadAllText(path));
        }
        string entry = Assert.Single(
            Directory.GetFiles(Path.Combine(store.Folder, "journal"), "*.md", SearchOption.AllDirectories),
            file => File.ReadAllText(file).Contains("\n    outside: changed\n", StringComparison.Ordinal));
        string text = File.ReadAllText(entry);
        Assert.Single(Regex.Matches(text, "\ndone: true\n"));
        File.WriteAllText(entry, text.Replace("\ndone: true\n", "\ndone: false\n"));

        await using var restarted = await ServerProcess.StartAsync(store.Folder);

        Assert.Equal(found, File.ReadAllText(path));
        Assert.False(File.Exists(entry));
    }
}
