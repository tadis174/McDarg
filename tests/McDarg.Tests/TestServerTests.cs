using System.Net;
using System.Net.Sockets;

namespace McDarg.Tests;

/// <summary>
/// How the tests start a server: a port taken between its pick and the server's start does not
/// fail a test, while every other reason a start fails still does.
/// </summary>
public sealed class TestServerTests
{
    [Fact]
    public async Task A_server_whose_port_another_program_takes_first_serves_at_the_next_port()
    {
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            int taken = ((IPEndPoint)holder.LocalEndpoint).Port;
            int picked = 0;
            await using var server = await ServerProcess.StartAsync(ports: () => picked++ == 0 ? taken : ServerProcess.FreePort());

            // A third pick is right too, where another test's server took the second port meanwhile.
            Assert.InRange(picked, 2, 3);
            Assert.NotEqual(taken, server.Port);
            Assert.False(server.HasExited);
        }
        finally
        {
            holder.Stop();
        }
    }

    [Fact]
    public async Task A_start_made_again_at_the_next_port_has_the_files_prepared_for_the_setup_folder()
    {
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            int taken = ((IPEndPoint)holder.LocalEndpoint).Port;
            int picked = 0;
            await using var server = await ServerProcess.StartAsync(
                ports: () => picked++ == 0 ? taken : ServerProcess.FreePort(),
                setupFiles: new Dictionary<string, string> { ["prepared.txt"] = "Prepared." });

            Assert.NotEqual(taken, server.Port);
            Assert.Equal("Prepared.", File.ReadAllText(Path.Combine(server.SetupFolder, "prepared.txt")));
        }
        finally
        {
            holder.Stop();
        }
    }

    [Fact]
    public async Task A_server_that_does_not_start_for_another_reason_is_not_started_again()
    {
        string dataFolder = Directory.CreateTempSubdirectory("mcdarg-data-").FullName;
        try
        {
            await using var first = await ServerProcess.StartAsync(dataFolder);
            int picked = 0;

            var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => ServerProcess.StartAsync(dataFolder, ports: () =>
            {
                picked++;
                return ServerProcess.FreePort();
            }));

            Assert.Equal(1, picked);
            Assert.Contains($"did not start: The data folder {dataFolder} is locked by another McDarg", failure.Message);
        }
        finally
        {
            for (int attempt = 0; attempt < 50 && Directory.Exists(dataFolder); attempt++)
            {
                try { Directory.Delete(dataFolder, recursive: true); }
                catch (IOException) { Thread.Sleep(100); }
                catch (UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }
    }
}
