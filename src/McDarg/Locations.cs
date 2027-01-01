namespace McDarg;

/// <summary>How the server compares the locations of references, and which of them are paths on its own machine.</summary>
internal static class Locations
{
    /// <summary>A location as two of them are compared: a backslash counts as a slash.</summary>
    public static string Key(string location) => location.Replace('\\', '/');

    /// <summary>
    /// The files that a location may name a part of, the shortest first. A part of a file is
    /// recorded at the file's location, then # and the part's name, while a path and a part's name
    /// can each hold a # as well.
    /// </summary>
    public static IEnumerable<string> FilesOfPart(string location)
    {
        for (int mark = location.IndexOf('#'); mark >= 0; mark = location.IndexOf('#', mark + 1))
            yield return location[..mark];
    }

    /// <summary>
    /// The full path of a location on this machine, also where the location gives it as a file: address,
    /// or null for a web address, for a path as another system writes it and for one that does not
    /// stand on its own.
    /// </summary>
    public static string? PathHere(string location)
    {
        if (location.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(location, UriKind.Absolute, out var address))
            location = address.LocalPath + Uri.UnescapeDataString(address.Fragment);
        return Path.IsPathFullyQualified(location) && !location.Contains('\0') ? Path.GetFullPath(location) : null;
    }
}
