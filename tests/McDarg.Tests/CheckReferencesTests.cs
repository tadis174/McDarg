using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace McDarg.Tests;

/// <summary>The tool check_references, which takes the fingerprints of many references in one call.</summary>
public sealed partial class CheckReferencesTests : IAsyncLifetime
{
    const string Minute = @"\d{4}-\d\d-\d\dT\d\d:\d\dZ";

    static readonly HttpClient Http = new();

    readonly TestStore folder = new();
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
    }

    static string Print(char digit) => "sha256:" + new string(digit, 64);

    async Task<string> File(string title, string location, char digit = '1')
    {
        string answer = await store.Write("write_source", new() { ["title"] = title, ["location"] = location, ["fingerprint"] = Print(digit) });
        return McpCalls.Id(answer);
    }

    static Dictionary<string, object?> Read(string location, char? digit) => digit is { } value
        ? new() { ["location"] = location, ["fingerprint"] = Print(value) }
        : new() { ["location"] = location, ["missing"] = true };

    int JournalEntries() => Directory.EnumerateFiles(Path.Combine(folder.Folder, "journal"), "*", SearchOption.AllDirectories).Count();

    [Fact]
    public async Task A_short_list_raises_the_changed_names_the_unknown_and_lacking_and_records_the_gone()
    {
        string cart = await File("Cart", @"C:\Shop\src\Cart.cs");
        string order = await File("Order", @"C:\Shop\src\sub\Order.cs");
        string price = await File("Price", @"C:\Shop\src\Price.cs");
        await File("Readme", @"C:\Shop\docs\Readme.md");
        await store.Write("write_source", new() { ["id"] = cart, ["sealed"] = await store.SealedOf(cart), ["interpreted"] = true, ["hard_to_reread"] = true });
        var cartSealed = await store.SealedOf(cart);
        var statement = await store.Statement("A cart holds at most 100 items.", [Writer.Supports(cart, cartSealed)]);

        string answer = await store.Write("check_references", new()
        {
            ["folder"] = @"C:\Shop\src",
            ["references"] = new[] { Read("Cart.cs", '2'), Read("./sub/Order.cs", '1'), Read("C:/Shop/src/Gone.cs", null), Read("New.cs", '3') },
        });

        Assert.Equal($"4 locations checked: 1 reference unchanged, 1 changed, 0 recorded missing.\n"
            + $"Changed: {cart} now version 2\n"
            + "No reference of the store at 2 locations: C:/Shop/src/Gone.cs, New.cs\n"
            + $"Below C:\\Shop\\src, the list lacks 1 reference; report those that are gone with missing: {price} C:\\Shop\\src\\Price.cs\n"
            + $"1 statement marked for a check: {statement.Id}", answer);
        Assert.Matches($"read:\n  version: 1\n", store.File($"sources/{order}.md"));
        Assert.Matches(new Regex($"^- {cart} Cart since {Minute}: version 2 read, version 1 interpreted$", RegexOptions.Multiline),
            await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "uninterpreted" }));

        string gone = await store.Write("check_references", new() { ["references"] = new[] { Read(@"C:\Shop\src\Price.cs", null) } });
        Assert.Equal($"1 location checked: 0 references unchanged, 0 changed, 1 recorded missing.\nRecorded missing: {price}", gone);
        Assert.Matches("missing-since: ", store.File($"sources/{price}.md"));

        // A report that changes nothing writes no journal entry.
        int entries = JournalEntries();
        string again = await store.Write("check_references", new() { ["references"] = new[] { Read(@"C:\Shop\src\Price.cs", null), Read("C:/Shop/src/Cart.cs", '2') } });
        Assert.Equal("2 locations checked: 1 reference unchanged, 0 changed, 0 recorded missing, 1 missing already.", again);
        Assert.Equal(entries, JournalEntries());

        // A file found again is no longer missing.
        Assert.Equal("1 location checked: 0 references unchanged, 0 changed, 0 recorded missing, 1 found again.",
            await store.Write("check_references", new() { ["references"] = new[] { Read(@"C:\Shop\src\Price.cs", '1') } }));
        Assert.DoesNotMatch("missing-since: ", store.File($"sources/{price}.md"));
    }

    [Fact]
    public async Task A_part_of_a_file_is_a_reference_of_its_own_whose_change_marks_only_the_statements_on_it()
    {
        string whole = await File("Game.dll", @"C:\Game\Game.dll");
        string pawn = await File("Game.Pawn in Game.dll", @"C:\Game\Game.dll#Game.Pawn", '2');
        string map = await File("Game.Map in Game.dll", @"C:\Game\Game.dll#Game.Map", '3');
        var onWhole = await store.Statement("Nothing in Game.dll calls Pawn.Kill.", [Writer.Supports(whole, await store.SealedOf(whole))]);
        var onPawn = await store.Statement("A pawn starts with 100 health.", [Writer.Supports(pawn, await store.SealedOf(pawn))]);
        var onMap = await store.Statement("A map holds 250 by 250 cells.", [Writer.Supports(map, await store.SealedOf(map))]);

        // A part is reported at its own location; the file and the other part keep their reads.
        string answer = await store.Write("check_references", new()
        {
            ["references"] = new[] { Read("C:/Game/Game.dll#Game.Pawn", '4'), Read(@"C:\Game\Game.dll#Game.Map", '3') },
        });
        Assert.Equal("2 locations checked: 1 reference unchanged, 1 changed, 0 recorded missing.\n"
            + $"Changed: {pawn} now version 2\n"
            + $"1 statement marked for a check: {onPawn.Id}", answer);
        string marked = await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "marked" });
        Assert.Contains(onPawn.Id, marked);
        Assert.DoesNotContain(onMap.Id, marked);
        Assert.DoesNotContain(onWhole.Id, marked);
        Assert.Matches("read:\n  version: 1\n", store.File($"sources/{whole}.md"));

        // A new read of the whole file marks the statement on the whole and leaves those on its parts alone,
        // and the answer names the file's parts, which only a report of their own locations reaches.
        const string Parts = "Recorded in parts that the list lacks; report each part at its own location, the file's, then # and the part's name: ";
        string wholeAnswer = await store.Write("check_references", new() { ["references"] = new[] { Read(@"C:\Game\Game.dll", '5') } });
        Assert.Equal("1 location checked: 0 references unchanged, 1 changed, 0 recorded missing.\n"
            + $"Changed: {whole} now version 2\n"
            + Parts + "C:\\Game\\Game.dll with 2 parts\n"
            + "Named by every comparison until parts_compared names the file: C:\\Game\\Game.dll since TIME\n"
            + $"1 statement marked for a check: {onWhole.Id}", Regex.Replace(wholeAnswer, @"since \d{4}-\S+Z", "since TIME"));
        Assert.DoesNotContain(onMap.Id, await store.Client.AnswerAsync("waiting_work", new() { ["work"] = "marked" }));
        Assert.Matches("read:\n  version: 1\n", store.File($"sources/{map}.md"));

        // A file whose own reference is found unchanged names no parts once they are compared, and the parts of a listed file are no
        // references that the list lacks below its folder. A file recorded in parts alone cannot be found
        // unchanged, so it names its parts at each report and is no location without a reference.
        await store.Write("check_references", new() { ["parts_compared"] = new[] { "C:/Game/Game.dll" } });
        string units = await File("units.xml in Data.pak", @"C:\Game\Data.pak#units.xml");
        string gone = await File("Old.dll", @"C:\Game\Old.dll");
        Assert.Equal("2 locations checked: 1 reference unchanged, 0 changed, 0 recorded missing.\n"
            + Parts + "Data.pak with 1 part\n"
            + $"Below C:\\Game, the list lacks 1 reference; report those that are gone with missing: {gone} C:\\Game\\Old.dll",
            await store.Write("check_references", new() { ["folder"] = @"C:\Game", ["references"] = new[] { Read("Game.dll", '5'), Read("Data.pak", '6') } }));

        // A part that the list holds itself is not named, and a part's line in an uploaded list has its location in
        // place of the path. The part of a file that the list lacks is lacking with its file.
        string handedOut = await store.Write("check_references", new() { ["upload_for"] = "list.txt" });
        var match = HandedOut().Match(handedOut);
        Assert.True(match.Success, handedOut);
        string list = $"{new string('7', 64)}  Game.dll\n{new string('4', 64)}  Game.dll#Game.Pawn\n{new string('8', 64)}  Game.dll#Game.Map\n";
        var put = await Http.PutAsync(match.Groups[2].Value, new ByteArrayContent(Encoding.UTF8.GetBytes(list)), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, put.StatusCode);
        Assert.Equal("3 locations checked: 1 reference unchanged, 2 changed, 0 recorded missing.\n"
            + $"Changed: {whole} now version 3, {map} now version 2\n"
            + $"Below C:\\Game, the list lacks 2 references; report those that are gone with missing: {units} C:\\Game\\Data.pak#units.xml, {gone} C:\\Game\\Old.dll\n"
            // The answer names the marked statements in the order of their identifiers.
            + $"2 statements marked for a check: {string.Join(", ", new[] { onWhole.Id, onMap.Id }.Order(StringComparer.Ordinal))}",
            await store.Write("check_references", new() { ["upload"] = match.Groups[1].Value, ["folder"] = @"C:\Game" }));
    }

    [GeneratedRegex(@"^Upload the list within 10 minutes, then call check_references again with upload ([0-9a-hjkmnp-tv-z]{8}):\ncurl -T list\.txt (http://127\.0\.0\.1:\d+/upload/\1)$")]
    private static partial Regex HandedOut();

    [Fact]
    public async Task An_uploaded_list_as_sha256sum_prints_it_is_matched_below_its_folder()
    {
        byte[] cartBytes = Encoding.UTF8.GetBytes("class Cart {}\n");
        byte[] oddBytes = Encoding.UTF8.GetBytes("odd\n");
        string Hex(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
        string cart = await File("Cart", "/home/kim/shop/src/Cart.cs");
        string odd = await File("Odd", "/home/kim/shop/src/odd\\name.txt");
        string same = await File("Same", "/home/kim/shop/src/Same.cs", 'a');

        // Two spaces in text mode, an asterisk in binary mode, and a leading backslash where
        // sha256sum escaped a backslash in the path.
        string list = $"{Hex(cartBytes)}  ./Cart.cs\r\n{new string('a', 64)} *Same.cs\n\\{Hex(oddBytes)}  odd\\\\name.txt\n";

        string handedOut = await store.Write("check_references", new() { ["upload_for"] = "list.txt" });
        var match = HandedOut().Match(handedOut);
        Assert.True(match.Success, handedOut);
        var put = await Http.PutAsync(match.Groups[2].Value, new ByteArrayContent(Encoding.UTF8.GetBytes(list)), TestContext.Current.CancellationToken);
        Assert.Equal(HttpStatusCode.Created, put.StatusCode);

        string answer = await store.Write("check_references", new() { ["upload"] = match.Groups[1].Value, ["folder"] = "/home/kim/shop/src/" });

        Assert.Equal($"3 locations checked: 1 reference unchanged, 2 changed, 0 recorded missing.\nChanged: {cart} now version 2, {odd} now version 2", answer);
        Assert.Contains($"fingerprint: sha256:{Hex(cartBytes)}", store.File($"sources/{cart}.md"));
        Assert.Contains("version: 1", store.File($"sources/{same}.md"));
        // The call used the upload up.
        Assert.Empty(Directory.EnumerateFiles(folder.Folder, "upload-*"));
    }

    [Fact]
    public async Task A_list_that_does_not_read_as_sha256sum_prints_it_is_refused_with_its_line()
    {
        string handedOut = await store.Write("check_references", new() { ["upload_for"] = "list.txt" });
        var match = HandedOut().Match(handedOut);
        await Http.PutAsync(match.Groups[2].Value, new ByteArrayContent(Encoding.UTF8.GetBytes($"{new string('b', 64)}  A.cs\nA.cs: OK\n")), TestContext.Current.CancellationToken);

        Assert.Equal("Line 2 of the uploaded list does not read as sha256sum prints a file: 64 lowercase hexadecimal digits, a space, a space or an asterisk, and the path.",
            await store.Refused("check_references", new() { ["upload"] = match.Groups[1].Value }));
        Assert.Equal("Entry 1 of references gives neither a fingerprint nor missing.",
            await store.Refused("check_references", new() { ["references"] = new[] { new Dictionary<string, object?> { ["location"] = "A.cs" } } }));
        Assert.Equal("references is empty; give at least one file, or leave references out for McDarg to compare the files below folder itself.",
            await store.Refused("check_references", new() { ["references"] = Array.Empty<object>(), ["folder"] = "/home/kim/shop" }));
        Assert.Equal("../src/A.cs holds a .. segment, which the server does not resolve; give the path below folder, or the whole path.",
            await store.Refused("check_references", new() { ["references"] = new[] { Read("../src/A.cs", '1') }, ["folder"] = "/home/kim/shop/docs" }));
        // The refused list is deleted.
        Assert.Empty(Directory.EnumerateFiles(folder.Folder, "upload-*"));
    }
}
