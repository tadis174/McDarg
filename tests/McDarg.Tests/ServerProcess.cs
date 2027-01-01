using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;

namespace McDarg.Tests;

/// <summary>
/// The built McDarg program, started with a setup folder of its own in the temporary folder,
/// so that it runs beside an installed McDarg without touching that one's port or setup.
/// </summary>
public sealed class ServerProcess : IAsyncDisposable
{
    static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    readonly Process process;
    readonly StringBuilder errorOutput = new();

    ServerProcess(Process process, string setupFolder, int port)
    {
        this.process = process;
        SetupFolder = setupFolder;
        Port = port;
    }

    public string SetupFolder { get; }

    public int Port { get; }

    public Uri Endpoint => new($"http://127.0.0.1:{Port}/mcp");

    /// <summary>What the program wrote into its log so far.</summary>
    public string Log
    {
        get
        {
            string path = Path.Combine(SetupFolder, "mcdarg.log");
            if (!File.Exists(path))
                return "";
            // The program appends to the log meanwhile, which Windows allows only while every
            // reader shares writing.
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(file);
            return reader.ReadToEnd();
        }
    }

    /// <summary>What the program wrote to its error output so far.</summary>
    public string ErrorOutput
    {
        get
        {
            lock (errorOutput)
                return errorOutput.ToString();
        }
    }

    /// <summary>The most starts <see cref="StartAsync"/> makes, the first included, where it finds the port taken.</summary>
    const int PortAttempts = 3;

    /// <summary>
    /// Starts the program on a free port, with <paramref name="dataFolder"/> as its data folder
    /// and <paramref name="environment"/> added to its environment variables, and waits until it
    /// serves. <paramref name="ports"/> gives the ports to try, <see cref="FreePort"/> where it is
    /// null. <paramref name="setupFiles"/> gives the texts of files to put beside the setup file
    /// before the start, by their names. With <paramref name="whileReading"/> the wait ends once
    /// the program listens, also while it still reads its data folder.
    /// </summary>
    /// <remarks>
    /// A port is free only while it is picked: the program binds it after it has started, and
    /// meanwhile another test's server or another program can take it. A start that ends on a
    /// taken port is therefore made again on the next port, up to <see cref="PortAttempts"/>
    /// starts in all, each with a new setup folder; a start that ends for any other reason fails
    /// at once.
    /// </remarks>
    public static async Task<ServerProcess> StartAsync(string? dataFolder = null, IReadOnlyDictionary<string, string>? environment = null, Func<int>? ports = null, IReadOnlyDictionary<string, string>? setupFiles = null, bool whileReading = false)
    {
        ports ??= FreePort;
        for (int attempt = 1; ; attempt++)
        {
            int port = ports();
            string setupFolder = NewSetupFolder();
            File.WriteAllText(Path.Combine(setupFolder, "setup.yaml"), SetupText(port, dataFolder));
            foreach (var (name, text) in setupFiles ?? new Dictionary<string, string>())
                File.WriteAllText(Path.Combine(setupFolder, name), text);
            var server = LaunchIn(setupFolder, port, environment);
            try
            {
                if (whileReading)
                    await server.WaitUntilListeningAsync();
                else
                    await server.WaitUntilServingAsync();
                return server;
            }
            catch (InvalidOperationException) when (attempt < PortAttempts && server.HasExited && server.FoundPortTaken)
            {
                await server.DisposeAsync();
            }
            catch
            {
                // The exception carries the log, so the program and its setup folder can go.
                await server.DisposeAsync();
                throw;
            }
        }
    }

    /// <summary>Whether the program did not start because its port was taken, as its log says.</summary>
    bool FoundPortTaken
    {
        get
        {
            string log = Log;
            return log.Contains($"did not start: another program holds port {Port} ")
                || log.Contains($"did not start: McDarg already runs at port {Port}.");
        }
    }

