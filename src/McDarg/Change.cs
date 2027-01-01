using System.Security.Cryptography;
using System.Text;

namespace McDarg;

/// <summary>A change that could not be written; its message says why and what became of it.</summary>
internal sealed class ChangeFailedException(string message) : Exception(message);

/// <summary>
/// One change of the store, carried out in an order that a crash cannot break: the journal
/// entry with the previous content of every file the change touches comes first, then the files,
/// and last the entry is marked done. Only then does the change reach the store in memory, so a
/// change that fails on the way leaves memory as it was, and its files are taken back at once.
/// Changes run one after another, under the store's lock for writing. A file found changed
/// outside the server does not stop the change, which goes on from the server's own state; the
/// journal keeps the content found, and the call's answer and the list of waiting work name it.
/// </summary>
internal sealed class Change(Store given, Stamp stamp)
{
    // The change works on the store itself: a restricted address's view only says what it may touch.
    readonly Store store = given.Real;

    // A file with neither content nor a place it moves from is deleted.
    readonly List<(string Path, byte[]? Content, string? MovedFrom)> files = [];
    readonly Dictionary<string, (object Entry, byte[] Hash, byte[]? History)> entries = new(StringComparer.Ordinal);
    readonly HashSet<string> removed = new(StringComparer.Ordinal);

    public Stamp Stamp => stamp;

    /// <summary>
    /// Deletes the entry's file and takes the entry out of memory, in use or faulty, a reading
    /// text's diagrams and a task's history with it; a copy's content is deleted with <see cref="Delete"/>.
    /// </summary>
    public void Remove(string id)
    {
        Allow(id);
        Drop(id);
    }

    void Drop(string id)
    {
        string path = Ids.FileOf(id);
        files.RemoveAll(file => file.Path == path);
        files.Add((path, null, null));
        if (Ids.KindOf(id) == Kind.Text)
        {
            foreach (string diagram in Languages.All.Select(language => Store.DiagramOf(id, language)))
            {
                files.RemoveAll(file => file.Path == diagram);
                if (File.Exists(Full(diagram)))
                    files.Add((diagram, null, null));
            }
        }
        if (Ids.KindOf(id) == Kind.Task)
        {
            string history = Ids.HistoryFileOf(id);
            files.RemoveAll(file => file.Path == history);
            if (store.Hashes.ContainsKey(history) || File.Exists(Full(history)))
                files.Add((history, null, null));
        }
        entries.Remove(id);
        removed.Add(id);
    }

    void Allow(string id)
    {
        if (given.Locked(id) is { } reason)
            throw new ProtectedException($"This change would also touch an entry that this application may not change: {reason} Nothing was written.");
    }

    /// <summary>
    /// Deletes the reading texts whose section or page the change removes, so that no text names
    /// what is gone: a page deleted, or a section that no page holds once the change is done. A
    /// section that a faulty page's file names counts as held, since that page may be written anew,
    /// unless this change writes that page.
    /// </summary>
    void RemoveOrphanedTexts()
    {
        if (store.Texts.Count == 0 && !entries.Values.Any(written => written.Entry is ReadingText))
            return;
        var pagesAfter = store.Pages.Keys.Where(page => !removed.Contains(page))
            .Select(page => Written(page) as Page ?? store.Pages[page])
            .Concat(entries.Values.Select(written => written.Entry).OfType<Page>().Where(page => !store.Pages.ContainsKey(page.Id)))
            .ToList();
        var sectionsAfter = pagesAfter.SelectMany(page => page.Sections.Select(section => section.Id))
            .Concat(store.FaultySections.Where(pair => !removed.Contains(pair.Key) && !entries.ContainsKey(pair.Key)).SelectMany(pair => pair.Value))
            .ToHashSet(StringComparer.Ordinal);
        var pageIds = pagesAfter.Select(page => page.Id).Concat(store.Faulty.Keys.Where(id => Ids.KindOf(id) == Kind.Page && !removed.Contains(id))).ToHashSet(StringComparer.Ordinal);
        var texts = store.Texts.Values.Where(reading => !removed.Contains(reading.Id) && !entries.ContainsKey(reading.Id))
            .Concat(entries.Values.Select(written => written.Entry).OfType<ReadingText>())
            .ToList();
        foreach (var reading in texts)
        {
            bool held = Ids.KindOf(reading.Of) == Kind.Page ? pageIds.Contains(reading.Of) : sectionsAfter.Contains(reading.Of);
            // A text goes with its section or page also where the address does not show it.
            if (!held)
                Drop(reading.Id);
        }
    }

