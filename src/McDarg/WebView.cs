using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Net.Http.Headers;

namespace McDarg;

/// <summary>
/// The web view's addresses, on the port of MCP and the upload address: the start page, the
/// search and the suggestions of its field, the glossary, the overview of the tasks, a page for each
/// topic page, statement, source, origin, area and task, the content of a copy or an attachment,
/// the settings, the status page, a backup, the choice of a language and that of the data folder.
/// Only a POST changes the store, makes a backup or chooses a language, and the Origin check that guards every address refuses one from another site; a page
/// fetched counts as a read of the statements and pages it shows, and a search among the day's searches, unless another site's page asked for it. Every
/// page forbids being embedded in another site's page, which could steer the user's clicks, and
/// runs only the web view's own script; a copy's content runs no script at all, in a sandbox
/// whose requests carry no origin the Origin check admits, but for a PDF, which browsers show in
/// no sandbox.
/// </summary>
internal static partial class WebView
{
    const string PagePolicy = "default-src 'none'; script-src 'self'; connect-src 'self'; style-src 'self'; img-src 'self'; frame-src 'self'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";

    // The sandbox runs no script and gives the copy an origin of its own, so that a request it
    // sends carries the origin null, which the Origin check refuses. Only the web view frames it.
    const string CopyPolicy = "sandbox; default-src 'none'; img-src data:; style-src 'unsafe-inline'; frame-ancestors 'self'";

    // Browsers show no PDF in a sandbox, neither one of this header nor one of the frame: Edge 159
    // showed the sign of a blocked page instead, on 2027-01-01. What guards here is the type, which
    // the server names itself and nosniff makes final, so that no file called a PDF runs as a web
    // page of this address. A script within a PDF has fewer means than a web page's and no rights of
    // the address it came from, as Chromium's security FAQ says. No guard rests on this policy's
    // limits on loading, which Chromium is said to ignore for a PDF.
    const string PdfPolicy = "default-src 'none'; frame-ancestors 'self'";

    // A diagram runs no script and loads nothing, also opened at its own address, where the server's
    // check of its elements is the first guard and this policy the second.
    const string DiagramPolicy = "sandbox; default-src 'none'; style-src 'unsafe-inline'; frame-ancestors 'none'";

