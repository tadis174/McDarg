using System.Net;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>
/// What an address shows once the store has kinds of protection, asked of the running server. The
/// hidden entries hold a marker word that no other text holds, so that any answer with the word has
/// shown something it must not.
/// </summary>
public sealed class ProtectionTests : IDisposable
{
    const string Marker = "zanzibar";
    const string Hidden = "protected and not shown to this application";

    static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false });

    readonly TestStore store = new();

    public void Dispose() => store.Dispose();

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    static async Task<string> Kind(Writer writer, string name) =>
        McpCalls.Id(await writer.Write("write_tag", new() { ["name"] = name, ["description"] = $"What concerns {name}.", ["protects"] = true }));

    static async Task Classify(Writer writer, string[] entries, string[] applies, string[]? not = null) =>
        await writer.Write("classify", new() { ["entries"] = entries, ["applies"] = applies, ["does_not_apply"] = not });

    /// <summary>Saves the settings page with the applications given, each with its kinds, the first time adding them.</summary>
    static async Task Admit(ServerProcess server, string application, params string[] kinds)
    {
        var fields = WebViewChangeTests.Form().ToList();
        fields.AddRange([new("access", "shown"), new("mcp-all", "yes"), new("new-application", application)]);
        fields.AddRange(kinds.Select(kind => new KeyValuePair<string, string>("new-application-kinds", kind)));
        var response = await Send(server, fields);
        Assert.Equal(HttpStatusCode.SeeOther, response.StatusCode);
    }

    static Task<HttpResponseMessage> Send(ServerProcess server, IEnumerable<KeyValuePair<string, string>> fields)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{server.Port}/settings") { Content = new FormUrlEncodedContent(fields) };
        request.Headers.Add("Origin", $"http://127.0.0.1:{server.Port}");
        return Http.SendAsync(request, Cancel);
    }

    static async Task<bool> Sees(McpClient client, string id) => !(await client.CallAsync("read", new() { ["id"] = id })).IsError;

    [Fact]
    public async Task No_tool_shows_a_hidden_entry_over_a_restricted_address_while_the_common_one_shows_it()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string customers = await Kind(writer, "customer-data");
        var topic = await writer.Tag("shipping");
        var origin = await writer.Origin("A customer");

        // A statement that said the marker and was then made harmless keeps the word in the journal alone.
        var cleaned = await writer.Statement($"The parcel of {Marker} arrives on Monday.");
        await Classify(writer, [cleaned.Id], [customers]);
        string cleaning = await writer.Write("write_statement", new() { ["id"] = cleaned.Id, ["sealed"] = await writer.SealedOf(cleaned.Id), ["text"] = "A parcel arrives on Monday.", ["protection"] = Array.Empty<string>(), ["trust"] = "probable" });
        Assert.Contains("changed", cleaning);

        string copy = McpCalls.Id(await writer.Write("write_source", new()
        {
            ["title"] = $"Mail from {Marker}", ["description"] = $"A mail of the customer {Marker}.", ["media_type"] = "text/plain",
            ["content"] = $"The order of {Marker} is late.", ["origin"] = origin.Id, ["protection"] = new[] { "customer-data" },
        }));
        string reference = McpCalls.Id(await writer.Write("write_source", new()
        {
            ["title"] = $"List of {Marker}", ["location"] = $"https://example.org/{Marker}", ["fingerprint"] = "sha256:" + new string('1', 64),
            ["origin"] = origin.Id, ["protection"] = new[] { "customer-data" },
        }));
        var (page, sections) = await writer.Page("Shipping", "Delays", "Scope");
        string section = sections["Delays"];
        string secret = McpCalls.Id(await writer.Write("write_statement", new()
        {
            ["text"] = $"The order of {Marker} is late.", ["tags"] = new[] { topic.Id }, ["trust"] = "probable", ["protection"] = new[] { "customer-data" },
            ["evidence"] = new[] { Writer.Supports(copy, await writer.SealedOf(copy)), Writer.Supports(reference, await writer.SealedOf(reference)) },
            ["place"] = new Dictionary<string, object?> { ["section"] = section },
        }));
        string unjudged = McpCalls.Id(await writer.Write("write_statement", new()
        {
            ["text"] = $"The address of {Marker} is unknown.", ["place"] = new Dictionary<string, object?> { ["section"] = section },
        }));
        string free = McpCalls.Id(await writer.Write("write_statement", new()
        {
            ["text"] = "A late order is reported the same day.", ["trust"] = "probable", ["protection"] = Array.Empty<string>(),
            ["evidence"] = new[] { Writer.Supports(secret, await writer.SealedOf(secret), "derived") },
            ["place"] = new Dictionary<string, object?> { ["section"] = section },
        }));
        string text = await writer.Write("write_text", new()
        {
            ["of"] = section, ["text"] = $"{Marker} waits for an order [{secret}].",
            ["diagram"] = $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 10 10\"><text data-statements=\"{secret}\">{Marker}</text></svg>",
        });
        string textId = McpCalls.Id(text);
        await writer.Write("write_text", new() { ["of"] = section, ["sealed"] = McpCalls.Sealed(text), ["checked"] = true, ["corrections"] = 0, ["diagram"] = "keep" });
        string gone = McpCalls.Id(await writer.Write("write_statement", new() { ["text"] = $"{Marker} moved.", ["protection"] = new[] { "customer-data" } }));
        await writer.Write("delete", new() { ["id"] = gone, ["sealed"] = await writer.SealedOf(gone) });
        await writer.Write("write_source", new() { ["id"] = reference, ["sealed"] = await writer.SealedOf(reference), ["fingerprint"] = "sha256:" + new string('2', 64) });

        await Admit(server, "copilot");
        await using var restricted = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        // A search that is to go on behind a hidden entry is refused as behind one that does not exist.
        async Task<string> Behind(string id) => (await restricted.RefusalAsync("search", new() { ["kind"] = "statement", ["after"] = id })).Replace(id, "it", StringComparison.Ordinal);
        Assert.Equal(await Behind("stm-zzzzzzzz"), await Behind(secret));
        var changes = Regex.Matches(await all.AnswerAsync("journal", new() { ["limit"] = 1000 }), $@"(?m)^({Writer.Change}) ").Select(match => match.Groups[1].Value).ToList();
        string[] ids = [cleaned.Id, copy, reference, page, section, sections["Scope"], secret, unjudged, free, textId, gone, origin.Id, topic.Id, customers, "settings"];

        var calls = new List<(string Tool, Dictionary<string, object?> Arguments)>();
        foreach (string id in ids)
        {
            calls.Add(("read", new() { ["id"] = id }));
            calls.Add(("read", new() { ["id"] = id, ["full"] = true }));
            calls.Add(("read", new() { ["id"] = id, ["with_content"] = true }));
            calls.Add(("references", new() { ["id"] = id }));
            calls.Add(("journal", new() { ["entry"] = id }));
        }
        calls.AddRange(changes.Select(change => ("journal", new Dictionary<string, object?> { ["change"] = change })));
        calls.Add(("journal", new() { ["limit"] = 1000 }));
        foreach (bool full in new[] { false, true })
        {
            calls.Add(("search", new() { ["words"] = $"{Marker} order late", ["full"] = full }));
            calls.Add(("search", new() { ["words"] = $"{Marker} order late", ["full"] = full, ["tag"] = "shipping" }));
            foreach (string kind in new[] { "origin", "source", "statement", "page", "tag", "term" })
                calls.Add(("search", new() { ["kind"] = kind, ["full"] = full, ["limit"] = 1000 }));
        }
        calls.Add(("waiting_work", new()));
        foreach (string work in new[] { "marked", "unassessed", "uninterpreted", "unclassified", "origin_record", "read_often", "due", "report", "text" })
            calls.Add(("waiting_work", new() { ["work"] = work }));

        // Each reading tool, and the word the common address finds with it.
        var found = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (tool, arguments) in calls)
        {
            string hidden = (await restricted.CallAsync(tool, new(arguments))).Text;
            Assert.False(hidden.Contains(Marker, StringComparison.OrdinalIgnoreCase), $"{tool} {string.Join(", ", arguments)} shows a hidden entry: {hidden}");
            if ((await all.CallAsync(tool, new(arguments))).Text.Contains(Marker, StringComparison.OrdinalIgnoreCase))
                found.Add(tool);
        }
        Assert.Equal(["journal", "read", "references", "search", "waiting_work"], found.Order(StringComparer.Ordinal));

        // The writing tools, as a model of the restricted application would call them.
        var apart = new Writer(restricted, store.Folder);
        string pageSealed = McpCalls.Sealed(await restricted.AnswerAsync("read", new() { ["id"] = page, ["full"] = true }), page);
        string freeSealed = McpCalls.Sealed(await restricted.AnswerAsync("read", new() { ["id"] = free, ["full"] = true }), free);
        string secretSealed = await writer.SealedOf(secret), copySealed = await writer.SealedOf(copy);
        var writes = new List<(string Tool, Dictionary<string, object?> Arguments, bool Refused)>
        {
            ("write_statement", new() { ["id"] = secret, ["sealed"] = secretSealed, ["text"] = "Nothing." }, true),
            ("write_statement", new() { ["id"] = free, ["sealed"] = freeSealed, ["trust"] = "confirmed" }, true),
            ("write_statement", new() { ["text"] = "New.", ["evidence"] = new[] { Writer.Supports(secret, secretSealed) } }, true),
            ("write_source", new() { ["id"] = copy, ["sealed"] = copySealed, ["title"] = "Nothing" }, true),
            ("write_source", new() { ["title"] = "Newer", ["location"] = "https://example.org/new", ["replaces"] = reference }, true),
            ("write_source", new() { ["title"] = "Again", ["location"] = $"https://example.org/{Marker}" }, true),
            ("write_text", new() { ["of"] = section, ["sealed"] = await writer.SealedOf(textId), ["remove"] = true }, true),
            ("write_text", new() { ["of"] = page, ["text"] = $"All [{secret}]." }, true),
            ("write_page", new() { ["id"] = page, ["sealed"] = pageSealed, ["checked"] = true }, true),
            ("classify", new() { ["entries"] = new[] { secret }, ["applies"] = Array.Empty<string>() }, true),
            ("classify", new() { ["entries"] = new[] { "all", page, topic.Id, origin.Id }, ["applies"] = Array.Empty<string>() }, false),
            ("write_tag", new() { ["id"] = customers, ["sealed"] = await writer.SealedOf(customers), ["protects"] = false }, true),
            ("delete", new() { ["id"] = secret, ["sealed"] = secretSealed }, true),
            ("delete", new() { ["id"] = copy, ["sealed"] = copySealed, ["user_agreed"] = true }, true),
            ("delete", new() { ["id"] = free, ["sealed"] = freeSealed, ["replacement"] = secret }, true),
            ("delete", new() { ["id"] = page, ["sealed"] = pageSealed }, true),
            ("delete", new() { ["id"] = origin.Id, ["sealed"] = await writer.SealedOf(origin.Id) }, true),
            ("check_references", new() { ["references"] = new[] { new Dictionary<string, object?> { ["location"] = $"https://example.org/{Marker}", ["missing"] = true } } }, false),
        };
        writes.AddRange(changes.Select(change => ("take_back", new Dictionary<string, object?> { ["change"] = change }, true)));
        string before = Contents();
        foreach (var (tool, arguments, refused) in writes)
        {
            arguments["model"] = Writer.Model;
            var (answer, isError) = await restricted.CallAsync(tool, arguments);
            // A change of nothing hidden, such as the topic's, may be taken back, so only its answer counts.
            if (tool != "take_back")
                Assert.True(isError == refused, $"{tool} answers: {answer}");
            Assert.False(answer.Contains(Marker, StringComparison.OrdinalIgnoreCase), $"{tool} shows a hidden entry: {answer}");
        }
        Assert.Equal(before, Contents());
        Assert.Contains("1 location of protected references", await apart.Write("check_references", new() { ["references"] = new[] { new Dictionary<string, object?> { ["location"] = $"https://example.org/{Marker}", ["missing"] = true } } }));

        // A location that a hidden reference has is refused to a new reference and to a change of another, which learn its identifier alone.
        string open = await apart.Write("write_source", new() { ["title"] = "Open list", ["location"] = "https://example.org/open", ["protection"] = Array.Empty<string>() });
        foreach (var arguments in new Dictionary<string, object?>[] { new() { ["title"] = "Again" }, new() { ["id"] = McpCalls.Id(open), ["sealed"] = McpCalls.Sealed(open) } })
        {
            arguments["location"] = $"https://example.org/{Marker}";
            Assert.Equal($"The store holds this location already, as {reference}, which is {Hidden}. Tell the user: only an application that sees it can use or change it.",
                await apart.Refused("write_source", arguments));
        }

        // What the hidden entries' files hold.
        string Contents() => string.Join("\n", new[] { secret, copy, reference, unjudged }.Select(id => writer.File(id.StartsWith("stm", StringComparison.Ordinal) ? $"statements/{id}.md" : $"sources/{id}.md")));
    }

    [Fact]
    public async Task A_page_with_a_hidden_statement_is_changed_and_keeps_the_statement_in_its_place()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string kind = await Kind(writer, "customer-data");
        var (page, sections) = await writer.Page("Shipping", "Delays");
        string section = sections["Delays"];
        var first = await writer.Statement("One.", section: section);
        var secret = await writer.Statement("Two.", section: section);
        var last = await writer.Statement("Three.", section: section);
        await Classify(writer, [first.Id, last.Id], []);
        await Classify(writer, [secret.Id], [kind]);
        await Admit(server, "copilot");
        await using var restricted = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        var apart = new Writer(restricted, store.Folder);

        Assert.Equal($"Shipping › Delays ({section})\n- One.\n- {secret.Id}, {Hidden}\n- Three.", await apart.Read(section));
        Dictionary<string, object?> Change(string pageSealed, params string[] statements) => new()
        {
            ["id"] = page, ["sealed"] = pageSealed,
            ["sections"] = new[] { new Dictionary<string, object?> { ["id"] = section, ["heading"] = "Late parcels", ["statements"] = statements } },
        };

        Assert.Contains($"would take {secret.Id} off the page", await apart.Refused("write_page", Change(await apart.SealedOf(page), first.Id, last.Id)));
        await apart.Write("write_page", Change(await apart.SealedOf(page), last.Id, secret.Id, first.Id));

        Assert.Equal($"Shipping › Late parcels ({section})\n- Three.\n- Two.\n- One.", await writer.Read(section));
        // A page the application splits keeps the statement as well, on whichever page.
        Assert.Contains($"would take {secret.Id} off the page", await apart.Refused("write_page", new() { ["id"] = page, ["sealed"] = await apart.SealedOf(page), ["remove"] = new[] { section } }));
        // The statement itself is as it was, not the stand-in the application saw.
        Assert.EndsWith("---\nTwo.\n", writer.File($"statements/{secret.Id}.md"));
    }

    [Fact]
    public async Task Evidence_the_application_does_not_see_stays_when_it_replaces_the_list()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string kind = await Kind(writer, "customer-data");
        var secret = await writer.Reference("Secret");
        var open = await writer.Reference("Open");
        var statement = await writer.Statement("Orders arrive late.", [Writer.Supports(secret.Id, secret.Sealed)]);
        await Classify(writer, [secret.Id], [kind]);
        await Classify(writer, [open.Id, statement.Id], []);
        await Admit(server, "copilot");
        await using var restricted = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        var apart = new Writer(restricted, store.Folder);

        await apart.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = await apart.SealedOf(statement.Id), ["evidence"] = new[] { Writer.Supports(open.Id, await apart.SealedOf(open.Id)) } });

        string full = await writer.Full(statement.Id);
        Assert.Contains($"\n- {open.Id} Open, ", full);
        Assert.Contains($"\n- {secret.Id} Secret, ", full);
    }

    [Fact]
    public async Task The_user_adds_an_application_in_the_settings_and_a_new_address_shows_only_what_is_free()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string kind = await Kind(writer, "customer-data");
        var free = await writer.Statement("Free.");
        var customer = await writer.Statement("Customer.");
        var unjudged = await writer.Statement("Unjudged.");
        await Classify(writer, [free.Id], []);
        await Classify(writer, [customer.Id], [kind]);

        var unknown = await Http.PostAsync($"http://127.0.0.1:{server.Port}/mcp/copilot", new StringContent("{}"), Cancel);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.StartsWith("McDarg knows no application copilot.", await unknown.Content.ReadAsStringAsync(Cancel));

        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        Assert.True(await Sees(copilot, free.Id));
        Assert.False(await Sees(copilot, customer.Id));
        Assert.False(await Sees(copilot, unjudged.Id));

        // Ticking the kind admits the application to it at once, but never to what nobody classified.
        string page = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/settings", Cancel);
        Assert.Contains($"Its address: http://127.0.0.1:{server.Port}/mcp/copilot", page);
        Assert.Contains($"""<input type="checkbox" name="kinds-of-copilot" value="{kind}"> customer-data""", page);
        List<KeyValuePair<string, string>> Form(params (string Name, string Value)[] more) =>
            [.. WebViewChangeTests.Form(), new("access", "shown"), new("application", "copilot"), .. more.Select(field => new KeyValuePair<string, string>(field.Name, field.Value))];
        Assert.Equal(HttpStatusCode.SeeOther, (await Send(server, Form(("mcp-all", "yes"), ("kinds-of-copilot", kind)))).StatusCode);
        Assert.True(await Sees(copilot, customer.Id));
        Assert.False(await Sees(copilot, unjudged.Id));
        Assert.EndsWith($"\naccess:\n  mcp: all\n  applications:\n    \"copilot\": [{kind}]\n", writer.File("settings.yaml"));

        // The common address shows everything until the user restricts it.
        Assert.True(await Sees(all, unjudged.Id));
        Assert.Equal(HttpStatusCode.SeeOther, (await Send(server, Form(("kinds-of-copilot", kind)))).StatusCode);
        Assert.False(await Sees(all, customer.Id));
        Assert.True(await Sees(all, free.Id));

        // A form without the addresses, as an older page sends it, leaves them as they are.
        Assert.Equal(HttpStatusCode.SeeOther, (await Send(server, WebViewChangeTests.Form())).StatusCode);
        Assert.False(await Sees(all, customer.Id));
        Assert.True(await Sees(copilot, customer.Id));

        var bad = await Send(server, Form(("new-application", "Co Pilot")));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("where at most 40 lowercase letters, digits and hyphens belong", await bad.Content.ReadAsStringAsync(Cancel));

        // A removed application's address answers no more, also to a client that is connected already.
        Assert.Equal(HttpStatusCode.SeeOther, (await Send(server, Form(("mcp-all", "yes"), ("remove-application", "copilot")))).StatusCode);
        await Assert.ThrowsAnyAsync<Exception>(() => copilot.CallAsync("read", new() { ["id"] = free.Id }));
    }

    [Fact]
    public async Task What_the_addresses_show_survives_a_restart_and_a_fault_in_the_settings()
    {
        string statement;
        await using (var server = await ServerProcess.StartAsync(store.Folder))
        {
            await using var all = await McpCalls.ConnectAsync(server);
            var writer = new Writer(all, store.Folder);
            await Kind(writer, "customer-data");
            statement = (await writer.Statement("Unjudged.")).Id;
            await Send(server, [.. WebViewChangeTests.Form(), new("access", "shown"), new("new-application", "copilot")]);
        }
        string settings = File.ReadAllText(Path.Combine(store.Folder, "settings.yaml"));
        foreach (string fault in new[] { "", "upload-mb: many\n", "\tno yaml: [\n", DamagedYamlTests.OpenBracket, DamagedYamlTests.StrayAlias })
        {
            store.Write("settings.yaml", fault.StartsWith("upload", StringComparison.Ordinal) ? settings.Replace("upload-mb: 12\n", fault) : settings + fault);
            await using var server = await ServerProcess.StartAsync(store.Folder);
            await using var all = await McpCalls.ConnectAsync(server);
            Assert.False(await Sees(all, statement), $"With the fault \"{fault}\", /mcp shows what nobody classified.");
        }
    }

    [Fact]
    public async Task Without_kinds_of_protection_nothing_asks_for_a_classification()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);

        string created = await writer.Write("write_statement", new() { ["text"] = "One." });
        string id = McpCalls.Id(created);

        Assert.DoesNotContain("lassif", created);
        Assert.DoesNotContain("unclassified", await client.AnswerAsync("waiting_work", new()));
        Assert.DoesNotContain("Protection", await writer.Full(id));
        Assert.DoesNotContain("protection:", writer.File($"statements/{id}.md"));
        Assert.StartsWith("The store has no kinds of protection", await writer.Refused("classify", new() { ["entries"] = new[] { id }, ["applies"] = Array.Empty<string>() }));
    }

    [Fact]
    public async Task Unclassified_entries_are_waiting_work_and_are_classified_many_at_once()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        var origin = await writer.Origin("A customer");
        var source = await writer.Reference("List", origin.Id);
        var topic = await writer.Tag("shipping");
        var (page, sections) = await writer.Page("Shipping", "Delays");
        var placed = await writer.Statement("One.", section: sections["Delays"]);
        var tagged = await writer.Statement("Two.", tags: [topic.Id]);
        var alone = await writer.Statement("Three.");

        string kind = await writer.Write("write_tag", new() { ["name"] = "customer-data", ["description"] = "Names of customers.", ["protects"] = true });

        Assert.Contains("\nIt is open for 4 entries, ", kind);
        Assert.Contains(", unclassified 4, ", await client.AnswerAsync("waiting_work", new()));
        string work = await client.AnswerAsync("waiting_work", new() { ["work"] = "unclassified" });
        Assert.StartsWith("4 entries not classified for every kind of protection, ", work);
        Assert.Contains($"\n- {placed.Id} open for customer-data\n  One.", work);
        Assert.Contains($"\n- {source.Id} List, a reference, open for customer-data", work);

        string answer = await writer.Write("classify", new() { ["entries"] = new[] { page, topic.Id, origin.Id }, ["applies"] = new[] { "customer-data" } });
        Assert.StartsWith("3 entries classified: customer-data applies\nChange ", answer);
        Assert.Contains(", unclassified 1, ", await client.AnswerAsync("waiting_work", new()));
        // The word all fills what is open and leaves what was judged.
        Assert.StartsWith("1 entry classified: no kind judged applies; 3 had an answer already\n", await writer.Write("classify", new() { ["entries"] = new[] { "all" }, ["applies"] = Array.Empty<string>() }));
        Assert.Matches(@"\nProtection: customer-data applies \(claude-opus-5-5, ", await writer.Full(placed.Id));
        Assert.Matches(@"\nProtection: customer-data does not apply \(claude-opus-5-5, ", await writer.Full(alone.Id));
        Assert.Contains("3 references to customer-data", await client.AnswerAsync("references", new() { ["id"] = McpCalls.Id(kind) }));
        // A change of a classification is one change, which can be taken back.
        await writer.Write("take_back", new() { ["change"] = Writer.ChangeOf(answer) });
        Assert.Contains(", unclassified 3, ", await client.AnswerAsync("waiting_work", new()));
    }

    [Fact]
    public async Task A_kind_added_later_hides_older_entries_from_those_not_admitted_until_it_is_judged()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string customers = await Kind(writer, "customer-data");
        var free = await writer.Statement("Free.");
        var customer = await writer.Statement("Customer.");
        await Classify(writer, [free.Id], []);
        await Classify(writer, [customer.Id], [customers]);
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        Assert.True(await Sees(copilot, free.Id));

        string health = await Kind(writer, "health-data");
        await Admit(server, "doctor", health);
        await using var doctor = await McpCalls.ConnectAsync(server, address: "/mcp/doctor");

        Assert.False(await Sees(copilot, free.Id));
        Assert.True(await Sees(doctor, free.Id));
        Assert.False(await Sees(doctor, customer.Id));
        Assert.Matches(@"\nProtection: customer-data applies \(.*\); health-data open\n", await writer.Full(customer.Id));

        await Classify(writer, [free.Id, customer.Id], [], ["health-data"]);

        Assert.True(await Sees(copilot, free.Id));
        Assert.False(await Sees(copilot, customer.Id));
        Assert.Matches(@"\nProtection: customer-data applies \(.*\); health-data does not apply \(", await writer.Full(customer.Id));

        // A description that comes to cover more opens the kind again, one made clearer does not.
        Dictionary<string, object?> Described(string sealedValue, string description, bool? more) => new() { ["id"] = health, ["sealed"] = sealedValue, ["description"] = description, ["covers_more"] = more };
        Assert.Contains("says with covers_more", await writer.Refused("write_tag", Described(await writer.SealedOf(health), "Illnesses.", null)));
        await writer.Write("write_tag", Described(await writer.SealedOf(health), "Illnesses.", false));
        Assert.True(await Sees(copilot, free.Id));
        await writer.Write("write_tag", Described(await writer.SealedOf(health), "Illnesses and sick days.", true));
        Assert.False(await Sees(copilot, free.Id));
        Assert.Contains("health-data open, formerly does not apply", await writer.Full(free.Id));
    }

    [Fact]
    public async Task A_changed_text_is_open_again_and_keeps_its_former_answers_as_a_hint()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string kind = await Kind(writer, "customer-data");
        var statement = await writer.Statement("Free.");
        var source = await writer.Reference("List");
        await Classify(writer, [statement.Id, source.Id], []);
        await Admit(server, "copilot");
        await Admit(server, "office", kind);
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        await using var office = await McpCalls.ConnectAsync(server, address: "/mcp/office");
        Assert.True(await Sees(copilot, statement.Id));

        // An assessment, or a new read of a reference, says nothing on protection and leaves it.
        await writer.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = await writer.SealedOf(statement.Id), ["trust"] = "confirmed" });
        await writer.Write("write_source", new() { ["id"] = source.Id, ["sealed"] = await writer.SealedOf(source.Id), ["fingerprint"] = "sha256:" + new string('3', 64) });
        Assert.True(await Sees(copilot, statement.Id));
        Assert.True(await Sees(copilot, source.Id));

        string changed = await writer.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = await writer.SealedOf(statement.Id), ["text"] = "Ann ordered.", ["trust"] = "probable" });
        await writer.Write("write_source", new() { ["id"] = source.Id, ["sealed"] = await writer.SealedOf(source.Id), ["description"] = "Orders of Ann." });

        Assert.Contains("\nNot classified for customer-data, so applications not admitted to it do not see it; ", changed);
        Assert.False(await Sees(copilot, statement.Id));
        Assert.False(await Sees(copilot, source.Id));
        Assert.True(await Sees(office, statement.Id));
        Assert.Contains("\nProtection: customer-data open, formerly does not apply (", await writer.Full(statement.Id));
        Assert.Contains("\n    applies: false\n    outdated: true\n", writer.File($"statements/{statement.Id}.md"));

        await writer.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = await writer.SealedOf(statement.Id), ["protection"] = new[] { "customer-data" } });
        Assert.False(await Sees(copilot, statement.Id));
        Assert.True(await Sees(office, statement.Id));
    }

    [Fact]
    public async Task A_text_judged_wrongly_at_first_does_not_come_back_through_the_journal()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await Kind(writer, "customer-data");
        string id = McpCalls.Id(await writer.Write("write_statement", new() { ["text"] = $"{Marker} ordered.", ["protection"] = Array.Empty<string>() }));
        await Classify(writer, [id], ["customer-data"]);
        await writer.Write("write_statement", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["text"] = "Someone ordered.", ["protection"] = Array.Empty<string>() });
        await writer.Write("write_statement", new() { ["id"] = id, ["sealed"] = await writer.SealedOf(id), ["text"] = "Somebody ordered.", ["protection"] = Array.Empty<string>() });
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        Assert.True(await Sees(copilot, id));

        var changes = Regex.Matches(await copilot.AnswerAsync("journal", new() { ["entry"] = id }), $@"(?m)^({Writer.Change}) ").Select(match => match.Groups[1].Value).ToList();
        Assert.Equal(4, changes.Count);
        var shown = new List<string>();
        foreach (string change in changes)
            shown.Add(await copilot.AnswerAsync("journal", new() { ["change"] = change }));

        Assert.Contains("\"Someone ordered.\" → \"Somebody ordered.\"", shown[0]);
        Assert.All(shown.Skip(1), answer => Assert.Contains($"{id}: what it held then or later is {Hidden}", answer));
        Assert.All(shown, answer => Assert.DoesNotContain(Marker, answer));
    }

    [Fact]
    public async Task A_reading_text_that_restates_what_a_statement_said_before_stays_hidden()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await Kind(writer, "customer-data");
        var (_, sections) = await writer.Page("Shipping", "Delays");
        var statement = await writer.Statement($"{Marker} ordered.", section: sections["Delays"]);
        string text = McpCalls.Id(await writer.Write("write_text", new() { ["of"] = sections["Delays"], ["text"] = $"{Marker} ordered [{statement.Id}]." }));
        await writer.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = await writer.SealedOf(statement.Id), ["text"] = "Someone ordered.", ["protection"] = Array.Empty<string>() });
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");

        Assert.True(await Sees(copilot, statement.Id));
        Assert.Contains(Marker, await writer.Full(text));
        Assert.DoesNotContain(Marker, (await copilot.CallAsync("read", new() { ["id"] = text, ["full"] = true })).Text);
    }

    [Fact]
    public async Task A_merge_that_would_change_a_hidden_entry_is_refused_and_leaves_its_file()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await Kind(writer, "customer-data");
        var one = await writer.Statement("One.");
        var two = await writer.Statement("Two.");
        var secret = await writer.Statement($"{Marker} rests on one.", [Writer.Supports(one.Id, one.Sealed)]);
        await Classify(writer, [one.Id, two.Id], []);
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        var apart = new Writer(copilot, store.Folder);
        string before = writer.File($"statements/{secret.Id}.md");

        string refusal = await apart.Refused("delete", new() { ["id"] = one.Id, ["sealed"] = await apart.SealedOf(one.Id), ["replacement"] = two.Id });

        Assert.Contains($"{secret.Id} is protected and not shown to this application", refusal);
        Assert.Equal(before, writer.File($"statements/{secret.Id}.md"));
        Assert.True(writer.Exists($"statements/{one.Id}.md"));
    }

    [Fact]
    public async Task A_faulty_entry_and_a_faulty_kind_hide_rather_than_show()
    {
        store.Write("statements/stm-00000001.md", $"---\nversion: 1\nwritten: {TestStore.Judged()}\n---\n");
        store.Write("statements/stm-00000002.md", $"---\nversion: 1\nwritten: {TestStore.Judged()}\nprotection:\n  - id: tag-00000001\n    applies: false\n    judged: {TestStore.Judged()}\n---\nFree of {Marker}.\n");
        store.Write("statements/stm-00000003.md", $"---\nversion: {Marker}\n---\n{Marker}\n");
        store.Write("tags/tag-00000001.md", $"---\nname: customer-data\ndescribed: {TestStore.Judged()}\nprotects: {TestStore.Judged()}\n---\nCustomers.\n");
        store.Write("tags/tag-00000002.md", $"---\nname: health-data\ndescribed: {TestStore.Judged()}\nprotects: broken\n---\nHealth.\n");
        store.Write("settings.yaml", "access:\n  applications:\n    copilot: []\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");

        Assert.True(await Sees(all, "stm-00000002"));
        Assert.False(await Sees(copilot, "stm-00000002"));
        Assert.False(await Sees(copilot, "stm-00000003"));
        Assert.Contains(Marker, await all.AnswerAsync("waiting_work", new() { ["work"] = "report" }));
        Assert.DoesNotContain(Marker, await copilot.AnswerAsync("waiting_work", new() { ["work"] = "report" }));
    }

    [Theory]
    [InlineData("protects: broken\n")]
    [InlineData("protect: true\n")]
    public async Task A_faulty_kind_cannot_be_deleted_and_is_repaired_only_with_a_word_on_what_it_is(string fault)
    {
        string judged = TestStore.Judged();
        store.Write("statements/stm-00000001.md", $"---\nversion: 1\nwritten: {judged}\nprotection:\n  - id: tag-00000001\n    applies: true\n    judged: {judged}\n---\n{Marker} ordered.\n");
        store.Write("tags/tag-00000001.md", $"---\nname: customer-data\ndescribed: {judged}\n{fault}---\nCustomers.\n");
        store.Write("settings.yaml", "access:\n  applications:\n    copilot: []\n    office: [tag-00000001]\n");
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        var writer = new Writer(all, store.Folder);
        const string Tag = "tag-00000001";

        Assert.False(await Sees(copilot, "stm-00000001"));
        Assert.Contains("may be a kind of protection", await writer.Refused("delete", new() { ["id"] = Tag, ["sealed"] = await writer.SealedOf(Tag) }));
        Assert.Contains("says with protects whether it is one", await writer.Refused("write_tag", new() { ["id"] = Tag, ["sealed"] = await writer.SealedOf(Tag), ["name"] = "customer-data", ["description"] = "Customers." }));

        // A save of the settings meanwhile keeps what admitted an application to the kind.
        List<KeyValuePair<string, string>> form = [.. WebViewChangeTests.Form(), new("access", "shown"), new("mcp-all", "yes"), new("application", "copilot"), new("application", "office")];
        Assert.Equal(HttpStatusCode.SeeOther, (await Send(server, form)).StatusCode);
        Assert.Contains($"\"office\": [{Tag}]", writer.File("settings.yaml"));

        await writer.Write("write_tag", new() { ["id"] = Tag, ["sealed"] = await writer.SealedOf(Tag), ["name"] = "customer-data", ["description"] = "Customers.", ["protects"] = true });
        Assert.False(await Sees(copilot, "stm-00000001"));
        await using var office = await McpCalls.ConnectAsync(server, address: "/mcp/office");
        Assert.True(await Sees(office, "stm-00000001"));
    }

    [Fact]
    public async Task A_settings_file_that_leaves_open_what_it_restricts_opens_no_address()
    {
        string judged = TestStore.Judged();
        store.Write("statements/stm-00000001.md", $"---\nversion: 1\nwritten: {judged}\n---\n{Marker} ordered.\n");
        async Task<bool> Shows()
        {
            await using var server = await ServerProcess.StartAsync(store.Folder);
            await using var client = await McpCalls.ConnectAsync(server);
            return await Sees(client, "stm-00000001");
        }
        void InUtf16() => File.WriteAllText(Path.Combine(store.Folder, "settings.yaml"), "access:\n  mcp: []\n", System.Text.Encoding.Unicode);

        // A store without kinds of protection has nothing to hide, whatever its settings file holds.
        InUtf16();
        Assert.True(await Shows());

        store.Write("tags/tag-00000001.md", $"---\nname: customer-data\ndescribed: {judged}\nprotects: {judged}\n---\nCustomers.\n");
        Assert.False(await Shows());
        store.Write("settings.yaml", "acces:\n  mcp: []\n");
        Assert.False(await Shows());
        // A fault in a file that plainly restricts nothing leaves /mcp open.
        store.Write("settings.yaml", "# access\nupload-mb: many\nobservation:\n  entries: 5\n");
        Assert.True(await Shows());
        store.Write("settings.yaml", Regex.Replace(File.ReadAllText(Path.Combine(store.Folder, "settings.yaml")), "^", " ", RegexOptions.Multiline) + "ages: # days\n  fast: 30 # {access: none}\n");
        Assert.True(await Shows());
        store.Write("settings.yaml", "# upload-mb: 12\n");
        Assert.True(await Shows());
    }

    [Theory]
    [InlineData(" access:\n   mcp: []\n upload-mb: many\n")]
    [InlineData("ages:\n  fast: 30\n  access:\n    mcp: []\n")]
    [InlineData("upload-mb: 12\n  access:\n    mcp: []\n")]
    [InlineData("ages:\n  slow: 365\n  mcp: []\n")]
    [InlineData("upload-mb: |\n  12\n  access:\n    mcp: []\n")]
    [InlineData("ages: {fast: 30, access: {mcp: []}}\n")]
    [InlineData("access:\n  applications:\n    copilot: []\nmcp: []\n")]
    [InlineData("upload-mb: many\raccess:\r  mcp: []\r")]
    [InlineData("upload-mb: 12\n---\naccess:\n  mcp: []\n")]
    [InlineData("upload-mb: 12\n...\naccess:\n  mcp: []\n")]
    [InlineData("\0\0\0\0\0\0\0\0")]
    [InlineData("upload-mb: 12\n\0\0\0\0")]
    [InlineData("upload-mb: many\nages:\n  slow: 365\0\0\0\0")]
    [InlineData("upload-mb: 12\n# What each address\0\0\0\0")]
    [InlineData("")]
    [InlineData(" \n\n")]
    public async Task A_damaged_settings_file_that_may_have_held_a_restriction_is_reported_and_opens_nothing(string damaged)
    {
        string judged = TestStore.Judged();
        store.Write("statements/stm-00000001.md", $"---\nversion: 1\nwritten: {judged}\n---\n{Marker} ordered.\n")
            .Write("tags/tag-00000001.md", $"---\nname: customer-data\ndescribed: {judged}\nprotects: {judged}\n---\nCustomers.\n")
            .Write("settings.yaml", damaged);

        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);

        Assert.False(await Sees(client, "stm-00000001"));
        Assert.Contains("Reported on settings.yaml: ", server.Log);
        Assert.DoesNotContain('\0', await client.AnswerAsync("waiting_work", new() { ["work"] = "report" }));
    }

    [Fact]
    public async Task An_application_keeps_its_address_where_a_fault_leaves_open_what_the_common_one_shows()
    {
        string judged = TestStore.Judged();
        store.Write("statements/stm-00000001.md", $"---\nversion: 1\nwritten: {judged}\n---\n{Marker} ordered.\n")
            .Write("tags/tag-00000001.md", $"---\nname: customer-data\ndescribed: {judged}\nprotects: {judged}\n---\nCustomers.\n")
            .Write("settings.yaml", "access:\n  applications:\n    office: [tag-00000001]\nmcp: []\n");

        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        await using var office = await McpCalls.ConnectAsync(server, address: "/mcp/office");

        Assert.False(await Sees(all, "stm-00000001"));
        Assert.Contains(" What /mcp may show cannot be read", server.Log);
        Assert.Contains("office", await office.AnswerAsync("read", new() { ["id"] = "settings" }));
        Assert.Equal(HttpStatusCode.SeeOther, (await Send(server, WebViewChangeTests.Form())).StatusCode);
        Assert.EndsWith("\naccess:\n  mcp: []\n  applications:\n    \"office\": [tag-00000001]\n", File.ReadAllText(Path.Combine(store.Folder, "settings.yaml")));
    }

    [Fact]
    public async Task Saving_the_settings_after_a_fault_hides_nothing_in_a_store_without_kinds_of_protection()
    {
        store.Statement("stm-a1b2c3d4", "A store without kinds has nothing to hide.").Write("settings.yaml", "");

        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        string page = await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/settings", Cancel);

        Assert.Contains("name=\"mcp-all\" value=\"yes\" checked", page);
        Assert.Equal(HttpStatusCode.SeeOther, (await Send(server, WebViewChangeTests.Form())).StatusCode);
        Assert.DoesNotContain("access:", File.ReadAllText(Path.Combine(store.Folder, "settings.yaml")));
        Assert.True(await Sees(client, "stm-a1b2c3d4"));
    }

    [Fact]
    public async Task A_tag_that_a_hidden_statement_carries_is_neither_deleted_nor_made_a_kind()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await Kind(writer, "customer-data");
        var topic = await writer.Tag("shipping");
        var secret = await writer.Statement($"{Marker} ordered.", tags: [topic.Id]);
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        var apart = new Writer(copilot, store.Folder);

        Assert.Contains($"1 entry refers to it: {secret.Id}", await apart.Refused("delete", new() { ["id"] = topic.Id, ["sealed"] = topic.Sealed }));
        Assert.Contains("1 entry carries", await apart.Refused("write_tag", new() { ["id"] = topic.Id, ["sealed"] = topic.Sealed, ["protects"] = true }));
    }

    [Fact]
    public async Task A_kind_merged_into_another_shows_nothing_it_hid_before_and_opens_no_address()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string customers = await Kind(writer, "customer-data"), clients = await Kind(writer, "client-data");
        var statement = await writer.Statement($"{Marker} ordered.");
        await Classify(writer, [statement.Id], [clients]);
        await writer.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = await writer.SealedOf(statement.Id), ["text"] = "Someone ordered.", ["protection"] = Array.Empty<string>() });
        string cleaning = await Newest(all, statement.Id);
        Dictionary<string, object?> Merge(string sealedValue) => new() { ["id"] = clients, ["sealed"] = sealedValue, ["replacement"] = customers };

        await Admit(server, "office", customers);
        Assert.Contains("/mcp/office is admitted to customer-data and not to client-data", await writer.Refused("delete", Merge(await writer.SealedOf(clients))));
        await Send(server, [.. WebViewChangeTests.Form(), new("access", "shown"), new("mcp-all", "yes"), new("application", "office"), new("remove-application", "office"), new("new-application", "copilot")]);
        await writer.Write("delete", Merge(await writer.SealedOf(clients)));

        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        Assert.True(await Sees(copilot, statement.Id));
        Assert.DoesNotContain(Marker, await copilot.AnswerAsync("journal", new() { ["change"] = cleaning }));
        // Taken back, the former text is open for the kind that is left, though it was judged for it once.
        await writer.Write("take_back", new() { ["change"] = cleaning });
        Assert.Contains(Marker, await writer.Read(statement.Id));
        Assert.False(await Sees(copilot, statement.Id));
    }

    /// <summary>The name of the newest change of an entry.</summary>
    static async Task<string> Newest(McpClient client, string id) =>
        Regex.Match(await client.AnswerAsync("journal", new() { ["entry"] = id }), $@"(?m)^({Writer.Change}) ").Groups[1].Value;

    [Fact]
    public async Task The_journal_gives_no_title_of_a_deleted_source_that_was_hidden_in_the_end()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string kind = await Kind(writer, "customer-data");
        string source = McpCalls.Id(await writer.Write("write_source", new() { ["title"] = $"Mail from {Marker}", ["location"] = "https://example.org/mail", ["protection"] = Array.Empty<string>() }));
        await Classify(writer, [source], [kind]);
        await writer.Write("delete", new() { ["id"] = source, ["sealed"] = await writer.SealedOf(source) });
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");

        Assert.Contains(Marker, await all.AnswerAsync("journal", new()));
        string listed = await copilot.AnswerAsync("journal", new());
        Assert.DoesNotContain(Marker, listed);
        Assert.Contains($"{source} deleted", listed);
    }

    [Fact]
    public async Task A_journal_entry_that_cannot_be_read_keeps_what_came_before_it_hidden()
    {
        string created, newest;
        await using (var server = await ServerProcess.StartAsync(store.Folder))
        {
            await using var all = await McpCalls.ConnectAsync(server);
            var writer = new Writer(all, store.Folder);
            await Kind(writer, "customer-data");
            created = await Newest(all, McpCalls.Id(await writer.Write("write_statement", new() { ["text"] = "One.", ["protection"] = Array.Empty<string>() })));
            await Admit(server, "copilot");
            await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
            Assert.Contains("One.", await copilot.AnswerAsync("journal", new() { ["change"] = created }));
            newest = Directory.EnumerateFiles(Path.Combine(store.Folder, "journal"), "*.md", SearchOption.AllDirectories).Max(StringComparer.Ordinal)!;
        }
        File.WriteAllText(newest, "---\nbroken\n");

        await using var again = await ServerProcess.StartAsync(store.Folder);
        await using var later = await McpCalls.ConnectAsync(again, address: "/mcp/copilot");
        string shown = await later.AnswerAsync("journal", new() { ["change"] = created });
        Assert.Contains(Hidden, shown);
        Assert.DoesNotContain("One.", shown);
    }

    [Fact]
    public async Task A_search_narrowed_by_a_kind_weighs_what_was_judged_for_it()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string kind = await Kind(writer, "customer-data");
        var applies = await writer.Statement("Order one.");
        var not = await writer.Statement("Order two.");
        await writer.Statement("Order three.");
        await Classify(writer, [applies.Id], [kind]);
        await Classify(writer, [not.Id], []);

        Assert.Equal($"1 hit\nStatement ({applies.Id}): Order one.", await client.AnswerAsync("search", new() { ["words"] = "order", ["tag"] = "customer-data" }));
        Assert.Equal($"1 hit\nStatement ({not.Id}): Order two.", await client.AnswerAsync("search", new() { ["words"] = "order", ["without_tag"] = "customer-data" }));

        // Once a plain tag again, the kind's answers are no tag of the statement, so a merge leaves it alone.
        await writer.Write("write_tag", new() { ["id"] = kind, ["sealed"] = await writer.SealedOf(kind), ["protects"] = false });
        var topic = await writer.Tag("orders");
        Assert.Contains("nothing carried it", await writer.Write("delete", new() { ["id"] = kind, ["sealed"] = await writer.SealedOf(kind), ["replacement"] = topic.Id }));
    }

    [Fact]
    public async Task An_answer_given_for_another_text_never_counts_again()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        string kind = await Kind(writer, "customer-data");
        var statement = await writer.Statement("Free.");
        await Classify(writer, [statement.Id], []);
        await writer.Write("write_tag", new() { ["id"] = kind, ["sealed"] = await writer.SealedOf(kind), ["protects"] = false });
        string lifting = await Newest(all, kind);
        await writer.Write("write_statement", new() { ["id"] = statement.Id, ["sealed"] = await writer.SealedOf(statement.Id), ["text"] = $"{Marker} ordered.", ["protection"] = Array.Empty<string>() });

        await writer.Write("take_back", new() { ["change"] = lifting });

        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        Assert.False(await Sees(copilot, statement.Id));
        Assert.Contains("customer-data open, formerly does not apply", await writer.Full(statement.Id));
    }

    [Fact]
    public async Task A_file_recorded_only_in_hidden_parts_is_known_and_a_gap_counts_as_no_read()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await Kind(writer, "customer-data");
        await writer.Write("write_source", new() { ["title"] = "Part", ["location"] = "C:/Game/Game.dll#Pawn", ["fingerprint"] = "sha256:" + new string('1', 64) });
        var (_, sections) = await writer.Page("Shipping", "Delays");
        var secret = await writer.Statement("Two.", section: sections["Delays"]);
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        var apart = new Writer(copilot, store.Folder);

        string answer = await apart.Write("check_references", new() { ["references"] = new[] { new Dictionary<string, object?> { ["location"] = "C:/Game/Game.dll", ["fingerprint"] = "sha256:" + new string('2', 64) } } });
        Assert.Contains("1 location of protected references", answer);
        Assert.DoesNotContain("No reference of the store", answer);

        await apart.Read(sections["Delays"]);
        Assert.Contains("Reads since its last assessment: 0", await writer.Full(secret.Id));
    }

    [Fact]
    public async Task An_application_that_does_not_see_all_parts_of_a_file_cannot_end_their_wait()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await Kind(writer, "customer-data");
        static Dictionary<string, object?> Read(char digit) => new() { ["references"] = new[] { new Dictionary<string, object?> { ["location"] = "C:/Game/Game.dll", ["fingerprint"] = "sha256:" + new string(digit, 64) } } };
        static Dictionary<string, object?> Compared() => new() { ["parts_compared"] = new[] { "C:/Game/Game.dll" } };
        async Task<string> Source(string location, bool applies) => McpCalls.Id(await writer.Write("write_source", new()
        {
            ["title"] = location, ["location"] = location, ["fingerprint"] = "sha256:" + new string('1', 64), ["protection"] = applies ? new[] { "customer-data" } : Array.Empty<string>(),
        }));
        string whole = await Source("C:/Game/Game.dll", false);
        await Source("C:/Game/Game.dll#Pawn", false);
        await Source("C:/Game/Game.dll#Secret", true);
        await Admit(server, "copilot");
        await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");
        var apart = new Writer(copilot, store.Folder);

        Assert.Contains("C:/Game/Game.dll with 1 part\n", await apart.Write("check_references", Read('2')));
        Assert.Contains("Parts still wait, since this application does not see all of them", await apart.Write("check_references", Compared()));
        Assert.Contains("parts-open-since: ", writer.File($"sources/{whole}.md"));
        Assert.Contains("C:/Game/Game.dll with 2 parts\n", await writer.Write("check_references", Read('2')));
        Assert.Contains("Parts compared, so they no longer wait: C:/Game/Game.dll", await writer.Write("check_references", Compared()));
        Assert.DoesNotContain("parts-open-since: ", writer.File($"sources/{whole}.md"));
    }

    [Fact]
    public async Task A_file_that_a_hidden_reference_names_is_compared_only_for_an_address_that_shows_it()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var all = await McpCalls.ConnectAsync(server);
        var writer = new Writer(all, store.Folder);
        await Kind(writer, "customer-data");
        string files = Directory.CreateTempSubdirectory("mcdarg-files-").FullName;
        try
        {
            string file = Path.Combine(files, $"{Marker}.txt");
            await File.WriteAllTextAsync(file, "One.", Cancel);
            string hidden = McpCalls.Id(await writer.Write("write_source", new() { ["title"] = Marker, ["location"] = file, ["fingerprint"] = "sha256:" + new string('1', 64) }));
            await Admit(server, "copilot");
            await using var copilot = await McpCalls.ConnectAsync(server, address: "/mcp/copilot");

            Assert.Equal($"No reference of the store names a file below {files}, so nothing was compared.\n"
                + "1 location of protected references, which this application does not see and so cannot report; report them from an application that sees them",
                await new Writer(copilot, store.Folder).Write("check_references", new() { ["folder"] = files }));
            Assert.Contains("version: 1", writer.File($"sources/{hidden}.md"));
            Assert.Contains($"Changed: {hidden} {Marker}.txt now version 2", await writer.Write("check_references", new() { ["folder"] = files }));
        }
        finally
        {
            Directory.Delete(files, recursive: true);
        }
    }

    [Fact]
    public async Task A_kind_of_protection_is_no_tag_for_a_topic_and_goes_only_once_it_protects_nothing()
    {
        await using var server = await ServerProcess.StartAsync(store.Folder);
        await using var client = await McpCalls.ConnectAsync(server);
        var writer = new Writer(client, store.Folder);
        string customers = await Kind(writer, "customer-data"), clients = await Kind(writer, "client-data");
        var topic = await writer.Tag("shipping");
        var one = await writer.Statement("One.", tags: [topic.Id]);
        var two = await writer.Statement("Two.");
        var three = await writer.Statement("Three.");
        await Classify(writer, [one.Id], [clients]);
        await Classify(writer, [two.Id], []);
        await Classify(writer, [three.Id], [], [customers]);

        Assert.Contains("which is a kind of protection and no tag for a topic", await writer.Refused("write_statement", new() { ["text"] = "Four.", ["tags"] = new[] { "customer-data" } }));
        Assert.Contains("which is a tag and no kind of protection", await writer.Refused("write_statement", new() { ["text"] = "Four.", ["protection"] = new[] { "shipping" } }));
        Assert.Contains("1 entry carries", await writer.Refused("write_tag", new() { ["id"] = topic.Id, ["sealed"] = topic.Sealed, ["protects"] = true }));
        Assert.Contains("deleting it would show what it hides", await writer.Refused("delete", new() { ["id"] = clients, ["sealed"] = await writer.SealedOf(clients) }));
        Assert.Contains("only one is a kind of protection", await writer.Refused("delete", new() { ["id"] = clients, ["sealed"] = await writer.SealedOf(clients), ["replacement"] = topic.Id }));

        string merged = await writer.Write("delete", new() { ["id"] = clients, ["sealed"] = await writer.SealedOf(clients), ["replacement"] = customers });

        Assert.Contains("it applies to 1 entry now", merged);
        Assert.Contains("\nProtection: customer-data applies (", await writer.Full(one.Id));
        Assert.Contains("\nProtection: customer-data does not apply (", await writer.Full(two.Id));
        Assert.Contains("\nProtection: customer-data open", await writer.Full(three.Id));

        await writer.Write("write_tag", new() { ["id"] = customers, ["sealed"] = await writer.SealedOf(customers), ["protects"] = false });
        await writer.Write("delete", new() { ["id"] = customers, ["sealed"] = await writer.SealedOf(customers) });
        Assert.DoesNotContain("Protection", await writer.Full(one.Id));
    }
}
