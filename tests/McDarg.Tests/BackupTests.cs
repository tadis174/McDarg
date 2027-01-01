using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>
/// A server whose store holds an entry of every kind, a copy's content, a statement whose text
/// changed, a copy deleted with its content kept in the journal, settings changed in the web view,
/// and reads that only the server's memory holds yet, built once for the backup's tests.
/// </summary>
public sealed class BackupStore : IAsyncLifetime
{
    public TestStore Data { get; } = new();

    public ServerProcess Server { get; private set; } = null!;

    public McpClient Client { get; private set; } = null!;

    /// <summary>The topic page.</summary>
    public string Page { get; private set; } = "";

    /// <summary>The statement whose text changed from "A dollar sign starts a variable." to "A dollar sign starts the name of a variable."</summary>
    public string Changed { get; private set; } = "";

    /// <summary>The statement read three times for use.</summary>
    public string Counted { get; private set; } = "";

    /// <summary>The deleted copy's content, which the journal keeps as a file, by its path in the data folder.</summary>
    public string Kept { get; private set; } = "";

    /// <summary>The term of the glossary.</summary>
    public string Term { get; private set; } = "";

    public async ValueTask InitializeAsync()
    {
        Server = await ServerProcess.StartAsync(Data.Folder);
        Client = await McpCalls.ConnectAsync(Server);
        var writer = new Writer(Client, Data.Folder);

        var (forum, _) = await writer.Origin("A forum");
        var (manual, manualSealed) = await writer.Reference("about_Quoting_Rules", forum);
        await writer.TextCopy("A forum answer", "Escaping differs between versions.\n", forum);
        await writer.Tag("powershell");
        string term = McpCalls.Id(await writer.Write("write_term", new() { ["name"] = "PowerShell", ["names"] = new[] { "pwsh" }, ["explanation"] = "Microsoft's command shell and scripting language." }));
        var (page, sections) = await writer.Page("Quoting in PowerShell", "Double quotes");
        var (changed, changedSealed) = await writer.Statement("A dollar sign starts a variable.", [Writer.Supports(manual, manualSealed)], "probable", sections["Double quotes"]);
        await writer.Write("write_statement", new() { ["id"] = changed, ["sealed"] = changedSealed, ["text"] = "A dollar sign starts the name of a variable." });
        var (counted, _) = await writer.Statement("In PowerShell, a string in double quotes expands variables.", [Writer.Supports(manual, manualSealed)], "probable", sections["Double quotes"]);
        // A content that ends in no line break stays in the journal as a file of its own once its copy is deleted.
        var (dropped, _) = await writer.TextCopy("A mail recorded by mistake", "Nothing to keep.", forum);
        await writer.Write("delete", new() { ["id"] = dropped, ["sealed"] = await writer.SealedOf(dropped), ["user_agreed"] = true });
        var settings = await WebViewChangeTests.Post(Server, "/settings", WebViewChangeTests.Form(("upload-mb", "5")));
        Assert.Equal(HttpStatusCode.SeeOther, settings.StatusCode);
        // The reads reach their file at most once a minute, so a backup made soon after finds them in memory alone.
        for (int count = 0; count < 3; count++)
            await writer.Read(counted);

        Page = page;
        Changed = changed;
        Counted = counted;
        Term = term;
        Kept = Assert.Single(Directory.EnumerateFiles(Path.Combine(Data.Folder, "journal"), $"{dropped}.*", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Data.Folder, path).Replace(Path.DirectorySeparatorChar, '/')));
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        Data.Dispose();
    }
}

