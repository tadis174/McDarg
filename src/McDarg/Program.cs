using System.Globalization;
using System.Reflection;
using McDarg;
using Microsoft.AspNetCore.Connections;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Protocol;

// The log and the answers write numbers alike on every machine, whatever its language: 0.5, not 0,5.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;

string version = typeof(Setup).Assembly
    .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

// The command line names at most another setup folder, as the tests do to run a server of their
// own beside an installed one, and then one of the commands the installer runs.
string setupFolder = Setup.DefaultFolder;
string[] command = args;
if (command is ["--setup-folder", var folder, .. var rest])
{
    setupFolder = Path.GetFullPath(folder);
    command = rest;
}
// A command for the installer does not serve, and opens no log for a start, so that a check
// before the installation leaves nothing behind.
if (command.Length > 0)
    return InstallerCommands.Run(command, setupFolder);

var log = ServerLog.Open(setupFolder);
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    log.Write($"McDarg {version} crashed: {e.ExceptionObject}");

// Before 10.0.15, .NET could let a failed flush to the drive look successful on Linux and macOS.
if (Environment.Version < new Version(10, 0, 15))
    return Refuse($"it needs .NET 10.0.15 or later and found {Environment.Version}.");

Setup setup;
try
{
    setup = Setup.Read(setupFolder);
}
catch (SetupException e)
{
    return Refuse(e.Message);
}

// The data folder's lock is taken before the port, so that a second server started on the same
// folder ends before it takes a port. Its entries are read once the port is taken, so that the web
// view and the tools answer while they are read.
using var data = new DataFolder(setup, setupFolder, log);
if (data.LockAtStart() is string locked)
    return Refuse(locked);

var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions
{
    Args = [],
    ContentRootPath = AppContext.BaseDirectory,
});
// The web framework would also open each address that an environment variable or an
// appsettings.json names, such as one that other machines reach, so the server reads no
// configuration: all it needs stands in setup.yaml.
builder.Configuration.Sources.Clear();
builder.Logging.ClearProviders();
builder.Logging.AddProvider(log);
builder.Logging.SetMinimumLevel(LogLevel.Warning);
builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenLocalhost(setup.Port));
// A request names the host it was sent to. A web page can point a host name of its own at this
// machine to reach the server through the browser; its requests name that host and get 400.
builder.Services.AddHostFiltering(options =>
{
    options.AllowedHosts = ["localhost", "127.0.0.1", "[::1]"];
    options.AllowEmptyHosts = false;
});
builder.Services.AddSingleton(data);
builder.Services.AddHostedService<ReadsWriter>();
builder.Services.AddHostedService<HistoryWriter>();
builder.Services.AddSingleton(new SearchCounts(log, setupFolder));
builder.Services.AddHostedService<SearchCountsWriter>();
builder.Services.AddSingleton(new Seals());
builder.Services.AddScoped<Viewer>();
builder.Services.AddSingleton(new Uploads(setup.Port));
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new Implementation { Name = "McDarg", Version = version };
        options.ServerInstructions = Prompts.Instructions;
    })
    // No request relies on a session, so one address serves the clients of the latest revision of
    // MCP, which has no sessions, and those of the earlier ones with their initialize handshake.
    .WithHttpTransport(options => options.SessionMode = HttpServerSessionMode.Stateless)
    .WithRequestFilters(filters => filters.AddCallToolFilter(ArgumentCheck.Filter(log)))
    .WithTools<SearchTool>()
    .WithTools<ReadTool>()
    .WithTools<WriteOriginTool>()
    .WithTools<WriteTagTool>()
    .WithTools<WriteTermTool>()
    .WithTools<WriteSourceTool>()
    .WithTools<CheckReferencesTool>()
    .WithTools<WriteStatementTool>()
    .WithTools<ClassifyTool>()
    .WithTools<WritePageTool>()
    .WithTools<WriteTextTool>()
    .WithTools<ReferencesTool>()
    .WithTools<DeleteTool>()
    .WithTools<JournalTool>()
    .WithTools<TakeBackTool>()
    .WithTools<WaitingWorkTool>()
    .WithTools<TasksTool>()
    .WithTools<ReadTaskTool>()
    .WithTools<WriteTaskTool>()
    .WithTools<WriteAreaTool>()
    .WithPrompts<Prompts>();

var app = builder.Build();
app.UseHostFiltering();
app.UseOriginCheck(setup.Port);
// The address tells an application apart: /mcp shows everything unless the user restricts it, and
// /mcp/<name> what the user admits the application of that name to.
app.UseApplicationAddresses(data);
app.MapMcp("/mcp");
app.MapMcp("/mcp/{application}");
// A file travels beside MCP, since a model writes its tool calls itself and never sees a file's bytes.
app.MapPut("/upload/{name}", (HttpContext context, string name, Uploads uploads, DataFolder folder) => uploads.Receive(context, name, folder));
// People read the store and change its settings in the web view, at the port's root.
app.MapWebView();

try
{
    await app.StartAsync();
}
catch (IOException e) when (e.InnerException is AddressInUseException)
{
    // A second start of this very program, such as from the Start menu while it runs without a
    // data folder, whose lock would otherwise have stopped it first, finds its own port taken.
    if (PortCheck.Holder(setup.Port) is string holder && string.Equals(holder, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase))
        return Refuse($"McDarg already runs at port {setup.Port}.");
    // On Windows the installer, started again, asks for the port; elsewhere the user changes it in
    // setup.yaml.
    return Refuse($"another program holds port {setup.Port} on this machine."
        + (OperatingSystem.IsWindows() ? " Start McDarg's installer again to choose another port." : ""));
}
log.Write($"McDarg {version} serves at http://127.0.0.1:{setup.Port}/mcp and shows its web view at {data.ViewAddress}, set up in {setupFolder}.");
data.TryLoad();
await app.WaitForShutdownAsync();
log.Write($"McDarg {version} stopped.");
return 0;

// The reason goes into the log, and to the error output for a start from a terminal.
int Refuse(string reason)
{
    string line = $"McDarg {version} did not start: {reason}";
    log.Write(line);
    Console.Error.WriteLine(line);
    return 1;
}
