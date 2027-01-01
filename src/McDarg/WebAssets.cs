namespace McDarg;

/// <summary>The web view's icon, style sheet and script, which its pages load from the server itself.</summary>
internal static class WebAssets
{
    /// <summary>The logo, an SVG drawing, which the browser shows as the icon of the web view's tab.</summary>
    public static readonly string Icon = Embedded("tadis.svg");

    static string Embedded(string name)
    {
        using var stream = typeof(WebAssets).Assembly.GetManifestResourceStream(name)!;
        return new StreamReader(stream).ReadToEnd();
    }

    /// <summary>
    /// A topic page reads like an encyclopedia article, in shades of gray, in the system's light or
    /// dark colors. Yellow, orange and red stand only where they warn: the marks of statements that
    /// are not established, a contradicting source, the header's levels, a warning and a problem.
    /// </summary>
    public const string Style = """
        :root { color-scheme: light dark; --text: #1f1f1f; --muted: #6b6b6b; --line: #d6d6d6; --underline: #b8b8b8; --box: #f5f5f5; --bar: #8a8a8a; --yellow: #c99a00; --orange: #e07b00; --red: #d73333; }
        @media (prefers-color-scheme: dark) { :root { --text: #ececec; --muted: #a3a3a3; --line: #3d3d3d; --underline: #666666; --box: #262626; --bar: #8f8f8f; --yellow: #e5b800; --orange: #ff9a3c; --red: #ff6b6b; } }
        body { margin: 0; font-family: system-ui, sans-serif; font-size: 16px; line-height: 1.6; color: var(--text); background: Canvas; }
        header { display: flex; flex-wrap: wrap; align-items: center; gap: 1rem; padding: 0.6rem 1.5rem; border-bottom: 1px solid var(--line); }
        header .home { font-weight: bold; color: var(--text); }
        header .figures { flex: 1 1 auto; display: flex; flex-wrap: wrap; justify-content: space-evenly; gap: 0.25rem 1rem; }
        form.search { position: relative; margin-left: auto; flex: 1 1 8rem; max-width: 13rem; display: flex; align-items: center; }
        form.search svg { position: absolute; left: 0.5rem; color: var(--muted); pointer-events: none; }
        form.search input[type=search] { width: 100%; padding: 0.2rem 0.5rem 0.2rem 1.8rem; border: 1px solid var(--line); border-radius: 4px; background: transparent; color: var(--text); }
        form.search input[type=search]:focus { border-color: var(--muted); outline: none; }
        #suggestions { position: absolute; top: calc(100% + 0.25rem); right: 0; z-index: 1; width: max(100%, 28rem); max-width: 90vw; margin: 0; padding: 0.25rem 0; list-style: none; background: Canvas; border: 1px solid var(--line); border-radius: 4px; font-size: 0.9rem; }
        #suggestions[hidden] { display: none; }
        #suggestions .group { padding: 0.3rem 0.75rem 0.1rem; font-size: 0.75rem; color: var(--muted); }
        #suggestions a { display: flex; gap: 0.5rem; padding: 0.25rem 0.75rem; color: var(--text); text-decoration: none; }
        #suggestions a .also { margin-left: auto; color: var(--muted); white-space: nowrap; }
        #suggestions [aria-selected=true] a, #suggestions a:hover { background: var(--box); }
        #suggestions .all { border-top: 1px solid var(--line); margin-top: 0.25rem; }
        #suggestions .all a { color: var(--muted); }
        header .settings, header .backup button { color: var(--muted); display: inline-flex; }
        header .settings:hover, header .backup button:hover { color: var(--text); }
        header .backup { display: inline-flex; }
        header .backup button, form.language button { margin: 0; padding: 0; border: 0; background: none; cursor: pointer; }
        form.language { color: var(--line); white-space: nowrap; }
        form.language button { font-size: 0.85rem; color: var(--muted); }
        form.language button:hover, form.language button[aria-pressed=true] { color: var(--text); }
        form.language button[aria-pressed=true] { font-weight: 600; }
        a.status { font-size: 0.85rem; color: var(--muted); white-space: nowrap; font-variant-numeric: tabular-nums; }
        a.status:hover { color: var(--text); text-decoration: none; }
        .signal { display: inline-block; width: 0.5rem; height: 0.5rem; border-radius: 50%; margin-right: 0.35rem; vertical-align: 0.05rem; }
        .signal.yellow { background: var(--yellow); }
        .signal.orange { background: var(--orange); }
        .signal.red { background: var(--red); }
        p.figure { font-size: 1.3rem; margin: 0.3rem 0; }
        .charts { display: grid; grid-template-columns: repeat(auto-fit, minmax(16rem, 1fr)); gap: 1rem; margin: 0.8rem 0 0.3rem; }
        figure.chart { margin: 0; background: var(--box); padding: 0.5rem 0.8rem; display: flex; flex-direction: column; }
        figure.chart figcaption { font-size: 0.85rem; color: var(--muted); }
        figure.chart svg { display: block; width: 100%; height: 7rem; margin: auto 0 0; padding-top: 0.3rem; overflow: visible; }
        figure.chart polyline { fill: none; stroke: var(--text); stroke-width: 1.5; stroke-linecap: round; stroke-linejoin: round; }
        figure.chart polyline.faint { stroke: var(--bar); }
        figure.chart polyline.dotted { stroke-width: 2; stroke-dasharray: 1 5; }
        figure.chart line.limit { stroke: var(--muted); stroke-width: 1; stroke-dasharray: 4 4; }
        figure.chart .axis { display: flex; justify-content: space-between; margin-top: 0.3rem; font-size: 0.75rem; color: var(--muted); }
        main { max-width: 60rem; margin: 0 auto; padding: 0.5rem 1.5rem 3rem; }
        h1, h2 { font-weight: 600; border-bottom: 1px solid var(--line); }
        h1 { font-size: 1.75rem; margin: 0.8rem 0 0.2rem; }
        h2 { font-size: 1.35rem; margin: 1.5rem 0 0.5rem; }
        h3 { font-weight: 600; }
        ul.statements { padding-left: 1.2rem; }
        ul.statements li { margin: 0.25rem 0; }
        details.statements { margin: 0.6rem 0 1rem; }
        details.statements summary { cursor: pointer; color: var(--muted); font-size: 0.9rem; }
        p.uncertain { font-size: 0.9rem; margin: 0.6rem 0 0.2rem; }
        /* A diagram is drawn for a light ground, which it keeps in a dark scheme as well. */
        figure.diagram { margin: 0.8rem 0; }
        figure.diagram img { display: block; box-sizing: border-box; max-width: 100%; height: auto; background: #fff; border: 1px solid var(--line); border-radius: 4px; padding: 0.5rem; }
        a { color: inherit; text-decoration: underline; text-decoration-color: var(--underline); text-underline-offset: 0.15em; }
        a:hover { text-decoration-color: var(--text); }
        header a, a.statement, sup a { text-decoration: none; }
        header a:hover, a.statement:hover, sup a:hover { text-decoration: underline; }
        sup a { color: var(--muted); }
        .subtitle, .muted, .legend { color: var(--muted); }
        .subtitle { font-size: 0.9rem; margin: 0 0 1rem; }
        .about { color: var(--muted); font-style: italic; }
        .about p { margin: 0.2rem 0 0.8rem; }
        .toc { display: inline-block; border: 1px solid var(--line); background: var(--box); padding: 0.4rem 1.2rem 0.4rem 0.8rem; margin: 0.5rem 0; }
        .toc ol { margin: 0.2rem 0 0; padding-left: 1.4rem; }
        sup { font-size: 0.75em; line-height: 0; }
        sup a.against { color: var(--red); }
        .dot { display: inline-block; width: 0.55em; height: 0.55em; border-radius: 50%; margin: 0 0.1em 0.12em 0.2em; vertical-align: middle; }
        .dot.possible, .dot.unassessed { background: var(--yellow); }
        .dot.doubtful, .dot.disputed { background: var(--red); }
        .check, .due { color: var(--muted); font-size: 0.9em; margin-left: 0.1em; }
        dl.glossary dt { font-weight: bold; margin-top: 1rem; }
        dl.glossary .english { font-weight: normal; color: var(--muted); margin-left: 0.4rem; }
        dl.glossary dd { margin: 0 0 0 1.5rem; }
        dl.glossary dd p { margin: 0.2rem 0; }
        ol.references { font-size: 0.92rem; }
        .legend { font-size: 0.85rem; }
        dl.facts { display: grid; grid-template-columns: max-content 1fr; gap: 0.2rem 1rem; }
        dl.facts dt { color: var(--muted); }
        dl.facts dd { margin: 0; }
        dl.parts { display: grid; grid-template-columns: max-content minmax(6rem, 1fr) max-content; gap: 0.2rem 1rem; align-items: center; }
        dl.parts dt { color: var(--muted); }
        dl.parts dd { margin: 0; text-align: right; }
        svg.bar { display: block; width: 100%; height: 0.6rem; }
        svg.bar rect { fill: var(--bar); stroke: var(--bar); stroke-width: 1px; vector-effect: non-scaling-stroke; }
        ul.tasks { padding-left: 1.2rem; }
        ul.tasks li { margin: 0.35rem 0; }
        ul.tasks div.muted { font-size: 0.92rem; }
        .number { color: var(--muted); font-weight: normal; font-variant-numeric: tabular-nums; }
        h1 .number { font-size: 1.1rem; margin-left: 0.3rem; }
        details.more { margin: 0.6rem 0 1rem; }
        details.more summary { cursor: pointer; color: var(--muted); font-size: 0.9rem; }
        ul.history { list-style: none; padding: 0; }
        ul.history li { border-top: 1px solid var(--line); padding: 0.5rem 0; }
        ul.history li:first-child { border-top: 0; }
        ul.history div.muted { font-size: 0.85rem; }
        ul.history p { margin: 0.2rem 0; overflow-wrap: anywhere; }
        img.attachment { display: block; box-sizing: border-box; max-width: 100%; max-height: 40rem; border: 1px solid var(--line); }
        iframe.copy { width: 100%; height: 32rem; border: 1px solid var(--line); background: #fff; }
        .notice, .problem { background: var(--box); padding: 0.5rem 1rem; margin: 1rem 0; }
        .notice { border-left: 4px solid var(--muted); }
        .notice.warning { border-left-color: var(--yellow); }
        .problem { border-left: 4px solid var(--red); }
        form.settings label { display: block; font-weight: bold; margin-top: 1rem; }
        form.settings fieldset { border: 1px solid var(--line); margin: 1rem 0; }
        form.settings h3 { margin-bottom: 0; }
        form.settings .kinds { margin: 0.25rem 0; }
        form.settings .kinds label { display: inline-block; font-weight: normal; margin: 0 1rem 0 0; }
        .explanation { color: var(--muted); font-size: 0.9rem; margin: 0; white-space: pre-line; }
        input[type=text], input[type=search], select { font: inherit; padding: 0.2rem 0.4rem; }
        button { font: inherit; margin-top: 1rem; }
        """;

