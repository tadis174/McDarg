using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using YamlDotNet.RepresentationModel;

namespace McDarg;

/// <summary>
/// One setting as settings.yaml and the web view's page show it: the group it stands under, if
/// any, its key, the comment that explains it, and its value.
/// </summary>
internal sealed record Setting(string? Group, string Key, string Comment, Func<Settings, double> Of)
{
    /// <summary>The name the web view's form gives the setting, such as observation-entries.</summary>
    public string Name => Group is null ? Key : $"{Group}-{Key}";

    /// <summary>The setting as a fault in the file names it, such as observation.entries.</summary>
    public string Path => Group is null ? Key : $"{Group}.{Key}";

    // Without an exponent, which the file's numbers do not admit, such as 1E-07 for 0.0000001.
    public string Value(Settings settings) => Of(settings).ToString("0.#################", CultureInfo.InvariantCulture);
}

/// <summary>
/// The store's settings, settings.yaml at the top of the data folder. A value left out takes its
/// starting value, and a faulty file leaves the starting values in force. The user changes them
/// in the web view, which writes the file anew in the layout of the starting file.
/// </summary>
internal sealed partial record Settings(
    double SpacePercent,
    int JournalReachDays,
    double UploadMb,
    int ObservationEntries,
    double ObservationStartSeconds,
    double ObservationMemoryPercent,
    int RecordConfirmations,
    int RecordContradictions,
    int ReadsStatements,
    int ReadsPages,
    int AgesFast,
    int AgesSlow)
{
    public const string FileName = "settings.yaml";

    /// <summary>The language topic pages open in, into which reading texts are translated; English for none.</summary>
    public Language ReadingLanguage { get; init; } = Languages.English;

    /// <summary>The key of the reading language in the file and in the web view's form.</summary>
    public const string LanguageKey = "reading-language";

    /// <summary>The comment above the reading language in the file, which the web view's page shows as well.</summary>
    public const string LanguageComment = "The language the models translate titles, headings, reading texts and the glossary's terms into, which are written in English; with English nothing is translated.\nTopic pages, the start page, the glossary and the tasks open in it, and the switch in their header shows them in English and back, which stops no translation. Where a translation is missing, the English text shows.";

    /// <summary>The kinds of protection that /mcp shows beside what is free, or null where it shows everything.</summary>
    public IReadOnlyList<string>? Mcp { get; init; }

    /// <summary>The applications with an address of their own, /mcp/ and their name, each with the kinds of protection it may see.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Applications { get; init; } = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

    /// <summary>Whether a faulty file left open what /mcp may show, so that /mcp shows only what is free.</summary>
    public bool AccessUnread { get; init; }

    /// <summary>The form of an application's name, which stands in its address.</summary>
    [GeneratedRegex(@"^[a-z0-9][a-z0-9-]{0,39}\z")]
    public static partial Regex ApplicationName();

    // Days of a pace: at least one, since at none an entry checked would wait again at once, and at
    // most 100 years.
    const int LongestPace = 36_500;

    public static readonly Settings Starting = new(1, 30, 12, 75000, 120, 10, 3, 2, 50, 50, 30, 365);

    /// <summary>The comment above each group of settings in the file.</summary>
    public static readonly IReadOnlyDictionary<string, string> Groups = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["observation"] = "Thresholds of the observation at start. A number above its threshold goes on the list of waiting work.",
        ["record"] = "Thresholds of an origin's record.",
        ["reads"] = "Thresholds of the reads since an entry's last check. An entry read this often goes on the list of waiting work.",
        ["ages"] = "Days after its last check at which a statement or topic page whose subject ages goes on the list of waiting work.",
    };

    /// <summary>Every setting in the order of the file; a group's settings follow each other.</summary>
    public static readonly IReadOnlyList<Setting> All =
    [
        new(null, "space-percent", "The space the data folder may take on disk, in percent of its drive.\nThe journal keeps as much history as fits below it, the oldest days going first.", settings => settings.SpacePercent),
        new(null, "journal-reach-days", "The journal reaching back fewer days than this goes on the list of waiting work.", settings => settings.JournalReachDays),
        new(null, "upload-mb", "The largest file a client may upload, in megabytes of 1,000,000 bytes.", settings => settings.UploadMb),
        new("observation", "entries", "entries in the store", settings => settings.ObservationEntries),
        new("observation", "start-seconds", "time to read the data folder and build its index", settings => settings.ObservationStartSeconds),
        new("observation", "memory-percent", "memory the index takes, in percent of physical memory", settings => settings.ObservationMemoryPercent),
        new("record", "confirmations", "an origin not rated reliable with this many confirmations and no contradiction goes on the list", settings => settings.RecordConfirmations),
        new("record", "contradictions", "an origin not rated not-reliable with this many contradictions goes on the list", settings => settings.RecordContradictions),
        new("reads", "statements", "a statement read this often since its last assessment", settings => settings.ReadsStatements),
        new("reads", "pages", "a topic page read this often since its last check", settings => settings.ReadsPages),
        new("ages", "fast", "a subject that changes fast, such as the newest version of a program", settings => settings.AgesFast),
        new("ages", "slow", "a subject that changes slowly, such as a program's behavior", settings => settings.AgesSlow),
    ];

    /// <summary>The file the server writes when it first starts in a data folder that holds none.</summary>
    public static readonly string StartingText = Text(Starting);

    // A setting of a group carries its comment on its own line, aligned in this column.
    const int CommentColumn = 24;

    /// <summary>The text of settings.yaml with these values, in the layout of the starting file.</summary>
    public static string Text(Settings settings) => LanguageText(settings) + Text(setting => setting.Value(settings)) + AccessText(settings);

    static string LanguageText(Settings settings) =>
        $"# {LanguageComment.Replace("\n", "\n# ", StringComparison.Ordinal)}\n# {string.Join(", ", Languages.All.Select(language => $"{language.Code} for {language.Name}"))}.\n{LanguageKey}: {settings.ReadingLanguage.Code}\n\n";

    /// <summary>The group that says what each address shows; left out while /mcp shows everything and no application has an address.</summary>
    static string AccessText(Settings settings)
    {
        if (settings.Mcp is null && settings.Applications.Count == 0)
            return "";
        var text = new StringBuilder("\n# What each address shows: all, or what is free and the kinds of protection listed.\n# An application's address is /mcp/ and its name.\naccess:\n");
        text.Append($"  mcp: {(settings.Mcp is null ? "all" : $"[{string.Join(", ", settings.Mcp)}]")}\n");
        if (settings.Applications.Count > 0)
        {
            text.Append("  applications:\n");
            foreach (var (name, kinds) in settings.Applications)
                text.Append($"    \"{name}\": [{string.Join(", ", kinds)}]\n");
        }
        return text.ToString();
    }

    static Settings WithAccess(Settings settings, Fields fields)
    {
        var access = fields.Map("access");
        if (access is null)
            return settings;
        var mcp = access.IdListOr("mcp", "all", [Kind.Tag]);
        var applications = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (access.Map("applications") is { } named)
        {
            foreach (string name in named.Names.ToList())
            {
                if (!ApplicationName().IsMatch(name))
                    throw new FaultException($"access.applications names {name}, where a name of at most 40 lowercase letters, digits and hyphens belongs, such as copilot.");
                applications[name] = named.IdList(name, [Kind.Tag]);
            }
        }
        access.Done();
        return settings with { Mcp = mcp, Applications = applications };
    }

    // A line that holds a group or a setting of the file other than access, at any indentation, with at
    // most a plain value and a comment, so that no part of an access group can hide in it.
    static readonly Regex OtherLine = new(
        $@"^\s*(?:{string.Join('|', All.SelectMany(setting => new[] { setting.Group, setting.Key }).OfType<string>().Append("check-percent").Append(LanguageKey).Distinct().Select(Regex.Escape))})\s*:[^:#\[{{]*(?:#.*)?\z",
        RegexOptions.CultureInvariant);

    /// <summary>
    /// The starting values with what the addresses show as a faulty file says it. A file whose every
    /// line is blank, a comment or a setting other than access restricts none and leaves them as they
    /// are; a single unknown line, such as an access group indented by mistake, can be a restriction.
    /// Otherwise an access group that can be read stays in force. Without one, or where it does not name
    /// mcp, /mcp shows only what is free, until the user saves the settings anew;
    /// <paramref name="text"/> is null for a file that is not to be read as text.
    /// </summary>
    public static Settings WithAccessOf(string? text)
    {
        // Behind a NUL character, a restriction may have stood that is lost.
        if (text is not null && !text.Contains('\0'))
        {
            var set = text.ReplaceLineEndings("\n").Split('\n').Where(line => !string.IsNullOrWhiteSpace(line) && !line.TrimStart().StartsWith('#')).ToList();
            if (set.Count > 0 && set.All(line => OtherLine.IsMatch(line)))
                return Starting;
            try
            {
                var documents = YamlText.Read(text);
                if (documents.Count > 0 && documents[0].RootNode is YamlMappingNode root && root.Children.TryGetValue(new YamlScalarNode("access"), out var access))
                {
                    var read = WithAccess(Starting, new Fields(root, null, lineOffset: 0));
                    // Left out, mcp would mean all, while in a faulty file it may stand misplaced.
                    return access is YamlMappingNode group && group.Children.ContainsKey(new YamlScalarNode("mcp"))
                        ? read
                        : read with { Mcp = [], AccessUnread = true };
                }
            }
            catch (FaultException)
            {
                // The file's fault is reported where it was read.
            }
        }
        return Starting with { Mcp = [], AccessUnread = true };
    }

    /// <summary>The numbers of settings.yaml with each setting's value as <paramref name="value"/> gives it.</summary>
    public static string Text(Func<Setting, string> value)
    {
        var text = new StringBuilder();
        string? group = null;
        foreach (var setting in All)
        {
            if (setting.Group is null)
            {
                foreach (string line in setting.Comment.Split('\n'))
                    text.Append($"# {line}\n");
                text.Append($"{setting.Key}: {value(setting)}\n\n");
                continue;
            }
            if (setting.Group != group)
            {
                if (group is not null)
                    text.Append('\n');
                group = setting.Group;
                text.Append($"# {Groups[group]}\n{group}:\n");
            }
            string entry = $"  {setting.Key}: {value(setting)}";
            text.Append(entry.Length < CommentColumn ? entry.PadRight(CommentColumn) : entry + " ").Append($"# {setting.Comment}\n");
        }
        return text.ToString();
    }

    /// <summary>Reads the settings from the text of settings.yaml; a fault throws <see cref="FaultException"/>.</summary>
    public static Settings Parse(string text)
    {
        var documents = YamlText.Read(text);
        if (documents.Count == 0)
            return Starting;
        if (documents[0].RootNode is not YamlMappingNode root)
            throw new FaultException("The file holds no fields.");
        var fields = new Fields(root, null, lineOffset: 0);
        var start = Starting;
        var language = Languages.Of(fields.OneOf(LanguageKey, [.. Languages.All.Select(language => language.Code)])) ?? start.ReadingLanguage;
        double spacePercent = fields.Number("space-percent", 100, whole: false) ?? start.SpacePercent;
        int reachDays = (int?)fields.Number("journal-reach-days", int.MaxValue, whole: true) ?? start.JournalReachDays;
        // A file may still hold check-percent, which sets nothing and goes with the next save in the web view.
        fields.PassOver("check-percent");
        double uploadMb = fields.Number("upload-mb", 1_000_000, whole: false) ?? start.UploadMb;
        var observation = fields.Map("observation");
        int entries = (int?)observation?.Number("entries", int.MaxValue, whole: true) ?? start.ObservationEntries;
        double startSeconds = observation?.Number("start-seconds", 86_400, whole: false) ?? start.ObservationStartSeconds;
        double memoryPercent = observation?.Number("memory-percent", 100, whole: false) ?? start.ObservationMemoryPercent;
        observation?.Done();
        var record = fields.Map("record");
        int confirmations = (int?)record?.Number("confirmations", int.MaxValue, whole: true) ?? start.RecordConfirmations;
        int contradictions = (int?)record?.Number("contradictions", int.MaxValue, whole: true) ?? start.RecordContradictions;
        record?.Done();
        var reads = fields.Map("reads");
        int readStatements = (int?)reads?.Number("statements", int.MaxValue, whole: true) ?? start.ReadsStatements;
        int readPages = (int?)reads?.Number("pages", int.MaxValue, whole: true) ?? start.ReadsPages;
        reads?.Done();
        var ages = fields.Map("ages");
        int fast = (int?)ages?.Number("fast", LongestPace, whole: true, minimum: 1) ?? start.AgesFast;
        int slow = (int?)ages?.Number("slow", LongestPace, whole: true, minimum: 1) ?? start.AgesSlow;
        ages?.Done();
        var settings = WithAccess(new Settings(spacePercent, reachDays, uploadMb, entries, startSeconds, memoryPercent, confirmations, contradictions, readStatements, readPages, fast, slow) { ReadingLanguage = language }, fields);
        fields.Done();
        return settings;
    }
}
