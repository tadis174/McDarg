namespace McDarg;

/// <summary>An application on the settings page, with the kinds of protection ticked for it.</summary>
internal sealed record ApplicationRow(string Name, IReadOnlyList<string> Kinds, bool Removed);

/// <summary>
/// The part of the settings page's form that says what each address shows, as the user filled it
/// in, so that a form that comes back with a problem keeps what was entered.
/// </summary>
internal sealed record AccessForm(
    IReadOnlyList<string>? Mcp,
    IReadOnlyList<ApplicationRow> Applications,
    string Added,
    IReadOnlyList<string> AddedKinds)
{
    /// <summary>The hidden field by which a form says that it holds this part.</summary>
    public const string Present = "access";
    public const string Names = "application";
    public const string Removed = "remove-application";
    public const string AddedName = "new-application";
    public const string AddedKindsName = "new-application-kinds";
    public const string McpAll = "mcp-all";
    public const string McpKinds = "mcp-kinds";

    /// <summary>The name of the checkboxes of an application's kinds.</summary>
    public static string KindsOf(string application) => $"kinds-of-{application}";

    public static AccessForm Of(Store store) => new(
        store.McpShows,
        store.Settings.Applications.Select(application => new ApplicationRow(application.Key, application.Value, false)).ToList(),
        "",
        []);

    /// <summary>What the form says, or null for a form without this part, which leaves the addresses as they are.</summary>
    public static AccessForm? From(IFormCollection form)
    {
        if (!form.ContainsKey(Present))
            return null;
        List<string> Values(string name) => form[name].OfType<string>().Where(value => value.Length > 0).Distinct(StringComparer.Ordinal).ToList();
        var removed = Values(Removed);
        return new AccessForm(
            Values(McpAll).Count > 0 ? null : Values(McpKinds),
            Values(Names).Select(name => new ApplicationRow(name, Values(KindsOf(name)), removed.Contains(name))).ToList(),
            form[AddedName].ToString().Trim(),
            Values(AddedKindsName));
    }

    /// <summary>
    /// The settings with what the form says of the addresses, or the problem that keeps it out. An
    /// application the form does not name, such as one added in another window meanwhile, stays as
    /// it is, and one it names that is gone meanwhile stays gone.
    /// </summary>
    public (Settings Settings, string? Problem) In(Settings settings, Store store)
    {
        var inUse = store.KindsInUse.Select(kind => kind.Id).ToHashSet(StringComparer.Ordinal);
        // A kind whose tag is faulty has no checkbox, so what admitted it before still does.
        IReadOnlyList<string> Known(IReadOnlyList<string> kinds, IReadOnlyList<string>? before = null) =>
            [.. kinds.Where(inUse.Contains), .. (before ?? []).Where(kind => !inUse.Contains(kind) && store.Faulty.ContainsKey(kind))];
        var applications = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (var (name, kinds) in store.Settings.Applications)
            applications[name] = kinds;
        foreach (var row in Applications.Where(row => applications.ContainsKey(row.Name)))
        {
            if (row.Removed)
                applications.Remove(row.Name);
            else
                applications[row.Name] = Known(row.Kinds, applications[row.Name]);
        }
        if (Added.Length > 0)
        {
            if (!McDarg.Settings.ApplicationName().IsMatch(Added))
                return (settings, $"The application's name is {Added}, where at most 40 lowercase letters, digits and hyphens belong, such as copilot.");
            if (!applications.TryAdd(Added, Known(AddedKinds)))
                return (settings, $"An application {Added} is there already.");
        }
        return (settings with { Mcp = Mcp is null ? null : Known(Mcp, store.Settings.Mcp), Applications = applications }, null);
    }
}
