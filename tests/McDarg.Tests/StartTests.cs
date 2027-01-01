using System.Net;
using System.Net.Sockets;

namespace McDarg.Tests;

/// <summary>When the server refuses to start, and what its log then says.</summary>
public sealed class StartTests
{
    [Fact]
    public async Task A_port_another_program_holds_stops_the_start_and_the_log_names_it()
    {
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            int port = ((IPEndPoint)holder.LocalEndpoint).Port;
            await using var server = ServerProcess.Launch($"port: {port}\n", port);

            Assert.Equal(1, await server.WaitForExitAsync());
            // On Windows the line names the installer, which asks for another port.
            string reason = $"did not start: another program holds port {port} on this machine."
                + (OperatingSystem.IsWindows() ? " Start McDarg's installer again to choose another port." : "");
            Assert.Contains(reason, server.Log);
            Assert.Contains(reason, server.ErrorOutput);
        }
        finally
        {
            holder.Stop();
        }
    }

    [Fact]
    public async Task A_setup_file_that_cannot_be_read_stops_the_start_and_the_log_says_why()
    {
        string folder = ServerProcess.NewSetupFolder();
        string file = Path.Combine(folder, "setup.yaml");
        File.WriteAllText(file, $"port: {ServerProcess.FreePort()}\n");
        // Held open without sharing, the file cannot be read, as while the installer replaces it.
        var holder = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var server = ServerProcess.LaunchIn(folder, 0);
        try
        {
            Assert.Equal(1, await server.WaitForExitAsync());
            Assert.Contains($"did not start: {file} cannot be read: ", server.Log);
        }
        finally
        {
            holder.Dispose();
            await server.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("port: twelve\n", "has the port twelve, where a number from 1 to 65535 belongs.")]
    [InlineData("port: 70000\n", "has the port 70000, where a number from 1 to 65535 belongs.")]
    [InlineData("colour: blue\n", "has the field colour, which McDarg does not know.")]
    [InlineData("data-folder:\n", "names no folder in data-folder.")]
    [InlineData("data-folder: knowledge\n", "has the data folder knowledge, where a full path belongs.")]
    [InlineData("- port\n", "holds no fields.")]
    [InlineData("port: [48800\n", "is not valid YAML")]
    [InlineData(DamagedYamlTests.OpenBracket, "Line 1: the file is not valid YAML")]
    [InlineData(DamagedYamlTests.StrayAlias, "Line 1: the file is not valid YAML")]
    [InlineData("", "cannot be used: The file is empty.")]
    [InlineData("\0\0\0\0", "cannot be used: Line 1: the file holds a NUL character")]
    [InlineData("# The port\n---\n# None\n---\nport: 48800\n", "cannot be used: Line 5: a second YAML document begins above or on this line")]
    [InlineData("# The port\rport: 48800\r\0\0", "cannot be used: Line 3: the file holds a NUL character")]
    [InlineData("port: 48800\n---\n", "cannot be used: Line 2: a second YAML document begins above or on this line")]
    public async Task A_faulty_setup_file_stops_the_start_and_the_log_says_why(string setup, string reason)
    {
        await using var server = ServerProcess.Launch(setup, ServerProcess.FreePort());

        Assert.Equal(1, await server.WaitForExitAsync());
        Assert.Contains("did not start: ", server.Log);
        Assert.Contains(Path.Combine(server.SetupFolder, "setup.yaml"), server.Log);
        Assert.Contains(reason, server.Log);
    }
}