    /// <summary>Deletes a file that is no entry's, such as a copy's content; a later step for the same file replaces an earlier one.</summary>
    public void Delete(string path)
    {
        files.RemoveAll(file => file.Path == path);
        files.Add((path, null, null));
    }

    /// <summary>Writes the entry's file; a later write of the same entry in the change replaces it.</summary>
    public void Put(object entry)
    {
        string id = Store.IdOf(entry);
        // A hidden entry reaches a tool as a stand-in, which must never be written in its place.
        Allow(id);
        string path = Ids.FileOf(id);
        byte[] content = Encoding.UTF8.GetBytes(EntryWriter.Text(entry));
        files.RemoveAll(file => file.Path == path);
        files.Add((path, content, null));
        entries[id] = (entry, SHA256.HashData(content), entry is UserTask task ? PutHistory(task) : null);
        removed.Remove(id);
    }

    /// <summary>
    /// Writes the task's history where it differs from the one the store holds, and returns its
    /// hash. A history left as it is stays out of the change, so that the journal does not keep it
    /// again with each change of the task, and one without entries has no file.
    /// </summary>
    byte[]? PutHistory(UserTask task)
    {
        string path = Ids.HistoryFileOf(task.Id);
        files.RemoveAll(file => file.Path == path);
        store.Hashes.TryGetValue(path, out byte[]? held);
        if (held is not null && store.Tasks.TryGetValue(task.Id, out var present) && present.History.SequenceEqual(task.History))
            return held;
        if (task.History.Count == 0)
        {
            if (held is not null)
                files.Add((path, null, null));
            return null;
        }
        byte[] content = Encoding.UTF8.GetBytes(EntryWriter.HistoryText(task));
        files.Add((path, content, null));
        return SHA256.HashData(content);
    }

    /// <summary>Writes a file that is no entry's, such as a copy's content; a later step for the same file replaces an earlier one.</summary>
    public void WriteFile(string path, byte[] content)
    {
        files.RemoveAll(file => file.Path == path);
        files.Add((path, content, null));
    }

    /// <summary>Moves a file that lies in the data folder already, such as an upload, to its place.</summary>
    public void MoveIn(string from, string path) => files.Add((path, null, from));

    /// <summary>The entries the change writes, as they will stand once it is done.</summary>
    public object? Written(string id) => entries.TryGetValue(id, out var written) ? written.Entry : null;

