using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace McDarg.Tests;

/// <summary>
/// The commands that the installer runs to check the data folder and the port, to write and show
/// the setup, to end a running server and to delete the data, run as the installer runs them.
/// </summary>
public sealed class InstallerTests : IDisposable
{
    static string ProgramFolder => Path.GetDirectoryName(ServerProcess.ProgramPath())!;

    readonly List<string> folders = [];

    public void Dispose()
    {
        foreach (string folder in folders)
        {
            for (int attempt = 0; attempt < 50 && Directory.Exists(folder); attempt++)
            {
                try { Directory.Delete(folder, recursive: true); }
                catch (IOException) { Thread.Sleep(100); }
                catch (UnauthorizedAccessException) { Thread.Sleep(100); }
            }
        }
    }

    [Fact]
    public async Task A_new_folder_on_a_local_drive_is_fit()
    {
        await AssumeTemporaryFolderFitAsync();
        string root = NewFolder();

        var (code, output) = await RunAsync("check-folder", Path.Combine(root, "store"), ProgramFolder);

        Assert.Equal(0, code);
        Assert.Equal("", output);
    }

    [Fact]
    public async Task A_folder_in_the_program_folder_a_relative_path_and_a_file_are_refused()
    {
        string file = Path.Combine(NewFolder(), "notes.txt");
        File.WriteAllText(file, "notes");
        string inProgram = Path.Combine(ProgramFolder, "store");

        Assert.Equal((1, $"refused: {inProgram} lies in McDarg's program folder, whose files an update replaces and an uninstall removes.\n"),
            await RunAsync("check-folder", inProgram, ProgramFolder));
        Assert.Equal((1, "refused: knowledge is no full path, such as C:\\Users\\Name\\McDarg.\n"),
            await RunAsync("check-folder", "knowledge", ProgramFolder));
        Assert.Equal((1, $"refused: {file} is a file, not a folder.\n"),
            await RunAsync("check-folder", file, ProgramFolder));
    }

    [Fact]
    public async Task A_folder_whose_name_holds_a_character_Windows_does_not_allow_is_refused()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("These characters are Windows' rule.");
        string folder = Path.Combine(NewFolder(), "notes|old");