/// <summary>
/// The backup that the symbol in the web view's header downloads: a ZIP archive of every file McDarg keeps in the
/// data folder, which only the web view's own page receives, and which, unpacked into a new folder,
/// serves the state it holds.
/// </summary>
public sealed partial class BackupTests(BackupStore shared) : IClassFixture<BackupStore>
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>Asks for a backup as the header's form does, or as another site's page where <paramref name="origin"/> names it.</summary>
    Task<HttpResponseMessage> Backup(string? origin = "own") => WebViewChangeTests.Post(shared.Server, "/backup", new(), origin);

    /// <summary>Makes a backup and opens its archive.</summary>
    async Task<ZipArchive> Archive()
    {
        var response = await Backup();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Cancel)));
    }

    static byte[] Bytes(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    [GeneratedRegex(@"^McDarg-backup-(\d{4}-\d\d-\d\dT\d\d-\d\d)Z\.zip\z")]
    private static partial Regex ArchiveName();

    [Fact]
    public async Task The_header_offers_a_backup_which_the_browser_receives_as_a_zip_archive_named_with_the_time_in_UTC()
    {
        string page = await Http.GetStringAsync($"http://127.0.0.1:{shared.Server.Port}/", Cancel);
        string settings = await Http.GetStringAsync($"http://127.0.0.1:{shared.Server.Port}/settings", Cancel);
        var before = DateTime.UtcNow;
        var response = await Backup();
        var after = DateTime.UtcNow;

        Assert.Matches("""<header>.*<form class="backup" method="post" action="/backup"><button type="submit" title="Download a backup of the data folder" aria-label="Download a backup"><svg.*</header>""", page);
        Assert.DoesNotContain("/backup", settings.Replace("""<form class="backup" method="post" action="/backup">""", ""));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/zip", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        string? name = response.Content.Headers.ContentDisposition?.FileName;
        var match = ArchiveName().Match(name ?? "");
        Assert.True(match.Success, $"The download is named {name}.");
        var at = DateTime.ParseExact(match.Groups[1].Value, "yyyy-MM-dd'T'HH-mm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        Assert.InRange(at, before.AddTicks(-(before.Ticks % TimeSpan.TicksPerMinute)), after);
        using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Cancel)));
        Assert.Contains(archive.Entries, entry => entry.FullName == "settings.yaml");
    }

    [Fact]
    public async Task The_archive_holds_every_file_McDarg_keeps_the_journal_included_but_not_the_lock_file_and_the_temporary_files()
    {
        string folder = shared.Data.Folder;
        string change = shared.Kept[..shared.Kept.IndexOf("/sources/", StringComparison.Ordinal)];
        // What writes cut off by a crash, an upload under way, the trimming and other programs can leave in the data folder.
        string[] strays =
        [
            "statements/stm-3fq8wz2k.md.7d1c0e5f2a9b4c3d8e6f1a2b3c4d5e6f.mcdarg-tmp",
            $"{change}.md.7d1c0e5f2a9b4c3d8e6f1a2b3c4d5e6f.mcdarg-tmp",
            $"{shared.Kept}.7d1c0e5f2a9b4c3d8e6f1a2b3c4d5e6f.mcdarg-tmp",
            "upload-k2m4x7pq.mcdarg-tmp",
            "journal/2026-11-20.trimmed/10-00-00-000.md",
            "statements/notes.txt",
            "notes.txt",
            "mail/answer.eml",
        ];
        foreach (string path in strays)
            shared.Data.Write(path, "Not McDarg's to keep.\n");
        try
        {
            // The server's own temporary files come and go meanwhile, such as while it writes the reads once a minute.
            var kept = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(folder, path).Replace(Path.DirectorySeparatorChar, '/'))
                .Where(path => !path.EndsWith(".mcdarg-tmp", StringComparison.Ordinal))
                .ToList();
            using var archive = await Archive();
            var names = archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal).ToList();

            Assert.Contains("mcdarg.lock", kept);
            Assert.Equal(kept.Except(["mcdarg.lock", .. strays]).Append("reads.yaml").Append("history.yaml").Distinct().Order(StringComparer.Ordinal), names);
            Assert.Contains(shared.Kept, names);
            Assert.Contains($"terms/{shared.Term}.md", names);
            Assert.Contains(names, name => Regex.IsMatch(name, @"^journal/\d{4}-\d\d-\d\d/\d\d-\d\d-\d\d-\d{3}(-\d+)?\.md\z"));
            foreach (var entry in archive.Entries.Where(entry => entry.FullName is not ("reads.yaml" or "history.yaml")))
                Assert.True(File.ReadAllBytes(Path.Combine(folder, entry.FullName)).SequenceEqual(Bytes(entry)), $"{entry.FullName} in the archive differs from its file.");
            // The reads come from memory, which holds those of the last minute that the file does not hold yet.
            Assert.Matches($"\n{shared.Counted}:\n  reads: 3\n  checked: ", Encoding.UTF8.GetString(Bytes(archive.GetEntry("reads.yaml")!)));
            // The history comes from memory as well and holds at least the reading of the start.
            Assert.Matches(@"\n\d{4}-\d\d-\d\dT\d\d:\d\dZ: \{taken: \d+, ", Encoding.UTF8.GetString(Bytes(archive.GetEntry("history.yaml")!)));
        }
        finally
        {
            foreach (string path in strays)
                File.Delete(Path.Combine(folder, path));
            Directory.Delete(Path.Combine(folder, "journal", "2026-11-20.trimmed"));
            Directory.Delete(Path.Combine(folder, "mail"));
        }
    }

    [Fact]
    public async Task A_page_of_another_site_starts_no_backup_and_receives_no_archive_and_neither_does_a_mere_visit()
    {
        var foreign = await Backup("http://example.com");
        var sandboxed = await Backup("null");
        var visit = await Http.GetAsync($"http://127.0.0.1:{shared.Server.Port}/backup", Cancel);

        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Assert.Empty(await foreign.Content.ReadAsByteArrayAsync(Cancel));
        Assert.Equal(HttpStatusCode.Forbidden, sandboxed.StatusCode);
        Assert.Empty(await sandboxed.Content.ReadAsByteArrayAsync(Cancel));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, visit.StatusCode);
        Assert.Empty(await visit.Content.ReadAsByteArrayAsync(Cancel));
    }

    [Fact]
    public async Task An_archive_unpacked_into_a_new_folder_serves_the_state_of_the_backup_and_takes_back_a_change_made_before_it()
    {
        string journal = await shared.Client.AnswerAsync("journal", new());
        using var restored = new TestStore();
        using (var archive = await Archive())
            archive.ExtractToDirectory(restored.Folder);

        await using var server = await ServerProcess.StartAsync(restored.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, restored.Folder);

        // The full form counts no read, so it shows the reads of the backup as they were.
        Assert.Matches("\nReads since its last assessment: 3(\n|$)", await writer.Full(shared.Counted));
        Assert.Contains("upload-mb: 5, the largest file a client may upload", await client.AnswerAsync("read", new() { ["id"] = "settings" }));
        Assert.Equal(journal, await client.AnswerAsync("journal", new()));
        Assert.Contains("Quoting in PowerShell", await writer.Read(shared.Page));
        Assert.Contains("A dollar sign starts the name of a variable.", await writer.Read(shared.Changed));
        Assert.Equal($"Term: PowerShell ({shared.Term}), also pwsh\nMicrosoft's command shell and scripting language.", await writer.Read(shared.Term));
        Assert.Contains(", report 0, text ", await client.AnswerAsync("waiting_work", new()));

        string changes = await client.AnswerAsync("journal", new() { ["entry"] = shared.Changed });
        string change = Regex.Match(changes, $@"\n({Writer.Change}) ").Groups[1].Value;
        Assert.StartsWith($"{change} taken back: {shared.Changed} restored\n", await writer.Write("take_back", new() { ["change"] = change }));
        Assert.EndsWith("---\nA dollar sign starts a variable.\n", writer.File($"statements/{shared.Changed}.md"));
        // The data folder the backup came from stays as it was.
        Assert.EndsWith("---\nA dollar sign starts the name of a variable.\n", File.ReadAllText(Path.Combine(shared.Data.Folder, "statements", $"{shared.Changed}.md")));
    }

    /// <summary>
    /// Writes 48 MB that no packing makes smaller into files an archive holds before every
    /// statement, so that the packing waits on a client that does not read on: a connection takes
    /// up only a few megabytes on its own.
    /// </summary>
    static void Fill(TestStore store)
    {
        Directory.CreateDirectory(Path.Combine(store.Folder, "sources"));
        byte[] content = new byte[4 << 20];
        for (int file = 0; file < 12; file++)
        {
            new Random(file).NextBytes(content);
            File.WriteAllBytes(Path.Combine(store.Folder, "sources", $"src-000000{file:00}.bin"), content);
        }
    }

    /// <summary>Starts a backup and returns once the download has begun, with nothing of the archive read yet.</summary>
    static async Task<HttpResponseMessage> Begin(ServerProcess server)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}/backup") { Content = new FormUrlEncodedContent([]) };
        request.Headers.Add("Origin", $"http://127.0.0.1:{server.Port}");
        var response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, Cancel);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return response;
    }

    /// <summary>Waits until the server's log holds <paramref name="line"/>.</summary>
    static async Task Logged(ServerProcess server, string line)
    {
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); !server.Log.Contains(line); await Task.Delay(50, Cancel))
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(5), $"The log lacks \"{line}\" after 5 seconds:\n{server.Log}");
    }

    [Fact]
    public async Task Changes_and_reads_go_on_while_a_backup_downloads_and_the_archive_shows_the_moment_it_began()
    {
        using var store = new TestStore();
        Fill(store);
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        var (manual, manualSealed) = await writer.Reference("about_Quoting_Rules");
        var (changed, changedSealed) = await writer.Statement("A dollar sign starts a variable.", [Writer.Supports(manual, manualSealed)], "probable");
        var (deleted, deletedSealed) = await writer.Statement("A backtick escapes a character.", [Writer.Supports(manual, manualSealed)], "probable");
        string before = writer.File($"statements/{changed}.md"), gone = writer.File($"statements/{deleted}.md");
        var journal = Directory.EnumerateFiles(Path.Combine(store.Folder, "journal"), "*.md", SearchOption.AllDirectories).Select(path => Path.GetFileName(path)).ToHashSet();

        using var response = await Begin(server);
        await writer.Write("write_statement", new() { ["id"] = changed, ["sealed"] = changedSealed, ["text"] = "A dollar sign starts the name of a variable." });
        await writer.Write("delete", new() { ["id"] = deleted, ["sealed"] = deletedSealed, ["user_agreed"] = true });
        var (created, _) = await writer.Statement("Single quotes expand nothing.", [Writer.Supports(manual, manualSealed)], "probable");
        Assert.Contains("the name of a variable", await writer.Read(changed));

        using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Cancel)));
        Assert.Equal(before, Encoding.UTF8.GetString(Bytes(archive.GetEntry($"statements/{changed}.md")!)));
        Assert.Equal(gone, Encoding.UTF8.GetString(Bytes(archive.GetEntry($"statements/{deleted}.md")!)));
        Assert.Null(archive.GetEntry($"statements/{created}.md"));
        Assert.Equal(journal.Order(), archive.Entries.Where(entry => entry.FullName.StartsWith("journal/")).Select(entry => entry.Name).Order());
        Assert.NotEqual(before, writer.File($"statements/{changed}.md"));
        Assert.False(writer.Exists($"statements/{deleted}.md"));
    }

    [Fact]
    public async Task The_journal_is_trimmed_to_a_lower_limit_only_once_the_backup_has_ended()
    {
        using var store = new TestStore();
        Fill(store);
        store.Statement("stm-3fq8wz2k", "A dollar sign starts a variable.");
        store.Write("journal/2026-11-20/10-00-00-000.md", $"---\nchanged: {TestStore.Judged()}\ndone: true\nfiles:\n  - path: statements/stm-3fq8wz2k.md\n    existed: false\n---\n");
        string day = Path.Combine(store.Folder, "journal", "2026-11-20");
        await using var server = await ServerProcess.StartAsync(store.Folder);

        using var response = await Begin(server);
        var settings = await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("space-percent", "0.0000000001")));
        Assert.Equal(HttpStatusCode.SeeOther, settings.StatusCode);
        Assert.True(Directory.Exists(day));

        using var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Cancel)));
        Assert.NotNull(archive.GetEntry("journal/2026-11-20/10-00-00-000.md"));
        for (var waited = System.Diagnostics.Stopwatch.StartNew(); Directory.Exists(day); await Task.Delay(50, Cancel))
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(5), $"The day is still there 5 seconds after the backup:\n{server.Log}");
    }

    [Fact]
    public async Task A_backup_ends_once_the_browser_breaks_its_download_off()
    {
        using var store = new TestStore();
        Fill(store);
        await using var server = await ServerProcess.StartAsync(store.Folder);

        (await Begin(server)).Dispose();

        await Logged(server, "A backup ended early, since the browser broke its download off.");
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_breaks_the_download_off_and_the_log_names_the_reason()
    {
        using var store = new TestStore();
        store.Statement("stm-3fq8wz2k", "A dollar sign starts a variable.");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        using (new FileStream(Path.Combine(store.Folder, "statements", "stm-3fq8wz2k.md"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            // The connection can break off before the client has seen the response's first line.
            await Assert.ThrowsAsync<HttpRequestException>(async () =>
            {
                using var response = await Begin(server);
                await response.Content.ReadAsByteArrayAsync(Cancel);
            });
            await Logged(server, "A backup broke off: ");
            Assert.Contains("stm-3fq8wz2k.md", server.Log[server.Log.IndexOf("A backup broke off: ", StringComparison.Ordinal)..]);
        }

        using var again = await Begin(server);
        using var archive = new ZipArchive(new MemoryStream(await again.Content.ReadAsByteArrayAsync(Cancel)));
        Assert.NotNull(archive.GetEntry("statements/stm-3fq8wz2k.md"));
    }
}
