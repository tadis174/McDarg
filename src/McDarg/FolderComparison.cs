using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;

namespace McDarg;

/// <summary>
/// A new read of what a reference names, by a client or by the server itself.
/// <paramref name="Fingerprints"/> holds those under which it counts as unchanged, its own first and
/// then those it has with other line endings, and none where it is gone.
/// <paramref name="PartOf"/> names the file where the server found a part gone with it.
/// <paramref name="IsFolder"/> says that a folder stands there, which has no fingerprint to compare.
/// </summary>
internal sealed record FileRead(string Location, IReadOnlyList<string> Fingerprints, string? PartOf = null, bool IsFolder = false)
{
    public bool Gone => Fingerprints.Count == 0;

    /// <summary>Whether the reference recorded with this fingerprint is unchanged; one recorded without a fingerprint never is, since nothing tells.</summary>
    public bool Same(string? recorded) => recorded is not null && Fingerprints.Contains(recorded);
}

/// <summary>
/// The server's own look at the files below a folder, for a client that names the folder alone. It
/// reads the files that references name and no others, and only for their fingerprints. The client
/// and the server are on one machine, since the server answers no other one.
/// </summary>
internal sealed partial class FolderComparison
{
    // Windows' error for a name that no file can have, such as one holding a <, as the names of a library's generic types do.
    const int InvalidName = unchecked((int)0x8007007B);

    enum Found { File, Gone, Closed }

    readonly Dictionary<string, (SourceRead Read, DateTime? MissingSince)> compared = new(StringComparer.Ordinal);

    FolderComparison(string folder) => Folder = folder;

    /// <summary>The folder's full path.</summary>
    public string Folder { get; }

    /// <summary>What the look found of each reference that it could compare or that is gone.</summary>
    public List<FileRead> Reads { get; } = [];

    /// <summary>The files recorded in parts alone, with the number of their parts: nothing tells the server whether such a file changed.</summary>
    public SortedDictionary<string, int> InPartsAlone { get; } = new(StringComparer.Ordinal);

    /// <summary>The files that another program holds or that are closed to the server.</summary>
    public SortedSet<string> Closed { get; } = new(StringComparer.Ordinal);

    /// <summary>How many references never named one file on a disk, such as a pattern or a file in a commit.</summary>
    public int NoFile { get; private set; }

    /// <summary>How many locations below the folder belong to references that the request's address hides.</summary>
    public int Hidden { get; private set; }

    /// <summary>Whether no reference that the address shows lies below the folder.</summary>
    public bool Empty => compared.Count == 0;

    /// <summary>Whether the reference still is as the look found it, so that a report another call made meanwhile stands.</summary>
    public bool Stands(Source source) => compared.TryGetValue(source.Id, out var state) && state == (source.Read, source.MissingSince);

    /// <summary>A location as the answer names it, by its path below the folder.</summary>
    public string Shown(string location) => Path.GetRelativePath(Folder, Locations.PathHere(location)!);

    /// <summary>
    /// Whether a path that is not there never named one file on a disk: a part of a folder that is
    /// there; a file in a commit, written as the repository, @, the commit, a colon and the file; or
    /// a pattern, which only Windows tells from a file's name, since no name there holds a *. The
    /// name of a part, from # on, can hold any character.
    /// </summary>
    static bool NamesNoFile(string path)
    {
        string name = Path.GetFileName(path);
        if (name.IndexOf('#') is > 0 and var mark && Directory.Exists(path[..(path.Length - name.Length + mark)]))
            return true;
        if (InCommit().IsMatch(path))
            return true;
        if (!OperatingSystem.IsWindows())
            return false;
        var belowRoot = path.AsSpan(Path.GetPathRoot(path)!.Length);
        int part = belowRoot.IndexOf('#');
        return (part < 0 ? belowRoot : belowRoot[..part]).IndexOfAny(":*?") >= 0;
    }

    [GeneratedRegex("@[0-9a-f]{7,64}:", RegexOptions.IgnoreCase)]
    private static partial Regex InCommit();

