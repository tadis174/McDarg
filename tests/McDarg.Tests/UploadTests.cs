using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>A data folder whose settings let a client upload at most 1,000 bytes, with a server of its own.</summary>
public sealed class SmallUploadStore : IAsyncLifetime
{
    public TestStore Store { get; } = new TestStore().Write("settings.yaml", "upload-mb: 0.001\n");

    public ServerProcess Server { get; private set; } = null!;

    public McpClient Client { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        Server = await ServerProcess.StartAsync(Store.Folder);
        Client = await McpCalls.ConnectAsync(Server);
    }

    public async ValueTask DisposeAsync()
    {
        await Client.DisposeAsync();
        await Server.DisposeAsync();
        Store.Dispose();
    }
}

/// <summary>The upload address beside MCP, which takes a file that write_source then makes a copy.</summary>
public sealed partial class UploadTests(SmallUploadStore small) : IClassFixture<SmallUploadStore>
{
    const string Model = "claude-opus-5-5";

    static readonly HttpClient Http = new();

    McpClient Client => small.Client;

    static CancellationToken Cancel => TestContext.Current.CancellationToken;

    [GeneratedRegex(@"^Upload the file within 10 minutes, then call write_source again with upload ([0-9a-hjkmnp-tv-z]{8}) and the source's fields:\ncurl -T (.+) (http://127\.0\.0\.1:(\d+)/upload/\1)$")]
    private static partial Regex HandedOut();

    /// <summary>Asks write_source for an upload address: the upload's name, the file's name as the command gives it, and the address.</summary>
    async Task<(string Name, string FileName, Uri Address)> HandOut(string fileName)
    {
        string answer = await Client.AnswerAsync("write_source", new() { ["model"] = Model, ["upload_for"] = fileName });
        var match = HandedOut().Match(answer);
        Assert.True(match.Success, answer);
        Assert.Equal(small.Server.Port.ToString(), match.Groups[4].Value);
        return (match.Groups[1].Value, match.Groups[2].Value, new Uri(match.Groups[3].Value));
    }

    /// <summary>Whether the file of an upload waits at the top of the data folder.</summary>
    bool Waits(string name) => File.Exists(Path.Combine(small.Store.Folder, $"upload-{name}.mcdarg-tmp"));

    static Task<HttpResponseMessage> Put(Uri address, byte[] bytes) => Http.PutAsync(address, new ByteArrayContent(bytes), Cancel);