    // The folder the choice proposes, as the installer does: McDarg in the user's home folder.
    static string ProposedFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "McDarg");

    public static void MapWebView(this WebApplication app)
    {
        app.MapGet("/view.css", (HttpContext context) => Asset(context, WebAssets.Style, "text/css; charset=utf-8"));
        app.MapGet("/icon.svg", (HttpContext context) => Asset(context, WebAssets.Icon, "image/svg+xml"));
        app.MapGet("/view.js", (HttpContext context) => Asset(context, WebAssets.Script, "text/javascript; charset=utf-8"));
        app.MapGet("/", (HttpContext context, DataFolder data) =>
            SendInLanguage(context, data, "/", (store, language) => ("McDarg", WebPages.Start(store, language))));
        app.MapGet("/search", (HttpContext context, DataFolder data, SearchCounts counts) =>
        {
            string query = context.Request.Query["q"].ToString();
            return WithStore(context, data, store => Send(context, 200, query.Length == 0 ? "Search" : query, Read(store, () =>
            {
                // A search that another site's page asked for counts neither as a read nor among the day's searches.
                bool counted = CountsAsRead(context);
                var page = WebPages.Search(store, query, counted ? counts : null, out var shown);
                if (counted)
                    store.CountRead(shown);
                return page;
            }), query));
        });
        app.MapGet("/suggest", SendSuggestions);
        app.MapGet("/glossary", (HttpContext context, DataFolder data) =>
            SendInLanguage(context, data, "/glossary", (store, language) => (language.Glossary.Title, WebPages.Glossary(store, language))));
        app.MapGet(WebPages.TasksPath, (HttpContext context, DataFolder data) =>
            SendInLanguage(context, data, WebPages.TasksPath, (store, language) => (language.Tasks.Title, WebPages.TasksPage(store, language))));
        app.MapGet(WebPages.GeneralPath, (HttpContext context, DataFolder data) =>
            SendInLanguage(context, data, WebPages.GeneralPath, (store, language) => (language.Tasks.General, WebPages.AreaPage(store, null, language))));
        app.MapPost("/language", ChooseLanguage);
        app.MapGet("/settings", (HttpContext context, DataFolder data) =>
            WithStore(context, data, store => Send(context, 200, "Settings", Read(store, () => WebPages.Settings(store, null, null,
                context.Request.Query.ContainsKey("saved"), context.Request.Query["outside"].ToString() is { Length: > 0 } outside ? outside : null)))));
        app.MapPost("/settings", ChangeSettings);
        app.MapGet("/status", (HttpContext context, DataFolder data) =>
            WithStore(context, data, store => Send(context, 200, "Status", Status.Page(store, data.ViewAddress, null))));
        // A backup takes a POST, which the Origin check refuses from another site's page; no GET
        // makes one, so that a link or an image of another site starts none.
        app.MapPost("/backup", SendBackup);
        app.MapGet("/setup", (HttpContext context, DataFolder data) => data.TryLoad() switch
        {
            (DataFolderState.NotChosen, _) => Send(context, 200, "Choose the data folder", WebPages.Choose(ProposedFolder, null, [])),
            (DataFolderState.Loaded, _) => Redirect(context, "/"),
            (DataFolderState.Reading, var reason) => SendReading(context, reason!),
            (_, var reason) => Send(context, 503, "McDarg cannot use its data folder", WebPages.Unavailable(reason!)),
        });
        app.MapPost("/setup", ChooseFolder);
        // An identifier holds a hyphen, which keeps this address from taking /mcp and the others.
        app.MapGet("/{kind}-{key}", (HttpContext context, DataFolder data, string kind, string key) => SendEntry(context, data, $"{kind}-{key}"));
        app.MapGet("/{kind}-{key}/copy", (HttpContext context, DataFolder data, string kind, string key) => SendCopy(context, data, $"{kind}-{key}"));
        app.MapGet("/{kind}-{key}/diagram", (HttpContext context, DataFolder data, string kind, string key) => SendDiagram(context, data, $"{kind}-{key}"));
    }

    /// <summary>Runs the work with the store, or sends the choice of the data folder or the reason the server cannot use it.</summary>
    static Task WithStore(HttpContext context, DataFolder data, Func<Store, Task> work) => data.TryLoad() switch
    {
        (DataFolderState.Loaded, _) => work(data.Store!),
        (DataFolderState.NotChosen, _) => Redirect(context, "/setup"),
        (DataFolderState.Reading, var reason) => SendReading(context, reason!),
        (_, var reason) => Send(context, 503, "McDarg cannot use its data folder", WebPages.Unavailable(reason!)),
    };

    /// <summary>
    /// The page while the server reads its data folder, which the browser loads again every few
    /// seconds, as the Refresh header of the HTML standard asks, until it shows the page asked for.
    /// A header rather than a script, which the pages' Content Security Policy would block.
    /// </summary>
    static Task SendReading(HttpContext context, string reason)
    {
        context.Response.Headers["Refresh"] = "5";
        return Send(context, 503, "McDarg is reading its data folder", WebPages.Reading(reason));
    }

    /// <summary>Builds a page while no change is under way.</summary>
    static T Read<T>(Store store, Func<T> read)
    {
        store.Gate.EnterReadLock();
        try
        {
            return read();
        }
        finally
        {
            store.Gate.ExitReadLock();
        }
    }

    /// <summary>What names a language by its code: the header's switch, and the address of a diagram, such as /txt-4k8m2q7w/diagram?lang=de.</summary>
    public const string LanguageField = "lang";

    /// <summary>The field of the header's switch that holds the address of the page it stands on.</summary>
    public const string PageField = "page";

    // The cookie that keeps the language the header's switch chose, by its code.
    const string LanguageCookie = "mcdarg-language";

    /// <summary>
    /// The language topic pages, the start page, the glossary and the pages on tasks stand in:
    /// English where the header's switch chose it, and the settings' reading language otherwise.
    /// </summary>
    static Language LanguageOf(HttpContext context, Store store)
    {
        string? chosen = context.Request.Cookies[LanguageCookie];
        // A browser keeps a cookie for a limited time, 400 days in Chrome, which each page read begins anew.
        if (Languages.Of(chosen) is { } kept)
            Keep(context, kept);
        return chosen == Languages.English.Code ? Languages.English : store.Settings.ReadingLanguage;
    }

    static void Keep(HttpContext context, Language language) => context.Response.Cookies.Append(LanguageCookie, language.Code,
        new CookieOptions { MaxAge = TimeSpan.FromDays(400), Path = "/", HttpOnly = true, SameSite = Microsoft.AspNetCore.Http.SameSiteMode.Lax });

    /// <summary>Sends the start page, the glossary or a list of tasks, at <paramref name="path"/>, in the reader's language, with the header's switch.</summary>
    static Task SendInLanguage(HttpContext context, DataFolder data, string path, Func<Store, Language, (string Title, Markup Body)> page) => WithStore(context, data, store =>
    {
        var ((title, body), languages) = Read(store, () =>
        {
            var language = LanguageOf(context, store);
            return (page(store, language), WebPages.LanguageSwitch(store, language, path));
        });
        return Send(context, 200, title, body, languages: languages);
    });

    /// <summary>Keeps the language that the header's switch chose, in this browser alone, and shows the page it stands on again.</summary>
    static async Task ChooseLanguage(HttpContext context)
    {
        if (!context.Request.HasFormContentType)
        {
            await Send(context, 400, "Language", WebPages.NotFound("The request carries no form."));
            return;
        }
        var form = await context.Request.ReadFormAsync();
        if (Languages.Of(form[LanguageField].ToString()) is not { } language)
        {
            await Send(context, 400, "Language", WebPages.NotFound($"{LanguageField} is {form[LanguageField]}, where {string.Join(" or ", Languages.All.Select(language => language.Code))} belongs."));
            return;
        }
        Keep(context, language);
        // Only a page with the switch is an address to go back to, so that no form leads elsewhere.
        string page = form[PageField].ToString();
        await SeeOther(context, page is "/glossary" or WebPages.TasksPath or WebPages.GeneralPath || (page.StartsWith('/') && Ids.KindOf(page[1..]) is Kind.Page or Kind.Task or Kind.Area) ? page : "/");
    }

    static Task SendEntry(HttpContext context, DataFolder data, string id) => WithStore(context, data, store =>
    {
        var languages = Markup.Empty;
        var (status, title, body, location) = Read(store, () =>
        {
            var language = Languages.English;
            if (store.Entry(id) is Page or UserTask or Area || (Ids.KindOf(id) == Kind.Area && store.Faulty.ContainsKey(id)))
            {
                language = LanguageOf(context, store);
                languages = WebPages.LanguageSwitch(store, language, $"/{id}");
            }
            var entry = Entry(store, id, language);
            if (entry.Status == 200 && CountsAsRead(context))
            {
                store.CountRead(store.Entry(id) switch
                {
                    Page page => [page.Id, .. page.Sections.SelectMany(section => section.Statements)],
                    Statement statement => [statement.Id],
                    _ => [],
                });
            }
            return entry;
        });
        return location is not null ? Redirect(context, location) : Send(context, status, title, body, languages: languages);
    });

    /// <summary>
    /// The suggestions for what the search field holds, as JSON for the page's script: the topic
    /// pages and the terms, each with where it leads. Before the data folder is in use, none.
    /// </summary>
    static Task SendSuggestions(HttpContext context, DataFolder data)
    {
        string typed = context.Request.Query["q"].ToString();
        var (pages, terms) = data.TryLoad() is (DataFolderState.Loaded, _) && data.Store is { } store
            ? Read(store, () => Suggestions.For(store, typed))
            : ([], []);
        var response = context.Response;
        Secure(response, "default-src 'none'; frame-ancestors 'none'");
        response.ContentType = "application/json; charset=utf-8";
        return response.WriteAsync(JsonSerializer.Serialize(new { pages, terms }, JsonSerializerOptions.Web));
    }

    /// <summary>
    /// Whether a page sent counts as read for the reads since an entry's check. A browser names in
    /// Sec-Fetch-Site who asked for a page: the web view itself, or the user from the address bar
    /// or a bookmark, counts; another site's page, which could fetch the web view's pages as
    /// images or frames to raise the counts, does not. A request without the header, such as from
    /// a program, counts as well.
    /// </summary>
    static bool CountsAsRead(HttpContext context) =>
        context.Request.Headers["Sec-Fetch-Site"].ToString() is "" or "same-origin" or "none";

    static (int Status, string Title, Markup Body, string? Location) Entry(Store store, string id, Language language)
    {
        if (Ids.KindOf(id) is null)
            return (404, "Not found", WebPages.NotFound($"{id} is no identifier of an entry."), null);
        if (store.Sections.TryGetValue(id, out var place))
            return (302, "", Markup.Empty, $"/{place.Page.Id}#{id}");
        if (store.Terms.ContainsKey(id))
            return (302, "", Markup.Empty, $"/glossary#{id}");
        // A reading text has no page of its own: its address leads to where it shows.
        if (store.Texts.TryGetValue(id, out var reading))
            return store.Sections.TryGetValue(reading.Of, out var shown)
                ? (302, "", Markup.Empty, $"/{shown.Page.Id}#{reading.Of}")
                : (302, "", Markup.Empty, $"/{reading.Of}");
        return store.Entry(id) switch
        {
            Page page => (200, page.TitleIn(language), WebPages.TopicPage(store, page, language), null),
            Statement statement => (200, Shortened(Tools.OneLine(store, statement.Text)), WebPages.StatementPage(store, statement), null),
            Source source => (200, source.Title, WebPages.SourcePage(store, source), null),
            Origin origin => (200, origin.Title, WebPages.OriginPage(store, origin), null),
            Tag tag => (404, tag.Name, WebPages.NotFound($"The tag {tag.Name} has no page of its own; the page of a statement names its tags."), null),
            UserTask task => (200, task.TitleIn(language) ?? task.Title, WebPages.TaskPage(store, task, language), null),
            Area area => (200, area.Name, WebPages.AreaPage(store, id, language), null),
            // An attachment shows on its task's page.
            Attachment attachment => (302, "", Markup.Empty, $"/{attachment.Of}#{id}"),
            _ => store.Faulty.TryGetValue(id, out var reason)
                ? (200, id, Ids.KindOf(id) == Kind.Area ? WebPages.AreaPage(store, id, language) : WebPages.Faulty(id, reason), null)
                : (404, "Not found", WebPages.NotFound($"The store holds no entry {id}."), null),
        };
    }

    /// <summary>A statement's text cut at a word for the browser's tab.</summary>
    static string Shortened(string text)
    {
        if (text.Length <= 60)
            return text;
        int cut = text.LastIndexOf(' ', 59);
        return text[..(cut > 0 ? cut : 60)] + " …";
    }

    /// <summary>Changes the settings as the form gives them, which are checked as the file is.</summary>
    static async Task ChangeSettings(HttpContext context, DataFolder data)
    {
        if (!context.Request.HasFormContentType)
        {
            await Send(context, 400, "Settings", WebPages.NotFound("The request carries no form."));
            return;
        }
        var form = await context.Request.ReadFormAsync();
        var entered = McDarg.Settings.All.ToDictionary(setting => setting.Name, setting => form[setting.Name].ToString().Trim(), StringComparer.Ordinal);
        // A form without the language, such as a script's, leaves it as it is, as one without the applications does with those.
        string? languageEntered = form[McDarg.Settings.LanguageKey] is { Count: > 0 } given ? given.ToString().Trim() : null;
        if (languageEntered is not null)
            entered[McDarg.Settings.LanguageKey] = languageEntered;
        await WithStore(context, data, store =>
        {
            string? problem = Checked(entered, out var settings);
            if (problem is null && languageEntered is not null && Languages.Of(languageEntered) is null)
                problem = $"{McDarg.Settings.LanguageKey} is {languageEntered}, where {string.Join(" or ", Languages.All.Select(language => language.Code))} belongs.";
            var access = AccessForm.From(form);
            if (problem is null)
                (settings, problem) = Read(store, () => access is null
                    ? (settings! with { Mcp = store.McpShows, Applications = store.Settings.Applications }, null)
                    : access.In(settings!, store));
            if (problem is null)
                settings = settings! with { ReadingLanguage = Languages.Of(languageEntered) ?? Read(store, () => store.Settings.ReadingLanguage) };
            int status = 400;
            string? outside = null;
            if (problem is null)
            {
                store.Gate.EnterWriteLock();
                try
                {
                    store.FoundOutside.Clear();
                    store.PutSettings(settings!);
                    outside = store.FoundOutside.FirstOrDefault()?.Change;
                }
                catch (ChangeFailedException e)
                {
                    (problem, status) = (e.Message, 500);
                }
                finally
                {
                    store.Gate.ExitWriteLock();
                }
            }
            return problem is not null ? Send(context, status, "Settings", Read(store, () => WebPages.Settings(store, entered, problem, false, access: access)))
                : outside is null ? SeeOther(context, "/settings?saved")
                : SeeOther(context, $"/settings?saved&outside={Uri.EscapeDataString(outside)}");
        });
    }

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)?\z")]
    private static partial Regex Number();

    [GeneratedRegex(@"^Line [0-9]+: ")]
    private static partial Regex LinePrefix();

    /// <summary>The settings the form gives, read as settings.yaml is read, or the problem that keeps them out.</summary>
    static string? Checked(IReadOnlyDictionary<string, string> entered, out Settings? settings)
    {
        settings = null;
        foreach (var setting in McDarg.Settings.All)
        {
            string value = entered[setting.Name];
            if (!Number().IsMatch(value))
                return value.Length == 0 ? $"{setting.Path} is empty, where a number belongs." : $"{setting.Path} is {value}, where a number belongs.";
        }
        try
        {
            settings = McDarg.Settings.Parse(McDarg.Settings.Text(setting => entered[setting.Name]));
            return null;
        }
        catch (FaultException e)
        {
            return LinePrefix().Replace(e.Message, "");
        }
    }

    /// <summary>
    /// Sends a backup of the data folder as a download, which begins at once and goes on while
    /// <see cref="Backup.Write"/> packs it, or shows the status page with the reason it could not
    /// begin. An error on the way breaks the connection off, so that the browser reports a failed
    /// download rather than a whole archive, and the log names the reason.
    /// </summary>
    static Task SendBackup(HttpContext context, DataFolder data) => WithStore(context, data, async store =>
    {
        Backup backup;
        try
        {
            backup = Backup.Begin(store);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            await Send(context, 500, "Status", Status.Page(store, data.ViewAddress, $"The backup could not be made: {e.Message}"));
            return;
        }
        using (backup)
        {
            var response = context.Response;
            Secure(response, PagePolicy);
            response.ContentType = "application/zip";
            response.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = backup.FileName }.ToString();
            // Closing a file in a ZIP archive writes the rest of it synchronously, also where the file is
            // closed asynchronously, which the server refuses unless a request allows it.
            context.Features.GetRequiredFeature<IHttpBodyControlFeature>().AllowSynchronousIO = true;
            var gone = context.RequestAborted;
            try
            {
                await response.StartAsync(gone);
                // The response sends each write at once, so the many small ones of an archive are gathered.
                var gathered = new BufferedStream(response.Body, 81920);
                await backup.Write(gathered, gone);
                await gathered.FlushAsync(gone);
            }
            catch (Exception) when (gone.IsCancellationRequested)
            {
                // Nothing is left to answer, and packing on would serve nobody.
                store.Log?.Write("A backup ended early, since the browser broke its download off.");
            }
            catch (Exception e)
            {
                // Any other error is a defect of the program, whose place the log has to name.
                store.Log?.Write($"A backup broke off: {(e is IOException or UnauthorizedAccessException ? e.Message : e.ToString())}");
                context.Abort();
            }
        }
    });

    /// <summary>Takes the data folder the form names, after the installer's checks; a warning needs the user's confirmation.</summary>
    static async Task ChooseFolder(HttpContext context, DataFolder data)
    {
        if (!context.Request.HasFormContentType)
        {
            await Send(context, 400, "Choose the data folder", WebPages.NotFound("The request carries no form."));
            return;
        }
        var form = await context.Request.ReadFormAsync();
        string folder = form["folder"].ToString().Trim();
        bool confirmed = form["confirmed"].ToString() == "yes";
        if (data.TryLoad().State != DataFolderState.NotChosen)
        {
            await SeeOther(context, "/");
            return;
        }
        var verdict = folder.Length == 0 ? Verdict.Refuse("Name the data folder by its full path.") : FolderCheck.Check(folder, AppContext.BaseDirectory);
        if (verdict.Refusal is { } refusal)
        {
            await Send(context, 400, "Choose the data folder", WebPages.Choose(folder, refusal, []));
            return;
        }
        if (verdict.Warnings.Count > 0 && !confirmed)
        {
            await Send(context, 200, "Choose the data folder", WebPages.Choose(folder, null, verdict.Warnings));
            return;
        }
        if (data.Choose(FolderCheck.Normalize(folder)) is { } failure)
        {
            await Send(context, 500, "Choose the data folder", WebPages.Choose(folder, failure, []));
            return;
        }
        await SeeOther(context, "/");
    }

    static Task SendCopy(HttpContext context, DataFolder data, string id) => WithStore(context, data, store =>
    {
        if (Read(store, () => CopyOf(store, id)) is not { } copy)
            return Send(context, 404, "Not found", WebPages.NotFound($"The store holds no content of a copy or an attachment under {id}."));
        var (bytes, mediaType, name) = copy;
        bool download = context.Request.Query.ContainsKey("download");
        var (contentType, inline) = Served(mediaType, bytes);
        // A mail shows as the text read from it, since its file holds much of it encoded; the
        // download is the file.
        if (!download && CopyText.TypeOf(mediaType) == CopyText.Mail && CopyText.Of(bytes, CopyText.Mail).Text is { } mail)
            (bytes, contentType) = (Encoding.UTF8.GetBytes(mail), "text/plain; charset=utf-8");
        var response = context.Response;
        Secure(response, contentType == Pdf ? PdfPolicy : CopyPolicy);
        response.ContentType = contentType;
        response.Headers.ContentDisposition = new ContentDispositionHeaderValue(inline && !download ? "inline" : "attachment") { FileNameStar = name }.ToString();
        return response.Body.WriteAsync(bytes).AsTask();
    });

    /// <summary>
    /// Sends a reading text's diagram as an image, or the one with labels in the language the query
    /// names, under a policy that runs no script and loads nothing, which holds even where the
    /// diagram is opened at its own address.
    /// </summary>
    static Task SendDiagram(HttpContext context, DataFolder data, string id) => WithStore(context, data, store =>
    {
        var language = Languages.Of(context.Request.Query[LanguageField].ToString());
        byte[]? bytes = Read(store, () =>
        {
            if (!store.Texts.ContainsKey(id) || !store.HasDiagram(id, language))
                return null;
            try
            {
                return File.ReadAllBytes(Path.Combine(store.Folder, Store.DiagramOf(id, language)));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        });
        if (bytes is null)
            return Send(context, 404, "Not found", WebPages.NotFound($"The store holds no diagram under {id}."));
        var response = context.Response;
        Secure(response, DiagramPolicy);
        response.ContentType = "image/svg+xml";
        return response.Body.WriteAsync(bytes).AsTask();
    });

    static (byte[] Bytes, string MediaType, string Name)? CopyOf(Store store, string id)
    {
        var (kind, file, mediaType, name) = store.Entry(id) switch
        {
            Source { IsCopy: true } source => (Kind.Source, source.ContentFile, source.MediaType, source.Title),
            Attachment attachment => (Kind.Attachment, attachment.ContentFile, attachment.MediaType, attachment.Name),
            _ => (Kind.Source, null, null, ""),
        };
        if (file is null)
            return null;
        string path = Path.Combine(store.Folder, Ids.Folder(kind), file);
        return File.Exists(path) ? (File.ReadAllBytes(path), mediaType ?? "application/octet-stream", FileName(name, file)) : null;
    }

    const string Pdf = "application/pdf";

    static string TypeOf(string mediaType) => mediaType.Split(';')[0].Trim().ToLowerInvariant();

    /// <summary>Whether a file of this media type is an image that browsers show.</summary>
    public static bool IsImage(string mediaType) => TypeOf(mediaType) is "image/png" or "image/jpeg" or "image/gif" or "image/webp" or "image/svg+xml";

    /// <summary>Whether a file of this media type is a PDF, which shows in a frame without a sandbox alone.</summary>
    public static bool IsPdf(string mediaType) => TypeOf(mediaType) == Pdf;

    /// <summary>Whether a copy or an attachment of this media type shows in a frame on its page, rather than only as a download.</summary>
    public static bool ShownInFrame(string mediaType) => Served(mediaType, []).Inline;

    /// <summary>
    /// The type a copy is served as, and whether it shows in the browser: a web page, an image and a
    /// PDF as what they are, any text and a mail as plain text, and any other file as a download of its
    /// own type.
    /// </summary>
    static (string ContentType, bool Inline) Served(string mediaType, byte[] bytes)
    {
        bool valid = MediaType().IsMatch(mediaType);
        string type = TypeOf(mediaType);
        if (type is "text/html" or "application/xhtml+xml")
            return (valid ? mediaType : "text/html", true);
        if (type == Pdf || IsImage(type))
            return (type, true);
        if (ReadTool.IsText(type) || type == CopyText.Mail)
            return (IsUtf8(bytes) ? "text/plain; charset=utf-8" : "text/plain", true);
        return (valid ? mediaType : "application/octet-stream", false);
    }

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*/[A-Za-z0-9][A-Za-z0-9!#$&^_.+-]*(\s*;\s*[A-Za-z0-9!#$&^_.+-]+=(""[^""\r\n]*""|[A-Za-z0-9!#$&^_.+-]+))*\z")]
    private static partial Regex MediaType();

    static bool IsUtf8(byte[] bytes)
    {
        try
        {
            _ = new UTF8Encoding(false, throwOnInvalidBytes: true).GetCharCount(bytes);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    // Characters that no file name may hold on Windows, macOS or Linux.
    static readonly char[] NotInNames = ['\\', '/', ':', '*', '?', '"', '<', '>', '|'];

    /// <summary>The name a download takes: the title of the source or the name of the attachment, with the extension of its content.</summary>
    static string FileName(string title, string file)
    {
        string extension = Path.GetExtension(file);
        string name = new string(title.Select(character => char.IsControl(character) || NotInNames.Contains(character) ? '_' : character).ToArray()).Trim(' ', '.');
        if (name.Length > 100)
            name = name[..100].TrimEnd(' ', '.');
        if (name.Length == 0)
            return file;
        return name.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? name : name + extension;
    }

    static Task Send(HttpContext context, int status, string title, Markup body, string query = "", Markup languages = default)
    {
        var response = context.Response;
        // A page names itself to its own addresses only: under no-referrer, a browser sends the
        // Origin null with the page's own form, which the Origin check refuses, as measured in a
        // browser built on Chromium 156 on 2026-12-02; a link to another site still carries no
        // referrer.
        Secure(response, PagePolicy, "same-origin");
        response.Headers.XFrameOptions = "DENY";
        response.StatusCode = status;
        response.ContentType = "text/html; charset=utf-8";
        var data = context.RequestServices.GetRequiredService<DataFolder>();
        bool loaded = data.State == DataFolderState.Loaded && data.Store is not null;
        var figures = loaded ? Status.Header(data.Store!) : Markup.Empty;
        return response.WriteAsync(WebPages.Layout(title, body, query, figures, loaded, languages).Value);
    }

    static void Secure(HttpResponse response, string policy, string referrer = "no-referrer")
    {
        response.Headers.ContentSecurityPolicy = policy;
        response.Headers.XContentTypeOptions = "nosniff";
        response.Headers["Referrer-Policy"] = referrer;
        response.Headers.CacheControl = "no-store";
    }

    static Task Asset(HttpContext context, string text, string contentType)
    {
        context.Response.ContentType = contentType;
        context.Response.Headers.XContentTypeOptions = "nosniff";
        context.Response.Headers.CacheControl = "no-cache";
        return context.Response.WriteAsync(text);
    }

    static Task Redirect(HttpContext context, string location)
    {
        context.Response.Redirect(location);
        return Task.CompletedTask;
    }

    /// <summary>Sends the browser on after a form, so that reloading the next page sends the form no second time.</summary>
    static Task SeeOther(HttpContext context, string location)
    {
        context.Response.StatusCode = StatusCodes.Status303SeeOther;
        context.Response.Headers.Location = location;
        return Task.CompletedTask;
    }
}