    /// <summary>A setup file that names <paramref name="port"/> and, where it is given, <paramref name="dataFolder"/>.</summary>
    public static string SetupText(int port, string? dataFolder = null) =>
        $"port: {port}\n" + (dataFolder is null ? "" : $"data-folder: '{dataFolder.Replace("'", "''")}'\n");

    /// <summary>
    /// Starts the program with <paramref name="setup"/> as its setup file, or with none where it
    /// is null, and returns at once. <paramref name="port"/> is the port the setup names.
    /// </summary>
    public static ServerProcess Launch(string? setup, int port, IReadOnlyDictionary<string, string>? environment = null)
    {
        string setupFolder = NewSetupFolder();
        if (setup is not null)
            File.WriteAllText(Path.Combine(setupFolder, "setup.yaml"), setup);
        return LaunchIn(setupFolder, port, environment);
    }

    /// <summary>A new, empty setup folder in the temporary folder.</summary>
    public static string NewSetupFolder() => Directory.CreateTempSubdirectory("mcdarg-test-").FullName;

    /// <summary>
    /// Starts the program with <paramref name="setupFolder"/> as it stands, and returns at once;
    /// <paramref name="program"/> names a copy of the program to start in place of the built one.
    /// </summary>
    public static ServerProcess LaunchIn(string setupFolder, int port, IReadOnlyDictionary<string, string>? environment = null, string? program = null)
    {
        var start = new ProcessStartInfo(program ?? ProgramPath())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        start.ArgumentList.Add("--setup-folder");
        start.ArgumentList.Add(setupFolder);
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
            start.Environment[name] = value;

        var server = new ServerProcess(Process.Start(start)!, setupFolder, port);
        server.process.ErrorDataReceived += (_, line) =>
        {
            if (line.Data is not null)
                lock (server.errorOutput)
                    server.errorOutput.AppendLine(line.Data);
        };
        server.process.BeginErrorReadLine();
        return server;
    }

    /// <summary>A port that nothing on this machine's loopback address holds at the moment.</summary>
    public static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    /// <summary>
    /// A port from 1024 to 49151 that nothing on this machine's loopback addresses holds at the
    /// moment, as the installer's check of the port asks; the system hands out its free ports from
    /// 49152 on.
    /// </summary>
    public static int FreeUserPort()
    {
        for (int attempt = 0; attempt < 100; attempt++)
        {
            int port = Random.Shared.Next(20000, 49152);
            try
            {
                // A machine without IPv6 lacks the second loopback address, as the server and the check do without it.
                foreach (var address in Socket.OSSupportsIPv6 ? new[] { IPAddress.Loopback, IPAddress.IPv6Loopback } : new[] { IPAddress.Loopback })
                {
                    var listener = new TcpListener(address, port);
                    listener.Start();
                    listener.Stop();
                }
                return port;
            }
            catch (SocketException)
            {
                // Taken, or kept from programs by Windows; another one is drawn.
            }
        }
        throw new InvalidOperationException("No free port from 20000 to 49151 was found in 100 attempts.");
    }

    /// <summary>Waits for the program to end by itself and returns its exit code.</summary>
    public async Task<int> WaitForExitAsync()
    {
        using var timeout = new CancellationTokenSource(Patience);
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            throw new TimeoutException($"The program still ran after {Patience.TotalSeconds} s. Its log:\n{Log}");
        }
        return process.ExitCode;
    }

    /// <summary>Whether the program has ended.</summary>
    public bool HasExited => process.HasExited;

    /// <summary>
    /// Waits until the program serves, as its log says, and has read its data folder, as its web
    /// view says by no longer loading itself again. <paramref name="patience"/> bounds the wait for
    /// the reading, <see cref="Patience"/> where it is not given.
    /// </summary>
    public async Task WaitUntilServingAsync(TimeSpan? patience = null)
    {
        await WaitUntilListeningAsync();
        var readingPatience = patience ?? Patience;
        var deadline = DateTime.UtcNow + readingPatience;
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false });
        while (true)
        {
            try
            {
                using var response = await client.GetAsync($"http://127.0.0.1:{Port}/");
                if (!response.Headers.Contains("Refresh"))
                    return;
            }
            catch (HttpRequestException)
            {
                // The program ended while it read, which the check below reports with its log.
            }
            if (process.HasExited)
                throw new InvalidOperationException($"The program ended with {process.ExitCode} while it read its data folder. Its log:\n{Log}");
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The program did not read its data folder within {readingPatience.TotalSeconds} s. Its log:\n{Log}");
            await Task.Delay(50);
        }
    }

    /// <summary>Waits until the program serves, as its log says, also while it still reads its data folder.</summary>
    public async Task WaitUntilListeningAsync()
    {
        var deadline = DateTime.UtcNow + Patience;
        while (!Log.Contains(" serves at "))
        {
            if (process.HasExited)
                throw new InvalidOperationException($"The program ended with {process.ExitCode} before it served. Its log:\n{Log}");
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException($"The program did not serve within {Patience.TotalSeconds} s. Its log:\n{Log}");
            await Task.Delay(50);
        }
    }

    /// <summary>The built program.</summary>
    public static string ProgramPath()
    {
        string folder = typeof(ServerProcess).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "ProgramFolder").Value!;
        string path = Path.Combine(folder, OperatingSystem.IsWindows() ? "McDarg.exe" : "McDarg");
        return File.Exists(path) ? path : throw new FileNotFoundException("The built program is missing.", path);
    }

    public async ValueTask DisposeAsync()
    {
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }
        process.Dispose();
        // The folder holds the log, which a killed program may still hold for a moment.
        for (int attempt = 0; attempt < 50 && Directory.Exists(SetupFolder); attempt++)
        {
            try { Directory.Delete(SetupFolder, recursive: true); }
            catch (IOException) { await Task.Delay(100); }
            catch (UnauthorizedAccessException) { await Task.Delay(100); }
        }
    }
}
