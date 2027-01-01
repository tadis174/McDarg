using System.ComponentModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace McDarg;

/// <summary>The tool write_source. Its description and parameters stand word for word in docs/interface.md.</summary>
[McpServerToolType]
internal sealed partial class WriteSourceTool
{
    public const string Description = """
        Records a source or changes one. To create one, leave out id; to change one, pass its id and the sealed value from reading it in the full form. Every call names your exact model name. Search by title first, for the same copy or a former version.

        A source that cannot be fetched again, such as a mail or a meeting note, is a copy, which never changes. Hand it over in its original form and name its media_type. A text copy stands in content. A file is uploaded: call with upload_for and the file's name; the answer gives a command that uploads it within 10 minutes; then call again with upload naming that upload and the other fields. A mail's .eml file is one copy with its attachments, whose text search and read take from it; an attachment is a source of its own only where a statement rests on it. A copy made of several files, such as a folder or a mail that comes in parts, is one source per file, each naming the source above it in part_of and its path within it in path; the source above holds a mail's text, a folder only its description.

        A source that can be read again, such as code, a document on disk or a web page, is a reference: location is its exact address or path, refused where another reference has it, and fingerprint is SHA-256 over its exact bytes, written sha256: and 64 lowercase hexadecimal digits. When you read a reference again, report its fingerprint: a different one marks the statements resting on the source for a check. Report missing when it is gone, and changed where you have no tool for fingerprints.

        Since a change marks every statement on a reference, record a large file whose parts you read apart, such as a compiled library's types or an archive's files, part by part: each part you draw from is a reference of its own, with the file's origin. Its location is the file's, then # and the part's full name as the file gives it, such as C:\Game\Game.dll#Game.Pawn. Its fingerprint is SHA-256 over the part as your tool delivers it, such as a type's decompiled code, and its description names that tool and form. Record the whole file only for a statement on all of it, such as what nothing in it calls. A file of source code stays one reference, since its parts depend on one another.

        A new version kept as a source of its own, such as corrected minutes or a new edition, names the former one in replaces, which marks the statements resting on that one for a check.

        Knowledge from a conversation rests on what it comes from: a file or web page you read is a reference; the user's own words and a measurement's output are copies, with the user or the measurement of our own as their origin. A reply of the user's that does not stand on its own, such as a choice by its number, carries above it the question and the options it answers, in a line of yours in square brackets.

        origin names the source's origin, a judgment of its own: for a paper on a preprint server or code on a hosting platform, it is open whether the platform or the authors are the origin. A large source, such as a book or a repository, is an origin whose chapters or files are its sources.

        interpreted records that you interpreted the source now, drawing what is worth keeping of it or finding nothing. A copy waits for its first interpretation unless only_to_search keeps it only to be searched, as one of many mails; a reference waits only with hard_to_reread, when new and after every change: set it where reading it again takes much, such as a long specification, not for code or a common web page.

        description says what the source is and how it came to be, with what fits no field, such as a mail's sender or how a copy's excerpts were chosen, and, once it is interpreted, the topics it covers, those you drew nothing from included. Search never looks into a reference's content, nor into a copy that is not text, PDF, a .docx document or a mail, so name such a source's topics as a search would ask for them. A description keeps no log of readings, no dates and no questions read for. When you extend one, keep what it says and name each topic once.
        """;

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*(\s*;\s*\S.*)?\z")]
    private static partial Regex MediaType();

    [GeneratedRegex(@"^sha256:[0-9a-f]{64}\z")]
    private static partial Regex Fingerprint();

    /// <summary>A path on the machine, as against a web address: from a drive letter, a slash, a backslash, a tilde or the scheme file on.</summary>
    [GeneratedRegex(@"^([A-Za-z]:[\\/]|[\\/]|~[\\/]|file:)", RegexOptions.IgnoreCase)]
    private static partial Regex LocalPath();

