namespace McDarg.Tests;

/// <summary>A data folder of its own in the temporary folder, holding the entries a test writes into it.</summary>
public sealed class TestStore : IDisposable
{
    public string Folder { get; } = Directory.CreateTempSubdirectory("mcdarg-data-").FullName;

    /// <summary>The record of a judgment or an act by <paramref name="model"/>, as docs/format.md writes it.</summary>
    public static string Judged(string model = "claude-opus-5-5") =>
        $"{{by: claude-code/2.1.331, model: {model}, at: 2026-11-27T20:08:03.123Z}}";

    /// <summary>Writes a file at <paramref name="path"/> within the data folder.</summary>
    public TestStore Write(string path, string text)
    {
        string full = Path.Combine(Folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return this;
    }

    /// <summary>Writes a statement without evidence, tags or trust.</summary>
    public TestStore Statement(string id, string text) => Write($"statements/{id}.md", $"---\nversion: 1\nwritten: {Judged()}\n---\n{text}\n");

    public void Dispose()
    {
        for (int attempt = 0; attempt < 50 && Directory.Exists(Folder); attempt++)
        {
            try { Directory.Delete(Folder, recursive: true); }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}
