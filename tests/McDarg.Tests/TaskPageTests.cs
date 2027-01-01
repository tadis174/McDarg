using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>
/// The tasks in the web view, written through the tools and read at the server's addresses: the
/// overview, the pages of areas and of tasks with their attachments, the search, and the header
/// and the status page with their numbers.
/// </summary>
public sealed class TaskPageTests : IAsyncLifetime
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

    readonly TestStore store = new();
    ServerProcess server = null!;
    McpClient client = null!;
    Writer writer = null!;

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    static DateOnly Today => TaskTests.Today;

    public async ValueTask InitializeAsync()
    {
        store.Write("settings.yaml", "reading-language: de\n");
        server = await ServerProcess.StartAsync(store.Folder);
        client = await McpCalls.ConnectAsync(server);
        writer = new Writer(client, store.Folder);
    }

    public async ValueTask DisposeAsync()
    {
        await client.DisposeAsync();
        await server.DisposeAsync();
        store.Dispose();
    }

    Task<HttpResponseMessage> Get(string path, string? language = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, $"http://127.0.0.1:{server.Port}{path}");
        if (language is not null)
            request.Headers.Add("Cookie", $"mcdarg-language={language}");
        return Http.SendAsync(request, Cancel);
    }

    async Task<string> Page(string path, string? language = null)
    {
        var response = await Get(path, language);
        string text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {response.StatusCode}: {text}");
        return text;
    }

    /// <summary>What a reader sees of a page below its header: its text without the markup.</summary>
    static string Seen(string page) => Regex.Replace(WebUtility.HtmlDecode(Regex.Replace(page[page.IndexOf("<main>", StringComparison.Ordinal)..], "<[^>]+>", " ")), @"\s+", " ");

    /// <summary>A day as the pages in English name it, such as 1 March 2027.</summary>
    static string Named(DateOnly day) => day.ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Asserts that the texts stand on the page in this order.</summary>
    static void InOrder(string seen, params string[] texts)
    {
        int at = 0;
        foreach (string text in texts)
        {
            int next = seen.IndexOf(text, at, StringComparison.Ordinal);
            Assert.True(next >= 0, $"\"{text}\" does not stand after position {at} of: {seen}");
            at = next + text.Length;
        }
    }

    [Fact]
    public async Task The_overview_shows_deadlines_then_what_is_up_again_then_each_area_then_what_rests_with_what_it_waits_for()
    {
        string house = await TaskTests.Area(writer, "House"), shop = await TaskTests.Area(writer, "Shop");
        await TaskTests.Create(writer, "The gutter is clean", new() { ["area"] = house });
        string later = await TaskTests.Create(writer, "The bill is paid", new() { ["area"] = house, ["due"] = TaskTests.Text(Today.AddDays(20)) });
        await TaskTests.Create(writer, "The form is sent", new() { ["area"] = shop, ["due"] = TaskTests.Text(Today.AddDays(-2)), ["priority"] = "high" });
        await TaskTests.Create(writer, "The programs are current", new() { ["rhythm"] = new { after = "3 months" } });
        await TaskTests.Create(writer, "The insurer pays", new() { ["area"] = house, ["rest"] = new { until = TaskTests.Text(Today.AddDays(40)), @for = "the insurer answers" } });
        await TaskTests.Create(writer, "The roof is checked", new() { ["rest"] = new { until = TaskTests.Text(Today.AddDays(30)) } });
        await TaskTests.Create(writer, "The receipt is filed", new() { ["area"] = house, ["rest"] = new { tasks = new[] { later } } });
        await TaskTests.Create(writer, "The lamp might flicker", new() { ["area"] = house, ["proposal"] = true });
        // Work on House came last, so Shop and the general tasks stand before it.
        await TaskTests.Change(writer, later, new() { ["history"] = "The bill came." });

        string page = await Page("/tasks", "en");

        InOrder(Seen(page),
            "Tasks", "4 up, 3 resting, 1 proposal waits for your decision.",
            "With a deadline",
            "3 The form is sent", $"Shop · was due by {Named(Today.AddDays(-2))}, high priority",
            "2 The bill is paid", $"House · due by {Named(Today.AddDays(20))}",
            "Up again",
            "4 The programs are current", "General tasks · up since", "3 months after the last time",
            "Areas",
            "General tasks : 4 The programs are current", "1 resting",
            "Shop : 3 The form is sent",
            "House : 2 The bill is paid", "1 more up, 2 resting, 1 proposal",
            "Resting",
            "6 The roof is checked", $"General tasks · until {Named(Today.AddDays(30))}",
            "5 The insurer pays", $"House · until {Named(Today.AddDays(40))}, or until this happens: “the insurer answers”",
            "7 The receipt is filed", "House · until task 2 has ended");
        Assert.Contains($"""<a href="/{house}">House</a>""", page);
        Assert.Contains("""<a href="/tasks/general">General tasks</a>""", page);
        Assert.Matches("""<a class="status" href="/tasks" title="4 tasks are up, 3 of them due, [^"]*">Tasks 4, 3 due</a>""", page);
    }

    [Fact]
    public async Task The_pages_stand_in_the_reading_language_and_in_English_once_chosen_and_what_has_no_version_stands_in_English()
    {
        string house = await TaskTests.Area(writer, "House");
        string gutter = await TaskTests.Create(writer, "The gutter is clean", new()
        {
            ["area"] = house, ["translated_title"] = "Die Regenrinne ist sauber", ["summary"] = "It overflows.", ["translated_summary"] = "Sie läuft über.", ["history"] = "Found in the rain.", ["begun"] = true,
        });
        string lamp = await TaskTests.Create(writer, "The lamp works", new() { ["area"] = house, ["rest"] = new { until = "2099-03-01" } });

        string overview = await Page("/tasks");
        InOrder(Seen(overview), "Aufgaben", "1 steht an, 1 ruht, 0 Vorschläge warten auf deine Entscheidung.", "Bereiche", "House : 1 Die Regenrinne ist sauber", "1 ruht", "Ruht", "2 The lamp works", "bis 1. März 2099");
        Assert.Contains("<title>Aufgaben · McDarg</title>", overview);
        // A title without a German version is not marked as one.
        Assert.Contains($"""<a href="/{lamp}">The lamp works</a>""", overview);
        InOrder(Seen(await Page($"/{house}")), "House", "What belongs to House.", "Steht an", "1 Die Regenrinne ist sauber", "begonnen", "Ruht", "2 The lamp works");
        string german = await Page($"/{gutter}");
        InOrder(Seen(german), "Die Regenrinne ist sauber 1", "Stand steht an seit", "begonnen", "Bereich House", "Sie läuft über.", "Verlauf", "Found in the rain.");
        Assert.Contains("<title>Die Regenrinne ist sauber · McDarg</title>", german);

        InOrder(Seen(await Page($"/{gutter}", "en")), "The gutter is clean 1", "State up since", "begun", "It overflows.", "History", "Found in the rain.");
        foreach (string at in new[] { "/tasks", "/tasks/general", $"/{house}", $"/{gutter}" })
        {
            string english = await Page(at, "en");
            Assert.DoesNotContain("lang=\"de\"", english[english.IndexOf("<main>", StringComparison.Ordinal)..]);
            Assert.Contains($"""<input type="hidden" name="page" value="{at}">""", english);
            var chosen = await Http.PostAsync($"http://127.0.0.1:{server.Port}/language", new FormUrlEncodedContent(new Dictionary<string, string> { ["page"] = at, ["lang"] = "de" }), Cancel);
            Assert.Equal(at, chosen.Headers.Location?.OriginalString);
        }
    }

    [Fact]
    public async Task An_area_has_a_page_with_all_its_open_tasks_its_proposals_and_those_that_ended_last()
    {
        string shop = await TaskTests.Area(writer, "Shop");
        for (int number = 1; number <= 23; number++)
            await TaskTests.Create(writer, $"Page {number} loads", new() { ["area"] = shop });
        string urgent = await TaskTests.Create(writer, "The checkout works", new() { ["area"] = shop, ["priority"] = "high" });
        string rests = await TaskTests.Create(writer, "The costs show", new() { ["area"] = shop, ["rest"] = new { tasks = new[] { urgent } } });
        await TaskTests.Create(writer, "The logo blurs", new() { ["area"] = shop, ["proposal"] = true });
        string done = await TaskTests.Create(writer, "The links work", new() { ["area"] = shop });
        await TaskTests.Change(writer, done, new() { ["done"] = "now" });
        string other = await TaskTests.Create(writer, "The gutter is clean");

        string page = await Page($"/{shop}", "en");

        InOrder(Seen(page), "Shop", "24 up, 1 resting, 1 proposal waits", "What belongs to Shop.", "Up", "24 The checkout works", "high priority", "1 Page 1 loads", "4 more", "23 Page 23 loads",
            "Proposals", "26 The logo blurs", "Resting", "25 The costs show", "until task 24 has ended", "Ended: 1", "27 The links work", ", done");
        Assert.DoesNotContain(other, page);
        Assert.Contains(rests, page);
        string general = await Page("/tasks/general", "en");
        Assert.Contains(other, general);
        Assert.DoesNotContain(urgent, general);
        Assert.Equal(HttpStatusCode.NotFound, (await Get("/area-00000000")).StatusCode);
    }

    [Fact]
    public async Task A_tasks_page_shows_its_rhythm_its_references_and_its_history_the_newest_first_and_says_when_that_is_newer_than_the_summary()
    {
        string letter = await TaskTests.Create(writer, "The letter is sent");
        string tax = await TaskTests.Create(writer, "The tax return is filed", new()
        {
            ["summary"] = "The <b>yearly</b> return.\n\nThe package goes first.", ["rhythm"] = new { every = "1 year", period = "2024", from = "2025-02-01", due = "2025-07-31" }, ["refers_to"] = new[] { letter }, ["former_names"] = new[] { "Household T-7" },
        });
        await TaskTests.Create(writer, "The refund is booked", new() { ["rest"] = new { tasks = new[] { letter } } });
        string fresh = await Page($"/{tax}", "en");
        Assert.DoesNotContain("The history is newer", fresh);
        await TaskTests.Change(writer, tax, new() { ["done"] = "2024", ["history"] = "Filed <script>alert(1)</script>." });
        for (int call = 1; call <= 21; call++)
            await TaskTests.Change(writer, tax, new() { ["history"] = $"Call {call}." });

        string page = await Page($"/{tax}", "en");

        Assert.Contains("<p>The &lt;b&gt;yearly&lt;/b&gt; return.</p><p>The package goes first.</p>", page);
        Assert.Contains("Filed &lt;script&gt;alert(1)&lt;/script&gt;.", page);
        string seen = Seen(page);
        InOrder(seen, "The tax return is filed 2", "Rhythm every year", "Open 2025, was due by 31 July 2026", "Area General tasks", "Formerly Household T-7", "Refers to 1 The letter is sent",
            "The history is newer than the summary", "History", "Call 21.", "Call 20.", "Call 2.", "3 earlier entries", "Call 1.", "done 2024", "Filed");
        Assert.DoesNotContain("Open 2024", seen);
        InOrder(Seen(await Page($"/{letter}", "en")), "The letter is sent 1", "Waiting for it 3 The refund is booked", "No summary yet.");

        // Once the letter has ended, nothing waits for it, though the file of the one that did still names it.
        await TaskTests.Change(writer, letter, new() { ["done"] = "now" });
        Assert.DoesNotContain("Waiting for it", await Page($"/{letter}", "en"));
        Assert.DoesNotContain("Waiting for it", await TaskTests.Read(client, letter));
    }

    [Fact]
    public async Task A_recurring_task_names_the_day_it_was_last_done_as_meant_and_counts_open_periods_past_twelve()
    {
        string apps = await TaskTests.Create(writer, "The programs are current", new() { ["rhythm"] = new { after = "3 months" }, ["done"] = TaskTests.Text(Today.AddDays(-20)) });
        InOrder(Seen(await Page($"/{apps}", "en")), "Rhythm 3 months after the last time", $"Last done {Named(Today.AddDays(-20))} Area");

        string orders = await TaskTests.Create(writer, "The orders are placed", new() { ["rhythm"] = new { every = "1 month", period = "2024-01", from = "2024-01-01" } });
        string seen = Seen(await Page($"/{orders}", "en"));
        Assert.Matches(@"Open 2024-01; 2024-02; .*2024-12; \d+ more Next ", seen);
    }

    [Fact]
    public async Task The_tasks_of_an_area_whose_file_is_faulty_stay_on_its_page_below_the_fault()
    {
        string stamp = TestStore.Judged();
        store.Write("areas/area-00000001.md", $"---\nname: House\ndescribed: {stamp}\ncolour: blue\n---\nWhat belongs to House.\n");
        store.Write("tasks/tsk-00000001.md", $"---\nnumber: 1\ntitle: The gutter is clean\nwritten: {stamp}\ndecided: {stamp}\narea: area-00000001\n---\n");
        await server.DisposeAsync();
        server = await ServerProcess.StartAsync(store.Folder);

        Assert.Contains("""<a href="/area-00000001">area-00000001</a>""", await Page("/tasks", "en"));
        string page = await Page("/area-00000001");
        InOrder(Seen(page), "area-00000001", "failed its check", "colour", "Steht an", "1 The gutter is clean");
        Assert.Contains("""<input type="hidden" name="page" value="/area-00000001">""", page);
        Assert.Single(Regex.Matches(page, "<h1>"));
    }

    [Fact]
    public async Task Attachments_show_on_the_tasks_page_an_image_and_a_PDF_in_it_and_no_script_of_theirs_runs()
    {
        string task = await TaskTests.Create(writer, "The insurer pays");
        string image = await TaskTests.Attach(writer, task, "stain.png", [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], "The stain on the ceiling.");
        byte[] bytes = SearchDocumentTests.Pdf(["The letter to the insurer."]);
        string pdf = await TaskTests.Attach(writer, task, "letter.pdf", bytes, "The letter.");
        string web = await TaskTests.Attach(writer, task, "saved.html", Encoding.UTF8.GetBytes("<p>Saved.</p><script>1</script>"), "A saved page.");
        string archive = await TaskTests.Attach(writer, task, "photos.zip", [0x50, 0x4B, 5, 6, .. new byte[18]], "All photos.");

        string page = await Page($"/{task}", "en");

        InOrder(Seen(page), "Attachments", "stain.png", "The stain on the ceiling.", "letter.pdf", "The letter.", "saved.html", "photos.zip", "All photos.", "Download");
        Assert.Contains($"""<img class="attachment" src="/{image}/copy" alt="The stain on the ceiling.">""", page);
        // A browser shows no PDF in a sandbox, so its frame has none, and a saved web page's has one.
        Assert.Contains($"""<iframe class="copy" src="/{pdf}/copy" title="letter.pdf"></iframe>""", page);
        Assert.Contains($"""<iframe class="copy" sandbox="allow-same-origin" src="/{web}/copy" title="saved.html"></iframe>""", page);
        Assert.DoesNotContain($"src=\"/{archive}/copy\"", page);

        async Task<(string Type, string Policy, string Disposition)> Sent(string path)
        {
            var response = await Get(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
            return (response.Content.Headers.ContentType!.ToString(), Assert.Single(response.Headers.GetValues("Content-Security-Policy")), response.Content.Headers.ContentDisposition!.ToString());
        }
        var letter = await Sent($"/{pdf}/copy");
        Assert.Equal(("application/pdf", "default-src 'none'; frame-ancestors 'self'"), (letter.Type, letter.Policy));
        Assert.StartsWith("inline; ", letter.Disposition);
        Assert.Equal(bytes, await (await Get($"/{pdf}/copy")).Content.ReadAsByteArrayAsync(Cancel));
        Assert.Equal("attachment; filename*=UTF-8''letter.pdf", (await Sent($"/{pdf}/copy?download")).Disposition);
        Assert.StartsWith("sandbox; default-src 'none';", (await Sent($"/{web}/copy")).Policy);
        Assert.StartsWith("sandbox; default-src 'none';", (await Sent($"/{image}/copy")).Policy);
        Assert.StartsWith("attachment; ", (await Sent($"/{archive}/copy")).Disposition);

        // An attachment has no page of its own; its address leads to its place on the task's.
        var place = await Get($"/{pdf}");
        Assert.Equal((HttpStatusCode.Redirect, $"/{task}#{pdf}"), (place.StatusCode, place.Headers.Location?.OriginalString));
        Assert.Contains($"""<h3 id="{pdf}">letter.pdf</h3>""", page);
    }

    [Fact]
    public async Task A_PDF_copy_of_a_source_shows_in_a_frame_on_its_page_as_an_attachment_does()
    {
        store.Write("sources/src-p4d7f2k9.md", $"---\ntitle: A contract\nkind: copy\nmedia-type: application/pdf\nread:\n  version: 1\n  at: 2026-11-27T20:08:03.123Z\n---\n");
        File.WriteAllBytes(Path.Combine(store.Folder, "sources", "src-p4d7f2k9.pdf"), SearchDocumentTests.Pdf(["A contract."]));
        await server.DisposeAsync();
        server = await ServerProcess.StartAsync(store.Folder);

        Assert.Contains("""<iframe class="copy" src="/src-p4d7f2k9/copy" title="The copy&#x27;s content"></iframe>""", await Page("/src-p4d7f2k9"));
        Assert.Equal("default-src 'none'; frame-ancestors 'self'", Assert.Single((await Get("/src-p4d7f2k9/copy")).Headers.GetValues("Content-Security-Policy")));
    }

    [Fact]
    public async Task No_address_of_the_web_view_changes_a_task()
    {
        string house = await TaskTests.Area(writer, "House");
        string task = await TaskTests.Create(writer, "The gutter is clean", new() { ["area"] = house, ["summary"] = "It overflows." });
        string file = await TaskTests.Attach(writer, task, "gutter.txt", "Full"u8.ToArray(), "How it looks.");
        Dictionary<string, string> Files() => new[] { "tasks", "areas", "attachments", "journal" }
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(store.Folder, folder), "*", SearchOption.AllDirectories))
            .ToDictionary(path => path, path => Convert.ToHexString(File.ReadAllBytes(path)));
        var before = Files();
        Assert.Contains(before.Keys, path => path.EndsWith($"{task}.history.md", StringComparison.Ordinal));

        foreach (string path in new[] { "/tasks", "/tasks/general", $"/{house}", $"/{task}", $"/{file}/copy", "/search?q=gutter", "/status" })
        {
            string page = await Page(path);
            // The forms of the header download a backup, choose the language and search, and no page has another.
            Assert.All(Regex.Matches(page, "<form[^>]* action=\"([^\"]+)\""), form => Assert.Contains(form.Groups[1].Value, new[] { "/backup", "/language", "/search" }));
            foreach (var method in new[] { HttpMethod.Post, HttpMethod.Put, HttpMethod.Delete, HttpMethod.Patch })
            {
                var answer = await Http.SendAsync(new HttpRequestMessage(method, $"http://127.0.0.1:{server.Port}{path}") { Content = new FormUrlEncodedContent([new("title", "Changed"), new("done", "now")]) }, Cancel);
                Assert.Equal(HttpStatusCode.MethodNotAllowed, answer.StatusCode);
            }
        }
        Assert.Equal(before, Files());
    }

    [Fact]
    public async Task The_search_page_shows_the_tasks_found_ended_ones_too_and_first_the_one_whose_number_is_typed()
    {
        string first = await TaskTests.Create(writer, "The gutter is clean", new() { ["translated_title"] = "Die Regenrinne ist sauber" });
        string ended = await TaskTests.Create(writer, "The gutter has a grate");
        await TaskTests.Change(writer, ended, new() { ["done"] = "now" });
        await TaskTests.Create(writer, "The roof drains into the gutter", new() { ["proposal"] = true });
        string counts = await TaskTests.Create(writer, "All 3 bins are out");
        string bill = await TaskTests.Create(writer, "The bill is paid", new() { ["due"] = TaskTests.Text(Today.AddDays(-2)) });
        string scan = await TaskTests.Attach(writer, bill, "scan.txt", "x"u8.ToArray(), "The invoice of the gutter's repair.");
        var (page, _) = await writer.Page("Gutters", "Kinds");

        string hits = await Page("/search?q=gutter");

        string seen = Seen(hits);
        // The knowledge keeps its number of hits, and the tasks stand right below the topic pages.
        InOrder(seen, "1 hit in the knowledge, 4 tasks", "Topic pages", "Gutters", "Tasks");
        InOrder(hits, $"/{page}", "<h2>Tasks</h2>");
        InOrder(seen, "1 The gutter is clean", "General tasks · up since");
        InOrder(seen, "2 The gutter has a grate", "General tasks · ended", ", done");
        InOrder(seen, "3 The roof drains into the gutter", "a proposal, which waits for your decision");
        InOrder(seen, "5 The bill is paid", $"was due by {Named(Today.AddDays(-2))}", "in its attachment scan.txt");
        Assert.Contains($"""<a href="/{first}">The gutter is clean</a>""", hits);
        Assert.Contains($"""<a href="/{scan}">scan.txt</a>""", hits);

        // Of a number, the task that bears it comes before one whose words hold it.
        InOrder(Seen(await Page("/search?q=3")), "3 The roof drains", "4 All 3 bins are out");
        Assert.Contains(counts, await Page("/search?q=bins"));
        Assert.DoesNotContain("<h2>Tasks</h2>", await Page("/search?q=zebra"));
    }

    [Fact]
    public async Task The_status_page_shows_the_tasks_by_state_with_a_line_for_each_but_the_ended()
    {
        string old = $"{DateTime.UtcNow.AddHours(-1):yyyy-MM-dd'T'HH:mm'Z'}: {{taken: 1, journal: 0, drive: 9, free: 8, memory: 7, physical: 9, reach: 0, waiting: 0, statements: 0, up: 9, resting: 4, ended: 700, proposals: 2}}";
        await TaskTests.Create(writer, "The gutter is clean");
        string ended = await TaskTests.Create(writer, "The lamp works");
        await TaskTests.Change(writer, ended, new() { ["done"] = "now" });
        await client.DisposeAsync();
        await server.DisposeAsync();
        store.Write("history.yaml", $"# The figures\n{old}\n");
        server = await ServerProcess.StartAsync(store.Folder);
        client = await McpCalls.ConnectAsync(server);

        string status = await Page("/status");

        string section = Regex.Match(status, """<h2 id="tasks">Tasks</h2>.*?(?=<h2)""", RegexOptions.Singleline).Value;
        Assert.Contains("""<p class="figure">1 up, 0 resting, 0 proposals</p>""", section);
        Assert.Contains("<p>1 task is up, 0 of them due, with a deadline, a day or a rhythm. 0 rest until a day, an event or another task&#x27;s end, 0 proposals wait for your decision, and 1 has ended.</p>", section);
        // The chart is scaled to the open tasks: the 700 ended ones have no line.
        Assert.Contains("The last 7 days, highest 9 up", section);
        string chart = Regex.Match(section, "<svg.*?</svg>", RegexOptions.Singleline).Value;
        Assert.Equal(["line faint", "line dotted", "line"], Regex.Matches(chart, "<polyline class=\"([^\"]+)\"").Select(line => line.Groups[1].Value));
    }
}
