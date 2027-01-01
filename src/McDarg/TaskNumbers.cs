using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace McDarg;

/// <summary>
/// The numbers of the tasks, which the server gives in one row for all of them and never gives
/// again. The last one stands in task-numbers.yaml at the top of the data folder, which the server
/// writes before it writes the new task, outside the journal, so that taking back a task's creation
/// does not free its number.
/// </summary>
internal static partial class TaskNumbers
{
    public const string FileName = "task-numbers.yaml";

    const string Comment = "# The last number given to a task, so that none is given twice.";

    [GeneratedRegex(@"^number: (?<number>[0-9]{1,9})\r?$", RegexOptions.Multiline)]
    private static partial Regex NumberLine();

    /// <summary>
    /// The highest number given so far: the one the file names, or a higher one that a task has,
    /// a faulty one included, or that a history names as merged into its task. A former name that is
    /// a number comes from another program and counts for nothing.
    /// A file that is missing or faulty thereby leaves the numbers of the tasks there are.
    /// </summary>
    public static int Load(string folder, IEnumerable<UserTask> tasks, IReadOnlyDictionary<string, byte[]> faulty)
    {
        int last = 0;
        try
        {
            string path = Path.Combine(folder, FileName);
            if (File.Exists(path) && YamlText.Read(File.ReadAllText(path)) is [{ RootNode: YamlDotNet.RepresentationModel.YamlMappingNode map }])
                last = new Fields(map, null, lineOffset: 0).Version("last") ?? 0;
        }
        catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException)
        {
            // The next number written makes the file whole again.
        }
        foreach (var task in tasks)
        {
            last = Math.Max(last, task.Number);
            foreach (string merged in task.History.SelectMany(entry => entry.Changes).Where(change => change.StartsWith("merged ", StringComparison.Ordinal)))
                last = Math.Max(last, Number(merged["merged ".Length..]) ?? 0);
        }
        foreach (var (_, content) in faulty.Where(file => Ids.KindOf(file.Key) == Kind.Task))
        {
            last = Math.Max(last, In(content) ?? 0);
        }
        return last;
    }

    /// <summary>The number that a task's file names, also one that is faulty elsewhere, or null.</summary>
    public static int? In(byte[] content) =>
        NumberLine().Match(Encoding.UTF8.GetString(content)) is { Success: true } line ? Number(line.Groups["number"].Value) : null;

    /// <summary>A text that is a task's number, such as 12, or null for any other.</summary>
    public static int? Number(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) && number > 0 ? number : null;

    /// <summary>Gives the next number and writes it, under the store's lock for writing.</summary>
    public static int Next(Store given)
    {
        var store = given.Real;
        int next = store.LastNumber + 1;
        store.KeepForBackups(FileName);
        try
        {
            SafeFile.Write(Path.Combine(store.Folder, FileName), Encoding.UTF8.GetBytes($"{Comment}\nlast: {next.ToString(CultureInfo.InvariantCulture)}\n"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChangeFailedException($"The task's number could not be written: {e.Message} Nothing was created.");
        }
        return store.LastNumber = next;
    }
}