    /// <summary>Writes the change and takes it into memory; returns its name in the journal.</summary>
    public string Commit()
    {
        SettleUnfinished();
        RemoveOrphanedTexts();
        long before = files.Sum(file => File.Exists(Full(file.Path)) ? Journal.Blocks(new FileInfo(Full(file.Path)).Length) : 0);
        string entryPath, name, doneText;
        long kept;
        List<(string Path, string What)> outside;
        try
        {
            (entryPath, name, doneText, kept, outside) = Journal.Begin(store.Folder, stamp, files.Select(file => (file.Path, Held(file.Path))).ToList());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ChangeFailedException($"The change could not be written: {e.Message} Its journal entry failed, so it changed nothing.");
        }
        try
        {
            foreach (var (path, content, movedFrom) in files)
            {
                store.KeepForBackups(path);
                string full = Full(path);
                if (content is null && movedFrom is null)
                {
                    if (File.Exists(full))
                        File.Delete(full);
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                if (movedFrom is not null)
                    File.Move(movedFrom, full);
                else
                    SafeFile.Write(full, content);
            }
            Journal.Finish(entryPath, doneText);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // A file moved in, such as an upload, goes back where it waited, so that the call can be repeated.
            foreach (var (path, _, movedFrom) in files)
            {
                if (movedFrom is null || File.Exists(movedFrom) || !File.Exists(Full(path)))
                    continue;
                try { File.Move(Full(path), movedFrom); }
                catch (Exception back) when (back is IOException or UnauthorizedAccessException) { }
            }
            string after;
            try
            {
                Journal.TakeBack(store.Folder, entryPath, store.KeepForBackups);
                after = "McDarg took back what it had written of it.";
            }
            catch (Exception again) when (again is IOException or UnauthorizedAccessException or FaultException)
            {
                store.Unfinished = entryPath;
                after = $"Taking it back failed as well, {again.Message} McDarg tries again before the next change and at its next start.";
            }
            throw new ChangeFailedException($"The change could not be written: {e.Message} {after}");
        }

        // Removed first, so that a page merged into another gives up its sections before that one takes them.
        foreach (string id in removed)
            store.Remove(id, stamp.At);
        foreach (var (entry, hash, history) in entries.Values)
            store.Apply(entry, hash, history, stamp.At);
        if (files.LastOrDefault(file => file.Path == Settings.FileName).Content is { } settings)
            store.SettingsHash = SHA256.HashData(settings);
        // Reported after the entries are applied, which takes the reports of a faulty entry's file off the list.
        foreach (var (path, what) in outside)
        {
            var found = new FoundOutside(path, what, name);
            store.FoundOutside.Add(found);
            store.Reports.Add(found.Report);
        }
        long written = files.Sum(file => File.Exists(Full(file.Path)) ? Journal.Blocks(new FileInfo(Full(file.Path)).Length) : 0);
        store.Grew(written - before + kept + Journal.Blocks(new FileInfo(entryPath).Length));
        return name;
    }

    /// <summary>
    /// What the server holds of a file the change touches, against which the journal compares the
    /// file as it finds it: an entry's file and settings.yaml as last read or written, with the
    /// server's own version of the content. A copy's content, which a change only stores or deletes,
    /// is not compared, nor is a file the server could not read, of which it holds nothing.
    /// </summary>
    Held? Held(string path)
    {
        if (path == Settings.FileName)
            return store.SettingsHash is { } settingsHash
                ? new Held(settingsHash, () => store.SettingsFaulty ? store.FaultySettings : Encoding.UTF8.GetBytes(Settings.Text(store.Settings)))
                : null;
        string id = Journal.EntryOf(path);
        if (Ids.KindOf(id) == Kind.Task && path == Ids.HistoryFileOf(id))
        {
            // The history of a faulty task is not held in memory, so its file is taken as it is found.
            return store.Faulty.ContainsKey(id) ? null
                : new Held(store.Hashes.GetValueOrDefault(path), () => store.Tasks.TryGetValue(id, out var task) ? Encoding.UTF8.GetBytes(EntryWriter.HistoryText(task)) : null);
        }
        if (Ids.KindOf(id) is null || Ids.FileOf(id) != path)
            return null;
        if (!store.Hashes.TryGetValue(id, out var hash) && store.Faulty.ContainsKey(id))
            return null;
        return new Held(hash, () => store.Entry(id) is { } entry ? Encoding.UTF8.GetBytes(EntryWriter.Text(entry)) : store.FaultyContents.GetValueOrDefault(id));
    }

    /// <summary>
    /// Takes back a change that failed earlier and could not be taken back at once, before this
    /// change touches a file. Its entry is not done, so the next start would take it back and undo
    /// every later change of the same files; while taking it back still fails, changes are refused.
    /// </summary>
    void SettleUnfinished()
    {
        if (store.Unfinished is not { } pending)
            return;
        try
        {
            if (File.Exists(pending))
                Journal.TakeBack(store.Folder, pending, store.KeepForBackups);
            store.Unfinished = null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FaultException)
        {
            throw new ChangeFailedException($"A change that failed earlier could not be taken back yet: {e.Message} McDarg makes no change until it can, and tries again with every change and at its next start. Ask the user to check the data folder.");
        }
    }

    string Full(string path) => Path.Combine(store.Folder, path);
}
