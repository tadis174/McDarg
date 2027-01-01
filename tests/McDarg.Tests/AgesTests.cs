using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>
/// When a statement's or a page's check is due because time has passed: its pace, given with its
/// check, and the days the settings give the pace. Each test has a server of its own on a store
/// whose checks lie in the past, counted back from the time the test runs: a page due and one not,
/// and statements due at each pace, one not due, one without a pace, and one marked as well.
/// </summary>
public sealed class AgesTests : IAsyncLifetime
{
    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    readonly TestStore folder = new();
    readonly DateTime now = DateTime.UtcNow;
    ServerProcess server = null!;
    Writer store = null!;

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    /// <summary>The time a number of days before the test.</summary>
    DateTime Ago(int days) => now.AddDays(-days);

    static string Exact(DateTime at) => at.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    static string Day(DateTime at) => at.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    static string Minute(DateTime at) => at.ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);

    /// <summary>A time as the web view names it under the pointer, such as 2026-12-02 16:04 UTC.</summary>
    static string Utc(DateTime at) => at.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC";

    static string Judged(DateTime at) => $"{{by: claude-code/2.1.331, model: claude-opus-5-5, at: {Exact(at)}}}";

    /// <summary>A statement assessed at <paramref name="level"/> some days ago, with its pace where it has one, and its text written then or later.</summary>
    TestStore Assessed(string id, string text, string level, int daysAgo, string? ages, int? writtenDaysAgo = null) =>
        folder.Write($"statements/{id}.md",
            $"---\nversion: 1\nwritten: {Judged(Ago(writtenDaysAgo ?? daysAgo))}\ntrust:\n  level: {level}\n  since: {Exact(Ago(daysAgo))}\n  inputs-as-of: {Exact(Ago(daysAgo))}\n"
            + (ages is null ? "" : $"  ages: {ages}\n")
            + $"  judged: {Judged(Ago(daysAgo))}\n---\n{text}\n");

    /// <summary>A page checked some days ago at its pace, holding the statements given.</summary>
    TestStore Checked(string id, string title, int daysAgo, string ages, params string[] statements) =>
        folder.Write($"pages/{id}.md",
            $"---\ntitle: {title}\ndescription: What {title} covers.\nbuilt: {Judged(Ago(daysAgo))}\ncheck:\n  ages: {ages}\n  judged: {Judged(Ago(daysAgo))}\n---\nAn introduction.\n\n"
            + $"## Releases {{#sec-b8n3r7tz}}\n\n{string.Concat(statements.Select(statement => $"- {statement}\n"))}\n## Scope {{#sec-x4e7p3jd}}\n\nCovers the releases.\n");

    public async ValueTask InitializeAsync()
    {
        Assessed("stm-a1b2c3d4", "The newest release of the library is the fourth.", "probable", 40, "fast");
        Assessed("stm-e5f6g7h8", "The library reads its settings at start.", "possible", 40, "slow");
        Assessed("stm-j9k0m1n2", "The library keeps every release on its own branch.", "possible", 400, "slow");
        Assessed("stm-p3q4r5s6", "The first release of the library came out in a spring.", "probable", 1000, null);
        // Its text changed after its assessment, so that it is marked as well as due.
        Assessed("stm-t7v8w9x0", "The release notes of the library name every fix.", "probable", 45, "fast", writtenDaysAgo: 35);
        Checked("pg-h3v8n2qd", "Library releases", 40, "fast", "stm-a1b2c3d4", "stm-e5f6g7h8", "stm-p3q4r5s6");
        folder.Write("pages/pg-y6c2w9kt.md", $"---\ntitle: Library behavior\ndescription: How the library behaves.\nbuilt: {Judged(Ago(10))}\ncheck:\n  ages: slow\n  judged: {Judged(Ago(10))}\n---\nAn introduction.\n");
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
    }

    public async ValueTask DisposeAsync()
    {
        await store.Client.DisposeAsync();
        await server.DisposeAsync();
        folder.Dispose();
    }

    Task<string> Waiting(string? work = null) => store.Client.AnswerAsync("waiting_work", new() { ["work"] = work });

    async Task<string> Page(string path)
    {
        var response = await Http.GetAsync($"http://127.0.0.1:{server.Port}{path}", Cancel);
        string text = await response.Content.ReadAsStringAsync(Cancel);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path} answered {response.StatusCode}: {text}");
        return text;
    }

    [Fact]
    public async Task An_entry_whose_pace_s_days_have_passed_since_its_check_waits_the_pages_first_and_one_without_a_pace_never()
    {
        Assert.Equal("Waiting work: marked 1, unassessed 0, uninterpreted 0, origin_record 0, read_often 0, due 4, report 0, text 2", await Waiting());
        Assert.Equal(
            "4 entries whose check is due, the pages first, each the one due longest first\n"
            + $"- pg-h3v8n2qd Library releases: ages fast, last checked on {Day(Ago(40))}\n"
            + $"- stm-j9k0m1n2: ages slow, last checked on {Day(Ago(400))}\n  The library keeps every release on its own branch.\n"
            + $"- stm-t7v8w9x0: ages fast, last checked on {Day(Ago(45))}\n  The release notes of the library name every fix.\n"
            + $"- stm-a1b2c3d4: ages fast, last checked on {Day(Ago(40))}\n  The newest release of the library is the fourth.",
            await Waiting("due"));
    }

    [Fact]
    public async Task The_form_for_use_notes_the_day_of_the_last_check_once_the_check_is_due_and_the_full_form_since_when()
    {
        string hits = await store.Client.AnswerAsync("search", new() { ["words"] = "library", ["limit"] = 20 });

        Assert.Matches($"\n  The newest release of the library is the fourth\\. \\(as of {Day(Ago(40))}, check due\\)(\n|$)", hits);
        Assert.Matches($"\nStatement \\(stm-j9k0m1n2\\): The library keeps every release on its own branch\\. \\(possible, as of {Day(Ago(400))}, check due\\)(\n|$)", hits);
        Assert.Matches($"\nStatement \\(stm-t7v8w9x0\\): The release notes of the library name every fix\\. \\(as of {Day(Ago(45))}, check pending\\)(\n|$)", hits);
        // A statement not due shows no date, and one without a pace never comes due.
        Assert.Matches("\n  The library reads its settings at start\\. \\(possible\\)(\n|$)", hits);
        Assert.Matches("\n  The first release of the library came out in a spring\\.(\n|$)", hits);
        Assert.Equal($"Statement (stm-a1b2c3d4): The newest release of the library is the fourth. (as of {Day(Ago(40))}, check due)", await store.Read("stm-a1b2c3d4"));

        string full = await store.Full("stm-a1b2c3d4");
        Assert.Contains($"\nTrust: probable since {Minute(Ago(40))}, ages fast (claude-opus-5-5, {Minute(Ago(40))})\nCheck due since {Minute(Ago(40).AddDays(30))}\n", full);
        Assert.Contains($"\nChecked, ages fast (claude-opus-5-5, {Minute(Ago(40))}); reads since: 0\nCheck due since {Minute(Ago(40).AddDays(30))}\n", await store.Full("pg-h3v8n2qd"));
        Assert.DoesNotContain("Check due", await store.Full("stm-e5f6g7h8"));
        Assert.DoesNotContain("Check due", await store.Full("pg-y6c2w9kt"));
        Assert.Matches($"\nTrust: probable since {Minute(Ago(1000))} \\(claude-opus-5-5, {Minute(Ago(1000))}\\)\n", await store.Full("stm-p3q4r5s6"));
    }

    [Fact]
    public async Task A_check_given_again_keeps_the_pace_and_takes_the_entry_off_the_list()
    {
        await store.Write("write_statement", new() { ["id"] = "stm-a1b2c3d4", ["sealed"] = await store.SealedOf("stm-a1b2c3d4"), ["trust"] = "probable" });
        await store.Write("write_page", new() { ["id"] = "pg-h3v8n2qd", ["sealed"] = await store.SealedOf("pg-h3v8n2qd"), ["checked"] = true });

        Assert.Contains("\n  ages: fast\n  judged: ", store.File("statements/stm-a1b2c3d4.md"));
        Assert.Contains("\ncheck:\n  ages: fast\n  judged: ", store.File("pages/pg-h3v8n2qd.md"));
        Assert.Equal("Statement (stm-a1b2c3d4): The newest release of the library is the fourth.", await store.Read("stm-a1b2c3d4"));
        Assert.StartsWith("2 entries whose check is due, the pages first, each the one due longest first\n- stm-j9k0m1n2: ", await Waiting("due"));
    }

    [Fact]
    public async Task Ages_goes_with_an_assessment_or_a_page_s_check_is_kept_where_left_out_and_none_removes_it()
    {
        var (id, _) = await store.Statement("The library writes its log in UTF-8.", trust: null);
        var (page, _) = await store.Page("Library logs", "Scope");

        Assert.Equal("ages goes with trust, since the pace is judged with the assessment. Give trust as well, or leave ages out.",
            await store.Refused("write_statement", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id), ["ages"] = "slow" }));
        Assert.Equal("ages goes with checked, since the pace is judged with the check of the page as a whole. Pass checked as well, or leave ages out.",
            await store.Refused("write_page", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page), ["ages"] = "slow" }));
        Assert.Equal("ages is weekly, where fast, slow or none belongs.",
            await store.Refused("write_statement", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id), ["trust"] = "probable", ["ages"] = "weekly" }));

        await store.Write("write_statement", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id), ["trust"] = "probable", ["ages"] = "slow" });
        Assert.Matches("\n  since: [^\n]+\n  ages: slow\n  judged: ", store.File($"statements/{id}.md"));
        Assert.Matches(@"\nTrust: probable since [^\n]+, ages slow \(claude-opus-5-5, ", await store.Full(id));
        await store.Write("write_statement", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id), ["trust"] = "possible" });
        Assert.Contains("\n  ages: slow\n", store.File($"statements/{id}.md"));
        await store.Write("write_statement", new() { ["id"] = id, ["sealed"] = await store.SealedOf(id), ["trust"] = "possible", ["ages"] = "none" });
        Assert.DoesNotContain("ages", store.File($"statements/{id}.md"));

        await store.Write("write_page", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page), ["checked"] = true, ["ages"] = "fast" });
        Assert.Matches(@"\ncheck:\n  ages: fast\n  judged: \{by: mcdarg-tests/1\.0, model: claude-opus-5-5, at: [^}]+\}\n", store.File($"pages/{page}.md"));
        await store.Write("write_page", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page), ["checked"] = true });
        Assert.Contains("\ncheck:\n  ages: fast\n", store.File($"pages/{page}.md"));
        await store.Write("write_page", new() { ["id"] = page, ["sealed"] = await store.SealedOf(page), ["checked"] = true, ["ages"] = "none" });
        Assert.Matches(@"\ncheck:\n  judged: ", store.File($"pages/{page}.md"));
    }

    [Fact]
    public async Task The_settings_give_each_pace_its_days_which_the_web_view_changes_at_once_within_their_bounds()
    {
        Assert.Equal(
            "Settings, changed in the web view:\nreading-language: en, English, the language titles, headings, checked reading texts and terms are translated into; they are written in it, so nothing is translated\nspace-percent: 1, the space the data folder may take, in percent of its drive; the journal keeps as much history as fits below it\njournal-reach-days: 30, below this many days of history the server reports on the waiting work\nupload-mb: 12, the largest file a client may upload\nobservation: entries 75000, start-seconds 120, memory-percent 10\nrecord: confirmations 3, contradictions 2\nreads: statements 50, pages 50\nages: fast 30, slow 365, the days after its last check at which an entry whose subject ages at that pace waits on the waiting work",
            await store.Client.AnswerAsync("read", new() { ["id"] = "settings" }));
        string page = await Page("/settings");
        Assert.Contains("""<fieldset><legend>ages</legend><p class="explanation">Days after its last check at which a statement or topic page whose subject ages goes on the list of waiting work.</p>""", page);
        Assert.Contains("""<label for="ages-fast">fast</label><p class="explanation">a subject that changes fast, such as the newest version of a program</p><input type="text" inputmode="decimal" id="ages-fast" name="ages-fast" value="30">""", page);

        var refused = await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("ages-fast", "0")));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("""<p class="problem">ages.fast is 0, where a whole number from 1 to 36500 belongs.</p>""", await refused.Content.ReadAsStringAsync(Cancel));
        Assert.Equal(HttpStatusCode.BadRequest, (await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("ages-slow", "36501")))).StatusCode);

        // A slow pace of 30 days makes the statement assessed 40 days ago due at once.
        var changed = await WebViewChangeTests.Post(server, "/settings", WebViewChangeTests.Form(("ages-slow", "30")));
        Assert.Equal(HttpStatusCode.SeeOther, changed.StatusCode);
        Assert.Contains("\nages:\n  fast: 30              # a subject that changes fast, such as the newest version of a program\n  slow: 30              # ", store.File("settings.yaml"));
        Assert.Contains(", due 5, report 0, text ", await Waiting());
        Assert.Contains($"(possible, as of {Day(Ago(40))}, check due)", await store.Read("stm-e5f6g7h8"));
    }

    [Fact]
    public async Task The_web_view_shows_a_statement_s_last_check_under_the_pointer_and_an_hourglass_on_one_whose_check_is_due()
    {
        string article = await Page("/pg-h3v8n2qd");
        string statementPage = await Page("/stm-a1b2c3d4");

        string due = $"Check due since {Utc(Ago(40).AddDays(30))}, since its subject ages fast";
        Assert.Contains($"""<a class="statement" href="/stm-a1b2c3d4" title="Last checked {Utc(Ago(40))}">The newest release of the library is the fourth.</a><span class="due" title="{due}" role="img" aria-label="{due}">""", article);
        // Not due, and without a pace, a statement carries no hourglass, while its last check shows all the same.
        Assert.Matches($"""<a class="statement" href="/stm-e5f6g7h8" title="Last checked {Utc(Ago(40))}">The library reads its settings at start\.</a><span class="dot possible" [^>]*></span>(?!<span class="due")""", article);
        Assert.Matches($"""<a class="statement" href="/stm-p3q4r5s6" title="Last checked {Utc(Ago(1000))}">The first release of the library came out in a spring\.</a>(?!<span class="due")""", article);
        Assert.Contains("<span class=\"due\">\u231B\uFE0E</span> a check is due, since time has passed since the last one.", article);
        Assert.Matches(@"<dt>Check due</dt><dd>since <time datetime=""[^""]+"" title=""[^""]+ UTC"">[^<]+ UTC</time></dd>", statementPage);
        Assert.Contains("; its subject ages fast</dd>", statementPage);
    }
}
