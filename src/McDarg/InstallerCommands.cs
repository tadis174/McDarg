using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace McDarg;

/// <summary>
/// The commands that McDarg's installer for Windows runs, so that each check of the setup
/// exists once, in the program, rather than a second time in the installer's script. Each answers
/// on the standard output, which the installer captures: a line "refused: reason" and the exit
/// code 1, or a line "warning: reason" for each risk the user may take and the exit code 0. An
/// unknown command ends with the exit code 2. The program has no window, so a terminal shows these
/// lines only where the output is redirected: a person changes the setup by starting the installer
/// again.
/// </summary>
internal static class InstallerCommands
{
    const string Usage = "Usage: McDarg [--setup-folder <folder>] [check-folder <folder> <program folder> | check-port <port> <program folder> | show-setup | write-setup <folder> <port> | stop-server <program folder> | delete-data]";

    /// <summary>The program's file in its program folder.</summary>
    public static string ProgramFile => OperatingSystem.IsWindows() ? "McDarg.exe" : "McDarg";

    public static int Run(string[] command, string setupFolder) => command switch
    {
        ["check-folder", var folder, var programFolder] => Answer(FolderCheck.Check(folder, programFolder)),
        ["check-port", var port, var programFolder] => Answer(PortCheck.Check(port, programFolder)),
        ["show-setup"] => ShowSetup(setupFolder),
        ["write-setup", var folder, var port] => WriteSetup(setupFolder, folder, port),
        ["stop-server", var programFolder] => StopServer(setupFolder, programFolder),
        ["delete-data"] => DeleteData(setupFolder),
        _ => Unknown(),
    };

    static int Answer(Verdict verdict)
    {
        if (verdict.Refusal is not null)
            return Refused(verdict.Refusal);
        Write(string.Concat(verdict.Warnings.Select(warning => $"warning: {warning}\n")));
        return 0;
    }

    /// <summary>The data folder on the first line, empty while none is chosen, and the port on the second.</summary>
    static int ShowSetup(string setupFolder)
    {
        Setup setup;
        try
        {
            setup = Setup.Read(setupFolder);
        }
        catch (SetupException e)
        {
            return Refused(e.Message);
        }
        Write($"{setup.DataFolder}\n{setup.Port}\n");
        return 0;
    }

    /// <summary>
    /// Writes setup.yaml and creates the data folder, which the server does not create, since a
    /// missing data folder can be a drive that is not connected. The installer's pages checked
    /// both values before the installation, and the user took their warnings; checking again here
    /// keeps a refused value out of setup.yaml all the same.
    /// </summary>
    static int WriteSetup(string setupFolder, string folder, string port)
    {
        var folderVerdict = FolderCheck.Check(folder, AppContext.BaseDirectory);
        if (folderVerdict.Refusal is not null)
            return Refused(folderVerdict.Refusal);
        var portVerdict = PortCheck.Check(port, AppContext.BaseDirectory);
        if (portVerdict.Refusal is not null)
            return Refused(portVerdict.Refusal);
        PortCheck.TryParse(port, out int number);

        string dataFolder = FolderCheck.Normalize(folder);
        try
        {
            Directory.CreateDirectory(dataFolder);
            Setup.Write(setupFolder, dataFolder, number);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Refused($"The setup could not be written: {e.Message}");
        }
        return 0;
    }