    /// <summary>
    /// Reads the files below <paramref name="folder"/> that references name, or refuses. It holds
    /// the store only while it collects the references, since reading hundreds of files takes
    /// seconds, during which other calls go on.
    /// </summary>
    public static (FolderComparison? Comparison, CallToolResult? Refusal) Of(DataFolder data, Viewer viewer, string folder)
    {
        folder = Tools.Clean(folder);
        if (Tools.OneLineOnly("folder", folder) is { } badFolder)
            return (null, badFolder);
        if (Locations.PathHere(folder) is not { } path)
            return (null, Tools.Refuse($"folder is {folder}, which is no whole path on the machine McDarg runs on, so it cannot compare the files there. Give the whole path, or, for files on another machine, their fingerprints in references."));
        path = Path.TrimEndingDirectorySeparator(path);
        if (!Directory.Exists(path))
            return (null, Tools.Refuse($"There is no folder {path} on the machine McDarg runs on, so nothing was compared or recorded. Check the path, or ask the user to connect its drive; for files on another machine, give their fingerprints in references."));

        var comparison = new FolderComparison(path);
        var references = new List<Source>();
        var collected = Tools.Reading(data, viewer, store =>
        {
            references.AddRange(store.Sources.Values.Where(Below));
            comparison.Hidden = store.Real.Sources.Values.Where(source => Below(source) && store.IsHidden(source.Id))
                .Select(source => Locations.Key(source.Location!)).Distinct(StringComparer.Ordinal).Count();
            return Tools.Answer("");
        });
        if (collected.IsError == true)
            return (null, collected);
        comparison.Read(references);
        // A drive disconnected meanwhile would show every file after it as gone.
        return Directory.Exists(path)
            ? (comparison, null)
            : (null, Tools.Refuse($"The folder {path} went away while McDarg read its files, so nothing was recorded. Ask the user to connect its drive, then repeat the call."));

        bool Below(Source source) => !source.IsCopy && source.Location is not null
            && Locations.PathHere(source.Location) is { } file && FolderCheck.Within(file, path);
    }

    void Read(List<Source> references)
    {
        foreach (var source in references)
            compared[source.Id] = (source.Read, source.MissingSince);
        var keys = references.Select(source => Locations.Key(source.Location!)).ToHashSet(StringComparer.Ordinal);
        foreach (var group in references.GroupBy(source => Locations.Key(source.Location!), StringComparer.Ordinal))
        {
            string location = group.First().Location!, path = Locations.PathHere(location)!;
            if (Directory.Exists(path))
            {
                Reads.Add(new FileRead(location, [], IsFolder: true));
                continue;
            }
            // The file with a reference of its own that this may be a part of, found as check_references finds a file's parts.
            string? whole = Locations.FilesOfPart(group.Key).FirstOrDefault(keys.Contains);
            // A path can hold a # itself, so a location is a part's only where a file stands at what comes before one.
            if (!File.Exists(path))
            {
                if (Locations.FilesOfPart(path).FirstOrDefault(File.Exists) is { } file)
                {
                    // The reference to the whole file says whether its parts can have changed.
                    if (whole is null)
                        InPartsAlone[Shown(file)] = InPartsAlone.GetValueOrDefault(Shown(file)) + group.Count();
                    continue;
                }
                if (NamesNoFile(path))
                {
                    NoFile += group.Count();
                    continue;
                }
            }
            IReadOnlyList<string> fingerprints = [];
            var found = Open(path, stream => fingerprints = Fingerprints(stream, group.Select(source => source.Read.Fingerprint)));
            if (found == Found.Closed)
                Closed.Add(Shown(location));
            else
                Reads.Add(new FileRead(location, fingerprints, found == Found.Gone ? whole : null));
        }
    }

    /// <summary>Opens a file and reads it, or says what stands in the way.</summary>
    static Found Open(string path, Action<FileStream> read)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 65_536, FileOptions.SequentialScan);
            read(stream);
            return Found.File;
        }
        // The name of a part whose file is gone can be longer than a file's.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or PathTooLongException || e.HResult == InvalidName)
        {
            return Found.Gone;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Found.Closed;
        }
    }

    /// <summary>
    /// The fingerprints under which a file counts as unchanged: its own and, where a reference holds
    /// another one, those it has once all its lines end alike, in a line feed or in a carriage return
    /// and a line feed. Git rewrites a file's line endings when it checks the file out, while the text
    /// stays the same.
    /// </summary>
    static IReadOnlyList<string> Fingerprints(FileStream file, IEnumerable<string?> recorded)
    {
        string own = Print(SHA256.HashData(file));
        if (recorded.All(fingerprint => fingerprint is null || fingerprint == own))
            return [own];

        file.Position = 0;
        using var withoutReturns = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var withReturns = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var piece = new byte[65_536];
        // A return that ends the piece before comes on top.
        var shorter = new byte[piece.Length + 1];
        var longer = new byte[2 * piece.Length];
        bool afterReturn = false;
        for (int count; (count = file.Read(piece)) > 0;)
        {
            int inShorter = 0, inLonger = 0;
            foreach (byte one in piece.AsSpan(0, count))
            {
                if (one == '\n')
                {
                    if (!afterReturn)
                        longer[inLonger++] = (byte)'\r';
                    shorter[inShorter++] = one;
                }
                else
                {
                    // The return before ended no line, so it stays.
                    if (afterReturn)
                        shorter[inShorter++] = (byte)'\r';
                    if (one != '\r')
                        shorter[inShorter++] = one;
                }
                longer[inLonger++] = one;
                afterReturn = one == '\r';
            }
            withoutReturns.AppendData(shorter, 0, inShorter);
            withReturns.AppendData(longer, 0, inLonger);
        }
        if (afterReturn)
            withoutReturns.AppendData("\r"u8);
        return [own, Print(withoutReturns.GetHashAndReset()), Print(withReturns.GetHashAndReset())];
    }

    static string Print(byte[] hash) => "sha256:" + Convert.ToHexStringLower(hash);
}
