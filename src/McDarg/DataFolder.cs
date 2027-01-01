namespace McDarg;

internal enum DataFolderState { NotChosen, Missing, Unreadable, Locked, Reading, Loaded }

/// <summary>
/// The data folder that setup.yaml names, and the store read from it. A folder that is missing
/// or cannot be read leaves the server running without it, and the next attempt reads it once it
/// is back. The entries are read in the background, while the tools and the web view answer that
/// the reading is under way. While the server uses the folder, it holds the lock file
/// mcdarg.lock open, so that a second server started on the same folder finds it locked.
/// Where setup.yaml names no folder, the user chooses one in the web view, which writes it into
/// setup.yaml.
/// </summary>
internal sealed class DataFolder(Setup setup, string setupFolder, ServerLog log) : IDisposable
{
    public const string LockFileName = "mcdarg.lock";

    // Tools call TryLoad at once from several requests, and only one of them may read the folder.
    readonly Lock gate = new();

    FileStream? lockFile;

    // Whether a reading runs in the background, which a call does not start a second time.
    bool reading;

    public string? Path { get; private set; } = setup.DataFolder;

    /// <summary>The web view's address, where the user chooses the data folder and reads the store.</summary>
    public string ViewAddress { get; } = $"http://127.0.0.1:{setup.Port}/";

    public DataFolderState State { get; private set; } = DataFolderState.NotChosen;

    /// <summary>Why the folder is not in use, where it is not.</summary>
    string? Reason { get; set; }

    // The last reason written into the log, so that a failure that stays is written once, also
    // where each attempt passes through the reading.
    string? logged;

    public Store? Store { get; private set; }

    /// <summary>
    /// Runs with the store just read, before the server uses it, outside the lock, so that calls
    /// meanwhile are answered that the reading is under way; after the web view's choice of a
    /// folder, only once setup.yaml names it.
    /// </summary>
    public event Action<Store>? StoreRead;

    /// <summary>
    /// Starts reading the folder where the server does not use it yet, and returns the state that
    /// leaves with its reason, both taken under the lock, so that another call's reading cannot
    /// change the reason before it is read.
    /// </summary>
    public (DataFolderState State, string? Reason) TryLoad()
    {
        lock (gate)
            return (Load(), Reason);
    }

    /// <summary>
    /// Takes <paramref name="folder"/>, which the web view checked as the installer does, as the
    /// data folder while none is chosen: creates it, reads it, and writes it into setup.yaml only
    /// once the server uses it, so that setup.yaml never names a folder the server could not use.
    /// Returns null once the folder is in use, or why it is not, the server staying without one.
    /// </summary>
    public string? Choose(string folder)
    {
        lock (gate)
        {
            if (Path is not null)
                return $"A data folder is chosen already: {Path}.";
            try
            {
                Directory.CreateDirectory(folder);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return $"The folder {folder} could not be created: {e.Message}";
            }
            Path = folder;
            try
            {
                if (Load(background: false) != DataFolderState.Loaded)
                {
                    // Load logs that the server runs without the folder until it can use it, which
                    // holds for a folder setup.yaml names, but this one the server does not keep.
                    log.Write($"The web view's choice of the data folder {folder} is taken back, so McDarg stays without one until the user chooses one.");
                    return Unchosen(Reason!);
                }
            }
            catch
            {
                Unchosen("");
                throw;
            }
            try
            {
                Setup.Write(setupFolder, folder, setup.Port);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Store = null;
                Release();
                return Unchosen($"The setup could not be written, so McDarg does not use the folder: {e.Message}");
            }
            log.Write($"The data folder {folder} was chosen in the web view.");
            StoreRead?.Invoke(Store!);
            return null;
        }
    }

    string Unchosen(string reason)
    {
        Path = null;
        State = DataFolderState.NotChosen;
        // The state is again the one before the choice, whose line the log holds already.
        Reason = logged = "No data folder is chosen yet.";
        return reason;
    }

    /// <summary>
    /// Takes the folder's lock at start, before the server takes its port, and returns why the
    /// server must not start: another McDarg holds the folder. A folder that is missing or
    /// cannot be used leaves the server running without it, and the next attempt takes the lock.
    /// </summary>
    public string? LockAtStart()
    {
        lock (gate)
            return Path is not null && !TakeLock() && State == DataFolderState.Locked ? Reason : null;
    }

