using System.Globalization;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// The web view's header: the space the data folder takes, the memory the server holds and the
/// days the journal reaches back, each with a level of green, yellow, orange or red, and the
/// statements that wait for a check, which have none, beside the symbol that downloads a backup
/// and the gear that leads to the settings; and the status page they lead to, with the history of
/// the figures.
/// </summary>
public sealed partial class StatusTests : IDisposable
{
    const string Judged = "{by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:08:03.123Z}";

    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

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

    void Write(string path, string text)
    {
        string full = Path.Combine(dataFolder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    /// <summary>Writes a journal day <paramref name="daysAgo"/> days before today in UTC, with <paramref name="changes"/> changes, and returns its name.</summary>
    string Day(int daysAgo, int changes = 1)
    {
        string day = DateTime.UtcNow.Date.AddDays(-daysAgo).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        for (int change = 0; change < changes; change++)
            Write($"journal/{day}/10-00-00-{change:000}.md", $"---\nchanged: {Judged}\ndone: true\nfiles:\n  - path: statements/stm-3fq8wz2k.md\n    existed: false\n---\n");
        return day;
    }

    /// <summary>
    /// The days from <paramref name="day"/> to today in UTC, read right after the server answered,
    /// so that a test whose days were written before midnight expects what the server saw, unless
    /// midnight falls in the moment between the server's reading of the clock and this one.
    /// </summary>
    static int DaysSince(string day) => (DateTime.UtcNow.Date - DateTime.ParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture)).Days;

    static async Task<string> Header(ServerProcess server)
    {
        string page = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/", Cancel);
        var header = Regex.Match(page, "<header>.*?</header>", RegexOptions.Singleline);
        Assert.True(header.Success, page);
        return header.Value;
    }

    /// <summary>
    /// The figure that begins with <paramref name="name"/>: its level, none for one that names
    /// none, its pointer text and its text. A figure whose level is not green carries a dot of its
    /// level, and any other none.
    /// </summary>
    static (string Level, string Title, string Text) Figure(string header, string name)
    {
        string anchor = name.Trim().ToLowerInvariant();
        var match = Regex.Match(header, $"""<a class="status" href="/status#{anchor}" title="(?<title>((?<level>Green|Yellow|Orange|Red): )?[^"]*)">(<span class="signal (?<dot>yellow|orange|red)" role="img" aria-label="(?<label>\w+)"></span>)?(?<text>{name}[^<]*)</a>""");
        Assert.True(match.Success, $"The header holds no figure {name}: {header}");
        string level = match.Groups["level"].Success ? match.Groups["level"].Value.ToLowerInvariant() : "none";
        if (level is "green" or "none")
            Assert.False(match.Groups["dot"].Success, $"The figure {name} of the level {level} carries a dot: {header}");
        else
        {
            Assert.Equal(level, match.Groups["dot"].Value);
            Assert.Equal(match.Groups["level"].Value, match.Groups["label"].Value);
        }
        return (level, match.Groups["title"].Value, match.Groups["text"].Value);
    }

    static string Percent(double percent) => percent.ToString("0.##########################", CultureInfo.InvariantCulture);

    static long DriveSize(string folder) => new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder).TotalSize;