    [Fact]
    public async Task An_uploaded_file_becomes_a_copy_whose_content_lies_beside_its_description()
    {
        byte[] bytes = Encoding.ASCII.GetBytes("%PDF-1.7\nA small document.\n%%EOF\n");
        string fingerprint = "sha256:" + Convert.ToHexStringLower(SHA256.HashData(bytes));
        var (name, fileName, address) = await HandOut("Quoting rules.PDF");
        Assert.Equal("\"Quoting rules.PDF\"", fileName);
        Dictionary<string, object?> Source() => new() { ["model"] = Model, ["upload"] = name, ["title"] = "Quoting rules", ["media_type"] = "application/pdf" };

        Assert.Equal($"Upload {name} has received no file yet. Upload the file with the command its address came with, then repeat the call.",
            await Client.RefusalAsync("write_source", Source()));

        var received = await Put(address, bytes);
        Assert.Equal(HttpStatusCode.Created, received.StatusCode);
        Assert.Equal($"Received {bytes.Length} bytes, {fingerprint}\n", await received.Content.ReadAsStringAsync(Cancel));
        Assert.True(Waits(name));
        // The address takes one file.
        Assert.Equal(HttpStatusCode.NotFound, (await Put(address, bytes)).StatusCode);

        string answer = await Client.AnswerAsync("write_source", Source());
        Assert.Matches($"^src-[0-9a-hjkmnp-tv-z]{{8}} Quoting rules created, copy of {bytes.Length} bytes, sealed [0-9a-z]{{17}}$", answer);
        string id = McpCalls.Id(answer);
        Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(small.Store.Folder, "sources", $"{id}.pdf")));
        Assert.Matches($@"^---\ntitle: Quoting rules\nkind: copy\nmedia-type: application/pdf\nread:\n  version: 1\n  fingerprint: {fingerprint}\n  at: \d{{4}}-\d\d-\d\dT\d\d:\d\d:\d\d\.\d{{3}}Z\n---\n$",
            File.ReadAllText(Path.Combine(small.Store.Folder, "sources", $"{id}.md")));
        Assert.False(Waits(name));
        Assert.Equal($"upload is {name}, which names no upload of the last 10 minutes. Ask for an address again with upload_for, and upload the file.",
            await Client.RefusalAsync("write_source", Source()));
    }

    [Fact]
    public async Task An_uploaded_Markdown_file_takes_the_extension_markdown_beside_the_description_in_md()
    {
        var (name, fileName, address) = await HandOut("notes.md");
        Assert.Equal("notes.md", fileName);
        Assert.Equal(HttpStatusCode.Created, (await Put(address, "# Notes\n"u8.ToArray())).StatusCode);

        string answer = await Client.AnswerAsync("write_source", new() { ["model"] = Model, ["upload"] = name, ["title"] = "Notes", ["media_type"] = "text/markdown" });

        string id = McpCalls.Id(answer);
        Assert.Equal("# Notes\n", File.ReadAllText(Path.Combine(small.Store.Folder, "sources", $"{id}.markdown")));
        Assert.Equal($"Notes ({id}), text/markdown:\n# Notes\n", await Client.AnswerAsync("read", new() { ["id"] = id, ["with_content"] = true }));
    }

    [Fact]
    public async Task A_file_above_upload_mb_is_refused_whether_or_not_its_length_comes_first()
    {
        var (sized, _, sizedAddress) = await HandOut("large.bin");
        var refused = await Put(sizedAddress, new byte[1_001]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, refused.StatusCode);
        Assert.Equal("The file holds more than the 1,000 bytes that upload-mb allows.\n", await refused.Content.ReadAsStringAsync(Cancel));
        Assert.False(Waits(sized));

        // Sent in chunks, a file's length is not known before its end, and the server counts what it reads.
        var (chunked, _, chunkedAddress) = await HandOut("large.bin");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await Http.PutAsync(chunkedAddress, new Unsized(new byte[5_000]), Cancel)).StatusCode);
        Assert.False(Waits(chunked));

        var (exact, _, exactAddress) = await HandOut("exact.bin");
        Assert.Equal(HttpStatusCode.Created, (await Http.PutAsync(exactAddress, new Unsized(new byte[1_000]), Cancel)).StatusCode);
        Assert.True(Waits(exact));
    }

    [Fact]
    public async Task An_address_not_handed_out_takes_nothing()
    {
        var response = await Put(new Uri($"http://127.0.0.1:{small.Server.Port}/upload/abcdefgh"), [1, 2, 3]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("This upload address was not handed out, has expired or has taken its file already.\n", await response.Content.ReadAsStringAsync(Cancel));
        Assert.False(Waits("abcdefgh"));
    }

    [Fact]
    public async Task An_upload_from_a_foreign_web_page_is_refused()
    {
        var (name, _, address) = await HandOut("page.html");
        var request = new HttpRequestMessage(HttpMethod.Put, address) { Content = new ByteArrayContent("<p>A page.</p>\n"u8.ToArray()) };
        request.Headers.Add("Origin", "http://example.com");

        Assert.Equal(HttpStatusCode.Forbidden, (await Http.SendAsync(request, Cancel)).StatusCode);
        Assert.False(Waits(name));
        // A program names no Origin, and the address still takes its file.
        Assert.Equal(HttpStatusCode.Created, (await Put(address, "<p>A page.</p>\n"u8.ToArray())).StatusCode);
    }

    [Fact]
    public async Task Without_a_data_folder_the_upload_address_takes_nothing()
    {
        await using var server = await ServerProcess.StartAsync();

        var response = await Put(new Uri($"http://127.0.0.1:{server.Port}/upload/abcdefgh"), [1, 2, 3]);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("McDarg cannot use its data folder at the moment.\n", await response.Content.ReadAsStringAsync(Cancel));
    }

    /// <summary>Content whose length the client does not know beforehand, so that it sends it in chunks.</summary>
    sealed class Unsized(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
