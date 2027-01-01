using System.Globalization;
using System.Text;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>
/// The server's numbers on the searches with words of each day in UTC, from the tool search in the
/// form for use and from the web view's search: how many searches there were, how many came back
/// empty, how many a term widened, and how many hits only the widening brought. The server counts
/// in memory and keeps the day's numbers in searches.yaml beside its log, written at most once a
/// minute while they change and when it stops, since on Windows the installer and a shutdown end
/// the server without notice; such an end costs at most a minute of searches. Once the day has
/// ended, at its end or at the next start, the server writes the day's numbers into its log,
/// without the words searched for, and counts the new day from zero.
/// </summary>
internal sealed class SearchCounts
{
    public const string FileName = "searches.yaml";

    // A look at the day waits at most this long, so that a clock set anew or a machine woken from
    // sleep still finds the day's end within a minute, and the file is written at most this often.
    static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(1);

    readonly Lock gate = new();
    readonly ServerLog log;
    readonly string path;

    DateTime day;
    int searches, empty, widened, onlyThroughTerms;
    bool unsaved, writeFailed;

    public SearchCounts(ServerLog log, string setupFolder)
    {
        this.log = log;
        path = Path.Combine(setupFolder, FileName);
        day = DateTime.UtcNow.Date;
        Read();
        lock (gate)
            EndDayIfOver();
    }

    /// <summary>Counts a search with words, in the day it falls into.</summary>
    public void Count(bool foundNothing, bool termWidened, int hitsOnlyThroughTerms)
    {
        lock (gate)
        {
            EndDayIfOver();
            searches++;
            if (foundNothing)
                empty++;
            if (termWidened)
                widened++;
            onlyThroughTerms += hitsOnlyThroughTerms;
            unsaved = true;
        }
    }

    /// <summary>How long to wait before looking again whether the day has ended.</summary>
    public static TimeSpan UntilNextLook()
    {
        var now = DateTime.UtcNow;
        // A moment past midnight, so that the look finds the new day.
        var untilEnd = now.Date.AddDays(1) - now + TimeSpan.FromMilliseconds(50);
        return untilEnd < LongestWait ? untilEnd : LongestWait;
    }

    /// <summary>
    /// Writes the numbers of the day counted into the log where that day has ended, and keeps the
    /// numbers in searches.yaml where they changed since the last write.
    /// </summary>
    public void Look()
    {
        lock (gate)
        {
            EndDayIfOver();
            Save();
        }
    }

    /// <summary>
    /// Takes over the numbers searches.yaml holds. A file that cannot be read goes into the log,
    /// and the numbers start anew.
    /// </summary>
    void Read()
    {
        if (!File.Exists(path))
            return;
        try
        {
            var documents = YamlText.Read(File.ReadAllText(path, new UTF8Encoding(false, throwOnInvalidBytes: true)));
            if (documents.Count == 0 || documents[0].RootNode is not YamlMappingNode root)
                throw new FaultException("The file holds no numbers.");
            DateTime? fileDay = null;
            var numbers = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var (key, value) in root.Children)
            {
                string? name = (key as YamlScalarNode)?.Value;
                string? text = (value as YamlScalarNode)?.Value;
                if (name == "day")
                {
                    fileDay = DateTime.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
                        ? parsed.Date
                        : throw new FaultException($"Line {key.Start.Line}: day is {text ?? "a group"}, where a date such as 2026-12-03 belongs.");
                }
                else if (name is "searches" or "empty" or "widened" or "only-through-terms")
                {
                    numbers[name] = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                        ? number
                        : throw new FaultException($"Line {key.Start.Line}: {name} is {text ?? "a group"}, where a whole number from 0 on belongs.");
                }
                else
                {
                    throw new FaultException($"Line {key.Start.Line}: {name ?? "a group"} is no field of the file.");
                }
            }
            day = fileDay ?? throw new FaultException("The file names no day.");
            searches = numbers.GetValueOrDefault("searches");
            empty = numbers.GetValueOrDefault("empty");
            widened = numbers.GetValueOrDefault("widened");
            onlyThroughTerms = numbers.GetValueOrDefault("only-through-terms");
        }
        catch (Exception e) when (e is FaultException or IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            day = DateTime.UtcNow.Date;
            searches = empty = widened = onlyThroughTerms = 0;
            string reason = e is DecoderFallbackException ? "The file is not valid UTF-8." : e.Message;
            log.Write($"{FileName} could not be read, so the numbers on today's searches count anew: {reason}");
        }
    }

    /// <summary>
    /// Writes the numbers of the day counted into the log where that day has ended, counts the new
    /// day from zero, and keeps that in searches.yaml at once, so that a later start does not write
    /// the ended day's numbers a second time.
    /// </summary>
    void EndDayIfOver()
    {
        var today = DateTime.UtcNow.Date;
        if (today == day)
            return;
        log.Write($"Searches on {Clock.Day(day)} in UTC: {searches} with words, {empty} came back empty, {widened} widened by a term, "
            + $"{onlyThroughTerms} {(onlyThroughTerms == 1 ? "hit" : "hits")} found only through a term's other names.");
        day = today;
        searches = empty = widened = onlyThroughTerms = 0;
        unsaved = true;
        Save();
    }

    /// <summary>
    /// Writes searches.yaml where the numbers changed since the last write, as a new file that
    /// replaces the old one. A write that fails goes into the log once and is tried again at the
    /// next look.
    /// </summary>
    void Save()
    {
        if (!unsaved)
            return;
        string text = string.Create(CultureInfo.InvariantCulture,
            $"# The numbers on the searches with words of the day in UTC, which McDarg counts, writes here at most once a minute and puts into its log once the day has ended.\nday: {Clock.Day(day)}\nsearches: {searches}\nempty: {empty}\nwidened: {widened}\nonly-through-terms: {onlyThroughTerms}\n");
        try
        {
            SafeFile.Write(path, Encoding.UTF8.GetBytes(text));
            unsaved = false;
            writeFailed = false;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            if (!writeFailed)
                log.Write($"{FileName} could not be written, so the numbers on today's searches may be lost at the next end of the server: {e.Message}");
            writeFailed = true;
        }
    }
}

/// <summary>
/// Looks at the numbers on searches at least once a minute: it writes a day's numbers into the log
/// once the day in UTC has ended, keeps the numbers in searches.yaml while they change, and keeps
/// them there when the server stops.
/// </summary>
internal sealed class SearchCountsWriter(SearchCounts counts) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (true)
            {
                await Task.Delay(SearchCounts.UntilNextLook(), stoppingToken);
                counts.Look();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        counts.Look();
    }
}