    /// <summary>
    /// Writes each time in the browser's local time, such as 2026-12-02 17:04, while the time in
    /// UTC, which the page holds, stays under the pointer and stands wherever the script does not run.
    /// Lists suggestions under the search field as the user types: the arrow keys choose one, Enter
    /// opens it or, with none chosen, runs the full search, and Escape closes the list. Without the
    /// script the field still sends the full search. The texts go in as text, never as markup.
    /// </summary>
    public const string Script = """
        "use strict";
        const two = number => String(number).padStart(2, "0");
        for (const element of document.querySelectorAll("time[datetime]")) {
            const at = new Date(element.getAttribute("datetime"));
            if (Number.isNaN(at.getTime()))
                continue;
            element.textContent = `${at.getFullYear()}-${two(at.getMonth() + 1)}-${two(at.getDate())} ${two(at.getHours())}:${two(at.getMinutes())}`;
        }

        const field = document.querySelector("form.search input[type=search]");
        const list = document.getElementById("suggestions");
        if (field && list) {
            let chosen = -1, timer = 0, asked = 0;
            const options = () => [...list.querySelectorAll("[role=option]")];
            // Closing also drops a request still waiting or under way, so that its answer opens no list.
            const close = () => { clearTimeout(timer); asked++; list.hidden = true; field.setAttribute("aria-expanded", "false"); field.removeAttribute("aria-activedescendant"); chosen = -1; };
            // The first ArrowDown chooses the first suggestion and the first ArrowUp the last.
            const choose = step => {
                const all = options();
                chosen = all.length === 0 ? -1 : chosen < 0 ? (step > 0 ? 0 : all.length - 1) : (chosen + step + all.length) % all.length;
                all.forEach((option, i) => option.setAttribute("aria-selected", String(i === chosen)));
                if (chosen >= 0)
                    field.setAttribute("aria-activedescendant", all[chosen].id);
            };
            const option = (href, text, also) => {
                const item = document.createElement("li");
                item.setAttribute("role", "option");
                item.id = `suggestion-${list.children.length}`;
                const link = document.createElement("a");
                link.href = href;
                link.tabIndex = -1;
                link.append(text);
                if (also) {
                    const note = document.createElement("span");
                    note.className = "also";
                    note.textContent = `also ${also}`;
                    link.append(note);
                }
                item.append(link);
                list.append(item);
                return item;
            };
            const group = label => {
                const item = document.createElement("li");
                item.className = "group";
                item.setAttribute("role", "presentation");
                item.textContent = label;
                list.append(item);
            };
            const show = (typed, found) => {
                list.replaceChildren();
                if (found.terms.length > 0) {
                    group("Terms");
                    found.terms.forEach(term => option(term.href, term.text, term.also));
                }
                if (found.pages.length > 0) {
                    group("Topic pages");
                    found.pages.forEach(page => option(page.href, page.text));
                }
                option(`/search?q=${encodeURIComponent(typed)}`, `Search for “${typed}” in the knowledge and the tasks`).className = "all";
                list.hidden = false;
                field.setAttribute("aria-expanded", "true");
                field.removeAttribute("aria-activedescendant");
                chosen = -1;
            };
            const ask = async () => {
                const typed = field.value.trim();
                if (typed.length < 2) {
                    close();
                    return;
                }
                const number = ++asked;
                try {
                    const answer = await fetch(`/suggest?q=${encodeURIComponent(typed)}`);
                    const found = answer.ok ? await answer.json() : null;
                    if (number !== asked)
                        return;
                    if (found && field.value.trim() === typed && document.activeElement === field)
                        show(typed, found);
                    else if (!found)
                        close();
                } catch {
                    // Without an answer the list closes, so that no suggestions for earlier words stay; the field still searches in full.
                    if (number === asked)
                        close();
                }
            };
            field.addEventListener("input", () => { clearTimeout(timer); timer = setTimeout(ask, 120); });
            field.addEventListener("keydown", event => {
                if (event.key === "ArrowDown" || event.key === "ArrowUp") {
                    if (list.hidden)
                        return;
                    event.preventDefault();
                    choose(event.key === "ArrowDown" ? 1 : -1);
                } else if (event.key === "Enter" && !list.hidden && chosen >= 0) {
                    event.preventDefault();
                    location.href = options()[chosen].querySelector("a").href;
                } else if (event.key === "Escape" && !list.hidden) {
                    event.preventDefault();
                    close();
                }
            });
            // A click on a suggestion keeps the focus in the field, so that the list stays until the link opens.
            list.addEventListener("mousedown", event => event.preventDefault());
            field.addEventListener("blur", close);
        }
        """;
}