    static bool DriveHasRoom(string folder)
    {
        var drive = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(folder)! : folder);
        return (double)drive.AvailableFreeSpace / drive.TotalSize >= 0.10;
    }

    [Fact]
    public async Task The_header_shows_the_five_figures_after_the_home_link_then_the_backup_then_the_gear_then_the_search()
    {
        // A young journal that has deleted nothing: its few days hold the whole history.
        string day = Day(5);

        await using var server = await ServerProcess.StartAsync(dataFolder);
        string header = await Header(server);
        int reach = DaysSince(day);

        var data = Figure(header, "Data ");
        var memory = Figure(header, "Memory ");
        var history = Figure(header, "History ");
        Assert.Matches(@"^Data \d+(\.\d)? %$", data.Text);
        Assert.Matches(@"^Memory \d+(\.\d)? %$", memory.Text);
        Assert.Equal($"History {reach} days", history.Text);
        var checks = Figure(header, "Checks ");
        Assert.Equal("Checks 0 %", checks.Text);
        Assert.Equal("none", checks.Level);
        // The tasks lead to their overview rather than to the status page, and name no due ones where there are none.
        Assert.Matches("""<a class="status" href="/tasks" title="0 tasks are up, 0 of them due, [^"]*">Tasks 0</a></span>""", header);
        if (DriveHasRoom(dataFolder))
            Assert.Equal("green", data.Level);
        Assert.Equal("green", memory.Level);
        Assert.Equal("green", history.Level);
        Assert.Contains("space-percent allows", data.Title);
        Assert.Contains("its working set", memory.Title);
        Assert.Equal($"Green: the journal reaches back {reach} days and has deleted no day, so it holds the whole history.", history.Title);

        int home = header.IndexOf("class=\"home\"", StringComparison.Ordinal);
        int figures = header.IndexOf("class=\"status\"", StringComparison.Ordinal);
        int backup = header.IndexOf("""<form class="backup" method="post" action="/backup">""", StringComparison.Ordinal);
        int gear = header.IndexOf("""<a class="settings" href="/settings" title="Settings" aria-label="Settings"><svg""", StringComparison.Ordinal);
        int search = header.IndexOf("<form class=\"search\" action=\"/search\"", StringComparison.Ordinal);
        Assert.True(home >= 0 && home < figures && figures < backup && backup < gear && gear < search, header);
        // The figures stand together in one group, which spreads them between the home link and the symbols.
        Assert.Contains("""McDarg</a><span class="figures"><a class="status" """, header);
        Assert.DoesNotContain(">Settings<", header);
    }

    [Fact]
    public async Task Data_and_memory_turn_red_at_nine_tenths_of_their_limits()
    {
        Write("settings.yaml", "space-percent: 0.0000000001\nobservation:\n  memory-percent: 0.0001\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);
        string header = await Header(server);

        Assert.Equal("red", Figure(header, "Data ").Level);
        Assert.Equal("red", Figure(header, "Memory ").Level);
        Assert.StartsWith("Red: ", Figure(header, "Memory ").Title);
        // The memory's threshold lies below its value here, so its chart draws it.
        Assert.Contains("""<line class="limit" """, Section(await StatusPage(server), "memory"));
    }

    [Theory]
    [InlineData(28, "orange")]
    [InlineData(40, "red")]
    [InlineData(16, "yellow")]
    [InlineData(15, "green")]
    public async Task Once_the_journal_has_deleted_days_its_reach_is_colored_against_journal_reach_days(int reachDays, string level)
    {
        string oldest = Day(40, changes: 2);
        string kept = Day(30);
        Day(20);
        // The server counts each file as whole blocks of 4,096 bytes: the settings and the days
        // take five blocks, the oldest day two of them, and the record of the trimmed days takes
        // one once a day goes, so a limit of four and a half makes the oldest day go alone.
        double percent = 4.5 * 4096 / DriveSize(dataFolder) * 100;
        Write("settings.yaml", $"space-percent: {Percent(percent)}\njournal-reach-days: {reachDays}\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);
        string header = await Header(server);

        Assert.Equal($"# The last day the journal deleted to keep to the space limit.\nthrough: {oldest}\n", File.ReadAllText(Path.Combine(dataFolder, "journal", "trimmed.yaml")));
        var history = Figure(header, "History ");
        Assert.Equal($"History {DaysSince(kept)} days", history.Text);
        Assert.Equal(level, history.Level);
        Assert.Contains($"it deleted its days up to {oldest} to keep to space-percent", history.Title);
        // The reach's threshold is drawn however far above the line it lies, which is just where
        // the figure is red or orange.
        Assert.Contains("""<line class="limit" """, Section(await StatusPage(server), "history"));

        // The journal, which keeps to the limit by itself, does not count toward the data's color:
        // the settings alone take one block of the four and a half.
        var data = Figure(header, "Data ");
        Assert.Contains("The knowledge without the journal takes 4.0 KB, 22 % of the 18 KB that space-percent allows", data.Title);
        Assert.Equal("Data 22 %", data.Text);
        if (DriveHasRoom(dataFolder))
            Assert.Equal("green", data.Level);
    }

    [Fact]
    public async Task A_backup_holds_the_record_of_the_trimmed_days()
    {
        string oldest = Day(40, changes: 2);
        Day(30);
        Day(20);
        double percent = 4.5 * 4096 / DriveSize(dataFolder) * 100;
        Write("settings.yaml", $"space-percent: {Percent(percent)}\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);
        var response = await Http.PostAsync($"http://127.0.0.1:{server.Port}/backup", null, Cancel);
        await using var archive = new System.IO.Compression.ZipArchive(await response.Content.ReadAsStreamAsync(Cancel));

        var record = archive.GetEntry("journal/trimmed.yaml");
        Assert.NotNull(record);
        using var reader = new StreamReader(record.Open());
        Assert.Contains($"through: {oldest}", await reader.ReadToEndAsync(Cancel));
    }
    static async Task<string> StatusPage(ServerProcess server) =>
        await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/status", Cancel);

    /// <summary>The section of the status page that begins at the heading <paramref name="anchor"/>, up to the next heading of its rank.</summary>
    static string Section(string page, string anchor)
    {
        var match = Regex.Match(page, $"""<h2 id="{anchor}">.*?(?=<h2 |</main>)""", RegexOptions.Singleline);
        Assert.True(match.Success, $"The status page holds no section {anchor}: {page}");
        return match.Value;
    }

    /// <summary>A reading of history.yaml at <paramref name="at"/>.</summary>
    static string Reading(DateTime at, long taken = 40960, int reach = 3) =>
        $"{at.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture)}: {{taken: {taken}, journal: 8192, drive: 1099511627776, free: 549755813888, memory: 104857600, physical: 17179869184, reach: {reach}}}\n";

    [Fact]
    public async Task Each_figure_leads_to_its_section_of_the_status_page_with_its_thresholds_and_history_beside_the_parts_of_the_data_folder_the_server_and_the_backup()
    {
        Day(5);
        Write("settings.yaml", "space-percent: 10\njournal-reach-days: 30\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);
        string page = await StatusPage(server);

        Assert.Contains("<title>Status · McDarg</title>", page);
        string data = Section(page, "data");
        Assert.Matches("""<p class="figure">Data \d+(\.\d)? KB of \d+(\.\d)? (GB|TB)</p>""", data);
        Assert.Contains("<p>Green: the data folder takes ", data);
        Assert.Matches(@"The knowledge without the journal turns the figure yellow at \d+(\.\d)? (GB|TB), orange at", data);
        // A reading at the start draws each chart: for the data the knowledge and the whole folder.
        // The threshold lies far above a few kilobytes, so the caption names it rather than the
        // chart drawing it and pressing the line flat.
        Assert.Matches(@"<figcaption>The last 7 days, highest \d+(\.\d)? KB; yellow begins at \d+(\.\d)? (GB|TB), above the chart</figcaption>", data);
        Assert.Contains("<figcaption>The last year by day, highest ", data);
        Assert.Contains("""<polyline class="line" points=""", data);
        Assert.Contains("""<polyline class="line faint" points=""", data);
        Assert.DoesNotContain("""<line class="limit" """, data);
        Assert.Matches("""<h3>Parts of the data folder</h3><dl class="parts">.*<dt>Journal</dt><dd><svg class="bar" [^>]*><rect width="100" height="1"/></svg></dd><dd>4.0 KB</dd>""", data);
        Assert.Matches("""<dt>Settings</dt><dd><svg class="bar" [^>]*><rect width="100" height="1"/></svg></dd><dd>4.0 KB</dd>""", data);

        string memory = Section(page, "memory");
        Assert.Matches(@"The figure turns yellow at \d+(\.\d)? (MB|GB), orange at \d+(\.\d)? (MB|GB) and red at", memory);
        Assert.Contains("""<polyline class="line" points=""", memory);

        // A journal that has deleted nothing has no threshold to draw.
        string history = Section(page, "history");
        Assert.Contains("Once the journal has deleted a day, the figure turns yellow below 60 days, orange below 45 and red below 30; until then it stays green.", history);
        Assert.DoesNotContain("""<line class="limit" """, history);

        string facts = Section(page, "server");
        Assert.Contains($"<dt>Data folder</dt><dd>{dataFolder}</dd>", facts);
        Assert.Contains($"<dt>Web view</dt><dd>http://127.0.0.1:{server.Port}/</dd>", facts);
        Assert.Contains($"<dt>MCP</dt><dd>http://127.0.0.1:{server.Port}/mcp</dd>", facts);
        Assert.Matches("<dt>Version</dt><dd>[^<]+</dd>", facts);
        Assert.Matches("<dt>Started</dt><dd><time ", facts);
        Assert.Matches("<dt>History since</dt><dd><time ", facts);

        string backup = Section(page, "backup");
        Assert.Contains("To bring a backup back, unpack it into a new, empty folder", backup);
        Assert.DoesNotContain("Backup", await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/settings", Cancel));
    }

    [Fact]
    public async Task Each_part_of_the_data_folder_has_a_bar_as_long_as_its_share_of_the_largest_part_and_a_tiny_part_keeps_a_thin_line()
    {
        // In whole blocks of 4 KB: other files 1 MB, the tags 100 KB, the settings 4 KB, which is
        // less than half a percent of the largest part and so keeps the thin line.
        Write("large.bin", new string('x', 1024 * 1024));
        Write("tags/large.bin", new string('x', 25 * 4096));
        Write("settings.yaml", "space-percent: 10\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);
        string data = Section(await StatusPage(server), "data");

        Assert.Matches("""<dl class="parts"><dt>Other files</dt><dd><svg class="bar" [^>]*><rect width="100" height="1"/></svg></dd><dd>1.0 MB</dd><dt>Tags</dt><dd><svg class="bar" [^>]*><rect width="9.77" height="1"/></svg></dd><dd>100 KB</dd>""", data);
        Assert.Matches("""<dt>Settings</dt><dd><svg class="bar" [^>]*><rect width="0.5" height="1"/></svg></dd><dd>4.0 KB</dd>""", data);
    }

    [Fact]
    public async Task The_history_takes_a_reading_at_the_start_keeps_a_year_and_breaks_its_line_where_the_server_did_not_run()
    {
        var now = DateTime.UtcNow;
        string old = Reading(now.AddDays(-400));
        string firstHour = Reading(now.AddDays(-2).AddHours(-2), taken: 81920);
        string secondHour = Reading(now.AddDays(-2).AddHours(-1), taken: 81920);
        string thirdHour = Reading(now.AddDays(-2), taken: 122880);
        Write("history.yaml", "# A comment the server replaces.\n" + old + firstHour + secondHour + thirdHour);

        var before = DateTime.UtcNow;
        await using var server = await ServerProcess.StartAsync(dataFolder);
        string page = await StatusPage(server);

        string[] lines = File.ReadAllText(Path.Combine(dataFolder, "history.yaml")).Split('\n');
        Assert.Equal("# The figures of the web view's header, read at each start and at each full hour, kept for a year; sizes in bytes.", lines[0]);
        Assert.Equal(new[] { firstHour.TrimEnd('\n'), secondHour.TrimEnd('\n'), thirdHour.TrimEnd('\n') }, lines[1..4]);
        Assert.Matches(@"^\d{4}-\d\d-\d\dT\d\d:\d\dZ: \{taken: \d+, journal: \d+, drive: \d+, free: \d+, memory: \d+, physical: \d+, reach: \d+, waiting: 0, statements: 0, up: 0, resting: 0, ended: 0, proposals: 0\}$", lines[4]);
        var at = DateTime.ParseExact(lines[4][..17], "yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
        Assert.InRange(at, before.AddTicks(-(before.Ticks % TimeSpan.TicksPerMinute)), DateTime.UtcNow);
        Assert.Equal("", lines[5]);
        Assert.Equal(6, lines.Length);

        // Within the last 7 days, the three readings of two days ago, an hour apart, and the reading
        // at the start lie in two runs, since two days pass between them without a reading.
        string chart = Regex.Match(Section(page, "data"), """<figure class="chart"><figcaption>The last 7 days.*?</figure>""", RegexOptions.Singleline).Value;
        Assert.Equal(2, Regex.Count(chart, """<polyline class="line" """));
        Assert.Contains(", highest 112 KB; yellow begins at ", chart);
        Assert.Contains("<dt>History since</dt><dd><time datetime=\"" + lines[1][..16], Section(page, "server"));
    }

    [Fact]
    public async Task A_clock_set_back_replaces_the_readings_after_it_so_that_the_history_stays_in_order_and_loads_again()
    {
        // Readings that a clock running ahead wrote two and three hours into the future.
        var now = DateTime.UtcNow;
        string earlier = Reading(now.AddDays(-1));
        Write("history.yaml", earlier + Reading(now.AddHours(2)) + Reading(now.AddHours(3)));

        await using (var server = await ServerProcess.StartAsync(dataFolder))
        {
            string[] lines = File.ReadAllText(Path.Combine(dataFolder, "history.yaml")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(3, lines.Length);
            Assert.Equal(earlier.TrimEnd('\n'), lines[1]);
            Assert.True(string.CompareOrdinal(lines[2][..17], now.AddMinutes(1).ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture)) <= 0, lines[2]);
        }

        // The next start reads the file it left.
        await using var again = await ServerProcess.StartAsync(dataFolder);
        Assert.DoesNotContain("history.yaml could not be read", again.Log);
    }

    /// <summary>A statement with an assessment, which waits for no check.</summary>
    void Assessed(string id) => Write($"statements/{id}.md",
        $"---\nversion: 1\nwritten: {Judged}\ntrust:\n  level: probable\n  since: 2026-11-27T20:08:03.123Z\n  inputs-as-of: 2026-11-27T20:08:03.123Z\n  judged: {Judged}\n---\nThe library writes its log in UTF-8.\n");

    /// <summary>A statement without an assessment, which waits for a check.</summary>
    void Unassessed(string id) => Write($"statements/{id}.md", $"---\nversion: 1\nwritten: {Judged}\n---\nThe library writes its log in UTF-8.\n");

    [Fact]
    public async Task The_share_of_the_statements_that_wait_for_a_check_has_no_color_however_large_it_is()
    {
        // Nine of ten statements wait for a check.
        Assessed("stm-aaaaaaa0");
        for (int index = 0; index < 9; index++)
            Unassessed($"stm-bbbbbbb{index}");

        await using var server = await ServerProcess.StartAsync(dataFolder);
        var checks = Figure(await Header(server), "Checks ");

        Assert.Equal("Checks 90 %", checks.Text);
        Assert.Equal("none", checks.Level);
        Assert.Equal("9 of the 10 statements wait for a check, 90 %: marked since an input changed, never assessed, read often or due. That is a normal state and no debt: a model checks such a statement before something hangs on it, and maintenance checks more where you ask for it.", checks.Title);
    }

    [Fact]
    public async Task The_checks_have_a_section_of_the_status_page_whose_history_counts_them_from_the_readings_that_hold_them()
    {
        Assessed("stm-aaaaaaa1");
        Unassessed("stm-bbbbbbb1");
        // A reading taken before the server counted the statements, which loads and draws no point.
        string earlier = Reading(DateTime.UtcNow.AddDays(-2));
        Write("history.yaml", earlier);

        await using var server = await ServerProcess.StartAsync(dataFolder);
        string checks = Section(await StatusPage(server), "checks");

        Assert.DoesNotContain("history.yaml could not be read", server.Log);
        string[] lines = File.ReadAllText(Path.Combine(dataFolder, "history.yaml")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(earlier.TrimEnd('\n'), lines[1]);
        Assert.EndsWith(", waiting: 1, statements: 2, up: 0, resting: 0, ended: 0, proposals: 0}", lines[2]);

        Assert.Contains("""<p class="figure">Checks 1</p>""", checks);
        Assert.Contains("<p>1 of the 2 statements wait for a check, 50 %: ", checks);
        Assert.DoesNotContain("yellow", checks);
        Assert.DoesNotContain("""<line class="limit" """, checks);
        // The reading at the start alone gives a point; the earlier one, without the counts, none.
        string chart = Regex.Match(checks, """<figure class="chart"><figcaption>The last 7 days.*?</figure>""", RegexOptions.Singleline).Value;
        Assert.Contains("<figcaption>The last 7 days, highest 50 %</figcaption>", chart);
        Assert.Equal(1, Regex.Count(chart, """<polyline class="line" """));
    }

    [Fact]
    public async Task A_faulty_history_goes_into_the_log_and_starts_anew()
    {
        Write("history.yaml", "2026-12-01T10:00Z: {taken: many}\n");

        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.Contains("history.yaml could not be read, so the history of the header's figures starts anew: ", server.Log);
        string[] lines = File.ReadAllText(Path.Combine(dataFolder, "history.yaml")).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith(DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)[..7], lines[1]);
    }
}
