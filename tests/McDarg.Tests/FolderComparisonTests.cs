using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>The tool check_references with a folder alone, whose files the server reads and compares itself.</summary>
public sealed class FolderComparisonTests : IAsyncLifetime
{
    const string InParts = "Recorded in parts, which only your tool can compare; report each part that changed, went or came back at its own location, the file's, then # and the part's name: ";

    static readonly HttpClient Http = new();

    readonly TestStore folder = new();
    readonly string files = Directory.CreateTempSubdirectory("mcdarg-files-").FullName;
    ServerProcess server = null!;
    Writer store = null!;

    public async ValueTask InitializeAsync()
    {
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
    }

    public async ValueTask DisposeAsync()
    {
        await store.Client.DisposeAsync();
        await server.DisposeAsync();
        folder.Dispose();
        if (Directory.Exists(files))
            Directory.Delete(files, recursive: true);
    }

    static string Print(string text) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>The line on the references for which there is nothing to compare.</summary>
    static string Nothing(string references) => $"\nNothing to compare for {references} at a folder, a pattern or a file in a commit";

    /// <summary>A path below the test's folder, with the separators of the system the test runs on.</summary>
    string At(string path) => Path.Combine([files, .. path.Split('/')]);

    void Put(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(At(path))!);
        File.WriteAllBytes(At(path), Encoding.UTF8.GetBytes(text));
    }

    /// <summary>Records a reference to a file, or to a part of one, as it was read with <paramref name="text"/>.</summary>
    async Task<string> Reference(string path, string? text) =>
        McpCalls.Id(await store.Write("write_source", new() { ["title"] = path, ["location"] = At(path), ["fingerprint"] = text is null ? null : Print(text) }));

    async Task<string> Recorded(string path, string text)
    {
        Put(path, text);
        return await Reference(path, text);
    }

    Task<string> Compare(string path) => store.Write("check_references", new() { ["folder"] = path });

    async Task<string> StatementOn(string text, string source) =>
        (await store.Statement(text, [Writer.Supports(source, await store.SealedOf(source))])).Id;

    Task<string> Marked() => store.Client.AnswerAsync("waiting_work", new() { ["work"] = "marked" });

    /// <summary>The line on the changed files whose parts wait, with each time left out.</summary>
    string Waiting(params string[] paths) => "\nNamed by every comparison until parts_compared names the file: " + string.Join(", ", paths.Select(path => $"{At(path)} since TIME"));

    static string Timeless(string answer) => Regex.Replace(answer, @"since \d{4}-\d\d-\d\dT\d\d:\d\dZ", "since TIME");

    Dictionary<string, object?> Read(string path, string text) => new() { ["location"] = At(path), ["fingerprint"] = Print(text) };

    async Task<string> Report(object? reads, params string[] compared)
    {
        var arguments = new Dictionary<string, object?>();
        if (reads is not null)
            arguments["references"] = reads;
        if (compared.Length > 0)
            arguments["parts_compared"] = compared.Select(At).ToArray();
        return Timeless(await store.Write("check_references", arguments));
    }

    bool Waits(string id) => store.File($"sources/{id}.md").Contains("parts-open-since: ");

    static string InOrder(params string[] ids) => string.Join(", ", ids.Order(StringComparer.Ordinal));

    int JournalEntries() => Directory.EnumerateFiles(Path.Combine(folder.Folder, "journal"), "*", SearchOption.AllDirectories).Count();

    [Fact]
    public async Task A_folder_alone_marks_what_rests_on_its_changed_files_and_records_the_gone_ones()
    {
        string cart = await Recorded("src/Cart.cs", "class Cart {}\n");
        string order = await Recorded("src/Order.cs", "class Order {}\n");
        string old = await Recorded("src/Old.cs", "class Old {}\n");
        await Recorded("src/sub/Price.cs", "class Price {}\n");
        // A folder whose name only begins like the one compared lies beside it, not below it.
        string other = await Recorded("src2/Other.cs", "class Other {}\n");
        await store.Reference("A web page");
        await store.TextCopy("A mail", "The order arrived.");
        // A file in a commit never named one on the disk, and on Windows neither did a pattern, so none is gone.
        string pattern = await Reference(OperatingSystem.IsWindows() ? "src/*.cs" : "src/sub@4f2a91c:Price.cs", "all of them");
        string inCommit = await Reference("src@4f2a91c:Cart.cs", "class Cart {}\n");
        string onCart = await StatementOn("A cart holds at most 100 items.", cart);
        string onOrder = await StatementOn("An order holds one cart.", order);
        string onOld = await StatementOn("Old orders are kept for ten years.", old);
        string onOther = await StatementOn("Other holds nothing.", other);
        Put("src/Order.cs", "class Order { int id; }\n");
        Put("src2/Other.cs", "class Other { int id; }\n");
        File.Delete(At("src/Old.cs"));

        Assert.Equal($"4 locations checked below {At("src")}: 2 references unchanged, 1 changed, 1 recorded missing.\n"
            + $"Changed: {order} Order.cs now version 2\n"
            + $"Recorded missing: {old} Old.cs{Nothing("1 reference")}\n"
            + $"2 statements marked for a check: {InOrder(onOrder, onOld)}",
            await Compare(At("src")));
        Assert.Contains($"fingerprint: {Print("class Order { int id; }\n")}", store.File($"sources/{order}.md"));
        Assert.Contains("missing-since: ", store.File($"sources/{old}.md"));
        Assert.Contains("version: 1", store.File($"sources/{other}.md"));
        string marked = await Marked();
        Assert.DoesNotContain(onCart, marked);
        Assert.DoesNotContain(onOther, marked);

        // A comparison that finds nothing new writes no journal entry.
        int entries = JournalEntries();
        Assert.Equal($"4 locations checked below {At("src")}: 3 references unchanged, 0 changed, 0 recorded missing, 1 missing already.{Nothing("1 reference")}", await Compare(At("src")));
        Assert.Equal(entries, JournalEntries());

        // A file that is back as it was takes the mark from the statements resting on it.
        Put("src/Old.cs", "class Old {}\n");
        Assert.Equal($"4 locations checked below {At("src")}: 3 references unchanged, 0 changed, 0 recorded missing, 1 found again.{Nothing("1 reference")}", await Compare(At("src")));
        Assert.DoesNotContain(onOld, await Marked());

        // The folder above holds them all.
        Assert.StartsWith($"5 locations checked below {files}: 4 references unchanged, 1 changed, 0 recorded missing.\nChanged: {other} {Path.Combine("src2", "Other.cs")} now version 2{Nothing("2 references")}\n", await Compare(files));
        foreach (string left in new[] { pattern, inCommit })
            Assert.DoesNotContain("missing-since: ", store.File($"sources/{left}.md"));
    }

    [Fact]
    public async Task A_file_that_differs_in_its_line_endings_alone_counts_as_unchanged()
    {
        // The server reads a file in pieces, so line ends lie across the borders of every likely size of a piece.
        var pieces = new StringBuilder();
        foreach (int border in new[] { 4_096, 8_192, 16_384, 32_768, 65_536, 81_920, 131_072, 262_144 })
            pieces.Append('x', border - 1 - pieces.Length).Append("\r\n");
        string longText = pieces.ToString();
        await Recorded("Unix.cs", "a\nb\n");
        await Recorded("Windows.cs", "a\r\nb\r\n");
        await Recorded("Mixed.cs", "a\nb\nc");
        await Recorded("Long.cs", longText.Replace("\r\n", "\n"));
        string changed = await Recorded("Changed.cs", "a\nb\n");
        string returns = await Recorded("Returns.cs", "a\nb\n");
        Put("Unix.cs", "a\r\nb\r\n");
        Put("Windows.cs", "a\nb\n");
        Put("Mixed.cs", "a\r\nb\nc");
        Put("Long.cs", longText);
        Put("Changed.cs", "a\r\nc\r\n");
        // A carriage return that ends no line is a change.
        Put("Returns.cs", "a\nb\r");

        Assert.Equal($"6 locations checked below {files}: 4 references unchanged, 2 changed, 0 recorded missing.\n"
            + $"Changed: {changed} Changed.cs now version 2, {returns} Returns.cs now version 2", await Compare(files));
        Assert.Contains($"fingerprint: {Print("a\r\nc\r\n")}", store.File($"sources/{changed}.md"));
    }

    [Fact]
    public async Task The_parts_of_a_file_wait_for_the_client_when_it_changes_and_go_and_come_back_with_it()
    {
        string whole = await Recorded("Game.dll", "one");
        string pawn = await Reference("Game.dll#Game.Pawn", "pawn");
        string map = await Reference("Game.dll#Game.Map<T>", "map");
        string removed = await Reference("Game.dll#Game.Removed", "removed");
        Put("Data.pak", "data");
        string units = await Reference("Data.pak#units.xml", "units");
        // A file whose own name holds a # is no part.
        await Recorded("C#/Notes.cs", "notes");
        await store.Write("check_references", new() { ["references"] = new[] { new Dictionary<string, object?> { ["location"] = At("Game.dll#Game.Removed"), ["missing"] = true } } });
        string onPawn = await StatementOn("A pawn starts with 100 health.", pawn);

        // A file found unchanged as a whole needs no look at its parts, while nothing tells of a file recorded in parts alone whether it changed.
        Assert.Equal($"3 locations checked below {files}: 2 references unchanged, 0 changed, 0 recorded missing.\n{InParts}Data.pak with 1 part", await Compare(files));

        Put("Game.dll", "two");
        Assert.Equal($"3 locations checked below {files}: 1 reference unchanged, 1 changed, 0 recorded missing.\n"
            + $"Changed: {whole} Game.dll now version 2\n"
            + $"{InParts}Data.pak with 1 part, Game.dll with 2 parts{Waiting("Game.dll")}", Timeless(await Compare(files)));
        Assert.DoesNotContain(onPawn, await Marked());

        File.Delete(At("Game.dll"));
        File.Delete(At("Data.pak"));
        Assert.Equal($"6 locations checked below {files}: 1 reference unchanged, 0 changed, 4 recorded missing, 1 missing already.\n"
            + $"Recorded missing: {units} Data.pak#units.xml, {whole} Game.dll, 2 parts of Game.dll\n"
            + $"1 statement marked for a check: {onPawn}", await Compare(files));
        foreach (string part in new[] { pawn, map, units })
            Assert.Contains("missing-since: ", store.File($"sources/{part}.md"));

        // The parts recorded missing with their file come back with it, but not the one its tool found gone before,
        // and a file recorded in parts alone may have come back as another one.
        Put("Game.dll", "two");
        Put("Data.pak", "other data");
        Assert.Equal($"3 locations checked below {files}: 1 reference unchanged, 0 changed, 0 recorded missing, 3 found again.\n{InParts}Data.pak with 1 part, Game.dll with 2 parts{Waiting("Game.dll")}", Timeless(await Compare(files)));
        foreach (string part in new[] { pawn, map })
            Assert.DoesNotContain("missing-since: ", store.File($"sources/{part}.md"));
        foreach (string part in new[] { removed, units })
            Assert.Contains("missing-since: ", store.File($"sources/{part}.md"));
        Assert.DoesNotContain(onPawn, await Marked());

        // Where the file comes back changed, the parts that went with it wait for the client, also after the next comparison.
        await Report(null, "Game.dll");
        File.Delete(At("Game.dll"));
        await Compare(files);
        Put("Game.dll", "three");
        Assert.Equal($"3 locations checked below {files}: 1 reference unchanged, 1 changed, 0 recorded missing.\n"
            + $"Changed: {whole} Game.dll now version 3\n"
            + $"{InParts}Data.pak with 1 part, Game.dll with 2 parts{Waiting("Game.dll")}", Timeless(await Compare(files)));
        Assert.Equal($"3 locations checked below {files}: 2 references unchanged, 0 changed, 0 recorded missing.\n"
            + $"{InParts}Data.pak with 1 part, Game.dll with 2 parts{Waiting("Game.dll")}", Timeless(await Compare(files)));
    }

    [Fact]
    public async Task The_parts_of_a_changed_file_are_named_by_every_comparison_until_the_client_says_that_they_are_compared()
    {
        string whole = await Recorded("Game.dll", "one");
        string pawn = await Reference("Game.dll#Game.Pawn", "pawn");
        await Reference("Game.dll#Game.Map", "map");
        string onPawn = await StatementOn("A pawn starts with 100 health.", pawn);
        string unchanged = $"1 location checked below {files}: 1 reference unchanged, 0 changed, 0 recorded missing.";
        string named = $"\n{InParts}Game.dll with 2 parts{Waiting("Game.dll")}";
        Assert.Equal(unchanged, await Compare(files));
        Assert.Equal($"1 file named in parts_compared and no new read: 0 references unchanged, 0 changed, 0 recorded missing.\nNo reference that waits for its parts at: {At("Game.dll")}", await Report(null, "Game.dll"));

        Put("Game.dll", "two");
        Assert.EndsWith(named, Timeless(await Compare(files)));
        int entries = JournalEntries();
        Assert.Equal(unchanged + named, Timeless(await Compare(files)));
        Assert.Equal(entries, JournalEntries());

        // Neither a restart nor a report of some parts or of the file itself ends it.
        await store.Client.DisposeAsync();
        await server.DisposeAsync();
        server = await ServerProcess.StartAsync(folder.Folder);
        store = new Writer(await McpCalls.ConnectAsync(server), folder.Folder);
        Assert.Equal(unchanged + named, Timeless(await Compare(files)));
        Assert.Contains("Its parts wait to be compared since ", await store.Full(whole));
        Assert.Contains("<dt>Parts to be compared since</dt>", await Http.GetStringAsync($"http://127.0.0.1:{server.Port}/{whole}", TestContext.Current.CancellationToken));
        Assert.Equal($"1 location checked: 0 references unchanged, 1 changed, 0 recorded missing.\nChanged: {pawn} now version 2{Waiting("Game.dll")}\n1 statement marked for a check: {onPawn}",
            await Report(new[] { Read("Game.dll#Game.Pawn", "pawn 2") }));
        Assert.Contains(Waiting("Game.dll"), await Report(new[] { Read("Game.dll", "two") }));
        Assert.Equal(unchanged + named, Timeless(await Compare(files)));

        Assert.EndsWith($"\nParts compared, so they no longer wait: {At("Game.dll")} at version 2", await Report(null, "Game.dll"));
        Assert.False(Waits(whole));
        Assert.Equal(unchanged, await Compare(files));

        // The next change begins it anew, and a report of all parts in one call ends it as well.
        Put("Game.dll", "three");
        Assert.EndsWith(named, Timeless(await Compare(files)));
        Assert.EndsWith($"\nParts compared, so they no longer wait: {At("Game.dll")} at version 3", await Report(new[] { Read("Game.dll#Game.Pawn", "pawn 2"), Read("Game.dll#Game.Map", "map") }));
        Assert.Equal(unchanged, await Compare(files));
    }

    [Fact]
    public async Task The_parts_wait_as_well_where_a_list_or_write_source_reports_the_change()
    {
        string whole = await Recorded("Game.dll", "one");
        await Reference("Game.dll#Game.Pawn", "pawn");

        Put("Game.dll", "two");
        Assert.EndsWith(Waiting("Game.dll"), await Report(new[] { Read("Game.dll", "two") }));
        Assert.EndsWith($"{InParts}Game.dll with 1 part{Waiting("Game.dll")}", Timeless(await Compare(files)));
        await Report(null, "Game.dll");

        // A list that reports the file with all its parts, or says that they are compared, leaves none waiting.
        await Report(new[] { Read("Game.dll", "three"), Read("Game.dll#Game.Pawn", "pawn") });
        Assert.False(Waits(whole));
        string answer = await Report(new[] { Read("Game.dll", "four") }, "Game.dll");
        Assert.DoesNotContain("parts", answer);
        Assert.False(Waits(whole));

        Put("Game.dll", "five");
        Assert.Contains("\nRecorded in parts, whose fingerprints this read does not give: 1 part. ",
            await store.Write("write_source", new() { ["id"] = whole, ["sealed"] = await store.SealedOf(whole), ["fingerprint"] = Print("five") }));
        Assert.EndsWith($"1 reference unchanged, 0 changed, 0 recorded missing.\n{InParts}Game.dll with 1 part{Waiting("Game.dll")}", Timeless(await Compare(files)));
        // Another change of the source keeps it.
        await store.Write("write_source", new() { ["id"] = whole, ["sealed"] = await store.SealedOf(whole), ["title"] = "The game" });
        Assert.True(Waits(whole));

        // With a list, a relative path stands below folder.
        await store.Write("check_references", new() { ["folder"] = files, ["references"] = new[] { Read("Game.dll#Game.Pawn", "pawn 5") }, ["parts_compared"] = new[] { "Game.dll" } });
        Assert.False(Waits(whole));
        await Reference("Game.dll#Game.Map", "map");
        string lacking = await store.Write("check_references", new() { ["folder"] = files, ["references"] = new[] { Read("Game.dll#Game.Pawn", "pawn 5") }, ["parts_compared"] = new[] { "Game.dll" } });
        // The file's own reference is lacking, but none of the parts said to be compared.
        Assert.Contains($"the list lacks 1 reference; report those that are gone with missing: {whole} ", lacking);
        Assert.StartsWith("Entry 1 of parts_compared holds a line break", await store.Refused("check_references", new() { ["parts_compared"] = new[] { "C:/A.dll\nC:/B.dll" } }));
        Assert.Contains($"\nNo reference of the store at 1 location: {At("Other.dll")}", await Report(null, "Other.dll"));
        Assert.StartsWith("folder alone has McDarg look for changed files, while parts_compared says",
            await store.Refused("check_references", new() { ["folder"] = files, ["parts_compared"] = new[] { At("Game.dll") } }));
    }

    [Fact]
    public async Task The_parts_go_on_waiting_where_the_file_moves_ahead_of_them_or_its_reference_is_merged()
    {
        string whole = await Recorded("v1/Game.dll", "one");
        string pawn = await Reference("v1/Game.dll#Game.Pawn", "pawn");
        Put("v2/Game.dll", "two");
        Assert.Contains("\nRecorded in parts, whose fingerprints this read does not give: 1 part. ", await store.Write("write_source", new()
        {
            ["id"] = whole, ["sealed"] = await store.SealedOf(whole), ["location"] = At("v2/Game.dll"), ["fingerprint"] = Print("two"),
        }));
        Assert.EndsWith($"1 reference unchanged, 0 changed, 0 recorded missing.{Waiting("v2/Game.dll")}", Timeless(await Compare(At("v2"))));
        Assert.True(Waits(whole));
        await store.Write("write_source", new() { ["id"] = pawn, ["sealed"] = await store.SealedOf(pawn), ["location"] = At("v2/Game.dll#Game.Pawn") });
        Assert.Contains("Game.dll with 1 part", await Compare(At("v2")));

        string kept = await Recorded("v3/Game.dll", "two");
        await store.Write("delete", new() { ["id"] = whole, ["sealed"] = await store.SealedOf(whole), ["replacement"] = kept });
        Assert.True(Waits(kept));
    }

    [Fact]
    public async Task Parts_found_gone_while_the_file_waits_still_count_when_it_changes_again()
    {
        await Recorded("Game.dll", "one");
        await Reference("Game.dll#Game.Pawn", "pawn");
        await Reference("Game.dll#Game.Map", "map");
        Put("Game.dll", "two");
        await Compare(files);
        await Report(new[] { new Dictionary<string, object?> { ["location"] = At("Game.dll#Game.Map"), ["missing"] = true } });
        Put("Game.dll", "three");
        Assert.Contains("Game.dll with 2 parts", await Compare(files));

        // A file another program holds is named with its parts all the same.
        if (OperatingSystem.IsWindows())
        {
            await using (new FileStream(At("Game.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
                Assert.Contains("Game.dll with 2 parts", await Compare(files));
        }
    }

    [Fact]
    public async Task A_file_reported_back_with_write_source_brings_its_parts_back()
    {
        string whole = await Recorded("Game.dll", "one");
        string pawn = await Reference("Game.dll#Game.Pawn", "pawn");
        File.Delete(At("Game.dll"));
        await Compare(files);
        Assert.Contains("missing-since: ", store.File($"sources/{pawn}.md"));

        string answer = await store.Write("write_source", new() { ["id"] = whole, ["sealed"] = await store.SealedOf(whole), ["fingerprint"] = Print("one") });
        Assert.Contains("\nFound again with it: 1 part", answer);
        Assert.DoesNotContain("missing-since: ", store.File($"sources/{pawn}.md"));

        // A file that moved leaves its parts where they were, and one reported back without a fingerprint brings them back.
        await Compare(files);
        async Task<string> Report(string field, object value) =>
            await store.Write("write_source", new() { ["id"] = whole, ["sealed"] = await store.SealedOf(whole), [field] = value, ["missing"] = false });
        Assert.DoesNotContain("Found again", await Report("location", At("moved/Game.dll")));
        Assert.Contains("missing-since: ", store.File($"sources/{pawn}.md"));
        await store.Write("write_source", new() { ["id"] = whole, ["sealed"] = await store.SealedOf(whole), ["location"] = At("Game.dll"), ["missing"] = true });
        await store.Write("write_source", new() { ["id"] = pawn, ["sealed"] = await store.SealedOf(pawn), ["missing"] = false });
        await Compare(files);
        Assert.Contains("\nFound again with it: 1 part", await Report("title", "Game.dll"));
    }

    [Fact]
    public async Task A_gone_file_whose_path_holds_a_mark_of_parts_is_named_by_its_own_path()
    {
        // A folder named as the path is up to the mark stands beside it.
        await Recorded("C/Kept.c", "int kept;\n");
        string old = await Recorded("C#/Old.cs", "class Old {}\n");
        string notes = await Recorded("#notes.md", "notes\n");
        // A part of a folder that is there is not gone.
        await Reference("C#build layout", null);
        File.Delete(At("C#/Old.cs"));
        File.Delete(At("#notes.md"));

        Assert.Equal($"3 locations checked below {files}: 1 reference unchanged, 0 changed, 2 recorded missing.\n"
            + $"Recorded missing: {notes} #notes.md, {old} {Path.Combine("C#", "Old.cs")}{Nothing("1 reference")}", await Compare(files));
    }

    [Fact]
    public async Task A_folder_that_is_not_there_records_nothing_and_a_folder_without_references_says_so()
    {
        string cart = await Recorded("src/Cart.cs", "class Cart {}\n");
        Directory.CreateDirectory(At("empty"));
        Assert.Equal($"No reference of the store names a file below {At("empty")}, so nothing was compared.", await Compare(At("empty")));

        Directory.Delete(At("src"), recursive: true);
        int entries = JournalEntries();
        Assert.Equal($"There is no folder {At("src")} on the machine McDarg runs on, so nothing was compared or recorded. "
            + "Check the path, or ask the user to connect its drive; for files on another machine, give their fingerprints in references.",
            await store.Refused("check_references", new() { ["folder"] = At("src") }));
        Assert.Equal(entries, JournalEntries());
        Assert.DoesNotContain("missing-since: ", store.File($"sources/{cart}.md"));

        Assert.Equal("folder is src, which is no whole path on the machine McDarg runs on, so it cannot compare the files there. "
            + "Give the whole path, or, for files on another machine, their fingerprints in references.",
            await store.Refused("check_references", new() { ["folder"] = "src" }));
        Assert.Equal("The call names nothing to check: give folder alone for McDarg to compare the files below it, or give a list in references, or upload a long one with upload_for and then upload.",
            await store.Refused("check_references", new()));
    }

    [Fact]
    public async Task What_cannot_be_compared_keeps_its_last_read()
    {
        await Recorded("Cart.cs", "class Cart {}\n");
        Directory.CreateDirectory(At("pictures"));
        string pictures = await Reference("pictures", null);
        string held = await Recorded("Held.cs", "class Held {}\n");
        Put("Held.cs", "class Held { int id; }\n");

        // Only Windows keeps a program from reading a file that another one holds for itself.
        if (OperatingSystem.IsWindows())
        {
            await using (new FileStream(At("Held.cs"), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Equal($"2 locations checked below {files}: 1 reference unchanged, 0 changed, 0 recorded missing.\n"
                    + $"Not compared, held by another program or closed to McDarg: Held.cs{Nothing("1 reference")}", await Compare(files));
            }
            Assert.Contains("version: 1", store.File($"sources/{held}.md"));
        }

        Assert.Equal($"3 locations checked below {files}: 1 reference unchanged, 1 changed, 0 recorded missing.\n"
            + $"Changed: {held} Held.cs now version 2{Nothing("1 reference")}", await Compare(files));
        Assert.Contains("version: 1", store.File($"sources/{pictures}.md"));
        Assert.DoesNotContain("missing-since: ", store.File($"sources/{pictures}.md"));

        // A folder that was recorded missing and is back is no longer missing.
        Directory.Delete(At("pictures"));
        Assert.Equal($"3 locations checked below {files}: 2 references unchanged, 0 changed, 1 recorded missing.\nRecorded missing: {pictures} pictures", await Compare(files));
        Directory.CreateDirectory(At("pictures"));
        Assert.Equal($"3 locations checked below {files}: 2 references unchanged, 0 changed, 0 recorded missing, 1 found again.", await Compare(files));
    }

    [Fact]
    public async Task A_first_fingerprint_counts_as_a_change_once_and_a_path_is_matched_as_the_system_does()
    {
        string cart = await Recorded("src/Cart.cs", "class Cart {}\n");
        Put("src/Late.cs", "class Late {}\n");
        string late = await Reference("src/Late.cs", null);
        // A location can also give a file as a file: address, with a blank written as %20.
        Put("src/User guide.html", "<p>One.</p>\n");
        await store.Write("write_source", new() { ["title"] = "User guide", ["location"] = new Uri(At("src/User guide.html")).AbsoluteUri, ["fingerprint"] = Print("<p>One.</p>\n") });
        // The same folder, written with a detour and a separator at its end.
        string detour = Path.Combine(files, "docs", "..", "src") + Path.DirectorySeparatorChar;

        Assert.Equal($"3 locations checked below {At("src")}: 2 references unchanged, 1 changed, 0 recorded missing.\nChanged: {late} Late.cs now version 2", await Compare(detour));
        const string Settled = "3 references unchanged, 0 changed, 0 recorded missing.";
        Assert.Equal($"3 locations checked below {At("src")}: {Settled}", await Compare(At("src")));

        // Windows and macOS take a path in another case for the same one, and Windows takes a slash for a backslash.
        if (!OperatingSystem.IsLinux())
            Assert.EndsWith(Settled, await Compare(At("src").ToUpperInvariant()));
        if (OperatingSystem.IsWindows())
            Assert.EndsWith(Settled, await Compare(At("src").Replace('\\', '/')));
        Assert.Contains("version: 1", store.File($"sources/{cart}.md"));
    }
}