    [McpServerTool(Name = "write_source", OpenWorld = false)]
    [Description(Description)]
    public static CallToolResult WriteSource(
        DataFolder data,
        Viewer viewer,
        Seals seals,
        Uploads uploads,
        McpServer server,
        [Description("The source to change; left out to create one.")] string? id = null,
        [Description("The source's sealed value; with `id` only.")] string? @sealed = null,
        [Description("Required.")] string? model = null,
        [Description("What the source is called. Required to create.")] string? title = null,
        [Description("What the source is, how it came to be, what fits no field, and the topics it covers.")] string? description = null,
        [Description("The media type, such as `application/pdf`; required for a copy.")] string? media_type = null,
        [Description("A text copy's content; makes the source a copy.")] string? content = null,
        [Description("The name of a file to upload; the answer gives the address.")] string? upload_for = null,
        [Description("The upload that holds a copy's file; makes the source a copy.")] string? upload = null,
        [Description("For a file of a copy made of several files, the source above it.")] string? part_of = null,
        [Description("With `part_of`, the file's path within it.")] string? path = null,
        [Description("A reference's exact address or path; makes the source a reference.")] string? location = null,
        [Description("A reference's fingerprint as read now.")] string? fingerprint = null,
        [Description("The reference's source is gone.")] bool? missing = null,
        [Description("The reference's source changed, by the model's judgment, without a fingerprint.")] bool? changed = null,
        [Description("The reference is hard to read again, so it waits for an interpretation when it is new and after every change.")] bool? hard_to_reread = null,
        [Description("The copy is kept only to be searched, so it does not wait for an interpretation.")] bool? only_to_search = null,
        [Description("The source this one takes the place of; empty takes back that it replaces any.")] string? replaces = null,
        [Description("The source's origin.")] string? origin = null,
        [Description("The model interpreted the source now.")] bool? interpreted = null,
        [Description("The kinds of protection that apply to the source, its title, description and content, by their descriptions; empty where none does. Every other kind counts as not applying. Left out, a new source, or one with a new title or description, is not classified.")] List<string>? protection = null) =>
        Tools.Writing(data, viewer, model, (store, model) =>
        {
            if (upload_for is not null)
            {
                if (new object?[] { id, @sealed, title, description, media_type, content, upload, part_of, path, location, fingerprint, missing, changed, hard_to_reread, only_to_search, replaces, origin, interpreted, protection }.Any(field => field is not null))
                    return Tools.Refuse("upload_for asks for an upload address alone. Give the source's fields in the call with upload, once the file is uploaded.");
                return uploads.Ask(upload_for, "write_source", name => $"with upload {name} and the source's fields");
            }

            Source? old = null;
            bool anew = false;
            if (id is not null)
            {
                var (entry, faulty, refusal) = Tools.Target(store, seals, id, @sealed, Kind.Source);
                if (refusal is not null)
                    return refusal;
                (old, anew) = ((Source?)entry, faulty);
            }
            else if (@sealed is not null)
                return Tools.Refuse("sealed goes with id, to change an existing source; leave both out to create one.");

            // A faulty copy written anew keeps the content that lies beside it, since a copy never changes.
            string? contentBeside = null;
            if (anew)
            {
                var beside = Directory.EnumerateFiles(Path.Combine(store.Folder, Ids.Folder(Kind.Source)), $"{id}.*")
                    .Select(path => Path.GetFileName(path))
                    .Where(name => name != $"{id}.md" && !SafeFile.IsTemporary(name))
                    .Order(StringComparer.Ordinal)
                    .ToList();
                if (beside.Count > 1)
                    return Tools.Refuse($"{id} has {beside.Count} files of content beside it: {string.Join(", ", beside)}. A copy has one; ask the user which belongs to it and to remove the others, then write it anew.");
                if (beside.Count == 1)
                {
                    if (location is not null)
                        return Tools.Refuse($"{id} has its content {beside[0]} beside it, so it is a copy, and location belongs to a reference. Write it anew as a copy, without location.");
                    if (content is not null || upload is not null)
                        return Tools.Refuse($"A copy never changes: {id} keeps its content {beside[0]}, which lies beside it. Write it anew without content and upload.");
                    contentBeside = beside[0];
                }
            }

            bool creating = old is null;
            if (creating)
            {
                if (title is null)
                    return Tools.Refuse("title is missing, which a new source requires.");
                if (content is not null && upload is not null)
                    return Tools.Refuse("content and upload both give a copy's content; give one of them.");
                if ((content is not null || upload is not null) && location is not null)
                    return Tools.Refuse("A source is a copy, with content or upload, or a reference, with location; this call names both.");
                if (content is null && upload is null && location is null && media_type is null)
                    return Tools.Refuse("A new source is a copy, with media_type and content or upload, or a reference, with location; this call names none of them.");
                if (missing is not null || changed is not null)
                    return Tools.Refuse("missing and changed report a new read of a reference the store holds; a new source has none yet.");
            }
            else if (content is not null || upload is not null)
                return Tools.Refuse("A copy never changes, and a reference has no content in the store. Record a new source for new content.");

            bool isCopy = creating ? location is null : old!.IsCopy;
            if (isCopy)
            {
                foreach (var (field, value) in new (string, object?)[] { ("location", location), ("fingerprint", fingerprint), ("missing", missing), ("changed", changed) })
                {
                    if (value is not null)
                        return Tools.Refuse($"{field} belongs to a reference, and {(creating ? "this source" : id)} is a copy.");
                }
                if (hard_to_reread == true)
                    return Tools.Refuse($"hard_to_reread belongs to a reference, and {(creating ? "this source" : id)} is a copy, which waits for its first interpretation without it. Leave it out.");
            }
            else if (only_to_search == true)
                return Tools.Refuse($"only_to_search belongs to a copy, and {(creating ? "this source" : id)} is a reference, whose content no search looks into. Leave it out.");
            else if (part_of is not null || path is not null)
                return Tools.Refuse("part_of and path belong to a file of a copy made of several files, and a reference is no copy. A part of a file that is a reference takes location alone: the file's, then # and the part's name.");

            if (only_to_search == true && interpreted == true)
                return Tools.Refuse("only_to_search keeps a copy from waiting for an interpretation, which interpreted says it has now; give one of them.");
            if (only_to_search == true && old?.Interpretation is not null)
                return Tools.Refuse($"only_to_search keeps a copy from waiting for an interpretation, and {id} has one already. Leave it out.");

            string? newTitle = title is null ? null : Tools.Clean(title);
            if (newTitle is not null && Tools.OneLineOnly("title", newTitle) is { } badTitle)
                return badTitle;
            string? newMediaType = media_type is null ? null : media_type.Trim();
            if (newMediaType is not null && !MediaType().IsMatch(newMediaType))
                return Tools.Refuse($"media_type is {newMediaType}, where a media type such as text/plain or application/pdf belongs.");
            if (isCopy && creating && newMediaType is null)
                return Tools.Refuse("media_type is missing, which a copy requires, such as text/plain or application/pdf.");
            string? newLocation = location is null ? null : Tools.Clean(location);
            if (newLocation is not null && Tools.OneLineOnly("location", newLocation) is { } badLocation)
                return badLocation;
            // Two references at one location would split what is known about it, and a new read reported
            // for one of them would miss the statements resting on the other. A faulty entry is written
            // anew all the same, since it cannot be merged while it is faulty, and the answer names the
            // other one.
            string? heldAlready = newLocation is null || (old is not null && Locations.Key(newLocation) == Locations.Key(old.Location ?? "")) ? null
                : HeldAlready(store, newLocation, id);
            if (heldAlready is not null && !anew)
                return Tools.Refuse(heldAlready);
            if (fingerprint is not null && !Fingerprint().IsMatch(fingerprint))
                return Tools.Refuse($"fingerprint is {fingerprint}, where sha256: and 64 lowercase hexadecimal digits belong, as sha256sum prints them.");
            if (fingerprint is not null && changed == true)
                return Tools.Refuse("fingerprint and changed both report a new read; give the fingerprint where you have one, and changed only without one.");
            if (missing == true && (fingerprint is not null || changed == true))
                return Tools.Refuse("missing says the source is gone, while fingerprint and changed report a read of it; give one of them.");

            string? partOf = part_of is null ? old?.PartOf : part_of.Length == 0 ? null : part_of;
            string? pathWithin = path is null ? old?.PathWithin : path.Length == 0 ? null : Tools.Clean(path);
            if (part_of is { Length: > 0 })
            {
                if (part_of == id)
                    return Tools.Refuse("A source cannot be part of itself.");
                if (!store.Sources.ContainsKey(part_of))
                    return store.Faulty.ContainsKey(part_of)
                        ? Tools.Refuse($"{part_of} is faulty; repair it before a source names it in part_of.")
                        : Tools.NoEntry("part_of", part_of, "a source");
            }
            if (pathWithin is not null && Tools.OneLineOnly("path", pathWithin) is { } badPath)
                return badPath;
            if ((partOf is null) != (pathWithin is null))
                return Tools.Refuse("part_of and path stand together: the source above and the file's path within it.");
            if (origin is { Length: > 0 } && !store.Origins.ContainsKey(origin))
                return store.Faulty.ContainsKey(origin)
                    ? Tools.Refuse($"{origin} is faulty; repair it before a source names it as its origin.")
                    : Tools.NoEntry("origin", origin, "an origin");
            Source? replaced = null;
            if (replaces is { Length: > 0 })
            {
                if (replaces == id)
                    return Tools.Refuse("A source cannot replace itself.");
                if (!store.Sources.TryGetValue(replaces, out replaced))
                    return store.Faulty.ContainsKey(replaces)
                        ? Tools.Refuse($"{replaces} is faulty; repair it before another source replaces it.")
                        : Tools.NoEntry("replaces", replaces, "a source");
                if (id is not null && store.IsReplacedInTurn(id, replaces))
                    return Tools.Refuse($"{replaces} itself replaces {id}, directly or over other sources, so {id} cannot replace it. Where that is wrong, take it back first with replaces left empty in a change of the source that replaces {id}.");
                // A source has one that replaces it, so a further version replaces the last one.
                if (replaced.ReplacedBy is { } earlier && earlier.Id != id)
                    return Tools.Refuse($"{replaces} is replaced already, by {Tools.SourceNamed(store, earlier.Id)}. Name {earlier.Id} in replaces where this source takes the place of that one; where that one never replaced {replaces}, take it back first with replaces left empty in a change of {earlier.Id}.");
            }

            var (applying, unknownKind) = Tools.KindsNamed(store, "protection", protection ?? []);
            if (unknownKind is not null)
                return unknownKind;
            if (replaces is { Length: > 0 } && store.IsHidden(replaces))
                return Tools.Refuse($"{replaces} is protected and not shown to this application, so it cannot say that another source replaces it.");

            Uploaded? file = null;
            if (upload is not null)
            {
                var (claimed, problem) = uploads.Claim(upload);
                if (problem is not null)
                    return Tools.Refuse(problem);
                file = claimed;
            }

            var stamp = Tools.StampOf(server, model);
            string sourceId = id ?? Ids.New(Kind.Source, store.Exists);
            byte[]? text = content is null ? null : Encoding.UTF8.GetBytes(content);
            string? contentFile = file is not null || text is not null ? $"{sourceId}.{Extension(file?.FileName, newMediaType!)}" : contentBeside ?? old?.ContentFile;

            // A copy has version 1. A reference written anew starts above every version that the
            // statements resting on it checked, so that they are marked for a check.
            var read = old?.Read ?? new SourceRead(anew && !isCopy ? Tools.FirstVersion(store, sourceId) : 1,
                file?.Fingerprint ?? (text is not null ? "sha256:" + Convert.ToHexStringLower(SHA256.HashData(text))
                    : contentBeside is not null ? FingerprintOf(Path.Combine(store.Folder, Ids.Folder(Kind.Source), contentBeside))
                    : isCopy ? null : fingerprint),
                stamp.At);
            bool raised = false;
            if (old is not null && !isCopy)
            {
                if (fingerprint is not null)
                {
                    raised = fingerprint != old.Read.Fingerprint;
                    read = raised ? new SourceRead(old.Read.Version + 1, fingerprint, stamp.At) : old.Read with { At = stamp.At };
                }
                else if (changed == true)
                {
                    raised = true;
                    read = new SourceRead(old.Read.Version + 1, null, stamp.At);
                }
            }
            DateTime? missingSince = old?.MissingSince;
            if (fingerprint is not null || changed == true || missing == false)
                missingSince = null;
            // The parts that went with a file are back with it where it is found again as it was, at its old location.
            bool foundAsItWas = missingSince is null && !raised && (newLocation is null || Locations.Key(newLocation) == Locations.Key(old?.Location ?? ""));
            List<Source> partsBack = foundAsItWas && old?.MissingSince is { } since ? [.. CheckReferencesTool.PartsBackWith(store, old, since)] : [];
            bool foundMissing = missing == true && missingSince is null;
            if (missing == true)
                missingSince ??= stamp.At;
            // A read of a whole file does not reach its parts, so they wait for a client that compares them.
            // One written anew may have lost with its faulty entry that they did.
            DateTime? partsOpenSince = old?.PartsOpenSince;
            int partsToCompare = 0;
            if ((raised || anew) && !isCopy)
            {
                var openSince = partsOpenSince ?? old?.MissingSince ?? stamp.At;
                // Where the file moved in the same call, its parts still name the old location.
                var parts = CheckReferencesTool.PartsByFile(store.Real);
                var waiting = new[] { newLocation, old?.Location }.OfType<string>().Select(Locations.Key).Distinct(StringComparer.Ordinal)
                    .SelectMany(file => CheckReferencesTool.Waiting(parts[file], openSince)).ToList();
                if (waiting.Count > 0)
                    partsOpenSince = openSince;
                partsToCompare = waiting.Count(part => !store.IsHidden(part.Id));
            }

            string? originId = old?.OriginId;
            Stamp? originJudged = old?.OriginJudged;
            if (origin is not null && origin != originId)
                (originId, originJudged) = origin.Length == 0 ? (null, null) : (origin, stamp);

            var source = new Source(
                sourceId,
                newTitle ?? old!.Title,
                isCopy,
                isCopy ? null : newLocation ?? old?.Location,
                newMediaType ?? old?.MediaType,
                partOf,
                pathWithin,
                originId,
                originJudged,
                hard_to_reread ?? old?.HardToReread ?? false,
                // An interpretation ends what only_to_search says of the copy.
                interpreted != true && (only_to_search ?? old?.OnlyToSearch ?? false),
                read,
                interpreted == true ? new Interpretation(read.Version, stamp) : old?.Interpretation,
                missingSince,
                old?.ReplacedBy,
                description is null ? old?.Description ?? "" : Tools.Clean(description))
            {
                ContentFile = contentFile,
                PartsOpenSince = partsOpenSince,
                Protection = old?.Protection ?? [],
            };
            // What the source's own fields say may have come under a kind of protection.
            bool reworded = old is not null && (source.Title != old.Title || source.Description != old.Description || source.Location != old.Location || source.PathWithin != old.PathWithin);
            if (reworded)
                source = source with { Protection = Tools.Outdated(source.Protection) };
            if (protection is not null)
                source = source with { Protection = Tools.Classified(store, source.Protection, applying, stamp) };
            // The replaced source holds which one replaces it, so its own file changes, not this one's.
            var newlyReplaced = replaced is not null && replaced.ReplacedBy is null ? replaced : null;
            var freed = replaces is { Length: 0 } ? store.SourcesReplacedBy(sourceId) : [];
            bool same = old is not null && source == old && fingerprint is null;
            if (same && newlyReplaced is null && freed.Count == 0)
                return Tools.Answer($"{source.Id} {source.Title} unchanged, sealed {Tools.SealOf(store, seals, source.Id)}");

            var change = new Change(store, stamp);
            if (!same)
                change.Put(source);
            // Before the replacements, since a source's last put in a change holds.
            foreach (var part in partsBack)
                change.Put(part with { MissingSince = null });
            if (newlyReplaced is not null)
                change.Put(newlyReplaced with { ReplacedBy = new Replacement(sourceId, stamp) });
            foreach (var other in freed)
                change.Put(other with { ReplacedBy = null });
            string folder = Ids.Folder(Kind.Source);
            if (text is not null)
                change.WriteFile($"{folder}/{contentFile}", text);
            if (file is not null)
                change.MoveIn(file.TemporaryPath, $"{folder}/{contentFile}");
            try
            {
                change.Commit();
            }
            catch (ChangeFailedException) when (file is not null && File.Exists(file.TemporaryPath))
            {
                uploads.Return(upload!, file);
                throw;
            }

            string done = !creating ? raised ? $"now version {read.Version}" : foundMissing ? $"recorded missing since {Clock.Minute(missingSince!.Value)}"
                    // A reference read again as it was: only the time of its read is new.
                    : source == old! with { Read = source.Read } ? "unchanged" : "changed"
                : anew ? "written anew"
                : file is not null ? $"created, copy of {file.Length:N0} bytes"
                : text is not null ? $"created, copy of {text.Length:N0} bytes"
                : isCopy ? "created, copy without content of its own"
                : "created, reference";
            var resting = raised || foundMissing || anew || (origin is not null && originJudged == stamp) ? Tools.RestingOn(store, source.Id) : [];
            string unfingerprinted = creating && !isCopy && source.Read.Fingerprint is null && LocalPath().IsMatch(source.Location ?? "")
                ? "\nNo fingerprint is recorded. Where this is a file or a part of one, give its SHA-256 now, a part's over the part as your tool delivers it, before a statement rests on it: a first fingerprint given later counts as a change and marks the statements resting on it for a check."
                    // The first fingerprint raises the version, above the one interpreted.
                    + (source.HardToReread && source.Interpretation is not null ? " Give interpreted again with it, or the source waits for an interpretation." : "")
                : "";
            string replacing = "";
            if (newlyReplaced is not null)
            {
                resting = resting.Concat(Tools.RestingOn(store, newlyReplaced.Id));
                replacing = $"\nIt replaces {newlyReplaced.Id} {newlyReplaced.Title}, which stays in the store";
            }
            else if (freed.Count > 0)
                replacing = $"\nIt no longer replaces {string.Join("; ", freed.Select(other => $"{other.Id} {other.Title}"))}";
            if (partsBack.Count > 0)
                replacing += $"\nFound again with it: {Tools.Count(partsBack.Count, "part")}";
            if (partsToCompare > 0)
                replacing += $"\nRecorded in parts, whose fingerprints this read does not give: {Tools.Count(partsToCompare, "part")}. Report with check_references each that changed, went or came back, then name the file in its parts_compared; until then each comparison that covers the file names it";
            if (heldAlready is not null)
                replacing += $"\n{heldAlready}";
            return Tools.Answer($"{source.Id} {source.Title} {done}, sealed {Tools.SealOf(store, seals, source.Id)}{unfingerprinted}{replacing}{(creating || reworded || protection is not null ? Tools.OpenLine(store, source.Protection) : "")}{Tools.MarkedLine(store, resting, "")}");
        });

