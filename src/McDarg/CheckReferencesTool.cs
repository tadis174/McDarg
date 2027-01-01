using System.ComponentModel;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>An entry of check_references' list, as a client passes it.</summary>
internal sealed record ReferenceRead(
    [property: JsonPropertyName("location")] string? Location,
    [property: JsonPropertyName("fingerprint")] string? Fingerprint = null,
    [property: JsonPropertyName("missing")] bool? Missing = null);

/// <summary>
/// The tool check_references. Its description and parameters stand word for word in
/// docs/interface.md. Where a client names a folder alone, the server reads the files below it that
/// references name and compares them itself, since that takes no judgment. A list of the client's
/// serves what the server cannot read, and one call takes it for many references, so that it does
/// not cost a read and a write_source for each.
/// </summary>
[McpServerToolType]
internal sealed partial class CheckReferencesTool
{
    public const string Description = """
        Checks references against what they name, so that the statements resting on a changed one are marked for a check. Every call names your exact model name.

        At the end of your work, give folder alone, the whole path of the folder you worked in, such as the project's: the server compares each file below it that a reference names with the fingerprint it holds. It reads these files alone, and only for their fingerprints. A file that differs in its line endings alone counts as unchanged, and one that is gone is recorded as missing. Make a call of its own for each further folder whose files you changed.

        What the server cannot read, you compare and report in a list: a web page, a part of a file that is a reference of its own, and a file on another machine. Give a short list in references: each entry names a location, exactly as the reference's location gives it, and its fingerprint, written sha256: and 64 lowercase hexadecimal digits, or missing set when it is gone. A part is reported at its own location, with the part's fingerprint. Upload a long list instead: call with upload_for and the list's file name; the answer gives an address and a command, such as curl, that uploads the file within 10 minutes; then call again with upload naming that upload. The uploaded list is the output of sha256sum: one file per line, its 64 hexadecimal digits, a space, a space or an asterisk, and the path. A part's line has the same form, with the part's location in place of the path. With a list, folder names a folder exactly as the references' locations give it: a relative path in the list then stands below it, and the answer names the references below it that the list lacks, the parts of a listed file left out; report those that are gone with missing. A slash and a backslash count as the same in a listed location; nothing else is matched loosely.

        A different fingerprint raises the reference's version and marks the statements resting on it for a check, as write_source does, and a reference recorded as hard to read again then waits for an interpretation. An unchanged fingerprint changes nothing. The answer counts the references found unchanged, changed, missing and found again after they were missing, names the changed and missing ones, the listed locations that no reference of the store has and the files whose parts wait for your report, and lists the statements marked.

        Once you have compared the parts of a changed file and reported those that changed, went or came back, name the file in parts_compared, in the call with that list or in one of its own. Until then every comparison names the file again, in later sessions too.

        Where it lists statements marked by files you changed, search the store for what your change altered and correct the statements it made wrong, without asking, unless your instructions or those of the project rule out writing to the store. Leave the others marked: a mark says that a source changed, and such a statement is checked once something hangs on it.
        """;

    // How many references or locations a part of the answer names before it counts the rest.
    const int Named = 50;

    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")]
    private static partial Regex Fingerprint();

    // A line of sha256sum: 64 hexadecimal digits, a space, a space or an asterisk for binary mode, and the path.
    [GeneratedRegex(@"^([0-9a-f]{64}) [ *](.+)\z")]
    private static partial Regex ListLine();