        Assert.Equal((1, $"refused: {folder} holds a character that the name of a folder cannot hold, such as | or *.\n"),
            await RunAsync("check-folder", folder, ProgramFolder));
    }

    [Fact]
    public async Task A_folder_on_a_drive_that_does_not_exist_is_refused()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("Drive letters are Windows'.");
        var taken = DriveInfo.GetDrives().Select(drive => char.ToUpperInvariant(drive.Name[0])).ToHashSet();
        char letter = "ZYXWVUTSRQPONMLKJIHGFED".First(candidate => !taken.Contains(candidate));

        Assert.Equal((1, $"refused: {letter}:\\ does not exist or cannot be reached.\n"),
            await RunAsync("check-folder", $"{letter}:\\McDarg", ProgramFolder));
    }

    [Fact]
    public async Task A_folder_in_a_git_repository_with_a_remote_is_warned_of_and_one_without_a_remote_is_fit()
    {
        await AssumeTemporaryFolderFitAsync();
        string root = NewFolder();
        string withRemote = Path.Combine(root, "with-remote");
        Directory.CreateDirectory(Path.Combine(withRemote, ".git"));
        File.WriteAllText(Path.Combine(withRemote, ".git", "config"),
            "[core]\n\tbare = false\n[remote \"origin\"]\n\turl = https://example.com/notes.git\n");
        string withoutRemote = Path.Combine(root, "without-remote");
        Directory.CreateDirectory(Path.Combine(withoutRemote, ".git"));
        File.WriteAllText(Path.Combine(withoutRemote, ".git", "config"), "[core]\n\tbare = false\n");
        // A worktree's file .git names its git folder, which names the repository's common folder.
        string worktree = Path.Combine(root, "worktree");
        Directory.CreateDirectory(Path.Combine(withRemote, ".git", "worktrees", "notes"));
        File.WriteAllText(Path.Combine(withRemote, ".git", "worktrees", "notes", "commondir"), "../..\n");
        Directory.CreateDirectory(worktree);
        File.WriteAllText(Path.Combine(worktree, ".git"), $"gitdir: {Path.Combine(withRemote, ".git", "worktrees", "notes").Replace('\\', '/')}\n");

        string store = Path.Combine(withRemote, "knowledge", "store");
        Assert.Equal((0, $"warning: {store} lies in the git repository {withRemote}, which has a remote. Private knowledge belongs in no repository that is pushed elsewhere.\n"),
            await RunAsync("check-folder", store, ProgramFolder));
        Assert.Equal((0, ""), await RunAsync("check-folder", Path.Combine(withoutRemote, "store"), ProgramFolder));
        var (code, output) = await RunAsync("check-folder", Path.Combine(worktree, "store"), ProgramFolder);
        Assert.Equal(0, code);
        Assert.Contains($"lies in the git repository {worktree}, which has a remote.", output);
    }

    [Fact]
    public async Task A_folder_that_Syncthing_or_OneDrive_mirrors_is_warned_of()
    {
        await AssumeTemporaryFolderFitAsync();
        string root = NewFolder();
        string mirrored = Path.Combine(root, "mirrored");
        Directory.CreateDirectory(Path.Combine(mirrored, ".stfolder"));
        string oneDrive = Path.Combine(root, "OneDrive");
        Directory.CreateDirectory(oneDrive);

        string bySyncthing = Path.Combine(mirrored, "knowledge", "store");
        Assert.Equal((0, $"warning: {bySyncthing} lies in a folder that Syncthing mirrors to other machines. It writes into the folder as well and can overwrite McDarg's files.\n"),
            await RunAsync("check-folder", bySyncthing, ProgramFolder));
        var (code, output) = await RunWithAsync(new Dictionary<string, string> { ["OneDrive"] = oneDrive },
            "check-folder", Path.Combine(oneDrive, "store"), ProgramFolder);
        Assert.Equal(0, code);
        Assert.Contains("lies in a folder that OneDrive mirrors to other machines.", output);
    }

    [Fact]
    public async Task A_folder_on_a_network_drive_is_warned_of()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("Network drives are recognized as Windows tells them.");
        var drive = DriveInfo.GetDrives().FirstOrDefault(drive => drive.DriveType == DriveType.Network && drive.IsReady);
        if (drive is null)
            Assert.Skip("This machine has no network drive that is ready.");
        string folder = Path.Combine(drive.RootDirectory.FullName, $"mcdarg-test-{Guid.NewGuid():N}");

        var (code, output) = await RunAsync("check-folder", folder, ProgramFolder);

        Assert.Equal(0, code);
        Assert.Contains($"warning: {folder} lies on a network drive, where McDarg does not always notice a change made from another machine.", output);
    }

    [Fact]
    public async Task A_free_port_is_fit_and_one_that_another_program_holds_is_refused()
    {
        int free = ServerProcess.FreeUserPort();
        Assert.Equal((0, ""), await RunAsync("check-port", free.ToString(), ProgramFolder));

        int held = ServerProcess.FreeUserPort();
        var holder = new TcpListener(IPAddress.Loopback, held);
        holder.Start();
        try
        {
            Assert.Equal((1, $"refused: Another program holds port {held} on this machine.\n"), await RunAsync("check-port", held.ToString(), ProgramFolder));
        }
        finally
        {
            holder.Stop();
        }
    }

    [Fact]
    public async Task A_port_that_the_replaced_McDarg_holds_is_fit_and_one_that_another_McDarg_holds_is_refused()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("Which program holds a port, Windows' table of listeners tells.");
        // The test's server runs from the built program, which stands for the installed one.
        int served = ServerProcess.FreeUserPort();
        await using var server = ServerProcess.Launch(ServerProcess.SetupText(served), served);
        await server.WaitUntilServingAsync();
        Assert.Equal((0, ""), await RunAsync("check-port", served.ToString(), ProgramFolder));
        // An installation into another folder does not end this server, so its port stays taken.
        Assert.Equal((1, $"refused: Another McDarg, which this installation does not replace, holds port {served}: {ServerProcess.ProgramPath()}.\n"),
            await RunAsync("check-port", served.ToString(), NewFolder()));
    }

    [Theory]
    [InlineData("80")]
    [InlineData("1023")]
    [InlineData("49152")]
    [InlineData("-1")]
    [InlineData("port")]
    public async Task A_port_outside_1024_to_49151_is_refused(string port)
    {
        Assert.Equal((1, $"refused: {port} is no number from 1024 to 49151, the range of ports for a service such as McDarg.\n"),
            await RunAsync("check-port", port, ProgramFolder));
    }

    [Fact]
    public async Task A_second_start_names_the_McDarg_that_runs_already()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("Which program holds a port, Windows' table of listeners tells.");
        // Without a data folder, no lock file stops the second start before it reaches the port.
        int port = ServerProcess.FreeUserPort();
        await using var first = ServerProcess.Launch(ServerProcess.SetupText(port), port);
        await first.WaitUntilServingAsync();

        await using var second = ServerProcess.Launch(ServerProcess.SetupText(port), port);

        Assert.Equal(1, await second.WaitForExitAsync());
        Assert.Contains($"did not start: McDarg already runs at port {port}.", second.Log);
    }

    [Fact]
    public async Task Writing_the_setup_creates_the_data_folder_and_the_server_serves_with_it()
    {
        string setupFolder = Path.Combine(NewFolder(), "setup");
        // An apostrophe and letters beyond ASCII travel through the setup file and the answer.
        string dataFolder = Path.Combine(NewFolder(), "Wissen Müller's");
        int port = ServerProcess.FreeUserPort();
        Assert.Equal((0, $"\n{48800}\n"), await RunAsync("--setup-folder", setupFolder, "show-setup"));

        Assert.Equal((0, ""), await RunAsync("--setup-folder", setupFolder, "write-setup", dataFolder, port.ToString()));

        Assert.True(Directory.Exists(dataFolder));
        Assert.Equal((0, $"{dataFolder}\n{port}\n"), await RunAsync("--setup-folder", setupFolder, "show-setup"));
        await using var server = ServerProcess.LaunchIn(setupFolder, port);
        await server.WaitUntilServingAsync();
        Assert.Contains($"serves at http://127.0.0.1:{port}/mcp and shows its web view at http://127.0.0.1:{port}/, set up in", server.Log);
        // The server writes the starting settings into the data folder it reads.
        Assert.True(File.Exists(Path.Combine(dataFolder, "settings.yaml")));
    }

    [Fact]
    public async Task Writing_the_setup_refuses_a_folder_or_a_port_the_checks_refuse_and_writes_nothing()
    {
        string setupFolder = Path.Combine(NewFolder(), "setup");
        string inProgram = Path.Combine(ProgramFolder, "store");

        var (code, output) = await RunAsync("--setup-folder", setupFolder, "write-setup", inProgram, "48800");
        Assert.Equal(1, code);
        Assert.StartsWith($"refused: {inProgram} lies in McDarg's program folder", output);
        (code, output) = await RunAsync("--setup-folder", setupFolder, "write-setup", Path.Combine(NewFolder(), "store"), "80");
        Assert.Equal(1, code);
        Assert.StartsWith("refused: 80 is no number from 1024 to 49151", output);

        Assert.False(Directory.Exists(setupFolder));
        Assert.False(Directory.Exists(inProgram));
    }

    [Fact]
    public async Task Ending_the_server_ends_the_one_that_runs_from_the_program_folder_alone_and_says_so_in_its_log()
    {
        // A copy of the program in a folder of its own stands for the installed one, so that the
        // command does not end the servers of the other tests, which run from the built program.
        string copy = Path.Combine(NewFolder(), "program");
        CopyFolder(ProgramFolder, copy);
        int port = ServerProcess.FreeUserPort();
        string setupFolder = ServerProcess.NewSetupFolder();
        File.WriteAllText(Path.Combine(setupFolder, "setup.yaml"), ServerProcess.SetupText(port));
        await using var installed = ServerProcess.LaunchIn(setupFolder, port, program: Path.Combine(copy, Path.GetFileName(ServerProcess.ProgramPath())));
        await installed.WaitUntilServingAsync();
        await using var other = await ServerProcess.StartAsync();

        // The temporary folder of macOS lies below /var or /tmp, links to folders in /private, and
        // the system names the file of a running program without the link.
        bool linked = OperatingSystem.IsMacOS()
            && (copy.StartsWith("/var/", StringComparison.Ordinal) || copy.StartsWith("/tmp/", StringComparison.Ordinal));
        Assert.Equal((0, ""), await RunAsync("--setup-folder", setupFolder, "stop-server", linked ? "/private" + copy : copy));

        await installed.WaitForExitAsync();
        Assert.False(other.HasExited);
        Assert.Contains("McDarg was ended by its installer, before it replaced or removed the program's files.", installed.Log);
    }

    [Fact]
    public async Task Deleting_the_data_deletes_what_McDarg_keeps_and_leaves_the_rest()
    {
        string setupFolder = Path.Combine(NewFolder(), "setup");
        string dataFolder = Path.Combine(NewFolder(), "store");
        string keptFolder = Path.Combine(NewFolder(), "kept");
        WriteStore(dataFolder);
        WriteStore(keptFolder);
        // Files of the user's own, also in folders that bear the names of McDarg's.
        File.WriteAllText(Path.Combine(keptFolder, "notes.txt"), "not McDarg's");
        File.WriteAllText(Path.Combine(keptFolder, "pages", "my page.txt"), "not McDarg's");
        File.WriteAllText(Path.Combine(keptFolder, "journal", "diary.txt"), "not McDarg's");
        File.WriteAllText(Path.Combine(keptFolder, "journal", "2026-11-30", "evening.txt"), "not McDarg's");
        WriteSetupFolder(setupFolder, keptFolder);

        Assert.Equal((0, $"kept: The data folder {keptFolder} stays, since it holds files that are not McDarg's.\n"),
            await RunAsync("--setup-folder", setupFolder, "delete-data"));
        Assert.Equal(
            ["journal/2026-11-30/evening.txt", "journal/diary.txt", "notes.txt", "pages/my page.txt"],
            Directory.EnumerateFiles(keptFolder, "*", SearchOption.AllDirectories)
                .Select(file => Path.GetRelativePath(keptFolder, file).Replace('\\', '/')).Order(StringComparer.Ordinal));
        Assert.Equal(["journal", "pages"], Directory.EnumerateDirectories(keptFolder).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(setupFolder));

        WriteSetupFolder(setupFolder, dataFolder);
        Assert.Equal((0, ""), await RunAsync("--setup-folder", setupFolder, "delete-data"));
        Assert.False(Directory.Exists(dataFolder));
        Assert.False(Directory.Exists(setupFolder));
    }

    [Fact]
    public async Task Deleting_the_data_from_the_setup_folder_itself_leaves_nothing()
    {
        string setupFolder = Path.Combine(NewFolder(), "setup");
        WriteStore(setupFolder);
        WriteSetupFolder(setupFolder, setupFolder);

        Assert.Equal((0, ""), await RunAsync("--setup-folder", setupFolder, "delete-data"));

        Assert.False(Directory.Exists(setupFolder));
    }

    [Fact]
    public async Task Deleting_the_data_keeps_the_setup_where_a_file_cannot_be_deleted()
    {
        if (!OperatingSystem.IsWindows())
            Assert.Skip("Only Windows keeps a file another program holds open from being deleted.");
        string setupFolder = Path.Combine(NewFolder(), "setup");
        string dataFolder = Path.Combine(NewFolder(), "store");
        WriteStore(dataFolder);
        WriteSetupFolder(setupFolder, dataFolder);
        string held = Path.Combine(dataFolder, "statements", "stm-3fq8wz2k.md");

        int code;
        string output;
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
            (code, output) = await RunAsync("--setup-folder", setupFolder, "delete-data");

        Assert.Equal(1, code);
        Assert.Contains($"failed: {held} could not be deleted: ", output);
        Assert.Contains($"kept: The data folder {dataFolder} stays, since not everything in it could be deleted.", output);
        Assert.True(File.Exists(held));
        Assert.Equal((0, $"{dataFolder}\n48800\n"), await RunAsync("--setup-folder", setupFolder, "show-setup"));
    }

    [Fact]
    public async Task Deleting_the_data_deletes_nothing_while_a_server_uses_the_data_folder()
    {
        string dataFolder = Path.Combine(NewFolder(), "store");
        Directory.CreateDirectory(dataFolder);
        await using var server = await ServerProcess.StartAsync(dataFolder);

        Assert.Equal((1, $"refused: McDarg still uses the data folder {dataFolder}.\n"),
            await RunAsync("--setup-folder", server.SetupFolder, "delete-data"));

        Assert.True(File.Exists(Path.Combine(dataFolder, "settings.yaml")));
        Assert.True(File.Exists(Path.Combine(server.SetupFolder, "setup.yaml")));
    }

    [Fact]
    public async Task An_unknown_command_ends_with_2_and_names_the_commands()
    {
        var start = Start("frobnicate");
        using var process = Process.Start(start)!;
        string error = await process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, process.ExitCode);
        Assert.StartsWith("Usage: McDarg [--setup-folder <folder>] [check-folder <folder> <program folder> | check-port <port> <program folder>", error);
    }

    /// <summary>
    /// Skips a test that expects no warning where the temporary folder itself draws one, such as
    /// inside a git repository with a remote, which would add its warning to every folder in it.
    /// </summary>
    async Task AssumeTemporaryFolderFitAsync()
    {
        var (code, output) = await RunAsync("check-folder", Path.GetTempPath(), ProgramFolder);
        if (code != 0 || output != "")
            Assert.Skip($"The temporary folder itself draws an answer: {output}");
    }

    /// <summary>Files of each kind McDarg keeps in a data folder, as docs/format.md names them.</summary>
    static void WriteStore(string dataFolder)
    {
        foreach (string folder in new[] { "origins", "sources", "statements", "pages", "tags", "terms", Path.Combine("journal", "2026-11-30", "20-34-16-123", "sources") })
            Directory.CreateDirectory(Path.Combine(dataFolder, folder));
        File.WriteAllText(Path.Combine(dataFolder, "statements", "stm-3fq8wz2k.md"), "---\n---\n");
        File.WriteAllText(Path.Combine(dataFolder, "terms", "trm-m8q3x6tp.md"), "---\n---\n");
        File.WriteAllText(Path.Combine(dataFolder, "sources", "src-r6t3n8wd.md"), "---\n---\n");
        File.WriteAllText(Path.Combine(dataFolder, "sources", "src-r6t3n8wd.pdf"), "%PDF");
        File.WriteAllText(Path.Combine(dataFolder, "pages", "pg-h3v8n2qd.md.0123456789abcdef.mcdarg-tmp"), "half a page");
        File.WriteAllText(Path.Combine(dataFolder, "journal", "2026-11-30", "20-34-16-123.md"), "---\n---\n");
        File.WriteAllText(Path.Combine(dataFolder, "journal", "2026-11-30", "20-34-16-123", "sources", "src-r6t3n8wd.pdf"), "%PDF");
        File.WriteAllText(Path.Combine(dataFolder, "settings.yaml"), "space-percent: 10\n");
        File.WriteAllText(Path.Combine(dataFolder, "history.yaml"), "2026-11-30T20:00Z: {taken: 4096, journal: 0, drive: 8192, free: 4096, memory: 1024, physical: 2048, reach: 1}\n");
        File.WriteAllText(Path.Combine(dataFolder, "mcdarg.lock"), "");
        File.WriteAllText(Path.Combine(dataFolder, "upload-x2.mcdarg-tmp"), "half an upload");
    }

    /// <summary>A setup folder whose setup.yaml names <paramref name="dataFolder"/>, with a log, an older log and the numbers on searches beside it.</summary>
    static void WriteSetupFolder(string setupFolder, string dataFolder)
    {
        Directory.CreateDirectory(setupFolder);
        File.WriteAllText(Path.Combine(setupFolder, "setup.yaml"), ServerProcess.SetupText(48800, dataFolder));
        File.WriteAllText(Path.Combine(setupFolder, "mcdarg.log"), "a line\n");
        File.WriteAllText(Path.Combine(setupFolder, "mcdarg.old.log"), "an older line\n");
        File.WriteAllText(Path.Combine(setupFolder, "searches.yaml"), "day: 2026-12-03\nsearches: 1\nempty: 0\nwidened: 0\nonly-through-terms: 0\n");
    }

    static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            string target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    /// <summary>A new, empty folder in the temporary folder, deleted after the test.</summary>
    string NewFolder()
    {
        string folder = Directory.CreateTempSubdirectory("mcdarg-test-").FullName;
        folders.Add(folder);
        return folder;
    }

    static ProcessStartInfo Start(params string[] arguments)
    {
        var start = new ProcessStartInfo(ServerProcess.ProgramPath())
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);
        return start;
    }

    static Task<(int Code, string Output)> RunAsync(params string[] arguments) => RunWithAsync(null, arguments);

    /// <summary>Runs the program with <paramref name="arguments"/> and returns its exit code and what it wrote to its standard output.</summary>
    static async Task<(int Code, string Output)> RunWithAsync(IReadOnlyDictionary<string, string>? environment, params string[] arguments)
    {
        var start = Start(arguments);
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
            start.Environment[name] = value;
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        var error = process.StandardError.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);
        Assert.Equal("", await error);
        return (process.ExitCode, await output);
    }
}