    /// <summary>
    /// Reads the folder where the server does not use it yet. A tool's call or a page starts the
    /// reading in the background and is answered at once, since reading thousands of entries takes
    /// up to a minute, longer than a client waits; the web view's choice of a folder reads it
    /// before it answers, since it writes the folder into setup.yaml only once the server uses it.
    /// </summary>
    DataFolderState Load(bool background = true)
    {
        if (State == DataFolderState.Loaded || reading)
            return State;
        if (Path is null)
            return Fail(DataFolderState.NotChosen, "No data folder is chosen yet.");
        if (lockFile is null && !TakeLock())
            return State;
        if (!background)
            return Finish(Path, Read(Path));

        string path = Path;
        reading = true;
        // After a reading that failed, the calls keep naming that failure while the next one runs,
        // which fails again within moments where the cause stays; a page that said the folder is
        // being read would hide the failure and load itself again at every attempt. The reason
        // adds the new attempt, so that a user who has mended the cause sees it under way.
        if (State == DataFolderState.Unreadable)
            Reason = $"{Reason} McDarg began reading it again at {Clock.Minute(Clock.Now())}.";
        else
        {
            State = DataFolderState.Reading;
            Reason = $"McDarg is reading its data folder {path}, which it began at {Clock.Minute(Clock.Now())}.";
        }
        // A thread of its own rather than a task, so that a failure no reason covers ends the
        // server through its handler of unhandled exceptions, which writes it into the log, as a
        // failure while reading at start did, rather than vanishing with an unobserved task.
        new Thread(() =>
        {
            var read = Read(path);
            if (read.Store is not null)
                StoreRead?.Invoke(read.Store);
            lock (gate)
                Finish(path, read);
        }) { IsBackground = true, Name = "Reading the data folder" }.Start();
        return State;
    }

    /// <summary>Takes the lock file, or records why it could not be taken.</summary>
    bool TakeLock()
    {
        if (!Directory.Exists(Path))
        {
            Fail(DataFolderState.Missing, $"The data folder {Path} is missing.");
            return false;
        }
        try
        {
            lockFile = FolderLock.Open(System.IO.Path.Combine(Path!, LockFileName), FileMode.OpenOrCreate);
            return true;
        }
        catch (IOException e) when (FolderLock.HeldElsewhere(e))
        {
            Fail(DataFolderState.Locked, $"The data folder {Path} is locked by another McDarg: {e.Message}");
        }
        // Any other failure, such as a drive that is write-protected or full, or a system that
        // refuses the lock, leaves the server running without the folder.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Fail(DataFolderState.Unreadable, $"The data folder {Path} cannot be used: {e.Message}");
        }
        return false;
    }

    /// <summary>The store read from <paramref name="path"/>, or the error that kept it from being read.</summary>
    Result Read(string path)
    {
        try
        {
            return new Result(Store.Load(path, log, ViewAddress[..^1]), null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new Result(null, e.Message);
        }
        catch
        {
            // Any other failure leaves the folder unread as well, and a lock file left open would
            // make the next attempt find the folder locked by this very server.
            lock (gate)
                Release();
            throw;
        }
    }

    DataFolderState Finish(string path, Result read)
    {
        reading = false;
        if (read.Store is null)
        {
            Release();
            return Fail(DataFolderState.Unreadable, $"The data folder {path} cannot be read: {read.Error}");
        }
        Store = read.Store;
        State = DataFolderState.Loaded;
        Reason = logged = null;
        return State;
    }

    readonly record struct Result(Store? Store, string? Error);

    DataFolderState Fail(DataFolderState state, string reason)
    {
        // A folder that stays missing is written into the log once, not at every attempt. A locked
        // folder is left to the caller, since at start it keeps the server from starting at all.
        if (state == DataFolderState.Locked)
            logged = null;
        else if (reason != logged)
        {
            log.Write(state == DataFolderState.NotChosen ? reason : $"{reason} McDarg runs without it until it can use it.");
            logged = reason;
        }
        State = state;
        Reason = reason;
        return state;
    }

    void Release()
    {
        lockFile?.Dispose();
        lockFile = null;
    }

    public void Dispose() => Release();
}
