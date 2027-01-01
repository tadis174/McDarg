using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using ModelContextProtocol.Client;

namespace McDarg.Tests;

/// <summary>One running server, which every test of the class addresses.</summary>
public sealed class SharedServer : IAsyncLifetime
{
    public ServerProcess Server { get; private set; } = null!;

    public async ValueTask InitializeAsync() => Server = await ServerProcess.StartAsync();

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>Who reaches the server at its address, and who is refused.</summary>
public sealed class AddressTests(SharedServer shared) : IClassFixture<SharedServer>
{
    static readonly HttpClient Http = new();

    ServerProcess Server => shared.Server;

    [Fact]
    public async Task A_client_of_the_latest_revision_of_MCP_connects_without_a_session()
    {
        // The revision has no ping, so the connection's own request, server/discover, is the one
        // the server answers here.
        await using var client = await ConnectAsync("2026-07-28");

        Assert.Equal("2026-07-28", client.NegotiatedProtocolVersion);
        Assert.Null(client.SessionId);
        Assert.Equal("McDarg", client.ServerInfo?.Name);
    }

    [Fact]
    public async Task A_client_of_the_initialize_handshake_connects_at_the_same_address_without_a_session()
    {
        await using var client = await ConnectAsync("2025-11-25");

        Assert.Equal("2025-11-25", client.NegotiatedProtocolVersion);
        Assert.Null(client.SessionId);
        Assert.Equal("McDarg", client.ServerInfo?.Name);
        await client.PingAsync(cancellationToken: TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task A_request_from_a_foreign_web_page_is_refused()
    {
        var request = Initialize(Server.Endpoint);
        request.Headers.Add("Origin", "http://example.com");

        var response = await Http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    [InlineData("[::1]")]
    public async Task A_request_from_McDargs_own_page_is_served(string host)
    {
        var request = Initialize(new Uri($"http://{host}:{Server.Port}/mcp"));
        request.Headers.Add("Origin", $"http://{host}:{Server.Port}");

        var response = await Http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_request_sent_to_another_host_name_is_refused()
    {
        var request = Initialize(Server.Endpoint);
        request.Headers.Host = $"example.com:{Server.Port}";

        var response = await Http.SendAsync(request, TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task The_server_answers_on_this_machine_alone()
    {
        Assert.True(await AnswersAt(IPAddress.Loopback, Server.Port), "The server does not answer at 127.0.0.1, so the check below would prove nothing.");
        Assert.True(await AnswersAt(IPAddress.IPv6Loopback, Server.Port), "The server does not answer at ::1.");

        var networkAddresses = NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up)
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .Where(address => !IPAddress.IsLoopback(address))
            .ToList();
        if (networkAddresses.Count == 0)
            Assert.Skip("This machine has no network address besides loopback, so there is no other address to try.");

        // Windows tries a refused connection again for about 2 s, so the addresses are tried at once.
        bool[] answers = await Task.WhenAll(networkAddresses.Select(address => AnswersAt(address, Server.Port)));
        var reachable = networkAddresses.Where((_, index) => answers[index]).ToList();
        Assert.True(reachable.Count == 0, $"The server answers at {string.Join(", ", reachable)}, which other machines can reach.");
    }

    [Fact]
    public async Task An_address_named_in_an_environment_variable_is_not_opened()
    {
        // The web framework would open this address besides the server's own, on every network.
        int otherPort = ServerProcess.FreePort();
        await using var server = await ServerProcess.StartAsync(environment: new Dictionary<string, string>
        {
            ["Kestrel__Endpoints__Other__Url"] = $"http://0.0.0.0:{otherPort}",
        });

        Assert.True(await AnswersAt(IPAddress.Loopback, server.Port), "The server does not answer at its own port.");
        Assert.False(await AnswersAt(IPAddress.Loopback, otherPort), $"The server opened port {otherPort}, which an environment variable named.");
    }

    async Task<McpClient> ConnectAsync(string protocolVersion)
    {
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = Server.Endpoint,
            TransportMode = HttpTransportMode.StreamableHttp,
        });
        return await McpClient.CreateAsync(transport, new McpClientOptions { ProtocolVersion = protocolVersion },
            cancellationToken: TestContext.Current.CancellationToken);
    }

    /// <summary>An initialize request of the 2025-11-25 revision, which a server of either era answers.</summary>
    static HttpRequestMessage Initialize(Uri endpoint)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(
                """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"tests","version":"1"}}}""",
                Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        return request;
    }

    static async Task<bool> AnswersAt(IPAddress address, int port)
    {
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await socket.ConnectAsync(address, port, timeout.Token);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!TestContext.Current.CancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
