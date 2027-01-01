using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace McDarg;

/// <summary>
/// The five figures the web view's header shows: the space the data folder takes against its
/// drive, the memory the server holds against physical memory, the days the journal reaches back,
/// the statements that wait for a check against all statements, and the tasks that are up. The
/// first three have a level of green, yellow, orange or red, while the other two ask for no action
/// by themselves and have none. The header shows all in gray, a figure whose level is not green
/// with a dot in the level's color, and each leads to its section of the status page, but the
/// tasks to their overview; the page gives the figures in full with their history, the parts of
/// the data folder, the server's facts and the backup.
/// </summary>
internal static class Status
{
    enum Level { Green, Yellow, Orange, Red }

    // Counting the data folder's space reads every file's size, about 0.1 s for 30,000 files on an
    // SSD, and counting the statements that wait for a check takes milliseconds, so a page reuses
    // each count for this long; memory and the journal's days are read anew.
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(1);

    // A gap this long between two readings breaks a chart's line, since the server did not run.
    static readonly TimeSpan Gap = TimeSpan.FromMinutes(90);

    static readonly Lock Gate = new();
    static (string Folder, DateTime At, long Taken, long Journal)? counted;
    static (Store Store, Settings Settings, DateTime At, int Waiting, int Statements)? checksCounted;

    /// <summary>
    /// A figure: its level, null for one that has none, its text on the status page, the
    /// explanation under the pointer and on the status page, the thresholds as fixed values, and
    /// in <see cref="Short"/> the text the header shows where it differs, short so that the
    /// header's figures leave room for the search field; <see cref="Leads"/> is where the header's
    /// figure leads, where that is not its section of the status page.
    /// </summary>
    readonly record struct Figure(string Anchor, Level? Level, string Text, string Explanation, string? Thresholds, string? Short = null, string? Leads = null)
    {
        /// <summary>The explanation after the level's name, or alone for a figure without a level.</summary>
        public string Explained => Level is { } level ? $"{level}: {Explanation}" : char.ToUpperInvariant(Explanation[0]) + Explanation[1..];
    }

    public static Markup Header(Store store) => Html.Join(Figures(store).Select(figure =>
        Html.Of($"""<a class="status" href="{figure.Leads ?? $"/status#{figure.Anchor}"}" title="{figure.Explained}">{Dot(figure.Level)}{figure.Short ?? figure.Text}</a>""")));

    static IEnumerable<Figure> Figures(Store store) => [Data(store), Memory(store), History(store), Checks(store), Tasks(store)];

    /// <summary>The dot of a figure whose level is not green, in the level's color; a green figure and one without a level have none.</summary>
    static Markup Dot(Level? level) => level is null or Level.Green
        ? Markup.Empty
        : Html.Of($"""<span class="signal {level.ToString()!.ToLowerInvariant()}" role="img" aria-label="{level.ToString()}"></span>""");

