using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.Features;
using ModelContextProtocol.Protocol;

namespace McDarg;

/// <summary>A file a client uploaded, waiting in the data folder for write_source to make it a copy, for write_task to attach it to a task or for check_references to read it as a list.</summary>
internal sealed record Uploaded(string TemporaryPath, string FileName, long Length, string Fingerprint);

/// <summary>
/// The upload address beside MCP, as docs/interface.md's section on uploading describes it:
/// write_source, write_task or check_references with upload_for hands out a one-time address, which
/// takes one file by PUT within 10 minutes; write_source with upload turns that file into a copy,
/// write_task with attach into a task's attachment, and
/// check_references with upload reads it as a list of fingerprints. The file waits in the data
/// folder under a temporary name, which the next start removes should the server end meanwhile, so that taking it
/// in moves it within one drive. A received file waits 10 minutes for the call that takes it.
/// </summary>
internal sealed class Uploads(int port)
{
    static readonly TimeSpan Holds = TimeSpan.FromMinutes(10);

    sealed class Upload(string fileName, DateTime handedOut)
    {
        public string FileName { get; } = fileName;
        public DateTime Since { get; set; } = handedOut;
        public bool Receiving { get; set; }
        public Uploaded? Received { get; set; }
    }

    readonly Lock gate = new();
    readonly Dictionary<string, Upload> uploads = new(StringComparer.Ordinal);

    /// <summary>Hands out an address for one file and returns its upload's name and the address.</summary>
    public (string Name, string Address) HandOut(string fileName)
    {
        lock (gate)
        {
            Expire();
            string name;
            do
                name = Ids.Draw();
            while (uploads.ContainsKey(name));
            uploads[name] = new Upload(fileName, DateTime.UtcNow);
            return (name, $"http://127.0.0.1:{port}/upload/{name}");
        }
    }

    /// <summary>
    /// The answer to a tool's upload_for: the command that uploads the file to an address of its
    /// own, and how <paramref name="tool"/> is called afterwards, which <paramref name="then"/> says by the upload's name.
    /// </summary>
    public CallToolResult Ask(string uploadFor, string tool, Func<string, string> then)
    {
        string fileName = Tools.Clean(uploadFor);
        if (Tools.OneLineOnly("upload_for", fileName) is { } badName)
            return badName;
        var (name, address) = HandOut(fileName);
        string quoted = fileName.Any(character => char.IsWhiteSpace(character) || character is '"' or '\'' or '&' or '(' or ')') ? $"\"{fileName.Replace("\"", "\\\"")}\"" : fileName;
        return Tools.Answer($"Upload the file within 10 minutes, then call {tool} again {then(name)}:\ncurl -T {quoted} {address}");
    }

    /// <summary>Takes the file of a finished upload, which write_source or write_task then moves to its place or check_references reads and deletes; or says why there is none.</summary>
    public (Uploaded? File, string? Problem) Claim(string name)
    {
        lock (gate)
        {
            Expire();
            if (!uploads.TryGetValue(name, out var upload))
                return (null, $"upload is {name}, which names no upload of the last 10 minutes. Ask for an address again with upload_for, and upload the file.");
            if (upload.Received is null)
                return (null, $"Upload {name} has received no file yet. Upload the file with the command its address came with, then repeat the call.");
            uploads.Remove(name);
            return (upload.Received, null);
        }
    }

    /// <summary>Puts a file that write_source could not take back among the uploads, as it was.</summary>
    public void Return(string name, Uploaded file)
    {
        lock (gate)
            uploads[name] = new Upload(file.FileName, DateTime.UtcNow) { Received = file };
    }

    /// <summary>
    /// Receives a file by PUT at an address handed out: 201 with its size and fingerprint, 404 for an
    /// address not handed out, expired or used, 413 for a file above upload-mb, for which reading stops.
    /// </summary>
    public async Task Receive(HttpContext context, string name, DataFolder data)
    {
        if (data.TryLoad() is not (DataFolderState.Loaded, _))
        {
            await Respond(context, StatusCodes.Status503ServiceUnavailable, "McDarg cannot use its data folder at the moment.");
            return;
        }
        var store = data.Store!;
        Upload? upload;
        lock (gate)
        {
            Expire();
            if (!uploads.TryGetValue(name, out upload) || upload.Receiving || upload.Received is not null)
                upload = null;
            else
                upload.Receiving = true;
        }
        if (upload is null)
        {
            await Respond(context, StatusCodes.Status404NotFound, "This upload address was not handed out, has expired or has taken its file already.");
            return;
        }

        long limit = (long)(store.Settings.UploadMb * 1_000_000);
        string temporary = Path.Combine(store.Folder, $"upload-{name}{SafeFile.TemporarySuffix}");
        try
        {
            if (context.Request.ContentLength > limit)
            {
                await TooLarge(context, limit);
                return;
            }
            // The server enforces upload-mb itself, in place of the web framework's own limit.
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } feature)
                feature.MaxRequestBodySize = null;
            long length = 0;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = await context.Request.Body.ReadAsync(buffer, context.RequestAborted)) > 0)
                {
                    length += read;
                    if (length > limit)
                        break;
                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), context.RequestAborted);
                }
                file.Flush(flushToDisk: true);
            }
            if (length > limit)
            {
                File.Delete(temporary);
                await TooLarge(context, limit);
                return;
            }
            string fingerprint = "sha256:" + Convert.ToHexStringLower(hash.GetHashAndReset());
            lock (gate)
            {
                upload.Received = new Uploaded(temporary, upload.FileName, length, fingerprint);
                upload.Since = DateTime.UtcNow;
            }
            await Respond(context, StatusCodes.Status201Created, $"Received {length:N0} bytes, {fingerprint}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            try { File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            if (!context.RequestAborted.IsCancellationRequested)
                await Respond(context, StatusCodes.Status500InternalServerError, $"The file could not be stored: {e.Message}");
        }
        finally
        {
            lock (gate)
                upload.Receiving = false;
        }
    }

    static Task TooLarge(HttpContext context, long limit) =>
        Respond(context, StatusCodes.Status413PayloadTooLarge, $"The file holds more than the {limit:N0} bytes that upload-mb allows.");

    static async Task Respond(HttpContext context, int status, string text)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "text/plain; charset=utf-8";
        await context.Response.WriteAsync(text + "\n");
    }

    /// <summary>Forgets the uploads older than 10 minutes and deletes their files.</summary>
    void Expire()
    {
        var now = DateTime.UtcNow;
        foreach (var (name, upload) in uploads.Where(pair => !pair.Value.Receiving && now - pair.Value.Since > Holds).ToList())
        {
            uploads.Remove(name);
            if (upload.Received is { } file)
            {
                try { File.Delete(file.TemporaryPath); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            }
        }
    }
}
