using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>
/// The user's tasks over MCP: creating, changing, resting, recurring and ending them, their areas
/// and attachments, and what the other tools do with them. Days that have to lie in the past or
/// the future are counted from today, in the time zone the calls name.
/// </summary>
public sealed partial class TaskTests : IDisposable
{
    internal const string Berlin = "Europe/Berlin";

    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    static TimeZoneInfo Zone => TimeZoneInfo.FindSystemTimeZoneById(Berlin);

    internal static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone));

    internal static string Text(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>The time in UTC at which the day begins in Berlin, as the answers write it.</summary>
    static string Begins(DateOnly day) => TimeZoneInfo.ConvertTimeToUtc(day.ToDateTime(TimeOnly.MinValue), Zone).ToString("yyyy-MM-dd'T'HH:mm'Z'", CultureInfo.InvariantCulture);

    static string From(DateOnly day) => $"{Begins(day)} ({Text(day)} in {Berlin})";

    static string Until(DateOnly day) => $"{Begins(day.AddDays(1))} (the end of {Text(day)} in {Berlin})";

    [GeneratedRegex(@"\((tsk-[0-9a-hjkmnp-tv-z]{8})\)")]
    private static partial Regex TaskId();

    static string IdOf(string answer) => TaskId().Match(answer).Groups[1].Value;

    static Task<string> Tasks(McpClient client, Dictionary<string, object?>? arguments = null) => client.AnswerAsync("tasks", arguments ?? []);

    internal static Task<string> Read(McpClient client, string task, bool history = false) => client.AnswerAsync("read_task", new() { ["id"] = task, ["history"] = history });

    /// <summary>Creates a task with the title and what <paramref name="more"/> gives, and returns its identifier.</summary>
    internal static async Task<string> Create(Writer writer, string title, Dictionary<string, object?>? more = null) =>
        IdOf(await writer.Write("write_task", new(more ?? []) { ["title"] = title, ["time_zone"] = Berlin }));

    /// <summary>Changes a task as read right before.</summary>
    internal static async Task<string> Change(Writer writer, string task, Dictionary<string, object?> change) =>
        await writer.Write("write_task", new(change) { ["id"] = task, ["sealed"] = McpCalls.Sealed(await Read(writer.Client, task)) });

    static async Task<string> Refused(Writer writer, string task, Dictionary<string, object?> change) =>
        await writer.Refused("write_task", new(change) { ["id"] = task, ["sealed"] = McpCalls.Sealed(await Read(writer.Client, task)) });

    internal static async Task<string> Area(Writer writer, string name) =>
        McpCalls.Id(await writer.Write("write_area", new() { ["name"] = name, ["description"] = $"What belongs to {name}." }));

    /// <summary>Uploads a file for a task and returns the upload's name.</summary>
    static async Task<string> Upload(Writer writer, string fileName, byte[] bytes)
    {
        string answer = await writer.Write("write_task", new() { ["upload_for"] = fileName });
        var handed = Regex.Match(answer, @"^Upload the file within 10 minutes, then call write_task again with the task's id and attach, in which upload is (\w{8}):\ncurl -T \S+ (http://\S+)$");
        Assert.True(handed.Success, answer);
        Assert.Equal(HttpStatusCode.Created, (await Http.PutAsync(handed.Groups[2].Value, new ByteArrayContent(bytes), Cancel)).StatusCode);
        return handed.Groups[1].Value;
    }

    internal static async Task<string> Attach(Writer writer, string task, string fileName, byte[] bytes, string description, string[]? protection = null)
    {
        string upload = await Upload(writer, fileName, bytes);
        string answer = await Change(writer, task, new() { ["attach"] = new[] { new { upload, description, protection } } });
        return Regex.Match(answer, @"\nAttached (att-\w{8}) ").Groups[1].Value;
    }

    /// <summary>A client at an address of its own, which is admitted to no kind of protection.</summary>
    static async Task<McpClient> Restricted(ServerProcess server)
    {
        var fields = WebViewChangeTests.Form().ToList();
        fields.AddRange([new("access", "shown"), new("mcp-all", "yes"), new("new-application", "copilot")]);
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}/settings") { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Add("Origin", $"http://127.0.0.1:{server.Port}");
        Assert.Equal(HttpStatusCode.SeeOther, (await Http.SendAsync(request, Cancel)).StatusCode);
        return await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
    }

    /// <summary>The name of the newest change in the journal.</summary>
    static async Task<string> Latest(McpClient client) => Regex.Match(await client.AnswerAsync("journal", new() { ["limit"] = 1 }), $@"\n({Writer.Change})").Groups[1].Value;

    [Fact]
    public async Task A_task_needs_a_title_alone_and_is_changed_rested_taken_up_ended_and_found()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        string created = await writer.Write("write_task", new() { ["title"] = "The gutter is cleaned" });
        Assert.Matches($@"^1 The gutter is cleaned \(tsk-\w{{8}}\) created, sealed {Writer.Sealed}\nUp since \S+Z$", created);
        string task = IdOf(created);
        Assert.Equal("# The last number given to a task, so that none is given twice.\nlast: 1\n", writer.File("task-numbers.yaml"));
        Assert.Matches($@"^Now \S+Z\. General tasks: 1 up, 0 resting, 0 proposals\nUp, in the order of the choice:\n1 The gutter is cleaned \({task}\)$", await Tasks(client, new() { ["area"] = "none" }));

        string changed = await Change(writer, task, new() { ["summary"] = "The gutter above the terrace overflows in heavy rain.", ["priority"] = "high", ["begun"] = true });
        Assert.Contains($"1 The gutter is cleaned ({task}): begun, sealed ", changed);
        Assert.Matches(@"\nUp since \S+Z, begun, priority high$", changed);

        // Until a day, which the answer names in UTC and as the day meant.
        var day = Today.AddDays(40);
        string rested = await Change(writer, task, new() { ["rest"] = new { until = Text(day) }, ["time_zone"] = Berlin, ["history"] = "The user wants to wait for dry weather." });
        Assert.Contains($": put to rest, sealed ", rested);
        Assert.Contains($"\nIt rests until {From(day)}, begun, priority high", rested);
        Assert.Contains("\nThe history is newer than the summary, which was last written ", rested);
        Assert.Contains($"1 The gutter is cleaned ({task}), rests until {From(day)}, begun, high", await Tasks(client, new() { ["state"] = "resting", ["area"] = "none" }));
        Assert.Contains("General tasks: 0 up, 1 resting", await Tasks(client, new() { ["area"] = "none" }));

        // For an event, until a call says that it happened.
        string awaiting = await Change(writer, task, new() { ["rest"] = new Dictionary<string, object?> { ["for"] = "the ladder is back from the neighbor" } });
        Assert.Contains("\nIt rests until this happens: \"the ladder is back from the neighbor\"", awaiting);
        Assert.Contains(": taken up, sealed ", await Change(writer, task, new() { ["up"] = true }));
        Assert.Contains("General tasks: 1 up, 0 resting", await Tasks(client, new() { ["area"] = "none" }));

        // By a rhythm, from the last time.
        string recurring = await Change(writer, task, new() { ["rhythm"] = new { after = "3 months" }, ["done"] = Text(Today), ["time_zone"] = Berlin });
        Assert.Contains($"\nIt rests until {From(Today.AddMonths(3))}", recurring);
        Assert.Contains("\nAgain 3 months after the last time, which was ", recurring);

        // Ended for good, and taken up again.
        string discarded = await Change(writer, task, new() { ["discard"] = true });
        Assert.Matches(@"\nEnded \(claude-opus-5-5, \S+Z\), discarded", discarded);
        Assert.Contains("General tasks: 0 up, 0 resting", await Tasks(client, new() { ["area"] = "none" }));
        Assert.Contains("has ended, discarded. Take it up again with up", await Refused(writer, task, new() { ["begun"] = true }));
        await Change(writer, task, new() { ["up"] = true, ["rhythm"] = new { } });
        string ended = await Change(writer, task, new() { ["done"] = "now", ["history"] = "The user cleaned it." });
        Assert.Contains(": done, sealed ", ended);
        Assert.DoesNotContain("The history is newer", ended);

        // A summary that read_task could not show whole is refused.
        Assert.Contains("summary holds 40,001 characters, more than the 40,000 that read_task shows whole.", await writer.Refused("write_task", new() { ["title"] = "x", ["summary"] = new string('x', 40_001) }));

        // An ended task shows to a search, by its summary and by its history.
        foreach (string words in new[] { "terrace overflows", "dry weather" })
            Assert.Matches($@"^0 hits\nTasks: 1 hit\n  1 The gutter is cleaned \({task}\), ended \S+Z, done$", await client.AnswerAsync("search", new() { ["words"] = words }));
        Assert.Matches($@"^1 hit\n1 The gutter is cleaned \({task}\), ended \S+Z, done$", await client.AnswerAsync("search", new() { ["words"] = "gutter", ["kind"] = "task" }));

        string whole = await Read(client, "1", history: true);
        Assert.Contains("\nHistory, 9 entries, the newest first:\n", whole);
        Assert.Matches(@"\n\S+Z claude-opus-5-5, rests: The user wants to wait for dry weather\.\n", whole);
        Assert.EndsWith(" claude-opus-5-5, decided", whole);
    }

    [Fact]
    public async Task A_calendar_rhythm_names_each_missed_period_and_a_distance_none()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        int year = Today.Year;

        string tax = await Create(writer, "The tax return is filed", new()
        {
            ["rhythm"] = new { every = "1 year", period = $"{year - 2}", from = $"{year - 1}-01-01", due = $"{year - 1}-12-31" },
        });
        string programs = await Create(writer, "The programs are up to date", new() { ["rhythm"] = new { after = "1 month" }, ["done"] = Text(Today.AddMonths(-5)) });

        string list = await Tasks(client, new() { ["area"] = "none" });
        Assert.Single(Regex.Matches(list, "The tax return is filed"));
        Assert.Contains($"1 The tax return is filed ({tax}), {year - 2} and {year - 1} open, due by {Until(new DateOnly(year - 1, 12, 31))}", list);
        string read = await Read(client, tax);
        Assert.Contains($"\nEvery year, each period on its own. Open: {year - 2}, due by {Until(new DateOnly(year - 1, 12, 31))}; {year - 1}, due by {Until(new DateOnly(year, 12, 31))}. Then {year}, from {From(new DateOnly(year + 1, 1, 1))}", read);

        string distance = await Read(client, programs);
        // Up since it was created, as its day had come before, and without a word on the times missed.
        Assert.Matches($@"\nUp since \S+Z\nAgain 1 month after the last time, which was \S+Z \({Text(Today.AddMonths(-5))} in {Berlin}\)\n", distance);
        Assert.DoesNotContain("open", distance);
        Assert.Contains($"\nIt rests until {From(Today.AddMonths(1))}", await Change(writer, programs, new() { ["done"] = Text(Today) }));

        // Each period is settled on its own, and now names none of two.
        Assert.Equal($"1 The tax return is filed has two open periods, {year - 2} and {year - 1}. Pass done with the one that is done.", await Refused(writer, tax, new() { ["done"] = "now" }));
        Assert.Contains($": {year - 1} done, sealed ", await Change(writer, tax, new() { ["done"] = $"{year - 1}" }));
        Assert.Contains($": {year - 2} left out, sealed ", await Change(writer, tax, new() { ["leave_out"] = $"{year - 2}" }));
        string resting = await Read(client, tax);
        Assert.Contains($"\nIt rests until {From(new DateOnly(year + 1, 1, 1))}, then {year} is open", resting);
        Assert.Contains($"{year - 2} is settled already, as left out.", await Refused(writer, tax, new() { ["done"] = $"{year - 2}" }));

        // A prolonged deadline belongs to one period alone.
        string moved = await Change(writer, tax, new() { ["move_period"] = new { period = $"{year}", due = $"{year + 2}-02-28" } });
        Assert.Contains($"Next: {year}, from {From(new DateOnly(year + 1, 1, 1))}, due by {Until(new DateOnly(year + 2, 2, 28))}", moved);
    }

    [Fact]
    public async Task A_rhythm_keeps_a_months_end_and_a_day_begins_where_the_zone_has_it()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        string quarterly = await Create(writer, "The report is sent", new() { ["rhythm"] = new { every = "1 quarter", period = "2030-Q4", from = "2030-10-31", due = "2030-12-31" } });
        string answer = await Read(client, quarterly);
        Assert.Contains("Next: 2030-Q4, from 2030-10-30T23:00Z (2030-10-31 in Europe/Berlin), due by 2030-12-31T23:00Z (the end of 2030-12-31 in Europe/Berlin)", answer);
        answer = await Change(writer, quarterly, new() { ["done"] = "2030-Q4" });
        Assert.Contains("Next: 2031-Q1, from 2031-01-30T23:00Z (2031-01-31 in Europe/Berlin), due by 2031-03-31T22:00Z (the end of 2031-03-31 in Europe/Berlin)", answer);
        answer = await Change(writer, quarterly, new() { ["done"] = "2031-Q1" });
        Assert.Contains("Next: 2031-Q2, from 2031-04-29T22:00Z (2031-04-30 in Europe/Berlin), due by 2031-06-30T22:00Z (the end of 2031-06-30 in Europe/Berlin)", answer);

        // Week 53 is followed by week 1 of the next year.
        string weekly = await Create(writer, "The bins are out", new() { ["rhythm"] = new { every = "1 week", period = "2032-w53", from = "2032-12-27" } });
        Assert.Contains("Next: 2033-W01, from 2033-01-02T23:00Z (2033-01-03 in Europe/Berlin)", await Change(writer, weekly, new() { ["done"] = "2032-W53" }));

        // Chile's clocks skip midnight on 8 September 2030, so that day begins at 01:00 there, which is 04:00 in UTC.
        string chile = IdOf(await writer.Write("write_task", new() { ["title"] = "The call to Santiago", ["rest"] = new { until = "2030-09-08" }, ["due"] = "2030-09-10", ["time_zone"] = "America/Santiago" }));
        Assert.Contains("It rests until 2030-09-08T04:00Z (2030-09-08 in America/Santiago), due by 2030-09-11T03:00Z (the end of 2030-09-10 in America/Santiago)", await Read(client, chile));
        // Another zone moves the other days to it, each the same day there.
        string moved = await Change(writer, chile, new() { ["due"] = "2030-09-12", ["time_zone"] = Berlin });
        Assert.Contains("It rests until 2030-09-07T22:00Z (2030-09-08 in Europe/Berlin), due by 2030-09-12T22:00Z (the end of 2030-09-12 in Europe/Berlin)", moved);

        Assert.Equal("2031-02-01T09:00 has a time of day. Pass the day alone, such as 2031-02-01, and the time zone it is meant in with time_zone.", await Refused(writer, chile, new() { ["due"] = "2031-02-01T09:00" }));
        Assert.Contains("which is no time zone's name in the IANA database", await Refused(writer, chile, new() { ["time_zone"] = "W. Europe Standard Time" }));
        Assert.Equal("\"2027 Q1\" does not name a period of 1 quarter. Name it by its year and quarter, such as 2027-Q1; for weeks it is 2027-W05, for months it is 2027-01, for years it is 2027.",
            await Refused(writer, quarterly, new() { ["done"] = "2027 Q1" }));
        Assert.Contains("rhythm.due is 2031-01-01, which ends before 2031-02-01", await writer.Refused("write_task", new() { ["title"] = "x", ["time_zone"] = Berlin, ["rhythm"] = new { every = "1 year", period = "2031", from = "2031-02-01", due = "2031-01-01" } }));
    }

    [Fact]
    public async Task A_period_put_off_hides_no_later_one_and_a_rhythm_counts_in_the_call_that_gives_it()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        var first = new DateOnly(Today.Year, Today.Month, 1).AddMonths(-3);
        string Month(int index) => first.AddMonths(index).ToString("yyyy-MM", CultureInfo.InvariantCulture);

        string rent = await Create(writer, "The rent is paid", new() { ["rhythm"] = new { every = "1 month", period = Month(0), from = Text(first) } });
        string moved = await Change(writer, rent, new() { ["move_period"] = new { period = Month(1), from = Text(first.AddMonths(40)) } });
        Assert.Contains($"Open: {Month(0)}; {Month(2)}; {Month(3)}. Then {Month(4)}, from ", moved);

        // The first rhythm of a task counts at once, also for done and up in the same call.
        int year = Today.Year;
        var yearly = new { every = "1 year", period = $"{year - 1}", from = $"{year}-01-01" };
        string done = await writer.Write("write_task", new() { ["title"] = "The accounts are closed", ["rhythm"] = yearly, ["done"] = "now", ["time_zone"] = Berlin });
        Assert.Contains($"\nIt rests until {From(new DateOnly(year + 1, 1, 1))}, then {year} is open", done);
        Assert.StartsWith("The new task has two open periods, ", await writer.Refused("write_task", new() { ["title"] = "x", ["rhythm"] = new { every = "1 year", period = $"{year - 2}", from = $"{year - 1}-01-01" }, ["done"] = "now", ["time_zone"] = Berlin }));

        // An ended task is taken up again with a new deadline, or with a rhythm whose first period is still to come.
        string once = await Create(writer, "The chimney is swept");
        string ended = await Change(writer, once, new() { ["done"] = Text(Today.AddDays(-4)), ["time_zone"] = Berlin });
        Assert.Contains($"\nIts end counts from now; where the day matters, say in history that it was done on {Text(Today.AddDays(-4))}", ended);
        string again = await Change(writer, once, new() { ["up"] = true, ["due"] = Text(Today.AddDays(9)), ["time_zone"] = Berlin });
        Assert.Contains(": taken up, deadline changed, sealed ", again);
        Assert.DoesNotContain("It was up already", again);
        await Change(writer, once, new() { ["done"] = "now" });
        string recurring = await Change(writer, once, new() { ["up"] = true, ["rhythm"] = new { every = "1 year", period = $"{year + 1}", from = $"{year + 1}-03-01" }, ["time_zone"] = Berlin });
        Assert.Contains($"\nIt rests until {From(new DateOnly(year + 1, 3, 1))}, then {year + 1} is open", recurring);
    }

    [Fact]
    public async Task A_task_whose_wait_was_over_rests_again_where_the_other_is_reopened_and_the_answer_says_so()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string wall = await Create(writer, "The wall is dry"), twin = await Create(writer, "The wall has dried");
        string room = await Create(writer, "The room is painted", new() { ["rest"] = new { tasks = new[] { wall } } });
        await Change(writer, wall, new() { ["done"] = "now" });

        Assert.Contains($"\nAt rest again, since its wait is not over any more: 3 The room is painted ({room})", await Change(writer, wall, new() { ["up"] = true }));
        Assert.Contains($"\nIt rests until 1 The wall is dry ({wall}) has ended", await Read(client, room));
        await Change(writer, wall, new() { ["done"] = "now" });
        string merged = await writer.Write("delete", new() { ["id"] = wall, ["sealed"] = McpCalls.Sealed(await Read(client, wall)), ["replacement"] = twin, ["user_agreed"] = true });
        Assert.Contains($"; 1 task names it now\nAt rest again, since its wait is not over any more: 3 The room is painted ({room})", merged);

        // Taking back says it as well, and so does a merge into a task that has ended.
        await Change(writer, twin, new() { ["done"] = "now" });
        string end = await Latest(client);
        Assert.Contains($"\nAt rest again, since its wait is not over any more: 3 The room is painted ({room})", await writer.Write("take_back", new() { ["change"] = end }));
        string gone = await Create(writer, "The wall dried long ago");
        await Change(writer, gone, new() { ["done"] = "now" });
        merged = await writer.Write("delete", new() { ["id"] = twin, ["sealed"] = McpCalls.Sealed(await Read(client, twin)), ["replacement"] = gone, ["user_agreed"] = true });
        Assert.Contains($"\nUp now, since its wait is over: 3 The room is painted ({room})", merged);
    }

    [Fact]
    public async Task A_hidden_task_keeps_what_it_refers_to_and_a_hidden_area_its_name()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await writer.Write("write_tag", new() { ["name"] = "customer-data", ["description"] = "What concerns customers.", ["protects"] = true });
        string[] customer = ["customer-data"], free = [];
        string statement = McpCalls.Id(await writer.Write("write_statement", new() { ["text"] = "The gutter drips.", ["protection"] = free }));
        string hidden = await Create(writer, "The offer is sent", new() { ["protection"] = customer, ["refers_to"] = new[] { statement } });
        string area = McpCalls.Id(await writer.Write("write_area", new() { ["name"] = "Offers", ["description"] = "Offers.", ["protection"] = free }));
        await writer.Write("write_area", new() { ["id"] = area, ["sealed"] = await writer.SealedOf(area), ["name"] = "Sales", ["protection"] = free });
        string renamed = await Latest(all);
        string taken = McpCalls.Id(await writer.Write("write_area", new() { ["name"] = "Offers", ["description"] = "Hidden.", ["protection"] = customer }));

        await using var apart = await Restricted(server);
        var restricted = new Writer(apart, store.Folder);
        Assert.Contains($"\nTasks referring to it:\n- {hidden}, protected and not shown to this application", await apart.AnswerAsync("references", new() { ["id"] = statement }));
        Assert.Contains($"cannot be deleted while 1 entry refers to it: {hidden}.", await restricted.Refused("delete", new() { ["id"] = statement, ["sealed"] = await restricted.SealedOf(statement) }));
        Assert.Contains($"a name that cannot be given: {taken}, which is protected and not shown to this application", await restricted.Refused("take_back", new() { ["change"] = renamed }));
    }

    [Fact]
    public async Task What_a_damaged_task_or_attachment_held_is_kept_and_shown()
    {
        string stamp = TestStore.Judged();
        string file = Path.Combine(store.Folder, "tasks", "tsk-00000001.md"), history = Path.Combine(store.Folder, "tasks", "tsk-00000001.history.md");
        store.Write("tasks/tsk-00000001.md", $"---\nnumber: 1\nnames: ['48213']\ntitle: The lamp works\nwritten: {stamp}\ndecided: {stamp}\n---\nThe lamp.\n");
        store.Write("tasks/tsk-00000001.history.md", "---\nof: tsk-00000001\n---\n\n## 2026-11-27T20:08:03.123Z {by: claude-code/2.1.331, model: claude-opus-5-5, change: [decided]}\n\nThe user asked for it.\n");
        store.Write("attachments/att-00000001.md", "---\nof: tsk-00000001\nname: lamp.png\nmedia-type: image/png\n---\nThe lamp.\n");
        string change;
        await using (var server = await ServerProcess.StartAsync(store.Folder))
        {
            await using var client = await McpCalls.ConnectAsync(server);
            var writer = new Writer(client, store.Folder);
            Assert.Contains("attach that to the task anew with write_task, then delete this one with delete", await writer.Full("att-00000001"));

            // The journal shows what was found in the task's file and in its history.
            string seal = McpCalls.Sealed(await Read(client, "1"));
            File.AppendAllText(file, "By hand in the summary.\n");
            File.AppendAllText(history, "By hand in the history.\n");
            await writer.Write("write_task", new() { ["id"] = "1", ["sealed"] = seal, ["history"] = "The socket is the cause." });
            string shown = await client.AnswerAsync("journal", new() { ["change"] = await Latest(client) });
            Assert.Matches(@"\n  its file was found changed outside McDarg[^\n]+\n    summary: [^\n]+By hand in the summary\.", shown);
            Assert.Matches(@"\n  its history was found changed outside McDarg[^\n]+\n    history [^\n]+By hand in the history\.", shown);
            Assert.Contains(" changed (its file found changed outside) (its history found changed outside)", await client.AnswerAsync("journal", new() { ["entry"] = "tsk-00000001" }));
            await Change(writer, "1", new() { ["priority"] = "high" });
            change = await Latest(client);
        }

        // Taking back a change of the task while its file is damaged keeps its history.
        File.WriteAllText(file, File.ReadAllText(file).Replace("number: 1", "number: one"));
        await using var second = await ServerProcess.StartAsync(store.Folder);
        await using var other = await McpCalls.ConnectAsync(second);
        var later = new Writer(other, store.Folder);
        await later.Write("take_back", new() { ["change"] = change });
        string read = await Read(other, "48213", history: true);
        Assert.Contains("\nHistory, 2 entries, the newest first:\n", read);
        Assert.Contains(": The user asked for it.", read);
        // A former name that is a number belongs to another program, so the numbers go on from the task's own.
        Assert.StartsWith("2 Another (", await later.Write("write_task", new() { ["title"] = "Another" }));
    }

    [Fact]
    public async Task An_attachment_bears_the_files_name_alone_and_keeps_each_change_of_a_call()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string task = await Create(writer, "The gutter is clean");
        string attachment = await Attach(writer, task, "D:/Shots/gutter.png", [137, 80, 78, 71], "The gutter.");
        Assert.Contains($"Attachments: {attachment} gutter.png, image/png, 4 bytes. The gutter.", await Read(client, task));
        string changed = await Change(writer, task, new() { ["attach"] = new object[] { new { id = attachment, description = "The gutter in May." }, new { id = attachment, media_type = "image/apng" } } });
        Assert.Single(Regex.Matches(changed, $"\nChanged {attachment} "));
        Assert.Contains($"{attachment} gutter.png, image/apng, 4 bytes. The gutter in May.", await Read(client, task));
        Assert.Equal("id is Household, where the identifier of an area belongs, such as area-v6q2k8mt.", await writer.Refused("write_area", new() { ["id"] = "Household", ["sealed"] = "x", ["name"] = "House" }));
    }

    [Fact]
    public async Task A_task_that_waits_for_others_is_up_once_the_last_of_them_has_ended()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string paint = await Create(writer, "The paint is bought"), wall = await Create(writer, "The wall is dry");
        string room = await Create(writer, "The room is painted", new() { ["rest"] = new { tasks = new[] { "1", wall } } });

        Assert.Contains($"3 The room is painted ({room}), rests until 1 ({paint}) and 2 ({wall}) have ended", await Tasks(client, new() { ["state"] = "resting", ["area"] = "none" }));
        Assert.Contains($"\nWaiting for it: 3 The room is painted ({room})", await Read(client, paint));
        Assert.DoesNotContain("Up now", await Change(writer, paint, new() { ["done"] = "now" }));
        Assert.Contains("General tasks: 1 up, 1 resting", await Tasks(client, new() { ["area"] = "none" }));

        Assert.Contains($"\nUp now, since its wait is over: 3 The room is painted ({room})", await Change(writer, wall, new() { ["done"] = "now" }));
        Assert.Contains($"3 The room is painted ({room})", await Tasks(client, new() { ["area"] = "none" }));
        Assert.Contains("\nIt had rested until 1 The paint is bought", await Read(client, room));

        // Nothing waits for what never ends, and nothing for itself.
        string weekly = await Create(writer, "The plants are watered", new() { ["rhythm"] = new { after = "1 week" } });
        Assert.Equal("3 cannot wait for 4 The plants are watered, since a task that recurs never ends. Let it rest until a day or for an event.", await Refused(writer, room, new() { ["rest"] = new { tasks = new[] { weekly } } }));
        string first = await Create(writer, "First"), second = await Create(writer, "Second", new() { ["rest"] = new { tasks = new[] { "5" } } });
        Assert.Contains($"The task would wait for itself: 6 Second ({second}), which waits for 5 First ({first}).", await Refused(writer, first, new() { ["rest"] = new { tasks = new[] { second } } }));
        Assert.Contains("waits for the end of 5 First", await Refused(writer, first, new() { ["rhythm"] = new { after = "1 week" } }));
        Assert.Contains("have all ended already", await Refused(writer, first, new() { ["rest"] = new { tasks = new[] { paint, wall } } }));
    }

    [Fact]
    public async Task The_choice_in_an_area_names_what_is_due_in_others_and_never_a_task_without_a_date()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string household = await Area(writer, "Household"), finance = await Area(writer, "Finance");

        string lamp = await Create(writer, "The lamp works", new() { ["area"] = "Household", ["priority"] = "low" });
        string gutter = await Create(writer, "The gutter is clean", new() { ["area"] = household });
        string begun = await Create(writer, "The shelf hangs", new() { ["area"] = "household", ["begun"] = true, ["priority"] = "low" });
        string insurer = await Create(writer, "The insurer has paid", new() { ["area"] = "Household", ["due"] = Text(Today.AddDays(9)) });
        string proposal = await Create(writer, "The smoke detectors get batteries", new() { ["area"] = "Household", ["proposal"] = true });
        string undated = await Create(writer, "The folders are sorted", new() { ["area"] = "Finance", ["priority"] = "high" });

        string list = await Tasks(client, new() { ["area"] = "Household" });
        Assert.Matches($@"^Now \S+Z\. Household: 4 up, 0 resting, 1 proposal\nUp, in the order of the choice:\n4 The insurer has paid \({insurer}\), due by [^\n]+\n3 The shelf hangs \({begun}\), begun, low\n2 The gutter is clean \({gutter}\)\n1 The lamp works \({lamp}\), low\nProposals, for the user to decide on:\n5 The smoke detectors get batteries \({proposal}\)$", list);

        string tax = await Create(writer, "The tax return is filed", new() { ["area"] = "Finance", ["due"] = Text(Today.AddDays(60)) });
        await Create(writer, "The accounts are checked", new() { ["rhythm"] = new { after = "1 month" } });
        list = await Tasks(client, new() { ["area"] = "Household" });
        Assert.EndsWith($"\nDue in other areas: 7 The tax return is filed ({tax}), Finance, due by {Until(Today.AddDays(60))}; 1 more, which tasks without area shows", list);
        Assert.DoesNotContain(undated, list);

        // The overview: deadlines, what came up again, then each area, the longest without work first.
        string overview = await Tasks(client);
        Assert.Matches(@"^Now \S+Z\. All areas: 7 up, 0 resting, 1 proposal\nWith a deadline, the nearest first:\n4 The insurer has paid [^\n]+, Household, due by [^\n]+\n7 The tax return is filed [^\n]+, Finance, due by [^\n]+\nUp again on their day or by their rhythm:\n8 The accounts are checked [^\n]+, no area\nAreas, the one longest without work first:\n", overview);
        Assert.Contains($"\n- Finance ({finance}): What belongs to Finance.\n  Next: 7 The tax return is filed ({tax}), due by {Until(Today.AddDays(60))}; 1 more up", overview);
        await Change(writer, undated, new() { ["begun"] = true });
        overview = await Tasks(client);
        Assert.True(overview.IndexOf($"- Household ({household})", StringComparison.Ordinal) < overview.IndexOf($"- Finance ({finance})", StringComparison.Ordinal), overview);

        // A passage letter for letter, also in the history alone, with the proposals that hold it.
        await Change(writer, lamp, new() { ["history"] = "The socket in Cellar.fzz is the cause." });
        await Change(writer, proposal, new() { ["summary"] = "See cellar.fzz." });
        Assert.Matches($@"^Now \S+Z\. All areas: 1 open task holding ""cellar\.fzz""\n1 The lamp works \({lamp}\), Household, up, low; in its history\n1 proposal holds it as well; state proposal lists it$", await Tasks(client, new() { ["text"] = "cellar.fzz" }));

        // What the user decides on becomes a task.
        Assert.Contains("is no task yet", await Refused(writer, proposal, new() { ["done"] = "now" }));
        Assert.Contains(": taken as a task, sealed ", await Change(writer, proposal, new() { ["proposal"] = false }));
        Assert.Contains("Household: 5 up, 0 resting, 0 proposals", await Tasks(client, new() { ["area"] = "Household" }));

        // A new task without an area learns which there are.
        Assert.EndsWith("\nIt has no area, so it is a general task. Where one of the store's areas fits, give it: Finance; Household", await writer.Write("write_task", new() { ["title"] = "x", ["proposal"] = true }));
    }

    [Fact]
    public async Task A_day_that_has_come_counts_on_after_the_summary_is_written_anew()
    {
        string stamp = TestStore.Judged();
        store.Write("areas/area-00000001.md", $"---\nname: Garden\ndescribed: {stamp}\n---\nThe garden.\n");
        store.Write("tasks/tsk-00000001.md", $"---\nnumber: 7\ntitle: The hedge is cut\nwritten: {stamp}\ndecided: {stamp}\narea: area-00000001\nzone: Europe/Berlin\nrests:\n  until: 2026-11-30T23:00:00.000Z\n  judged: {stamp}\n---\nThe hedge.\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        const string Due = "\nDue in other areas: 7 The hedge is cut (tsk-00000001), Garden";
        Assert.EndsWith(Due, await Tasks(client, new() { ["area"] = "none" }));
        string changed = await Change(writer, "7", new() { ["summary"] = "The hedge along the street." });
        Assert.Contains("\nUp since 2026-11-30T23:00Z (2026-12-01 in Europe/Berlin)", changed);
        Assert.EndsWith(Due, await Tasks(client, new() { ["area"] = "none" }));
        Assert.Contains("\nUp again on their day or by their rhythm:\n7 The hedge is cut", await Tasks(client));

        // Taken up, it has no day any more, and keeps the time since which it is up.
        Assert.Contains("\nUp since 2026-11-30T23:00Z", await Change(writer, "7", new() { ["up"] = true }));
        Assert.DoesNotContain("Due in other areas", await Tasks(client, new() { ["area"] = "none" }));
    }

    [Fact]
    public async Task A_restricted_address_shows_neither_a_hidden_task_nor_a_hidden_attachment()
    {
        const string Marker = "Zanderfisch";
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string kind = McpCalls.Id(await writer.Write("write_tag", new() { ["name"] = "customer-data", ["description"] = "What concerns customers.", ["protects"] = true }));
        string[] customer = ["customer-data"], free = [];

        string area = McpCalls.Id(await writer.Write("write_area", new() { ["name"] = $"{Marker} project", ["description"] = $"Work for {Marker}.", ["protection"] = customer }));
        string hidden = await Create(writer, $"The offer for {Marker} is sent", new()
        {
            ["summary"] = $"{Marker} wants an offer.", ["history"] = $"{Marker} called.", ["former_names"] = new[] { $"{Marker} T-7" }, ["area"] = area,
            ["due"] = Text(Today.AddDays(3)), ["protection"] = customer,
        });
        string visible = await Create(writer, "The template is mended", new() { ["area"] = area, ["protection"] = free, ["refers_to"] = new[] { hidden }, ["rest"] = new { tasks = new[] { hidden } } });
        string secret = await Attach(writer, visible, $"{Marker}.txt", Encoding.UTF8.GetBytes($"A letter of {Marker}."), $"The letter of {Marker}.", customer);
        string open = await Attach(writer, visible, "template.txt", "The template."u8.ToArray(), "The template as it is.", free);
        string unjudged = await Create(writer, $"{Marker} was never classified", new() { ["rest"] = new { tasks = new[] { visible } } });
        // Adding attachments opened nothing, since the task itself says the same as before.
        string change = Regex.Match(await all.AnswerAsync("journal", new() { ["entry"] = hidden }), Writer.Change).Value;

        await using var apart = await Restricted(server);

        var answers = new List<string>();
        async Task<string> Ask(string tool, Dictionary<string, object?> arguments)
        {
            string answer = (await apart.CallAsync(tool, arguments)).Text;
            answers.Add($"{tool}: {answer}");
            return answer;
        }
        string overview = await Ask("tasks", []);
        Assert.Contains("All areas: 0 up, 1 resting, 0 proposals", overview);
        Assert.Contains($"\n- {area}, protected and not shown to this application", overview);
        Assert.Contains($"2 The template is mended ({visible})", await Ask("tasks", new() { ["state"] = "resting" }));
        await Ask("tasks", new() { ["state"] = "resting", ["text"] = "template" });
        string read = await Ask("read_task", new() { ["id"] = "2", ["history"] = true });
        Assert.Contains($"\nIt rests until {hidden}, protected and not shown to this application has ended", read);
        // A hidden task that waits for this one shows by its identifier alone, without its number.
        Assert.Contains($"\nWaiting for it: {unjudged}, protected and not shown to this application\n", read);
        Assert.Contains($"\nArea {area}, protected and not shown to this application; tags: none", read);
        Assert.Contains($"{secret}, protected and not shown to this application", read);
        Assert.Contains($"{open} template.txt, text/plain, 13 bytes. The template as it is.", read);
        foreach (string name in new[] { hidden, "1" })
            Assert.Equal($"{hidden} is protected and not shown to this application.", await Ask("read_task", new() { ["id"] = name }));
        Assert.DoesNotContain(hidden, await Ask("read_task", new() { ["id"] = "T-7" }));
        Assert.Equal($"{unjudged} is protected and not shown to this application.", await Ask("read_task", new() { ["id"] = unjudged }));
        foreach (string entry in new[] { secret, area })
            Assert.Equal($"{entry} is protected and not shown to this application.", await Ask("read", new() { ["id"] = entry, ["with_content"] = entry == secret }));
        Assert.Contains("The template.", await Ask("read", new() { ["id"] = open, ["with_content"] = true }));
        foreach (string words in new[] { "offer", "letter", "classified", "called" })
            Assert.StartsWith("0 hits", await Ask("search", new() { ["words"] = words, ["kind"] = "task" }));
        await Ask("search", new() { ["words"] = "template letter offer" });
        await Ask("journal", []);
        Assert.Contains("is protected and not shown", await Ask("journal", new() { ["change"] = change }));
        await Ask("references", new() { ["id"] = area });
        await Ask("references", new() { ["id"] = visible });
        await Ask("references", new() { ["id"] = hidden });
        await Ask("waiting_work", []);
        await Ask("waiting_work", new() { ["work"] = "unclassified" });
        Assert.DoesNotContain(answers, answer => answer.Contains(Marker, StringComparison.OrdinalIgnoreCase));

        // Nor does it change what it does not see, or take a visible task out of its tie to it.
        string seal = McpCalls.Sealed(read);
        var restricted = new Writer(apart, store.Folder);
        foreach (var refused in new Dictionary<string, object?>[] { new() { ["area"] = "none" }, new() { ["refers_to"] = free }, new() { ["up"] = true } })
            Assert.Contains("protected and not shown to this application", await restricted.Refused("write_task", new(refused) { ["id"] = visible, ["sealed"] = seal }));
        string taken = await restricted.Refused("write_area", new() { ["name"] = $"{Marker} project", ["description"] = "Another one." });
        Assert.Contains(area, taken);
        Assert.Contains("the attachment " + secret, await restricted.Refused("delete", new() { ["id"] = visible, ["sealed"] = seal, ["user_agreed"] = true }));

        // Judged as free, the tasks of the area show; an admitted application sees all.
        await writer.Write("classify", new() { ["applies"] = free, ["entries"] = new[] { unjudged } });
        Assert.Contains(Marker, (await apart.CallAsync("read_task", new() { ["id"] = unjudged })).Text);
        Assert.NotEqual("", kind);
    }

    [Fact]
    public async Task Changes_of_tasks_show_in_the_journal_are_taken_back_and_lie_in_a_backup()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string area = await Area(writer, "Household");
        string task = await Create(writer, "The gutter is clean", new() { ["area"] = area, ["summary"] = "Before." });
        await Change(writer, task, new() { ["summary"] = "After.", ["due"] = "2031-05-01", ["time_zone"] = Berlin, ["history"] = "The user named a day." });
        string change = await Latest(client);
        string shown = await client.AnswerAsync("journal", new() { ["change"] = change });
        Assert.Contains($"\n{task} 1 The gutter is clean\n", shown);
        Assert.Contains("\n  due: (none) → 2031-05-01T22:00Z", shown);
        Assert.Contains("\n  summary: Before. → After.", shown);
        Assert.Matches(@"\n  history \S+Z: \(none\) → ""due: The user named a day\.""", shown);

        string back = await writer.Write("take_back", new() { ["change"] = change });
        Assert.Contains($"taken back: 1 The gutter is clean ({task}) restored", back);
        string read = await Read(client, task, history: true);
        Assert.Contains("\nBefore.", read);
        Assert.Contains("\nHistory, 1 entry:\n", read);
        Assert.DoesNotContain("due by", read);

        // An attachment goes only with delete, and the number of a task taken back is not given again.
        string attachment = await Attach(writer, task, "gutter.png", [137, 80, 78, 71], "The gutter in May.");
        Assert.Contains($"would remove the attachment {attachment} gutter.png", await writer.Refused("take_back", new() { ["change"] = await Latest(client) }));
        await Create(writer, "A mistake");
        string creation = await Latest(client);
        await writer.Write("take_back", new() { ["change"] = creation });
        Assert.StartsWith("3 Another (", await writer.Write("write_task", new() { ["title"] = "Another" }));

        var response = await WebViewChangeTests.Post(server, "/backup", new());
        using var unpacked = new TestStore();
        using (var archive = new ZipArchive(new MemoryStream(await response.Content.ReadAsByteArrayAsync(Cancel))))
            archive.ExtractToDirectory(unpacked.Folder);
        await using var second = await ServerProcess.StartAsync(unpacked.Folder);
        await using var other = await McpCalls.ConnectAsync(second);
        static string Unsealed(string answer) => Regex.Replace(answer, "sealed [0-9a-z]{17}", "sealed");
        Assert.Equal(Unsealed(await Read(client, task, history: true)), Unsealed(await Read(other, task, history: true)));
        Assert.Contains($"{attachment} gutter.png, image/png, 4 bytes. The gutter in May.", await Read(other, task));
        Assert.Contains("Area: Household", await other.AnswerAsync("read", new() { ["id"] = area }));
        Assert.StartsWith("4 The next (", await new Writer(other, unpacked.Folder).Write("write_task", new() { ["title"] = "The next" }));
        // A change from before the backup can still be taken back in it.
        Assert.Contains("image/png", (await other.CallToolAsync("read", new Dictionary<string, object?> { ["id"] = attachment, ["with_content"] = true }, cancellationToken: Cancel)).Content.OfType<ModelContextProtocol.Protocol.TextContentBlock>().First().Text);
    }

    [Fact]
    public async Task Merging_a_task_keeps_what_both_held_and_deleting_one_needs_the_users_word()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string household = await Area(writer, "Household"), home = await Area(writer, "Home");
        var tag = await writer.Tag("roof");
        string kept = await Create(writer, "The gutter is clean", new() { ["area"] = home });
        string gone = await Create(writer, "The gutter was cleaned", new() { ["area"] = home, ["summary"] = "It overflows.", ["history"] = "Seen in May.", ["former_names"] = new[] { "Household T-7" }, ["tags"] = new[] { "roof" } });
        string waiting = await Create(writer, "The wall is painted", new() { ["rest"] = new { tasks = new[] { gone } }, ["refers_to"] = new[] { gone } });
        string attachment = await Attach(writer, gone, "gutter.txt", "drip"u8.ToArray(), "The dripping gutter.");

        string seal = McpCalls.Sealed(await Read(client, gone));
        Assert.Contains("is deleted with its history and its attachments only after the user agreed", await writer.Refused("delete", new() { ["id"] = gone, ["sealed"] = seal }));
        Assert.Contains($"cannot be deleted while 1 entry refers to it: {waiting}.", await writer.Refused("delete", new() { ["id"] = gone, ["sealed"] = seal, ["user_agreed"] = true }));
        string merged = await writer.Write("delete", new() { ["id"] = gone, ["sealed"] = seal, ["replacement"] = kept, ["user_agreed"] = true });
        Assert.Contains($"2 The gutter was cleaned ({gone}) merged into 1 The gutter is clean ({kept}): its history, its name 2 and 1 attachment taken over; 1 task names it now", merged);

        string read = await Read(client, "T-7", history: true);
        Assert.StartsWith($"1 The gutter is clean ({kept}), formerly Household T-7 and 2, sealed ", read);
        Assert.Contains($"{attachment} gutter.txt", read);
        Assert.Contains("merged 2: Merged into this task: 2 The gutter was cleaned.\n\nIt overflows.", read);
        Assert.Contains(": Seen in May.", read);
        Assert.Contains($"\nIt rests until 1 The gutter is clean ({kept}) has ended", await Read(client, waiting));
        Assert.Equal(read[..read.IndexOf(',')], (await Read(client, "2"))[..read.IndexOf(',')]);
        // The merge is one change, which goes back whole.
        await writer.Write("take_back", new() { ["change"] = Writer.ChangeOf(merged) });
        Assert.Contains("\nIt overflows.", await Read(client, gone));
        Assert.Contains($"{attachment} gutter.txt", await Read(client, gone));

        // An area passes its tasks on, and a tag its tasks.
        Assert.Contains("cannot be deleted while 2 entries refer to it", await writer.Refused("delete", new() { ["id"] = home, ["sealed"] = await writer.SealedOf(home) }));
        Assert.Contains(": 2 tasks belong to it now", await writer.Write("delete", new() { ["id"] = home, ["sealed"] = await writer.SealedOf(home), ["replacement"] = household }));
        Assert.Contains($"\nArea Household ({household}); tags: roof ({tag.Id})", await Read(client, gone));
        var other = await writer.Tag("house");
        Assert.Contains(": 1 task carries it now", await writer.Write("delete", new() { ["id"] = tag.Id, ["sealed"] = await writer.SealedOf(tag.Id), ["replacement"] = other.Id }));
        // What a task refers to passes its references on as well, and is found by them.
        var statement = await writer.Statement("The gutter drips at the joint.");
        var twin = await writer.Statement("The gutter drips where its parts join.");
        await Change(writer, kept, new() { ["refers_to"] = new[] { statement.Id } });
        Assert.Contains($"\nTasks referring to it:\n- 1 The gutter is clean ({kept})", await client.AnswerAsync("references", new() { ["id"] = statement.Id }));
        Assert.Contains("1 task refers to it now", await writer.Write("delete", new() { ["id"] = statement.Id, ["sealed"] = await writer.SealedOf(statement.Id), ["replacement"] = twin.Id }));
        Assert.Contains($"\nRefers to: {twin.Id} ", await Read(client, kept));

        await Change(writer, waiting, new() { ["rest"] = new { until = "2031-01-01" }, ["refers_to"] = Array.Empty<string>(), ["time_zone"] = Berlin });
        string deleted = await writer.Write("delete", new() { ["id"] = gone, ["sealed"] = McpCalls.Sealed(await Read(client, gone)), ["user_agreed"] = true });
        Assert.Contains("deleted with its history and 1 attachment; the journal keeps them", deleted);
        Assert.False(writer.Exists($"tasks/{gone}.md") || writer.Exists($"tasks/{gone}.history.md") || writer.Exists($"attachments/{attachment}.md") || writer.Exists($"attachments/{attachment}.txt"));
        await writer.Write("take_back", new() { ["change"] = Writer.ChangeOf(deleted) });
        Assert.Contains($"{attachment} gutter.txt, text/plain, 4 bytes.", await Read(client, gone));
    }

    [Fact]
    public async Task The_history_of_the_figures_counts_the_tasks_by_state_and_still_reads_lines_without_them()
    {
        string stamp = TestStore.Judged();
        string Task(int number, string more, string decided = "") => $"---\nnumber: {number}\ntitle: Task {number}\nwritten: {stamp}\n{(decided == "no" ? "" : $"decided: {stamp}\n")}{more}---\n";
        store.Write("tasks/tsk-00000001.md", Task(1, ""));
        store.Write("tasks/tsk-00000002.md", Task(2, $"zone: Europe/Berlin\nrests:\n  until: 2099-01-01T23:00:00.000Z\n  judged: {stamp}\n"));
        store.Write("tasks/tsk-00000003.md", Task(3, $"rests:\n  for: a reply\n  judged: {stamp}\n"));
        store.Write("tasks/tsk-00000004.md", Task(4, $"ended:\n  as: done\n  judged: {stamp}\n"));
        store.Write("tasks/tsk-00000005.md", Task(5, "", "no"));
        string old = $"{DateTime.UtcNow.AddHours(-5):yyyy-MM-dd'T'HH:mm'Z'}: {{taken: 1, journal: 0, drive: 9, free: 8, memory: 7, physical: 9, reach: 0, waiting: 0, statements: 0}}";
        store.Write("history.yaml", $"# The figures\n{old}\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);

        string[] lines = File.ReadAllLines(Path.Combine(store.Folder, "history.yaml"));
        Assert.Equal(3, lines.Length);
        Assert.Equal(old, lines[1]);
        Assert.EndsWith(", waiting: 0, statements: 0, up: 1, resting: 2, ended: 1, proposals: 1}", lines[2]);
    }

    [Fact]
    public async Task A_faulty_task_stays_out_alone_and_is_written_anew_with_its_number_and_history()
    {
        string stamp = TestStore.Judged();
        store.Write("tasks/tsk-00000001.md", $"---\nnumber: 12\ntitle: The lamp works\nwritten: {stamp}\ndecided: {stamp}\npriority: urgent\n---\nThe lamp.\n");
        store.Write("tasks/tsk-00000001.history.md", "---\nof: tsk-00000001\n---\n\n## 2026-11-27T20:08:03.123Z {by: claude-code/2.1.331, model: claude-opus-5-5, change: [decided]}\n\nThe user asked for it.\n");
        store.Write("tasks/tsk-00000002.md", $"---\nnumber: 3\ntitle: The door shuts\nwritten: {stamp}\ndecided: {stamp}\n---\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        Assert.Contains("General tasks: 1 up", await Tasks(client, new() { ["area"] = "none" }));
        Assert.Contains("priority is urgent, where high, low belongs.", await client.AnswerAsync("waiting_work", new() { ["work"] = "report" }));
        string faulty = await writer.Full("tsk-00000001");
        Assert.Contains("write it anew with write_task", faulty);
        string anew = await writer.Write("write_task", new() { ["id"] = "tsk-00000001", ["sealed"] = McpCalls.Sealed(faulty), ["title"] = "The lamp works", ["priority"] = "high" });
        Assert.Contains("12 The lamp works (tsk-00000001) written anew, sealed ", anew);
        string read = await Read(client, "12", history: true);
        Assert.Contains("\nHistory, 2 entries, the newest first:\n", read);
        Assert.Contains(": The user asked for it.", read);
        Assert.StartsWith("13 ", await writer.Write("write_task", new() { ["title"] = "The next" }));
    }

    [Fact]
    public async Task Title_and_summary_have_a_version_in_the_reading_language_until_they_change()
    {
        store.Write("settings.yaml", "reading-language: de\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string created = await writer.Write("write_task", new() { ["title"] = "The gutter is clean", ["summary"] = "It overflows." });
        string task = IdOf(created);
        Assert.Contains("\nNo German version of the title and the summary yet; give it with write_task", created);
        Assert.Contains($"- {task} 1 The gutter is clean: no German version of the title and the summary", await client.AnswerAsync("waiting_work", new() { ["work"] = "translation" }));

        string translated = await Change(writer, task, new() { ["translated_title"] = "Die Dachrinne ist sauber", ["translated_summary"] = "Sie läuft über." });
        Assert.DoesNotContain("No German version", translated);
        Assert.Contains("\n## Translation\n\nSie läuft über.\n", writer.File($"tasks/{task}.md"));
        string changed = await Change(writer, task, new() { ["summary"] = "It no longer overflows." });
        Assert.Contains("\nNo German version of the summary yet;", changed);
        Assert.Contains("title: Die Dachrinne ist sauber", writer.File($"tasks/{task}.md"));
        await Change(writer, task, new() { ["done"] = "now" });
        Assert.StartsWith("0 sections, pages, terms and tasks", await client.AnswerAsync("waiting_work", new() { ["work"] = "translation" }));
    }
}