    /// <summary>
    /// What to do where another reference than <paramref name="id"/> has the location, or null where
    /// none has it. It looks at the hidden ones as well, which it names by their identifier alone.
    /// </summary>
    static string? HeldAlready(Store store, string location, string? id)
    {
        string key = Locations.Key(location);
        var other = store.Real.Sources.Values
            .Where(source => source.Id != id && !source.IsCopy && source.Location is not null && Locations.Key(source.Location) == key)
            .OrderBy(source => store.IsHidden(source.Id))
            .ThenBy(source => source.Id, StringComparer.Ordinal)
            .FirstOrDefault();
        return other is null ? null
            : store.IsHidden(other.Id) ? $"The store holds this location already, as {other.Id}, which is protected and not shown to this application. Tell the user: only an application that sees it can use or change it."
            : $"The store holds this location already, as {other.Id} {other.Title}. " + (id is null
                ? "Use that source rather than recording a second: read it in the full form, and report with its id what you read now."
                : $"Where {id} is the same source, merge the two: with the id {other.Id}, report what you read there now and add what only {id} holds, such as topics in its description or its origin, then delete {id} with {other.Id} as replacement. Where they are two sources, one of the locations is wrong: correct that one.");
    }

    static string FingerprintOf(string path)
    {
        using var stream = File.OpenRead(path);
        return "sha256:" + Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    /// <summary>
    /// The extension of a copy's content: that of the file name the client handed over, or else one
    /// that fits the media type. Markdown takes markdown, since md is the extension of the entry's
    /// own file beside it.
    /// </summary>
    internal static string Extension(string? fileName, string mediaType)
    {
        string extension = fileName is null ? "" : Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (extension.Length is > 0 and <= 10 && extension.All(char.IsAsciiLetterOrDigit))
            return extension == "md" ? "markdown" : extension;
        return mediaType.Split(';')[0].Trim().ToLowerInvariant() switch
        {
            "text/plain" => "txt",
            "text/markdown" => "markdown",
            "text/html" => "html",
            "text/csv" => "csv",
            "text/xml" or "application/xml" => "xml",
            "application/json" => "json",
            "application/yaml" or "application/x-yaml" or "text/yaml" => "yaml",
            "message/rfc822" => "eml",
            "application/pdf" => "pdf",
            "image/png" => "png",
            "image/jpeg" => "jpg",
            "image/gif" => "gif",
            "image/webp" => "webp",
            var type when type.StartsWith("text/", StringComparison.Ordinal) => "txt",
            _ => "bin",
        };
    }
}