    /// <summary>
    /// A reading of the figures for the history, or null where the data folder or the journal
    /// cannot be read, which the header then shows in red. A drive whose size cannot be read, such
    /// as a network share, gives 0 for its size and free space, so that the other figures still
    /// have their history.
    /// </summary>
    public static Sample? Measure(Store store)
    {
        long total = 0, free = 0;
        try
        {
            (total, free) = Drive(store.Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
        }
        try
        {
            var (taken, journal) = Space(store.Folder);
            var (waiting, statements) = Waiting(store);
            return new Sample(Clock.Now(), taken, journal, total, free, WorkingSet(), Physical(),
                Journal.Reach(store.Folder), Journal.TrimmedThrough(store.Folder) is not null, waiting, statements, TasksByState(store).Counts);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    static (long Total, long Free) Drive(string folder)
    {
        string full = Path.GetFullPath(folder);
        var drive = new DriveInfo(OperatingSystem.IsWindows() ? Path.GetPathRoot(full)! : full);
        return (drive.TotalSize, drive.AvailableFreeSpace);
    }

    static long WorkingSet()
    {
        using var process = Process.GetCurrentProcess();
        return process.WorkingSet64;
    }

    static long Physical() => GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;

    static Figure Data(Store store)
    {
        long taken, journal;
        try
        {
            (taken, journal) = Space(store.Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Figure("data", Level.Red, "Data unknown", $"the space the data folder takes cannot be counted: {e.Message}", null);
        }
        long total, free;
        try
        {
            (total, free) = Drive(store.Folder);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException)
        {
            // Without the drive's size the journal is not trimmed either.
            return new Figure("data", Level.Red, $"Data {Size(taken)}", $"the data folder takes {Size(taken)}, and the size of its drive cannot be read: {e.Message}", null);
        }

        // The journal keeps itself below the limit by deleting its oldest days, so the color
        // against the limit counts the knowledge alone, which nothing trims.
        long knowledge = taken - journal;
        double limit = Limit(store, total);
        var againstLimit = Share(knowledge, limit);
        double freeShare = total > 0 ? (double)free / total : 0;
        var againstFree = freeShare < 0.05 ? Level.Red : freeShare < 0.10 ? Level.Orange : Level.Green;
        var level = (Level)Math.Max((int)againstLimit, (int)againstFree);
        return new Figure("data", level, $"Data {Size(taken)} of {Size(total)}",
            $"the data folder takes {Size(taken)} on its drive of {Size(total)}, of which {Size(free)} is free. " +
            $"The knowledge without the journal takes {Size(knowledge)}, {Percent(knowledge, limit)} of the {Size((long)limit)} that space-percent allows: " +
            "yellow from 50 %, orange from 75 %, red from 90 %. The drive's free space turns the color orange below 10 % and red below 5 %. Counted within the last minute.",
            $"The knowledge without the journal turns the figure yellow at {Size((long)(limit * 0.5))}, orange at {Size((long)(limit * 0.75))} and red at {Size((long)(limit * 0.9))}; " +
            $"the drive's free space turns it orange below {Size(total / 10)} and red below {Size(total / 20)}.",
            $"Data {Short(knowledge / limit * 100)}");
    }

    static double Limit(Store store, long drive) => drive * store.Settings.SpacePercent / 100;

    static Figure Memory(Store store)
    {
        long held = WorkingSet();
        long physical = Physical();
        double threshold = MemoryThreshold(store, physical);
        var level = Share(held, threshold);
        return new Figure("memory", level, $"Memory {Size(held)} of {Size(physical)}",
            $"McDarg holds {Size(held)} in physical memory, its working set, of {Size(physical)}; " +
            $"that is {Percent(held, threshold)} of the {Size((long)threshold)} that memory-percent of the observation sets: yellow from 50 %, orange from 75 %, red from 90 %.",
            $"The figure turns yellow at {Size((long)(threshold * 0.5))}, orange at {Size((long)(threshold * 0.75))} and red at {Size((long)(threshold * 0.9))}.",
            $"Memory {Short(held / threshold * 100)}");
    }

    static double MemoryThreshold(Store store, long physical) => physical * store.Settings.ObservationMemoryPercent / 100;

    static Figure History(Store store)
    {
        int reach;
        string? through;
        try
        {
            reach = Journal.Reach(store.Folder);
            through = Journal.TrimmedThrough(store.Folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Figure("history", Level.Red, "History unknown", $"the journal cannot be read: {e.Message}", null);
        }
        string days = reach == 1 ? "1 day" : $"{reach} days";
        int threshold = store.Settings.JournalReachDays;
        string thresholds = $"Once the journal has deleted a day, the figure turns yellow below {threshold * 2} days, orange below {Days(threshold * 1.5)} and red below {threshold}; until then it stays green.";
        if (through is null)
            return new Figure("history", Level.Green, $"History {days}", $"the journal reaches back {days} and has deleted no day, so it holds the whole history.", thresholds);
        var level = reach < threshold ? Level.Red : reach < threshold * 1.5 ? Level.Orange : reach < threshold * 2 ? Level.Yellow : Level.Green;
        return new Figure("history", level, $"History {days}",
            $"the journal reaches back {days}; it deleted its days up to {through} to keep to space-percent. " +
            $"Against the {threshold} days of journal-reach-days: red below {threshold} days, orange below {Days(threshold * 1.5)}, yellow below {threshold * 2}.",
            thresholds);
    }

    /// <summary>
    /// The statements that wait for a check and all statements, read while no change is under way
    /// and counted at most once a minute, since counting about 10,000 statements took about 9 ms,
    /// as long again as the rest of a page. A change of the settings, whose thresholds decide which
    /// statements wait, counts them anew at once.
    /// </summary>
    static (int Waiting, int Statements) Waiting(Store store)
    {
        lock (Gate)
        {
            if (checksCounted is { } last && last.Store == store && last.Settings == store.Settings && DateTime.UtcNow - last.At < Fresh)
                return (last.Waiting, last.Statements);
        }
        int waiting, statements;
        var settings = store.Settings;
        store.Gate.EnterReadLock();
        try
        {
            (waiting, statements) = (WaitingWorkTool.WaitingStatements(store), store.Statements.Count);
        }
        finally
        {
            store.Gate.ExitReadLock();
        }
        lock (Gate)
            checksCounted = (store, settings, DateTime.UtcNow, waiting, statements);
        return (waiting, statements);
    }

    /// <summary>The tasks by their state at this moment, and how many of those that are up have a deadline, a day or a rhythm, counted while no change is under way.</summary>
    static (TaskCounts Counts, int Due) TasksByState(Store store)
    {
        store.Gate.EnterReadLock();
        try
        {
            var now = Clock.Now();
            var tasks = store.Tasks.Values.Select(task => (Task: task, store.StandingOf(task, now).State)).ToList();
            var counts = tasks.CountBy(pair => pair.State).ToDictionary();
            return (new TaskCounts(counts.GetValueOrDefault(TaskState.Up), counts.GetValueOrDefault(TaskState.Resting), counts.GetValueOrDefault(TaskState.Ended), counts.GetValueOrDefault(TaskState.Proposal)),
                tasks.Count(pair => pair.State == TaskState.Up && TaskText.HasDay(pair.Task)));
        }
        finally
        {
            store.Gate.ExitReadLock();
        }
    }

    /// <summary>The share of the statements that wait for a check, in percent; none of none is 0.</summary>
    static double CheckShare(int waiting, int statements) => statements > 0 ? waiting * 100.0 / statements : 0;

    /// <summary>
    /// The statements that wait for a check, without a level: a statement waits because something
    /// changed or time passed, not because it is likely wrong, and is checked once something hangs
    /// on it, so no share of them calls for action.
    /// </summary>
    static Figure Checks(Store store)
    {
        var (waiting, statements) = Waiting(store);
        double share = CheckShare(waiting, statements);
        return new Figure("checks", null, $"Checks {waiting:N0}",
            $"{waiting:N0} of the {statements:N0} statements wait for a check, {Number(share)} %: marked since an input changed, never assessed, read often or due. " +
            "That is a normal state and no debt: a model checks such a statement before something hangs on it, and maintenance checks more where you ask for it.",
            null, $"Checks {Short(share)}");
    }

    /// <summary>
    /// The tasks that are up, and in the header how many of them have a deadline, a day or a
    /// rhythm, those that the tool tasks names as due in other areas. It has no level: how many
    /// tasks there are is the user's own choice.
    /// </summary>
    static Figure Tasks(Store store)
    {
        var (counts, due) = TasksByState(store);
        return new Figure("tasks", null, $"{counts.Up:N0} up, {counts.Resting:N0} resting, {McDarg.Tools.Count(counts.Proposals, "proposal")}",
            $"{McDarg.Tools.Count(counts.Up, "task")} {(counts.Up == 1 ? "is" : "are")} up, {due:N0} of them due, with a deadline, a day or a rhythm. " +
            $"{counts.Resting:N0} {(counts.Resting == 1 ? "rests" : "rest")} until a day, an event or another task's end, {counts.Proposals:N0} {(counts.Proposals == 1 ? "proposal waits" : "proposals wait")} for your decision, and {counts.Ended:N0} {(counts.Ended == 1 ? "has" : "have")} ended.",
            null, $"Tasks {counts.Up:N0}{(due > 0 ? $", {due:N0} due" : "")}", WebPages.TasksPath);
    }

    static string Number(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>
    /// A share in percent as the header shows it, short so that its figures take little room:
    /// whole percent, and tenths below 10 %, where whole percent would hide how a small share grows.
    /// It is cut rather than rounded, so that a share just below a threshold does not show as the
    /// threshold itself.
    /// </summary>
    static string Short(double percent) => double.IsFinite(percent)
        ? (percent < 10 ? Math.Floor(percent * 10) / 10 : Math.Floor(percent)).ToString("0.#", CultureInfo.InvariantCulture) + " %"
        : "all";

    /// <summary>
    /// The status page: each figure in full with its thresholds and its history over the last 7
    /// days and, a day at a time, the year, the parts of the data folder, the server's facts, and
    /// the backup with <paramref name="problem"/> where one failed. It reads the settings, the data
    /// folder and the history, none of which needs the store's lock, so it is built without it and
    /// its count of the folder does not hold changes back. Only the count of the statements that
    /// wait for a check, at most once a minute, and that of the tasks take the read lock, and then
    /// wait while a change waits or is under way.
    /// </summary>
    public static Markup Page(Store store, string viewAddress, string? problem)
    {
        var samples = store.History.Samples;
        var now = Clock.Now();
        var figures = Figures(store).ToDictionary(figure => figure.Anchor);
        long drive = samples.Count > 0 ? samples[^1].Drive : 0;
        long physical = Physical();
        int reachThreshold = store.Settings.JournalReachDays * 2;
        bool trimmed;
        try
        {
            trimmed = Journal.TrimmedThrough(store.Folder) is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The header's figure names the failure; the chart then draws no threshold.
            trimmed = false;
        }

        // The light line of the whole folder comes first, so that the dark line of the knowledge,
        // which the level counts, lies over it.
        var data = Section(figures["data"], "Data", samples, now,
            [(sample => sample.Taken, "line faint"), (sample => sample.Taken - sample.Journal, "line")],
            drive > 0 ? Limit(store, drive) * 0.5 : null, Size,
            "The dark line is the knowledge without the journal, which the level counts, and the light line the whole data folder; a dashed line marks where yellow begins.");
        var memory = Section(figures["memory"], "Memory", samples, now,
            [(sample => sample.Memory, "line")], MemoryThreshold(store, physical) * 0.5, Size,
            "The line is McDarg's working set; a dashed line marks where yellow begins.");
        // The reach turns yellow below its threshold, so its threshold is drawn however far above
        // the line it lies: that is just where the figure is red or orange.
        var history = Section(figures["history"], "History", samples, now,
            [(sample => sample.Reach, "line")], trimmed ? reachThreshold : null, value => $"{value:0} days",
            trimmed ? "The line is the days the journal reaches back; a dashed line marks where yellow begins below it." : "The line is the days the journal reaches back.",
            alwaysDrawn: true);
        var checks = Section(figures["checks"], "Checks", samples, now,
            [(sample => sample.Waiting is { } waiting && sample.Statements is { } statements ? CheckShare(waiting, statements) : null, "line")],
            null, value => $"{Number(value)} %",
            "The line is the share of the statements that wait for a check. Readings before McDarg counted it leave a gap.");
        // The ended tasks only grow in number and would press the other lines flat, so they stand in the text alone.
        var tasks = Section(figures["tasks"], "Tasks", samples, now,
            [(sample => sample.Tasks?.Resting, "line faint"), (sample => sample.Tasks?.Proposals, "line dotted"), (sample => sample.Tasks?.Up, "line")],
            null, value => $"{value:N0} up",
            "The dark line is the tasks that are up, the light line those that rest and the dotted line the proposals. Readings before McDarg counted them leave a gap.");

        Markup notice = problem is null ? Markup.Empty : Html.Of($"""<p class="problem">{problem}</p>""");
        string version = typeof(Status).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        DateTime started;
        using (var process = Process.GetCurrentProcess())
            started = process.StartTime.ToUniversalTime();
        Markup since = samples.Count > 0 ? WebPages.Time(samples[0].At) : Html.Of($"no reading yet");

        return Html.Of($"""
            <h1>Status</h1>
            {notice}
            {data}
            {Parts(store.Folder)}
            {memory}
            {history}
            {checks}
            {tasks}
            <h2 id="server">Server</h2>
            <dl class="facts">
            <dt>Data folder</dt><dd>{store.Folder}</dd>
            <dt>Web view</dt><dd>{viewAddress}</dd>
            <dt>MCP</dt><dd>{viewAddress}mcp</dd>
            <dt>Version</dt><dd>{version}</dd>
            <dt>Started</dt><dd>{WebPages.Time(started)}</dd>
            <dt>History since</dt><dd>{since}</dd>
            </dl>
            <p class="muted">The history holds a reading at each start and at each full hour while McDarg runs, kept for a year; a gap in a line is a time in which it did not run.</p>
            <h2 id="backup">Backup</h2>
            <p>A backup is a ZIP archive of the data folder as it stands at this moment: the entries with the copies' content, the settings, the reads, the history of these figures and the journal. The symbol beside the gear in the header downloads one. It serves an occasion such as an update or a large change, while regular backups belong to the backup of this machine. Work with McDarg can go on while it downloads.</p>
            <p class="muted">To bring a backup back, unpack it into a new, empty folder and make that folder the data folder, on Windows by starting McDarg's installer again. The data folder used so far stays as it is.</p>
            """);
    }

    /// <summary>A figure's section: its value with its dot, its explanation, its thresholds, and its history over the last 7 days and the year.</summary>
    static Markup Section(Figure figure, string title, IReadOnlyList<Sample> samples, DateTime now,
        (Func<Sample, double?> Value, string Class)[] lines, double? threshold, Func<double, string> format, string legend, bool alwaysDrawn = false)
    {
        Markup thresholds = figure.Thresholds is null ? Markup.Empty : Html.Of($"""<p class="muted">{figure.Thresholds}</p>""");
        return Html.Of($"""
            <h2 id="{figure.Anchor}">{title}</h2>
            <p class="figure">{Dot(figure.Level)}{figure.Text}</p>
            <p>{figure.Explained}</p>
            {thresholds}
            <div class="charts">
            {Chart("The last 7 days", samples, now - TimeSpan.FromDays(7), now, lines, threshold, format, daily: false, alwaysDrawn)}
            {Chart("The last year by day", samples, now - TimeSpan.FromDays(365), now, lines, threshold, format, daily: true, alwaysDrawn)}
            </div>
            <p class="legend">{legend}</p>
            """);
    }

    /// <summary>
    /// A chart of the readings from <paramref name="from"/> to <paramref name="to"/>: a line for
    /// each value, broken where the server did not run, and the threshold as a dashed line where
    /// it lies near the values the level counts, those of the dark line, or where
    /// <paramref name="alwaysDrawn"/>, scaled from zero to a little above the highest value. Where
    /// <paramref name="daily"/>, each day shows its highest reading, since a year of readings an
    /// hour apart fills the chart with the ups and downs of each day.
    /// </summary>
    static Markup Chart(string caption, IReadOnlyList<Sample> samples, DateTime from, DateTime to,
        (Func<Sample, double?> Value, string Class)[] lines, double? threshold, Func<double, string> format, bool daily, bool alwaysDrawn)
    {
        const double Width = 600, Height = 120;
        var shown = samples.Where(sample => sample.At >= from && sample.At <= to).ToList();
        // A reading without a value, such as one taken before a figure was counted, gives no point,
        // so that the line breaks there as it does where the server did not run.
        var points = lines.Select(line => (line.Class, Points: (daily
            ? shown.GroupBy(sample => sample.At.Date).Select(day => (At: day.Key.AddHours(12), Value: day.Max(line.Value)))
            : shown.Select(sample => (sample.At, Value: line.Value(sample))))
            .Where(point => point.Value is not null).Select(point => (point.At, Value: point.Value!.Value)).ToList())).ToList();
        if (points.All(line => line.Points.Count == 0))
            return Html.Of($"""<figure class="chart"><figcaption>{caption}</figcaption><p class="muted">No reading in this time yet.</p></figure>""");
        // A day without a reading breaks a line of days, and an hour without one a line of hours.
        var gap = daily ? TimeSpan.FromHours(36) : Gap;
        double highestValue = points.Where(line => line.Points.Count > 0).Max(line => line.Points.Max(point => point.Value));
        double highestCounted = points.Where(line => line.Class == "line" && line.Points.Count > 0).Select(line => line.Points.Max(point => point.Value)).DefaultIfEmpty(0).Max();
        // A threshold far above the values would press their line flat against the bottom, so the
        // chart draws it only up to twice the highest value the level counts and names it otherwise.
        double? drawnLimit = threshold is { } candidate && (alwaysDrawn || candidate <= highestCounted * 2) ? candidate : null;
        double top = Math.Max(highestValue, drawnLimit ?? 0) * 1.1;
        if (top <= 0)
            top = 1;
        double span = (to - from).TotalSeconds;
        string X(DateTime at) => (Math.Clamp((at - from).TotalSeconds / span, 0, 1) * Width).ToString("0.#", CultureInfo.InvariantCulture);
        string Y(double value) => (Height - value / top * Height).ToString("0.#", CultureInfo.InvariantCulture);

        var drawn = new List<Markup>();
        if (drawnLimit is { } limit)
            drawn.Add(Html.Of($"""<line class="limit" x1="0" x2="{Width.ToString(CultureInfo.InvariantCulture)}" y1="{Y(limit)}" y2="{Y(limit)}" vector-effect="non-scaling-stroke"/>"""));
        foreach (var (cssClass, line) in points)
        {
            var run = new List<string>();
            DateTime? last = null;
            void Flush()
            {
                // A single reading between gaps shows as a dot rather than vanish.
                if (run.Count == 1)
                    run.Add(run[0]);
                if (run.Count > 0)
                    drawn.Add(Html.Of($"""<polyline class="{cssClass}" points="{string.Join(' ', run)}" vector-effect="non-scaling-stroke"/>"""));
                run.Clear();
            }
            foreach (var (at, value) in line)
            {
                if (last is { } previous && at - previous > gap)
                    Flush();
                run.Add($"{X(at)},{Y(value)}");
                last = at;
            }
            Flush();
        }
        string highest = format(highestCounted);
        string above = threshold is { } far && drawnLimit is null ? $"; yellow begins at {format(far)}, above the chart" : "";
        return Html.Of($"""
            <figure class="chart"><figcaption>{caption}, highest {highest}{above}</figcaption>
            <svg viewBox="0 0 {Width.ToString(CultureInfo.InvariantCulture)} {Height.ToString(CultureInfo.InvariantCulture)}" preserveAspectRatio="none" role="img" aria-label="{caption}">{drawn}</svg>
            <div class="axis"><span>{WebPages.Time(from)}</span><span>{WebPages.Time(to)}</span></div>
            </figure>
            """);
    }

    // What each part of the data folder holds, by its name at the top of the folder.
    static readonly Dictionary<string, string> PartNames = new(StringComparer.Ordinal)
    {
        ["sources"] = "Sources and the copies' content",
        ["statements"] = "Statements",
        ["pages"] = "Topic pages",
        ["origins"] = "Origins",
        ["tags"] = "Tags",
        ["terms"] = "Terms",
        ["texts"] = "Reading texts",
        ["tasks"] = "Tasks and their histories",
        ["attachments"] = "Attachments of tasks",
        ["areas"] = "Areas of tasks",
        [TaskNumbers.FileName] = "Last number of a task",
        [Journal.FolderName] = "Journal",
        [Settings.FileName] = "Settings",
        [Reads.FileName] = "Reads since each entry's check",
        [McDarg.History.FileName] = "History of these figures",
    };

    /// <summary>The space each part of the data folder takes, the largest first, counted as the header counts it.</summary>
    static Markup Parts(string folder)
    {
        Dictionary<string, long> parts;
        try
        {
            try
            {
                parts = CountParts(folder);
            }
            catch (DirectoryNotFoundException)
            {
                // A day the trimming deletes meanwhile vanishes under the count, which a second count passes.
                parts = CountParts(folder);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Html.Of($"""<h3>Parts of the data folder</h3><p class="problem">The parts of the data folder cannot be counted: {e.Message}</p>""");
        }
        long largest = parts.Count > 0 ? parts.Values.Max() : 0;
        var rows = parts.OrderByDescending(part => part.Value).ThenBy(part => part.Key, StringComparer.Ordinal)
            .Select(part => Html.Of($"""<dt>{(part.Key.Length == 0 ? "Other files" : PartNames[part.Key])}</dt><dd>{Bar(part.Value, largest)}</dd><dd>{Size(part.Value)}</dd>"""));
        return Html.Of($"""<h3>Parts of the data folder</h3><dl class="parts">{rows}</dl>""");
    }

    /// <summary>
    /// A gray bar whose length is a part's share of the largest part. It is drawn as SVG, since the
    /// page policy forbids style attributes, and a part larger than zero keeps at least a thin line,
    /// so that it does not look empty beside one a thousand times its size.
    /// </summary>
    static Markup Bar(long value, long largest)
    {
        if (value <= 0 || largest <= 0)
            return Html.Of($"""<svg class="bar" viewBox="0 0 100 1" preserveAspectRatio="none" aria-hidden="true"></svg>""");
        double length = Math.Max(value * 100.0 / largest, 0.5);
        return Html.Of($"""<svg class="bar" viewBox="0 0 100 1" preserveAspectRatio="none" aria-hidden="true"><rect width="{length.ToString("0.##", CultureInfo.InvariantCulture)}" height="1"/></svg>""");
    }

    static Dictionary<string, long> CountParts(string folder)
    {
        var parts = new Dictionary<string, long>(StringComparer.Ordinal);
        string root = Path.GetFullPath(folder);
        foreach (var file in new DirectoryInfo(root).EnumerateFiles("*", Journal.Everywhere))
        {
            string relative = Path.GetRelativePath(root, file.FullName);
            int separator = relative.IndexOfAny([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]);
            string part = separator < 0 ? relative : relative[..separator];
            if (!PartNames.ContainsKey(part))
                part = "";
            parts[part] = parts.GetValueOrDefault(part) + Journal.Blocks(file.Length);
        }
        return parts;
    }

    /// <summary>The level of a figure against its limit: yellow from half of it, orange from three quarters, red from nine tenths.</summary>
    static Level Share(long value, double limit)
    {
        double share = limit > 0 ? value / limit : double.PositiveInfinity;
        return share >= 0.9 ? Level.Red : share >= 0.75 ? Level.Orange : share >= 0.5 ? Level.Yellow : Level.Green;
    }

    /// <summary>The space the data folder takes and the part of it the journal takes, counted at most once a minute.</summary>
    static (long Taken, long Journal) Space(string folder)
    {
        lock (Gate)
        {
            if (counted is { } last && last.Folder == folder && DateTime.UtcNow - last.At < Fresh)
                return (last.Taken, last.Journal);
        }
        long taken, journal;
        try
        {
            (taken, journal) = Count(folder);
        }
        catch (DirectoryNotFoundException)
        {
            // A day the trimming deletes meanwhile vanishes under the count, which a second count passes.
            (taken, journal) = Count(folder);
        }
        lock (Gate)
            counted = (folder, DateTime.UtcNow, taken, journal);
        return (taken, journal);
    }

    /// <summary>Counts the data folder in one pass, so that both sums hold the same moment.</summary>
    static (long Taken, long Journal) Count(string folder)
    {
        string journal = Path.Combine(Path.GetFullPath(folder), Journal.FolderName) + Path.DirectorySeparatorChar;
        long taken = 0, inJournal = 0;
        foreach (var file in new DirectoryInfo(folder).EnumerateFiles("*", Journal.Everywhere))
        {
            long blocks = Journal.Blocks(file.Length);
            taken += blocks;
            if (file.FullName.StartsWith(journal, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
                inJournal += blocks;
        }
        return (taken, inJournal);
    }

    /// <summary>A size in units of 1,024, as Windows Explorer and Task Manager show them: 138 MB, 1.9 TB.</summary>
    static string Size(double bytes) => Size((long)bytes);

    /// <summary>A size in units of 1,024, as Windows Explorer and Task Manager show them: 138 MB, 1.9 TB.</summary>
    static string Size(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB", "PB"];
        double value = bytes;
        int unit = 0;
        // Rounded as shown, so that 1,023.6 MB shows as 1.0 GB rather than 1024 MB.
        while (Math.Round(value, value < 10 ? 1 : 0) >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} bytes" : value.ToString(value < 10 ? "0.0" : "0", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    static string Percent(long value, double limit) =>
        limit > 0 ? (value / limit * 100).ToString(value / limit < 0.01 ? "0.00" : "0", CultureInfo.InvariantCulture) + " %" : "all";

    static string Days(double days) => Math.Ceiling(days).ToString(CultureInfo.InvariantCulture);
}
