using System.Globalization;

namespace McDarg.Tests;

/// <summary>What the server does with its data folder at start: reading, checking, the journal and the lock.</summary>
public sealed class DataFolderTests : IDisposable
{
    const string Judged = "{by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:08:03.123Z}";

    readonly string dataFolder = Directory.CreateTempSubdirectory("mcdarg-data-").FullName;

    public void Dispose()
    {
        for (int attempt = 0; attempt < 50 && Directory.Exists(dataFolder); attempt++)
        {
            try { Directory.Delete(dataFolder, recursive: true); }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }

    [Fact]
    public async Task The_first_start_writes_the_starting_settings_and_a_second_server_finds_the_folder_locked()
    {
        await using var first = await ServerProcess.StartAsync(dataFolder);
        Assert.Equal(StartingSettings, File.ReadAllText(Path.Combine(dataFolder, "settings.yaml")));

        int port = ServerProcess.FreePort();
        await using var second = ServerProcess.Launch(ServerProcess.SetupText(port, dataFolder), port);
        Assert.Equal(1, await second.WaitForExitAsync());
        Assert.Contains($"did not start: The data folder {dataFolder} is locked by another McDarg", second.Log);
    }

    [Fact]
    public async Task While_the_server_reads_its_data_folder_the_web_view_and_the_tools_answer_at_once()
    {
        // Enough statements that the reading lasts well beyond the first answers.
        const string alphabet = "0123456789abcdefghjkmnpqrstvwxyz";
        for (int number = 0; number < 20000; number++)
        {
            var id = new char[8];
            for (int place = 7, rest = number; place >= 0; place--, rest /= alphabet.Length)
                id[place] = alphabet[rest % alphabet.Length];
            Write($"statements/stm-{new string(id)}.md", $"---\nversion: 1\nwritten: {Judged}\n---\nStatement number {number}.\n");
        }
        await using var server = await ServerProcess.StartAsync(dataFolder, whileReading: true);
        using var browser = new HttpClient();

        using (var page = await browser.GetAsync($"http://127.0.0.1:{server.Port}/", TestContext.Current.CancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.ServiceUnavailable, page.StatusCode);
            Assert.Equal("5", string.Join("", page.Headers.GetValues("Refresh")));
            Assert.Contains($"McDarg is reading its data folder {dataFolder}, which it began at ", await page.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
        await using (var client = await McpCalls.ConnectAsync(server))
            Assert.Matches(
                $@"^McDarg is reading its data folder {System.Text.RegularExpressions.Regex.Escape(dataFolder)}, which it began at \d{{4}}-\d\d-\d\dT\d\d:\d\dZ\. Repeat the call in about a minute\.$",
                await client.RefusalAsync("search", new() { ["kind"] = "tag" }));

        // On a Windows machine with Microsoft Defender's real-time protection on, the first reading
        // of 20,000 files just written took 45 s, where a later reading took about a second.
        await server.WaitUntilServingAsync(TimeSpan.FromSeconds(120));
        using (var page = await browser.GetAsync($"http://127.0.0.1:{server.Port}/", TestContext.Current.CancellationToken))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, page.StatusCode);
            Assert.False(page.Headers.Contains("Refresh"));
        }
    }

    [Fact]
    public async Task A_missing_data_folder_leaves_the_server_running_without_it()
    {
        string missing = Path.Combine(dataFolder, "gone");

        await using var server = await ServerProcess.StartAsync(missing);

        Assert.Contains($"The data folder {missing} is missing. McDarg runs without it until it can use it.", server.Log);
        Assert.False(Directory.Exists(missing));
    }

    [Fact]
    public async Task A_faulty_file_stays_out_alone_and_the_log_names_it_with_its_reason()
    {
        Write("origins/ori-k2m4x7pq.md", $"---\ntitle: Microsoft Learn\nrating:\n  level: reliable\n  since: 2026-11-27T20:08:03.123Z\n  judged: {Judged}\n---\nThe documentation.\n");
        Write("origins/ori-w3k9p2fm.md", $"---\ntitle: A blog\ncolour: blue\nrating:\n  level: untested\n  since: 2026-11-27T20:08:03.123Z\n  judged: {Judged}\n---\n");
        Write("sources/src-9w4k2m7q.md", $"---\ntitle: about_Quoting_Rules\nkind: reference\nlocation: https://learn.microsoft.com/\norigin:\n  id: ori-k2m4x7pq\n  judged: {Judged}\nread:\n  version: 1\n  at: 2026-11-27T20:08:03.123Z\n---\n");
        Write("sources/src-r6t3n8wd.md", "---\ntitle: A scan\nkind: scan\nread:\n  version: 1\n  at: 2026-11-27T20:08:03.123Z\n---\n");
        Write("tags/tag-c4n7r2ve.md", $"---\nname: powershell\ndescribed: {Judged}\n---\nKnowledge about PowerShell.\n");
        Write("statements/stm-3fq8wz2k.md", Statement("Double quotes expand variables.", Evidence("src-9w4k2m7q"), "tags:\n  ids: [tag-c4n7r2ve]\n  judged: " + Judged + "\n"));
        Write("statements/stm-5tq2kz8m.md", Statement("A scanned page rests on a faulty source.", Evidence("src-r6t3n8wd")));
        Write("statements/stm-h7m2p4xa.md", Statement("One half of a circle.", Evidence("stm-7k2m9q4t")));
        Write("statements/stm-7k2m9q4t.md", Statement("The other half of the circle.", Evidence("stm-h7m2p4xa")));
        Write("statements/stm-8vq2m4kx.md", Statement("It rests on nothing that exists.", Evidence("src-w3k9p2fm")));
        Write("statements/stm-y6c2w9kt.md", "---\nversion: [1\n---\nBroken.\n");
        Write("pages/pg-h3v8n2qd.md", $"---\ntitle: Quoting in PowerShell\ndescription: How PowerShell reads quotes.\nbuilt: {Judged}\n---\nAn introduction, see [[sec-b8n3r7tz]].\n\n## Double quotes {{#sec-b8n3r7tz}}\n\n- stm-3fq8wz2k\n- stm-5tq2kz8m\n");
        Write("statements/notes.txt", "A file of the user's own.\n");
        Write("tags/tag-g9d3x6sb.md", $"---\nname: powershell\ndescribed: {Judged}\n---\nThe same name again.\n");
        Write("sources/src-w3k9p2fm.pdf", "%PDF-1.7");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        string log = server.Log;
        Assert.Contains($"Read the data folder {dataFolder} in ", log);
        Assert.Contains("; entries in use: 5.", log);
        Assert.Contains("Reported on tags/tag-c4n7r2ve.md: The name powershell belongs to more than one tag: tag-c4n7r2ve, tag-g9d3x6sb.", log);
        Assert.Contains("Reported on tags/tag-g9d3x6sb.md: The name powershell belongs to more than one tag: tag-c4n7r2ve, tag-g9d3x6sb.", log);
        Assert.Contains("Reported on sources/src-w3k9p2fm.pdf: The content of a copy lies here without the copy's description.", log);
        Assert.Contains("Reported on origins/ori-w3k9p2fm.md: Line 3: colour is no field of its kind.", log);
        Assert.Contains("Reported on sources/src-r6t3n8wd.md: Line 3: kind is scan, where copy, reference belongs.", log);
        Assert.Contains("Reported on statements/stm-h7m2p4xa.md: Its supporting evidence closes a cycle through stm-7k2m9q4t, stm-h7m2p4xa.", log);
        Assert.Contains("Reported on statements/stm-7k2m9q4t.md: Its supporting evidence closes a cycle through stm-7k2m9q4t, stm-h7m2p4xa.", log);
        Assert.Contains("Reported on statements/stm-8vq2m4kx.md: It names src-w3k9p2fm, which does not exist.", log);
        Assert.Contains("Reported on statements/stm-y6c2w9kt.md: Line 3: the front matter is not valid YAML", log);
        Assert.Contains("Files whose names are no entry's, left alone: 1.", log);
        // The statements on the faulty source and the faulty tag, and the page holding them, stay in.
        Assert.DoesNotContain("stm-5tq2kz8m.md", log);
        Assert.DoesNotContain("stm-3fq8wz2k.md", log);
        Assert.DoesNotContain("pg-h3v8n2qd.md", log);
        Assert.Equal(9, log.Split('\n').Count(line => line.Contains(" Reported on ")));
    }

    [Fact]
    public async Task A_change_a_crash_interrupted_is_taken_back_at_start_also_under_the_day_before_the_newest()
    {
        string previous = Statement("Double quotes expand variables.");
        Write("statements/stm-3fq8wz2k.md", Statement("Double quotes expand variables, the change said."));
        Write("statements/stm-h7m2p4xa.md", Statement("A statement the change created."));
        // A clock set back across midnight files the later, unfinished change under the earlier day.
        Write("journal/2026-11-28/09-12-44-210.md", $"---\nchanged: {Judged}\ndone: true\nfiles:\n  - path: statements/stm-3fq8wz2k.md\n    existed: false\n---\n");
        Write("journal/2026-11-27/20-34-16-123.md",
            $"---\nchanged: {Judged}\ndone: false\nfiles:\n  - path: statements/stm-3fq8wz2k.md\n    existed: true\n  - path: statements/stm-h7m2p4xa.md\n    existed: false\n---\n## statements/stm-3fq8wz2k.md\n\n```\n{previous}```\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.Equal(previous, File.ReadAllText(Path.Combine(dataFolder, "statements", "stm-3fq8wz2k.md")));
        Assert.False(File.Exists(Path.Combine(dataFolder, "statements", "stm-h7m2p4xa.md")));
        Assert.False(File.Exists(Path.Combine(dataFolder, "journal", "2026-11-27", "20-34-16-123.md")));
        Assert.True(File.Exists(Path.Combine(dataFolder, "journal", "2026-11-28", "09-12-44-210.md")));
        Assert.Contains("Took back the change journal/2026-11-27/20-34-16-123.md, which a crash had interrupted.", server.Log);
    }

    [Fact]
    public async Task A_change_that_cannot_be_taken_back_whole_is_left_as_it_is_and_its_day_kept()
    {
        Write("statements/stm-h7m2p4xa.md", Statement("A statement the change created."));
        Write("journal/2026-01-01/10-00-00-000.md", $"---\nchanged: {Judged}\ndone: true\nfiles:\n  - path: statements/stm-h7m2p4xa.md\n    existed: false\n---\n");
        Write("journal/2026-01-02/10-00-00-000.md",
            $"---\nchanged: {Judged}\ndone: false\nfiles:\n  - path: statements/stm-h7m2p4xa.md\n    existed: false\n  - path: statements/stm-3fq8wz2k.md\n    existed: true\n---\n");
        // A limit far below what the folder takes, so that every day goes that may go.
        Write("settings.yaml", "space-percent: 0.0000000001\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.True(File.Exists(Path.Combine(dataFolder, "statements", "stm-h7m2p4xa.md")));
        Assert.True(File.Exists(Path.Combine(dataFolder, "journal", "2026-01-02", "10-00-00-000.md")));
        Assert.False(Directory.Exists(Path.Combine(dataFolder, "journal", "2026-01-01")));
        Assert.Contains("Reported on journal/2026-01-02/10-00-00-000.md: An unfinished change could not be taken back: It holds no previous content of statements/stm-3fq8wz2k.md.", server.Log);
    }

    [Fact]
    public async Task The_journal_is_trimmed_to_the_space_limit_the_oldest_day_first()
    {
        foreach (string day in new[] { "2026-01-01", "2026-01-02", "2026-01-03" })
            Write($"journal/{day}/10-00-00-000.md", $"---\nchanged: {Judged}\ndone: true\nfiles:\n  - path: statements/stm-3fq8wz2k.md\n    existed: false\n---\n");
        Write("journal/2026-01-01/10-00-00-001.md", $"---\nchanged: {Judged}\ndone: true\nfiles:\n  - path: statements/stm-3fq8wz2k.md\n    existed: false\n---\n");
        // The server counts each file as whole blocks of 4,096 bytes: the settings and the days
        // take five blocks, the oldest day two of them, and the record of the trimmed days takes
        // one once a day goes, so a limit of four and a half makes the oldest day go alone.
        long driveSize = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(dataFolder)! : dataFolder).TotalSize;
        double percent = 4.5 * 4096 / driveSize * 100;
        Write("settings.yaml", $"space-percent: {percent.ToString("0.##########################", CultureInfo.InvariantCulture)}\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.False(Directory.Exists(Path.Combine(dataFolder, "journal", "2026-01-01")));
        Assert.True(Directory.Exists(Path.Combine(dataFolder, "journal", "2026-01-02")));
        Assert.True(Directory.Exists(Path.Combine(dataFolder, "journal", "2026-01-03")));
        Assert.Contains("The journal was trimmed to the space limit: its days up to 2026-01-01 are deleted", server.Log);
    }

    [Fact]
    public async Task What_a_crash_leaves_behind_is_removed_at_start()
    {
        Write("statements/stm-3fq8wz2k.md.0123456789abcdef.mcdarg-tmp", "half written");
        Write("journal/2026-01-01.trimmed/10-00-00-000.md", "a day the trimming renamed");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.False(File.Exists(Path.Combine(dataFolder, "statements", "stm-3fq8wz2k.md.0123456789abcdef.mcdarg-tmp")));
        Assert.False(Directory.Exists(Path.Combine(dataFolder, "journal", "2026-01-01.trimmed")));
    }

    [Fact]
    public async Task What_the_start_cannot_remove_is_reported_and_the_entries_are_read_all_the_same()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps a folder whose file is open from being deleted.");
        Write("tags/tag-c4n7r2ve.md", $"---\nname: powershell\ndescribed: {Judged}\n---\nKnowledge about PowerShell.\n");
        Write("journal/2026-01-01.trimmed/10-00-00-000.md", "a day the trimming renamed");
        using var holder = new FileStream(Path.Combine(dataFolder, "journal", "2026-01-01.trimmed", "10-00-00-000.md"), FileMode.Open, FileAccess.Read, FileShare.None);

        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.Contains("; entries in use: 1.", server.Log);
        Assert.Contains("Reported on journal/2026-01-01.trimmed: What a crash left behind could not be removed, and the next start tries again: ", server.Log);
    }

    [Fact]
    public async Task The_start_builds_the_search_index_and_reports_a_number_above_its_threshold()
    {
        Write("tags/tag-c4n7r2ve.md", $"---\nname: powershell\ndescribed: {Judged}\n---\nKnowledge about PowerShell.\n");
        Write("tags/tag-g9d3x6sb.md", $"---\nname: strings\ndescribed: {Judged}\n---\nKnowledge about text values.\n");
        Write("settings.yaml", "observation:\n  entries: 1\n  start-seconds: 0\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        string log = server.Log;
        // Numbers stand with a dot whatever the machine's language.
        Assert.Matches(@"Read the data folder .* in \d+\.\d s; entries in use: 2\.", log);
        Assert.Matches(@"Built the search index in \d+\.\d s; it takes \d+\.\d MB, \d+\.\d\d % of the memory\.", log);
        Assert.Contains("Reported on the observation at start: The store holds 2 entries, more than the 1 that settings.yaml sets as the threshold.", log);
        Assert.Matches(@"Reported on the observation at start: Reading the data folder and building the search index took \d+\.\d s, longer than the 0 s that settings.yaml sets as the threshold\.", log);
        Assert.DoesNotContain("% of the memory, more than", log);
    }

    [Fact]
    public async Task A_faulty_settings_file_leaves_the_starting_values_and_is_reported()
    {
        Write("settings.yaml", "space-percent: lots\n");
        Write("journal/2026-01-01/10-00-00-000.md", $"---\nchanged: {Judged}\ndone: true\nfiles:\n  - path: statements/stm-3fq8wz2k.md\n    existed: false\n---\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.Contains("Reported on journal: The journal is not trimmed while settings.yaml is faulty, since its space limit is not known.", server.Log);
        Assert.True(Directory.Exists(Path.Combine(dataFolder, "journal", "2026-01-01")));

        Assert.Contains("Reported on settings.yaml: Line 1: space-percent is lots, where a number from 0 to 100 belongs. The starting values apply.", server.Log);
        Assert.Equal("space-percent: lots\n", File.ReadAllText(Path.Combine(dataFolder, "settings.yaml")));
    }

    void Write(string path, string text)
    {
        string full = Path.Combine(dataFolder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    static string Evidence(string id) =>
        $"evidence:\n  - id: {id}\n    version: 1\n    derivation: stated\n    relation: supports\n    judged: {Judged}\n";

    static string Statement(string text, string evidence = "", string tags = "") =>
        $"---\nversion: 1\nwritten: {Judged}\n{evidence}{tags}---\n{text}\n";

    // The starting values as docs/format.md gives them.
    const string StartingSettings = """
        # The language the models translate titles, headings, reading texts and the glossary's terms into, which are written in English; with English nothing is translated.
        # Topic pages, the start page, the glossary and the tasks open in it, and the switch in their header shows them in English and back, which stops no translation. Where a translation is missing, the English text shows.
        # en for English, de for German.
        reading-language: en

        # The space the data folder may take on disk, in percent of its drive.
        # The journal keeps as much history as fits below it, the oldest days going first.
        space-percent: 1

        # The journal reaching back fewer days than this goes on the list of waiting work.
        journal-reach-days: 30

        # The largest file a client may upload, in megabytes of 1,000,000 bytes.
        upload-mb: 12

        # Thresholds of the observation at start. A number above its threshold goes on the list of waiting work.
        observation:
          entries: 75000        # entries in the store
          start-seconds: 120    # time to read the data folder and build its index
          memory-percent: 10    # memory the index takes, in percent of physical memory

        # Thresholds of an origin's record.
        record:
          confirmations: 3      # an origin not rated reliable with this many confirmations and no contradiction goes on the list
          contradictions: 2     # an origin not rated not-reliable with this many contradictions goes on the list

        # Thresholds of the reads since an entry's last check. An entry read this often goes on the list of waiting work.
        reads:
          statements: 50        # a statement read this often since its last assessment
          pages: 50             # a topic page read this often since its last check

        # Days after its last check at which a statement or topic page whose subject ages goes on the list of waiting work.
        ages:
          fast: 30              # a subject that changes fast, such as the newest version of a program
          slow: 365             # a subject that changes slowly, such as a program's behavior

        """;
}
