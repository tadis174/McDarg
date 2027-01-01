namespace McDarg;

/// <summary>
/// Writes a file so that no file stands half written on disk: the content goes into a new file
/// beside it, which is flushed to the drive and then exchanged for the old one. A crash leaves
/// either the old file or the new one, and at most a temporary file, which the next start removes.
/// </summary>
internal static class SafeFile
{
    public const string TemporarySuffix = ".mcdarg-tmp";

    /// <summary>Whether <paramref name="name"/> names a temporary file, of a write or of an upload, which the next start removes.</summary>
    public static bool IsTemporary(string name) => name.EndsWith(TemporarySuffix, StringComparison.Ordinal);

    public static void Write(string path, ReadOnlySpan<byte> content)
    {
        string temporary = $"{path}.{Guid.NewGuid():N}{TemporarySuffix}";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(content);
                file.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        catch
        {
            // A temporary file that cannot be deleted goes at the next start; the write's own
            // failure is what the caller learns.
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