    [McpServerTool(Name = "check_references", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult CheckReferences(
        DataFolder data,
        Viewer viewer,
        Uploads uploads,
        McpServer server,
        [Description("Required.")] string? model = null,
        [Description("The references' new reads; each gives `fingerprint` or `missing`.")] List<ReferenceRead>? references = null,
        [Description("The name of a list's file to upload; the answer gives the address.")] string? upload_for = null,
        [Description("The upload that holds a list as sha256sum prints it.")] string? upload = null,
        [Description("The folder whose files the server compares, by its whole path; with a list, the folder below which a relative path stands, and whose references the answer names where the list lacks them.")] string? folder = null,
        [Description("The files whose parts you have compared since the files changed, each by its location.")] List<string>? parts_compared = null)
    {
        FolderComparison? comparison = null;
        if (parts_compared is { Count: 0 })
            parts_compared = null;
        // The server reads the files before the change begins, since every other call waits while a change runs.
        if (folder is not null && references is null && upload is null && upload_for is null && parts_compared is null && !string.IsNullOrWhiteSpace(model))
        {
            (comparison, var refusal) = FolderComparison.Of(data, viewer, folder);
            if (refusal is not null)
                return refusal;
        }
        return Tools.Writing(data, viewer, model, (store, model) =>
        {
            if (upload_for is not null)
            {
                if (references is not null || upload is not null || folder is not null || parts_compared is not null)
                    return Tools.Refuse("upload_for asks for an upload address alone. Give folder and parts_compared in the call with upload, once the list is uploaded.");
                string fileName = Tools.Clean(upload_for);
                if (Tools.OneLineOnly("upload_for", fileName) is { } badName)
                    return badName;
                var (uploadName, address) = uploads.HandOut(fileName);
                string quoted = fileName.Any(character => char.IsWhiteSpace(character) || character is '"' or '\'' or '&' or '(' or ')') ? $"\"{fileName.Replace("\"", "\\\"")}\"" : fileName;
                return Tools.Answer($"Upload the list within 10 minutes, then call check_references again with upload {uploadName}:\ncurl -T {quoted} {address}");
            }
            if (references is not null && upload is not null)
                return Tools.Refuse("references and upload both give the list; give one of them.");
            if (parts_compared is not null && folder is not null && references is null && upload is null)
                return Tools.Refuse("folder alone has McDarg look for changed files, while parts_compared says that you have compared the parts of some; give parts_compared without folder, each file by its whole path, and folder in a call of its own.");
            if (references is null && upload is null && comparison is null && parts_compared is null)
                return Tools.Refuse("The call names nothing to check: give folder alone for McDarg to compare the files below it, or give a list in references, or upload a long one with upload_for and then upload.");
            const string OfHidden = " of protected references, which this application does not see and so cannot report; report them from an application that sees them";
            if (comparison is { Empty: true })
                return Tools.Answer($"No reference of the store names a file below {comparison.Folder}, so nothing was compared."
                    + (comparison.Hidden > 0 ? $"\n{Tools.Count(comparison.Hidden, "location")}{OfHidden}" : ""));

            // The folder of a list, which the server compares as text alone.
            string? folderKey = null;
            if (folder is not null && comparison is null)
            {
                string cleaned = Tools.Clean(folder);
                if (Tools.OneLineOnly("folder", cleaned) is { } badFolder)
                    return badFolder;
                folderKey = Locations.Key(cleaned).TrimEnd('/');
                if (folderKey.Length == 0)
                    return Tools.Refuse("folder names no folder below the root; give the folder whose files the list covers.");
            }

            // A claimed upload stays until the change is written, so that a change that fails gives it back for the repeated call.
            Uploaded? file = null;
            try
            {
                var reads = new List<FileRead>();
                if (references is { Count: 0 })
                    return Tools.Refuse("references is empty; give at least one file, or leave references out for McDarg to compare the files below folder itself.");

                if (comparison is not null)
                    reads = comparison.Reads;
                else if (references is not null)
                {
                    foreach (var (item, index) in references.Select((item, index) => (item, index + 1)))
                    {
                        if (item is null || item.Location is null || Tools.Clean(item.Location).Length == 0)
                            return Tools.Refuse($"Entry {index} of references gives no location.");
                        string location = Tools.Clean(item.Location);
                        if (location.Contains('\n'))
                            return Tools.Refuse($"Entry {index} of references holds a line break in its location, where one line belongs.");
                        if (item.Missing == true && item.Fingerprint is not null)
                            return Tools.Refuse($"Entry {index} of references gives a fingerprint and says the file is gone; give one of them.");
                        if (item.Missing != true && item.Fingerprint is null)
                            return Tools.Refuse($"Entry {index} of references gives neither a fingerprint nor missing.");
                        if (item.Fingerprint is not null && !Fingerprint().IsMatch(item.Fingerprint))
                            return Tools.Refuse($"Entry {index} of references has the fingerprint {item.Fingerprint}, where sha256: and 64 lowercase hexadecimal digits belong, as sha256sum prints them.");
                        reads.Add(new FileRead(location, item.Fingerprint is null ? [] : [item.Fingerprint]));
                    }
                }
                else if (upload is not null)
                {
                    var (claimed, problem) = uploads.Claim(upload);
                    if (problem is not null)
                        return Tools.Refuse(problem);
                    file = claimed;
                    var (listed, refusal) = ReadList(file!.TemporaryPath);
                    if (refusal is not null)
                        return refusal;
                    reads.AddRange(listed);
                }

                // The key of a location the client gives, or the refusal; one the server looked at stands as it is.
                (string Key, CallToolResult? Refusal) KeyOf(string location)
                {
                    string key = Locations.Key(location);
                    if (comparison is null && !IsAbsolute(key) && key.Split('/').Contains(".."))
                        return (key, Tools.Refuse($"{location} holds a .. segment, which the server does not resolve; give the path below folder, or the whole path."));
                    if (folderKey is not null && !IsAbsolute(key))
                        key = $"{folderKey}/{(key.StartsWith("./", StringComparison.Ordinal) ? key[2..] : key)}";
                    return (key, null);
                }

                var byKey = new Dictionary<string, FileRead>(StringComparer.Ordinal);
                foreach (var read in reads)
                {
                    var (key, badLocation) = KeyOf(read.Location);
                    if (badLocation is not null)
                        return badLocation;
                    if (byKey.TryGetValue(key, out var earlier) && !earlier.Fingerprints.SequenceEqual(read.Fingerprints))
                        return Tools.Refuse($"The list names {read.Location} twice, with different reads; give each file once.");
                    byKey[key] = read;
                }
                // The files whose parts the client says it has compared, with their locations as it gives them.
                var settledFiles = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var (given, index) in (parts_compared ?? []).Select((given, index) => (given, index + 1)))
                {
                    string location = Tools.Clean(given ?? "");
                    if (location.Length == 0)
                        return Tools.Refuse($"Entry {index} of parts_compared gives no location.");
                    if (location.Contains('\n'))
                        return Tools.Refuse($"Entry {index} of parts_compared holds a line break in its location, where one line belongs.");
                    var (key, badLocation) = KeyOf(location);
                    if (badLocation is not null)
                        return badLocation;
                    settledFiles[key] = location;
                }

                var referencesByKey = store.Sources.Values
                    .Where(source => !source.IsCopy && source.Location is not null)
                    .ToLookup(source => Locations.Key(source.Location!), StringComparer.Ordinal);

                // A reference that this address hides keeps its last read, and the answer counts it, so
                // that the model neither takes its location for unknown nor records it a second time.
                var hiddenKeys = store.Real.Sources.Values
                    .Where(source => !source.IsCopy && source.Location is not null && store.IsHidden(source.Id))
                    .Select(source => Locations.Key(source.Location!)).ToHashSet(StringComparer.Ordinal);
                // A file recorded only in parts that are hidden is known as well.
                hiddenKeys.UnionWith(hiddenKeys.ToList().SelectMany(Locations.FilesOfPart));
                int hidden = comparison?.Hidden ?? byKey.Keys.Count(hiddenKeys.Contains)
                    + settledFiles.Keys.Count(key => !byKey.ContainsKey(key) && hiddenKeys.Contains(key) && !referencesByKey.Contains(key));

                var stamp = Tools.StampOf(server, model);
                var change = new Change(store, stamp);
                var changed = new List<Source>();
                var missing = new List<Source>();
                var unknown = new List<string>();
                int unchanged = 0, missingBefore = 0, foundAgain = 0, atFolders = 0;
                bool writes = false;

                // A file recorded part by part has a reference for each part, at the file's location, then # and the
                // part's name. A report reaches a part only at the part's own location, so the answer names each
                // checked file whose parts were not, unless the file's own reference was found unchanged.
                var partsOf = new Dictionary<string, List<IGrouping<string, Source>>>(StringComparer.Ordinal);
                foreach (var group in referencesByKey)
                {
                    if (Locations.FilesOfPart(group.Key).FirstOrDefault(byKey.ContainsKey) is { } fileKey)
                        (partsOf.TryGetValue(fileKey, out var parts) ? parts : partsOf[fileKey] = []).Add(group);
                }
                var comeBack = new HashSet<string>(StringComparer.Ordinal);
                var inParts = new List<string>();
                var named = new HashSet<string>(StringComparer.Ordinal);
                // The client knows the locations of its own list, while those the server looked at are named by their path below the folder.
                string Shown(string location) => comparison?.Shown(location) ?? location;
                // Names the parts of a file, those found gone before it left out: goneSince says since when it was missing, where it was.
                void NameParts(string key, string location, DateTime? goneSince = null)
                {
                    if (settledFiles.ContainsKey(key) || !partsOf.TryGetValue(key, out var parts))
                        return;
                    Name(key, location, parts.Where(group => !byKey.ContainsKey(group.Key)).Sum(group => group.Count(source => source.MissingSince is null || source.MissingSince >= goneSince)));
                }
                // Two references can stand at one location, whose parts are named once.
                void Name(string key, string location, int lacked)
                {
                    if (lacked > 0 && named.Add(key))
                        inParts.Add($"{Shown(location)} with {Tools.Count(lacked, "part")}");
                }

                foreach (var (key, read) in byKey.OrderBy(pair => pair.Key, StringComparer.Ordinal))
                {
                    if (!referencesByKey.Contains(key))
                    {
                        if (partsOf.ContainsKey(key))
                            NameParts(key, read.Location);
                        // A reference that the server compared can be deleted or moved since.
                        else if (comparison is null && !hiddenKeys.Contains(key))
                            unknown.Add(read.Location);
                        continue;
                    }
                    bool settled = true;
                    DateTime? goneSince = null;
                    foreach (var old in referencesByKey[key].OrderBy(source => source.Id, StringComparer.Ordinal))
                    {
                        if (comparison is not null && !comparison.Stands(old))
                            continue;
                        if (read.IsFolder)
                        {
                            // Nothing tells whether a folder changed, but one that was recorded missing is back.
                            if (old.MissingSince is null)
                                atFolders++;
                            else
                            {
                                change.Put(old with { MissingSince = null });
                                writes = true;
                                foundAgain++;
                            }
                        }
                        else if (read.Gone)
                        {
                            if (old.MissingSince is not null)
                            {
                                missingBefore++;
                                continue;
                            }
                            var gone = old with { MissingSince = stamp.At };
                            change.Put(gone);
                            writes = true;
                            settled = false;
                            missing.Add(gone);
                        }
                        else if (!read.Same(old.Read.Fingerprint))
                        {
                            var raised = old with { Read = new SourceRead(old.Read.Version + 1, read.Fingerprints[0], stamp.At), MissingSince = null };
                            change.Put(raised);
                            writes = true;
                            settled = false;
                            goneSince ??= old.PartsOpenSince ?? old.MissingSince;
                            changed.Add(raised);
                        }
                        else
                        {
                            // A file found again that was reported gone is no longer missing.
                            if (old.MissingSince is { } since)
                            {
                                change.Put(old with { Read = old.Read with { At = stamp.At }, MissingSince = null });
                                writes = true;
                                foundAgain++;
                                foreach (var part in partsOf.ContainsKey(key) ? PartsBackWith(store, old, since) : [])
                                {
                                    if (!byKey.ContainsKey(Locations.Key(part.Location!)) && comparison?.Stands(part) != false && comeBack.Add(part.Id))
                                    {
                                        change.Put(part with { MissingSince = null });
                                        foundAgain++;
                                    }
                                }
                            }
                            else
                                unchanged++;
                        }
                    }
                    if (!settled)
                        NameParts(key, read.Location, goneSince);
                }

                // The parts of a changed file wait until a client says that it has compared them, or reports them
                // all in one call: a client reports only those that changed, so nothing else tells that it is done.
                var open = new List<Source>();
                var closed = new List<Source>();
                var keptOpen = new List<string>();
                var changedIds = changed.Select(source => source.Id).ToHashSet(StringComparer.Ordinal);
                var partsByFile = new Lazy<ILookup<string, Source>>(() => PartsByFile(store.Real));
                foreach (var whole in referencesByKey.SelectMany(group => group).OrderBy(source => source.Location, StringComparer.Ordinal).ThenBy(source => source.Id, StringComparer.Ordinal))
                {
                    bool raised = changedIds.Contains(whole.Id);
                    if (!raised && whole.PartsOpenSince is null)
                        continue;
                    string key = Locations.Key(whole.Location!);
                    bool settled = settledFiles.ContainsKey(key);
                    var now = change.Written(whole.Id) as Source ?? whole;
                    if (now.MissingSince is not null && !settled)
                        continue;
                    // Where the file came back changed, the parts that went with it wait as well.
                    var since = whole.PartsOpenSince ?? whole.MissingSince ?? stamp.At;
                    var allParts = Waiting(partsByFile.Value[key], since).ToList();
                    var parts = allParts.Where(part => !store.IsHidden(part.Id)).ToList();
                    int lacked = parts.Count(part => !byKey.ContainsKey(Locations.Key(part.Location!)));
                    bool reportsPart = lacked < parts.Count;
                    if (!raised && !settled && !reportsPart && !byKey.ContainsKey(key) && comparison?.Stands(whole) != true)
                        continue;
                    // A file that waits and has no parts at its location may have moved ahead of them, so its wait stays.
                    bool stays = allParts.Count > parts.Count || (!settled && (lacked > 0 || (parts.Count == 0 && whole.PartsOpenSince is not null)));
                    if (now.PartsOpenSince is null == stays)
                    {
                        now = now with { PartsOpenSince = stays ? since : null };
                        change.Put(now);
                        writes = true;
                    }
                    if (!stays)
                    {
                        if (whole.PartsOpenSince is not null)
                            closed.Add(now);
                    }
                    else if (settled)
                        keptOpen.Add(whole.Location!);
                    // Where only protected parts wait, this application has none to compare.
                    else if (parts.Count > 0 || allParts.Count == 0)
                    {
                        open.Add(now);
                        if (byKey.TryGetValue(key, out var read))
                            Name(key, read.Location, lacked);
                        else if (comparison is not null)
                            Name(key, whole.Location!, lacked);
                    }
                }
                var notOpen = new List<string>();
                foreach (var (key, location) in settledFiles)
                {
                    if (!referencesByKey.Contains(key))
                    {
                        // What a protected reference or part leaves open, the count of the hidden locations says.
                        if (hiddenKeys.Contains(key))
                            continue;
                        // A file recorded in parts alone has no reference that could say that its parts wait.
                        if (partsByFile.Value.Contains(key))
                            notOpen.Add(location);
                        else if (!byKey.ContainsKey(key))
                            unknown.Add(location);
                    }
                    else if (!referencesByKey[key].Any(source => source.PartsOpenSince is not null || changedIds.Contains(source.Id)))
                        notOpen.Add(location);
                }
                if (comparison is not null)
                {
                    inParts.AddRange(comparison.InPartsAlone.Select(file => $"{file.Key} with {Tools.Count(file.Value, "part")}"));
                    inParts.Sort(StringComparer.Ordinal);
                }
                // A call that found nothing to change writes no journal entry.
                if (writes)
                    change.Commit();

                var answer = new StringBuilder();
                answer.Append(comparison is not null ? $"{Tools.Count(byKey.Count + comparison.InPartsAlone.Count, "location")} checked below {comparison.Folder}"
                    : byKey.Count > 0 ? $"{Tools.Count(byKey.Count, "location")} checked"
                    : $"{Tools.Count(settledFiles.Count, "file")} named in parts_compared and no new read");
                answer.Append($": {Tools.Count(unchanged, "reference")} unchanged, {changed.Count:N0} changed, {missing.Count:N0} recorded missing");
                if (missingBefore > 0)
                    answer.Append($", {missingBefore:N0} missing already");
                if (foundAgain > 0)
                    answer.Append($", {foundAgain:N0} found again");
                answer.Append('.');
                if (changed.Count > 0)
                    answer.Append("\nChanged: ").Append(Listing(changed.Select(source => $"{source.Id}{PathOf(source)} now version {source.Read.Version}")));
                if (missing.Count > 0)
                    answer.Append("\nRecorded missing: ").Append(Listing(missing
                        // The parts gone with a file that has a reference of its own, which can be thousands, count as one item.
                        .GroupBy(source => byKey[Locations.Key(source.Location!)].PartOf ?? source.Id, StringComparer.Ordinal)
                        .Select(group => byKey[Locations.Key(group.First().Location!)].PartOf is { } whole
                            ? $"{Tools.Count(group.Count(), "part")} of {Shown(whole)}"
                            : $"{group.Key}{PathOf(group.First())}")));
                if (unknown.Count > 0)
                    answer.Append($"\nNo reference of the store at {Tools.Count(unknown.Count, "location")}: ").Append(Listing(unknown));
                if (hidden > 0)
                    answer.Append($"\n{Tools.Count(hidden, "location")}{OfHidden}");
                if (inParts.Count > 0)
                    answer.Append(comparison is null
                        ? "\nRecorded in parts that the list lacks; report each part at its own location, the file's, then # and the part's name: "
                        : "\nRecorded in parts, which only your tool can compare; report each part that changed, went or came back at its own location, the file's, then # and the part's name: ").Append(Listing(inParts));
                if (open.Count > 0)
                    answer.Append("\nNamed by every comparison until parts_compared names the file: ")
                        .Append(Listing(open.Select(source => $"{source.Location} since {Clock.Minute(source.PartsOpenSince!.Value)}")));
                if (closed.Count > 0)
                    answer.Append("\nParts compared, so they no longer wait: ").Append(Listing(closed.Select(source => $"{source.Location} at version {source.Read.Version}")));
                if (keptOpen.Count > 0)
                    answer.Append("\nParts still wait, since this application does not see all of them; an application that sees them has to compare them: ").Append(Listing(keptOpen));
                if (notOpen.Count > 0)
                    answer.Append("\nNo reference that waits for its parts at: ").Append(Listing(notOpen));
                if (comparison is { Closed.Count: > 0 })
                    answer.Append("\nNot compared, held by another program or closed to McDarg: ").Append(Listing(comparison.Closed));
                if (atFolders + (comparison?.NoFile ?? 0) is > 0 and var nothing)
                    answer.Append($"\nNothing to compare for {Tools.Count(nothing, "reference")} at a folder, a pattern or a file in a commit");
                if (folderKey is not null)
                {
                    // The parts of a listed file are no files of the folder, so the list never lacks them.
                    var partKeys = partsOf.Values.SelectMany(parts => parts).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
                    var lacking = referencesByKey
                        .Where(group => group.Key.StartsWith(folderKey + "/", StringComparison.Ordinal) && !byKey.ContainsKey(group.Key) && !partKeys.Contains(group.Key)
                            && !Locations.FilesOfPart(group.Key).Any(settledFiles.ContainsKey))
                        .SelectMany(group => group)
                        .Where(source => source.MissingSince is null)
                        .OrderBy(source => source.Location, StringComparer.Ordinal)
                        .ToList();
                    if (lacking.Count > 0)
                        answer.Append($"\nBelow {folder!.Trim()}, the list lacks {Tools.Count(lacking.Count, "reference")}; report those that are gone with missing: ")
                            .Append(Listing(lacking.Select(source => $"{source.Id} {source.Location}")));
                }
                answer.Append(Tools.MarkedLine(store, changed.Concat(missing).SelectMany(source => Tools.RestingOn(store, source.Id)), ""));
                return Tools.Answer(Tools.Fitted(answer.ToString(), $"the counts above stand for the whole {(comparison is null ? "list" : "folder")}"));

                string PathOf(Source source) => comparison is null ? "" : $" {Shown(source.Location!)}";
            }
            catch (ChangeFailedException) when (file is not null)
            {
                uploads.Return(upload!, file);
                file = null;
                throw;
            }
            finally
            {
                if (file is not null)
                    Discard(file);
            }
        });
    }

    /// <summary>Deletes a list the call has read; one a scanner still holds open is left to the next start, which removes it.</summary>
    static void Discard(Uploaded file)
    {
        try { File.Delete(file.TemporaryPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>
    /// The parts of a file that were recorded missing no earlier than the file itself. Once the file is
    /// found again as it was, they are back with it, while a part that its tool found gone before that
    /// stays missing.
    /// </summary>
    public static IEnumerable<Source> PartsBackWith(Store store, Source file, DateTime since) =>
        store.Sources.Values.Where(part => part.MissingSince >= since && part.Location is not null
            && Locations.FilesOfPart(Locations.Key(part.Location)).Contains(Locations.Key(file.Location!), StringComparer.Ordinal));

    /// <summary>The references that may be parts of a file, by the key of the file's location.</summary>
    public static ILookup<string, Source> PartsByFile(Store store) =>
        store.Sources.Values.Where(source => !source.IsCopy && source.Location is not null)
            .SelectMany(part => Locations.FilesOfPart(Locations.Key(part.Location!)).Select(file => (file, part)))
            .ToLookup(pair => pair.file, pair => pair.part, StringComparer.Ordinal);

    /// <summary>Those of a file's parts that wait where it waits since <paramref name="since"/>: all but the ones found gone before.</summary>
    public static IEnumerable<Source> Waiting(IEnumerable<Source> parts, DateTime since) =>
        parts.Where(part => part.MissingSince is null || part.MissingSince >= since);

    /// <summary>Whether a path, with its backslashes made slashes, stands on its own rather than below a folder.</summary>
    static bool IsAbsolute(string key) =>
        key.StartsWith('/') || key.Contains("://", StringComparison.Ordinal) || (key.Length >= 2 && char.IsAsciiLetter(key[0]) && key[1] == ':');

    /// <summary>Up to <see cref="Named"/> items in a line, and the rest as a count.</summary>
    static string Listing(IEnumerable<string> items)
    {
        var all = items.ToList();
        string more = all.Count > Named ? $" and {all.Count - Named:N0} more" : "";
        return string.Join(", ", all.Take(Named)) + more;
    }

    /// <summary>
    /// The reads of an uploaded list as sha256sum prints it, or the refusal that names the first
    /// line that does not fit. A line that sha256sum begins with a backslash holds a path whose
    /// backslashes, line feeds and carriage returns it escaped.
    /// </summary>
    static (List<FileRead> Reads, CallToolResult? Refusal) ReadList(string path)
    {
        var reads = new List<FileRead>();
        using var reader = new StreamReader(path, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: true);
        int number = 0;
        while (reader.ReadLine() is { } line)
        {
            number++;
            if (line.Length == 0)
                continue;
            bool escaped = line.StartsWith('\\');
            var match = ListLine().Match(escaped ? line[1..] : line);
            if (!match.Success)
                return (reads, Tools.Refuse($"Line {number} of the uploaded list does not read as sha256sum prints a file: 64 lowercase hexadecimal digits, a space, a space or an asterisk, and the path."));
            string location = match.Groups[2].Value;
            if (escaped)
                location = location.Replace("\\\\", "\0").Replace("\\n", "\n").Replace("\\r", "\r").Replace('\0', '\\');
            reads.Add(new FileRead(location, ["sha256:" + match.Groups[1].Value]));
        }
        if (reads.Count == 0)
            return (reads, Tools.Refuse("The uploaded list names no file."));
        return (reads, null);
    }
}
