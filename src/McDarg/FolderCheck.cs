using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace McDarg;

/// <summary>What a check of the setup found: a refusal, or the warnings of a place the user may take.</summary>
internal sealed record Verdict(string? Refusal, IReadOnlyList<string> Warnings)
{
    public static readonly Verdict Fit = new(null, []);

    public static Verdict Refuse(string reason) => new(reason, []);
}

/// <summary>
/// Whether a folder is fit to be the data folder: refused where the store surely breaks or is lost,
/// on FAT32 and in McDarg's program folder; warned of, and the user may go on, where it costs space
/// or carries a risk the user may have a reason to take, on exFAT, on a network drive, in a folder
/// a sync program mirrors and in a git repository with a remote. The file system, the network drive
/// and most sync programs are recognized as Windows tells them, where the installer asks.
/// </summary>
internal static partial class FolderCheck
{
    /// <summary>A folder as the setup keeps it: a full path without a separator at its end, unless it is a drive's root.</summary>
    public static string Normalize(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));

    public static Verdict Check(string folder, string programFolder)
    {
        if (!Path.IsPathFullyQualified(folder))
            return Verdict.Refuse($"{folder} is no full path, such as C:\\Users\\Name\\McDarg.");
        string path = Normalize(folder);
        // A name holding such a character would fail only when the folder is created, after the installation.
        string[] names = path[Path.GetPathRoot(path)!.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        if (names.Any(name => name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            return Verdict.Refuse($"{path} holds a character that the name of a folder cannot hold, such as | or *.");
        if (File.Exists(path))
            return Verdict.Refuse($"{path} is a file, not a folder.");
        if (Within(path, Normalize(programFolder)))
            return Verdict.Refuse($"{path} lies in McDarg's program folder, whose files an update replaces and an uninstall removes.");
        // A folder still to be created lies where the nearest folder above it that exists lies.
        string? existing = NearestExisting(path);
        if (existing is null)
            return Verdict.Refuse($"{Path.GetPathRoot(path)} does not exist or cannot be reached.");

        var warnings = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            var (refusal, volumeWarnings) = Volume(path, existing);
            if (refusal is not null)
                return Verdict.Refuse(refusal);
            warnings.AddRange(volumeWarnings);
        }
        if (SyncProgram(path, existing) is string program)
            warnings.Add($"{path} lies in a folder that {program} mirrors to other machines. It writes into the folder as well and can overwrite McDarg's files.");
        if (RepositoryWithRemote(existing) is string repository)
            warnings.Add($"{path} lies in the git repository {repository}, which has a remote. Private knowledge belongs in no repository that is pushed elsewhere.");
        return new Verdict(null, warnings);
    }

    /// <summary>Whether a full path is the folder or lies below it, as the system compares paths.</summary>
    public static bool Within(string path, string folder)
    {
        var comparison = OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        return path.Equals(folder, comparison)
            || path.StartsWith(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar, comparison);
    }

    static string? NearestExisting(string path)
    {
        for (string? folder = path; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Directory.Exists(folder))
                return folder;
        }
        return null;
    }

    /// <summary>
    /// The file system and the kind of drive of the volume that holds <paramref name="existing"/>,
    /// which may be mounted in a folder of another drive. A volume Windows cannot describe is
    /// neither refused nor warned of.
    /// </summary>
    [SupportedOSPlatform("windows")]
    static (string? Refusal, List<string> Warnings) Volume(string path, string existing)
    {
        var warnings = new List<string>();
        var volume = new char[1024];
        if (!GetVolumePathName(existing, volume, volume.Length))
            return (null, warnings);
        string root = new string(volume).TrimEnd('\0');
        if (GetDriveType(root) == DriveRemote)
            warnings.Add($"{path} lies on a network drive, where McDarg does not always notice a change made from another machine.");
        var name = new char[64];
        if (GetVolumeInformation(root, null, 0, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, name, name.Length))
        {
            string fileSystem = new string(name).TrimEnd('\0');
            // FAT32 and the older FAT hold at most 65,534 entries in a folder, and a name such as
            // stm-k2m4x7pq.md takes three of them, so that about 21,800 such files fit.
            if (fileSystem is "FAT" or "FAT32")
                return ($"{path} lies on a drive formatted with {fileSystem}, whose folders hold about 21,800 of McDarg's files at most, after which it could store nothing more. Choose a drive formatted with NTFS.", warnings);
            if (fileSystem == "exFAT")
                warnings.Add($"{path} lies on a drive formatted with exFAT, where each small file can take up to 128 KB, so that 10,000 statements take more than a gigabyte.");
        }
        return (null, warnings);
    }

    /// <summary>The sync program that mirrors the folder, where one is recognized.</summary>
    static string? SyncProgram(string path, string existing)
    {
        var roots = new List<(string Program, string Folder)>();
        if (OperatingSystem.IsWindows())
            roots.AddRange(RegisteredSyncRoots());
        // OneDrive names its folders in environment variables, also where it registers none.
        foreach (string variable in new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" })
        {
            if (Environment.GetEnvironmentVariable(variable) is { Length: > 0 } folder && Path.IsPathFullyQualified(folder))
                roots.Add(("OneDrive", folder));
        }
        foreach (var (program, folder) in roots)
        {
            if (Within(path, Normalize(folder)))
                return program;
        }
        // Syncthing marks the top of each folder it mirrors with .stfolder.
        for (string? folder = existing; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            if (Path.Exists(Path.Combine(folder, ".stfolder")))
                return "Syncthing";
        }
        return null;
    }

    /// <summary>
    /// The folders that programs syncing through Windows' cloud files, such as OneDrive and iCloud,
    /// registered for this user, each with the program's name as its registration begins.
    /// </summary>
    [SupportedOSPlatform("windows")]
    static List<(string Program, string Folder)> RegisteredSyncRoots()
    {
        var roots = new List<(string Program, string Folder)>();
        try
        {
            string? user = WindowsIdentity.GetCurrent().User?.Value;
            using var manager = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\SyncRootManager");
            if (user is null || manager is null)
                return roots;
            foreach (string registration in manager.GetSubKeyNames())
            {
                using var userRoots = manager.OpenSubKey(registration + @"\UserSyncRoots");
                if (userRoots?.GetValue(user) is string folder && Path.IsPathFullyQualified(folder))
                    roots.Add((registration.Split('!')[0], folder));
            }
        }
        catch (Exception e) when (e is SecurityException or UnauthorizedAccessException or IOException)
        {
            // Registrations that cannot be read recognize nothing; the other ways still apply.
        }
        return roots;
    }

    /// <summary>
    /// The innermost git repository that holds <paramref name="existing"/>, where it has a remote.
    /// Git does not track a repository inside another one's folder, so the innermost one decides.
    /// </summary>
    static string? RepositoryWithRemote(string existing)
    {
        for (string? folder = existing; folder is not null; folder = Path.GetDirectoryName(folder))
        {
            string marker = Path.Combine(folder, ".git");
            string? gitFolder = Directory.Exists(marker) ? marker : File.Exists(marker) ? LinkedGitFolder(marker, folder) : null;
            if (gitFolder is not null)
                return HasRemote(gitFolder) ? folder : null;
        }
        return null;
    }

    /// <summary>The git folder that a worktree's or a submodule's file .git names.</summary>
    static string? LinkedGitFolder(string file, string folder)
    {
        const string Prefix = "gitdir:";
        try
        {
            string line = File.ReadLines(file).FirstOrDefault() ?? "";
            return line.StartsWith(Prefix, StringComparison.Ordinal)
                ? Path.GetFullPath(Path.Combine(folder, line[Prefix.Length..].Trim()))
                : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static bool HasRemote(string gitFolder)
    {
        try
        {
            // A worktree's git folder names the repository's common folder, which holds the configuration.
            string common = gitFolder;
            string commonFile = Path.Combine(gitFolder, "commondir");
            if (File.Exists(commonFile))
                common = Path.GetFullPath(Path.Combine(gitFolder, File.ReadAllText(commonFile).Trim()));
            string configuration = Path.Combine(common, "config");
            return File.Exists(configuration) && File.ReadLines(configuration).Any(line => RemoteSection().IsMatch(line));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [GeneratedRegex(@"^\s*\[\s*remote\s+""")]
    private static partial Regex RemoteSection();

    const uint DriveRemote = 4;

    [DllImport("kernel32.dll", EntryPoint = "GetVolumePathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetVolumePathName(string fileName, [Out] char[] volumePathName, int bufferLength);

    [DllImport("kernel32.dll", EntryPoint = "GetDriveTypeW", CharSet = CharSet.Unicode)]
    static extern uint GetDriveType(string rootPathName);

    [DllImport("kernel32.dll", EntryPoint = "GetVolumeInformationW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool GetVolumeInformation(string rootPathName, [Out] char[]? volumeNameBuffer, int volumeNameSize,
        IntPtr volumeSerialNumber, IntPtr maximumComponentLength, IntPtr fileSystemFlags,
        [Out] char[] fileSystemNameBuffer, int fileSystemNameSize);
}