    /// <summary>
    /// Ends every McDarg that runs from <paramref name="programFolder"/>, before the installer
    /// replaces or removes its files, and says so in the log. A program without a window cannot be
    /// asked to close, so it is ended as a crash would end it, and its next start takes back a
    /// change that the end cut off.
    /// </summary>
    static int StopServer(string setupFolder, string programFolder)
    {
        string program = Path.Combine(FolderCheck.Normalize(programFolder), ProgramFile);
        int ended = 0;
        string? refusal = null;
        foreach (var process in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ProgramFile)))
        {
            using (process)
            {
                if (refusal is not null || process.Id == Environment.ProcessId || !RunsFrom(process, program))
                    continue;
                try
                {
                    process.Kill();
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException)
                {
                    // It may have ended meanwhile; the wait below tells.
                }
                if (process.WaitForExit(TimeSpan.FromSeconds(10)))
                    ended++;
                else
                    refusal = $"McDarg, process {process.Id}, did not end within 10 s.";
            }
        }
        // The servers already ended are named in the log also where a later one did not end.
        if (ended > 0)
            ServerLog.Open(setupFolder).Write("McDarg was ended by its installer, before it replaced or removed the program's files.");
        return refusal is null ? 0 : Refused(refusal);
    }

    static bool RunsFrom(Process process, string program)
    {
        try
        {
            return string.Equals(process.MainModule?.FileName, program, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            // Such as another user's process, which this user cannot look into.
            return false;
        }
    }

    /// <summary>
    /// Deletes McDarg's data, on the user's confirmation in the uninstaller: in the data
    /// folder only what McDarg keeps there, as <see cref="DeleteStore"/> says; then setup.yaml
    /// with the log and the numbers on searches, unless something could not be deleted, since setup.yaml then says where it is
    /// left; and each of the two folders where nothing is left in it, the data folder being the
    /// setup folder included. While a server uses the data folder, it holds the lock file, and
    /// nothing is deleted; nor is anything where the lock file cannot be locked, since nothing
    /// then tells whether a server uses the folder.
    /// </summary>
    static int DeleteData(string setupFolder)
    {
        Setup setup;
        try
        {
            setup = Setup.Read(setupFolder);
        }
        catch (SetupException e)
        {
            return Refused(e.Message);
        }

        var lines = new StringBuilder();
        bool failed = false;
        string? data = setup.DataFolder;
        if (data is not null && !Directory.Exists(data))
        {
            lines.Append($"kept: The data folder {data} is missing, so nothing in it could be deleted.\n");
            data = null;
        }
        if (data is not null)
        {
            if (InUse(data) is string inUse)
                return Refused(inUse);
            try
            {
                DeleteStore(data, Delete);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Append($"failed: The data folder {data} could not be read: {e.Message}\n");
                failed = true;
            }
        }
        if (!failed)
        {
            foreach (string name in new[] { Setup.FileName, ServerLog.FileName, ServerLog.OldFileName, SearchCounts.FileName })
                Delete(Path.Combine(setupFolder, name));
        }
        if (data is not null && !RemoveIfEmpty(data, Delete))
        {
            lines.Append(failed
                ? $"kept: The data folder {data} stays, since not everything in it could be deleted.\n"
                : $"kept: The data folder {data} stays, since it holds files that are not McDarg's.\n");
        }
        RemoveIfEmpty(setupFolder, Delete);
        Write(lines.ToString());
        return failed ? 1 : 0;

        void Delete(string path)
        {
            try
            {
                if (Directory.Exists(path))
                    Directory.Delete(path, recursive: true);
                else if (File.Exists(path))
                    File.Delete(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lines.Append($"failed: {path} could not be deleted: {e.Message}\n");
                failed = true;
            }
        }
    }

    /// <summary>
    /// Deletes what McDarg keeps in <paramref name="data"/>, as docs/format.md names it, and
    /// nothing else: in each kind's folder the files that an identifier of that kind names, in the
    /// journal the folders of its days with the entries and the previous contents of their
    /// changes and the record of the trimmed days, the temporary files of writes and uploads, task-numbers.yaml, settings.yaml, reads.yaml, history.yaml and the lock
    /// file. A folder goes only where nothing is left in it, so that a folder of the user's own
    /// that bears one of these names keeps what McDarg did not put there. A backup takes the
    /// same files, but for the lock file, the temporary files and a day of the journal that the
    /// trimming renamed to delete it, as <see cref="Backup"/> says, so a change of what McDarg
    /// keeps in the data folder changes both.
    /// </summary>
    static void DeleteStore(string data, Action<string> delete)
    {
        foreach (Kind kind in Ids.KindsWithFiles)
        {
            string folder = Path.Combine(data, Ids.Folder(kind));
            if (!Directory.Exists(folder))
                continue;
            foreach (string file in Directory.EnumerateFiles(folder).ToList())
            {
                string name = Path.GetFileName(file);
                int dot = name.IndexOf('.');
                if (Ids.KindOf(dot < 0 ? name : name[..dot]) == kind || SafeFile.IsTemporary(name))
                    delete(file);
            }
            RemoveIfEmpty(folder, delete);
        }

        string journal = Path.Combine(data, Journal.FolderName);
        if (Directory.Exists(journal))
        {
            foreach (string day in Directory.EnumerateDirectories(journal).Where(day => Journal.IsDay(Path.GetFileName(day))).ToList())
            {
                foreach (string entry in Directory.EnumerateFileSystemEntries(day).ToList())
                {
                    string name = Path.GetFileName(entry);
                    if (Journal.IsChange(name) || SafeFile.IsTemporary(name))
                        delete(entry);
                }
                RemoveIfEmpty(day, delete);
            }
            delete(Path.Combine(journal, Journal.TrimmedFileName));
            foreach (string file in Directory.EnumerateFiles(journal, "*" + SafeFile.TemporarySuffix).ToList())
                delete(file);
            RemoveIfEmpty(journal, delete);
        }

        foreach (string file in Directory.EnumerateFiles(data, "*" + SafeFile.TemporarySuffix).ToList())
            delete(file);
        delete(Path.Combine(data, TaskNumbers.FileName));
        delete(Path.Combine(data, Settings.FileName));
        delete(Path.Combine(data, Reads.FileName));
        delete(Path.Combine(data, History.FileName));
        delete(Path.Combine(data, DataFolder.LockFileName));
    }

    /// <summary>Deletes <paramref name="folder"/> where it exists and nothing is left in it, unless it is a drive's root; false where it stays.</summary>
    static bool RemoveIfEmpty(string folder, Action<string> delete)
    {
        if (!Directory.Exists(folder))
            return true;
        if (Directory.EnumerateFileSystemEntries(folder).Any() || Path.GetPathRoot(folder) == folder)
            return false;
        delete(folder);
        return !Directory.Exists(folder);
    }

    /// <summary>Why the data folder must not be deleted now, or null where no server uses it.</summary>
    static string? InUse(string dataFolder)
    {
        string lockFile = Path.Combine(dataFolder, DataFolder.LockFileName);
        if (!File.Exists(lockFile))
            return null;
        try
        {
            using var _ = FolderLock.Open(lockFile, FileMode.Open);
            return null;
        }
        catch (IOException e) when (FolderLock.HeldElsewhere(e))
        {
            return $"McDarg still uses the data folder {dataFolder}.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return $"Whether McDarg still uses the data folder {dataFolder} cannot be told: {e.Message}";
        }
    }

    static int Refused(string reason)
    {
        Write($"refused: {reason}\n");
        return 1;
    }

    static int Unknown()
    {
        Console.Error.WriteLine(Usage);
        return 2;
    }

    // Inno Setup reads the captured output as UTF-8, by its source, whatever the machine's code
    // page, and a program without a console has no code page of its own to write in.
    static void Write(string text)
    {
        using var output = Console.OpenStandardOutput();
        output.Write(Encoding.UTF8.GetBytes(text));
    }
}
