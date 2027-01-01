# McDarg: format of the data folder

This document describes the files in McDarg's data folder exactly enough to read and write them without the server.

## The data folder

```text
settings.yaml                         the store's settings
reads.yaml                            the reads since each entry's last check, and its last read
history.yaml                          the history of the web view's figures
task-numbers.yaml                     the last number given to a task
mcdarg.lock                      held open by the running server
origins/ori-k2m4x7pq.md               an origin
sources/src-9w4k2m7q.md               a reference
sources/src-r6t3n8wd.md               a copy's description
sources/src-r6t3n8wd.pdf              and its content
statements/stm-3fq8wz2k.md            a statement
pages/pg-h3v8n2qd.md                  a topic page
tags/tag-c4n7r2ve.md                  a tag
terms/trm-m8q3x6tp.md                 a term
texts/txt-4k8m2q7w.md                 a reading text
texts/txt-4k8m2q7w.svg                 and its diagram
texts/txt-4k8m2q7w.de.svg              and the diagram with labels in German
areas/area-v6q2k8mt.md                an area of tasks
tasks/tsk-d4n8x2qm.md                 a task
tasks/tsk-d4n8x2qm.history.md         and its history
attachments/att-p3w7k9tb.md           an attachment's description
attachments/att-p3w7k9tb.pdf          and its content
journal/2026-11-27/20-34-16-123.md    a change
journal/2026-11-27/20-34-16-123/      previous contents kept byte for byte
journal/trimmed.yaml                  the last day the trimming deleted
```

Each kind of entry has a folder of its own, and its files lie side by side in it, named by their identifiers. A reading text's diagram lies beside the text as an SVG file of the same name, and the one with translated labels under that name followed by the language's code. A copy's content lies beside its description, with the same identifier and an extension of its own: the extension of the file name the client handed over, in lowercase, where it is 1 to 10 letters and digits, or else one that fits the copy's media type, `bin` where none does. A Markdown file's content takes `markdown`, since `md` is the extension of the description beside it. An attachment's content takes its extension by the same rule. A task's history lies beside the task, under its identifier and `.history.md`.

The journal holds a folder for each day, named by its date in UTC, and in it a file for each change, named by the time of the change in UTC to the millisecond: hours, minutes, seconds and milliseconds, joined by hyphens. A change that falls into the same millisecond as another gets the suffix -2, -3 and so on. A change keeps a previous content that is no UTF-8 text ending in a line break, such as the content of a copy it deletes, in a folder named like the change's entry, under the content's path in the data folder, such as `journal/2026-11-27/20-34-16-123/sources/src-r6t3n8wd.pdf`.

Once the trimming has deleted a day to keep to the space limit, the journal holds a file `trimmed.yaml` that names the last day it deleted, so that a journal that lost its oldest days can be told from one that holds the store's whole history. The server writes it anew at each trimming:

```yaml
# The last day the journal deleted to keep to the space limit.
through: 2026-11-27
```

The lock file is empty. The running server holds it open, so that a second server finds it locked and does not start: on Windows it opens the file so that no other program can open it, and on Linux and macOS it holds an exclusive flock lock on it, which other programs that ask for a lock respect.

The data folder belongs on a file system such as NTFS, ext4, Btrfs or APFS. The setup refuses a data folder on FAT32 or inside McDarg's program folder, and warns of one on exFAT, in a folder that a sync program mirrors to another machine, on a network drive or in a git repository with a remote.

## Identifiers

An identifier is a prefix that names the kind of entry, a hyphen and 8 characters that the server draws at random.

| Prefix | Kind |
|---|---|
| ori | origin |
| src | source |
| stm | statement |
| pg | topic page |
| sec | section of a topic page |
| tag | tag |
| trm | term |
| txt | reading text |
| area | area |
| tsk | task |
| att | attachment |

The characters are the 32 of Crockford's Base32 in lowercase, the digits and the letters without i, l, o and u: `0123456789abcdefghjkmnpqrstvwxyz`. As a regular expression, an identifier is `(ori|src|stm|pg|sec|tag|trm|txt|area|tsk|att)-[0-9a-hjkmnp-tv-z]{8}`. The server checks at creation that an identifier is free in the whole store, the identifiers of sections included. A journal entry has no identifier: its name is its time.

## Conventions

- Every file is UTF-8 without a byte order mark, and its lines end in LF.
- The file of an entry is Markdown: a front matter block in YAML between two lines `---`, then a body.
- Field names and the values of fixed lists are English words in lowercase, several words joined by a hyphen.
- A time is ISO 8601 in UTC to the millisecond, ending in Z, such as `2026-11-27T20:08:03.123Z`.
- `version` is everywhere the number of a version of an entry's content, starting at 1.
- A fingerprint is SHA-256 over the exact bytes, written `sha256:` and 64 hexadecimal digits in lowercase. For a part of a large file that is a reference of its own, the bytes are the part's as the client's tool delivers it.
- The record of who did something and when is one line, such as `{by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:08:03.123Z}`. `by` holds the client program and its version as the client names them in its request, joined by a slash, or `unknown` where the client names none; `model` holds the model the client names; `at` holds the time. A change the user made in the web view has `by: web-view` and no `model`.
- A judgment is a group named after what is judged, holding its values and the record `judged`. An act without values of its own gets the record alone, named after the act: `written` for the last change of a statement's text or evidence, `built` for a page's last build, `described` for a tag's or a term's description and `changed` for a change in the journal.
- The server writes in quotes any text that YAML could read as something else, such as a tag named `no`, `on` or `2024`; numbers such as a version stand without quotes.
- A field without a value is left out.

## Origin

```yaml
---
title: Microsoft Learn, PowerShell documentation
location: https://learn.microsoft.com/powershell/
rating:
  level: reliable
  since: 2026-11-27T20:08:03.123Z
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:08:03.123Z}
---
Microsoft's documentation of PowerShell, written by the product team.
```

| Field | Content |
|---|---|
| `title` | What the origin is called. |
| `location` | Where the origin is found, such as a website's address or a repository's path; left out where there is none. |
| `rating` | The judgment of how reliable the origin is: `level` is `reliable`, `untested` or `not-reliable`, and `since` is the time the level was set, which stays when a model gives the same level again. |

The body says who or what the origin is. The server computes the origin's record and stores it nowhere.

## Source

A reference:

```yaml
---
title: about_Quoting_Rules
kind: reference
location: https://learn.microsoft.com/powershell/module/microsoft.powershell.core/about/about_quoting_rules
media-type: text/html
origin:
  id: ori-k2m4x7pq
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:08:03.123Z}
read:
  version: 3
  fingerprint: sha256:9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08
  at: 2026-11-27T20:08:03.123Z
interpretation:
  version: 3
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:09:41.502Z}
---
```

A reference that is hard to read again and that a newer source replaces holds two fields more:

```yaml
hard-to-reread: true
read:
  version: 1
  fingerprint: sha256:7a1f0c5e3b9d2468ace013579bdf02468ace13579bdf0c5e3b9d7a1f2468ace0
  at: 2026-11-27T20:08:03.123Z
replaced-by:
  id: src-9w4k2m7q
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-12-02T09:20:11.640Z}
```

A copy that is the attachment of a mail handed over in parts, whose text is the source src-8vq2m4kx:

```yaml
---
title: Draft of the service contract
kind: copy
media-type: application/pdf
part-of: src-8vq2m4kx
path: attachments/contract-draft.pdf
origin:
  id: ori-w3k9p2fm
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:15:22.004Z}
read:
  version: 1
  fingerprint: sha256:4c1d7e0a9b2f63e58d17c94a0b6e2f3d815c7a9e04b6d2f1a3c8e57b90d46f12
  at: 2026-11-27T20:15:21.870Z
---
```

| Field | Content |
|---|---|
| `title` | What the source is called. |
| `kind` | `copy` or `reference`. |
| `location` | Where a reference lies, such as an address or a path, and for a part of a large file the file's, then `#` and the part's name, such as `C:\Game\Game.dll#Game.Pawn`; for references only. |
| `media-type` | The media type, such as `text/plain`, `text/html`, `application/pdf` or `message/rfc822`; required for a copy. |
| `part-of` | For a file of a copy made of several files, the source it belongs to. |
| `path` | With `part-of`, the file's path within that source. |
| `origin` | The judgment that assigns the source to its origin, whose identifier is `id`. |
| `hard-to-reread` | `true` for a reference that a model said is hard to read again, such as a long specification; left out otherwise. |
| `only-to-search` | `true` for a copy that is kept only to be found by a search, such as one of many mails; left out otherwise, and once the copy is interpreted. |
| `read` | The last read: the `version` it found, the `fingerprint` and the time `at`. A read with a changed fingerprint raises the version. A copy has version 1, read when it was stored. |
| `interpretation` | The last interpretation: the `version` it read, and `judged`. Left out until the first. |
| `missing-since` | The time from which a client found a reference's source missing; left out otherwise. |
| `parts-open-since` | For a reference to a file whose parts are references of their own, the time from which these wait to be compared: when the file was found changed, or when it went missing, where it came back changed. It goes once a client says that they are compared or reports them all in one call; left out otherwise. |
| `replaced-by` | The judgment that another source, whose identifier is `id`, takes this one's place, such as a new edition; left out otherwise. |
| `protection` | The answers for the kinds of protection, as described under Statement; they concern the source's title, description and content. |

Not stored: whether the source waits for an interpretation, which the server computes. A copy waits until its first interpretation unless it has `only-to-search`, and a reference with `hard-to-reread` until its present version has one; any other reference does not wait, and neither does a source with `missing-since` or `replaced-by`.

The body is the description: what the source is and how it came to be, with what fits no field, such as a mail's sender, recipients and date, and the topics the source covers, without a history of readings or their dates. A mail's `.eml` file is one copy, its attachments within it. The source above the files of a copy made of several files holds the text of a mail that came in parts as its content, while a folder has only its description.

## Statement

```yaml
---
version: 2
written: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:10:12.348Z}
evidence:
  - id: src-9w4k2m7q
    version: 3
    as-of: 2026-11-27T20:09:14.502Z
    derivation: stated
    relation: supports
    judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:10:12.348Z}
  - id: stm-5tq2kz8m
    version: 1
    as-of: 2026-11-27T20:10:05.913Z
    derivation: derived
    relation: supports
    judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:10:12.348Z}
tags:
  ids: [tag-c4n7r2ve, tag-g9d3x6sb]
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:10:12.348Z}
protection:
  - id: tag-k4d8w2rm
    applies: false
    judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:10:12.348Z}
trust:
  level: probable
  since: 2026-11-27T20:10:12.348Z
  ages: slow
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:10:12.348Z}
---
In PowerShell, a string in double quotes expands variables, while a string in single quotes keeps them as written.
```

| Field | Content |
|---|---|
| `version` | The statement's version, raised when its text changes. |
| `written` | Who created the statement or last changed its text or evidence, and when. |
| `evidence` | What the statement rests on and what contradicts it. Each entry names a source or a statement by `id`, the `version` of it that was checked, `as-of`, the time the model received that input, the `derivation`, which is `stated`, `derived` or `assumed`, the `relation`, which is `supports` or `contradicts`, and `judged`. A supporting entry must not close a cycle. |
| `tags` | The statement's tags, listed in `ids` and set together as one judgment. |
| `protection` | The answers for the kinds of protection, one entry for each kind judged: the kind's tag as `id`, `applies`, which is `true` or `false`, `outdated`, which is `true` once the entry's text changed after the answer and left out otherwise, and `judged`. A kind is open for an entry that has no answer for it, an outdated one, or one judged before the time in the tag's `protects`. An answer naming a tag that is no kind, or that the store no longer holds, counts for nothing and makes no file faulty. Left out until the first classification. |
| `trust` | The model's assessment: `level` is `confirmed`, `probable`, `possible`, `doubtful` or `disputed`, `since` is the time the level was set, which stays when a model gives the same level again, and `ages` is how fast the statement's subject ages, `fast` or `slow`, left out for a subject that does not age. The assessment is the statement's check. Left out until the first assessment. |

A file may hold a single `inputs-as-of` in its `trust` in place of an `as-of` in each entry of its evidence; each input then counts from that time, and the server writes each entry's `as-of` when it next writes the statement. An unassessed statement's entries may lack `as-of`, which an assessment gives them.

The body is the statement's text. Not stored: the mark of a stale assessment, which the server computes, whether the statement's check is due, which the server computes from the `at` of its trust's `judged`, its `ages` and the settings, and the pages a statement stands on, which refer to it themselves.

## Tag

```yaml
---
name: powershell
described: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T19:58:40.771Z}
---
Knowledge about PowerShell, its syntax and its pitfalls, in Windows PowerShell 5.1 and PowerShell 7.
```

| Field | Content |
|---|---|
| `name` | The tag's name, unique in the store. |
| `described` | Who created the tag or last changed its description. |
| `protects` | For a kind of protection, who made it one, or last changed it to cover more, and when; only answers judged since then count for it. Left out for any other tag. |

The body is the tag's description, which tells models when to assign the tag.

## Term

```yaml
---
name: MCP
names: [Model Context Protocol]
described: {by: claude-code/2.1.334, model: claude-opus-5-5, at: 2026-12-03T17:40:12.508Z}
---
The protocol through which AI programs use the tools and data of other programs.
```

| Field | Content |
|---|---|
| `name` | The term's name. |
| `names` | The term's other names, such as an acronym, a long form or another spelling, in the order the model gave them. Left out where it has none. |
| `described` | Who created the term or last changed its names or its explanation. A write_term that gives a translation alone is no such change. |
| `translation` | The term in another language: `language` is its code, such as `de`, `name` its name in it, the English one where the language has none of its own, and `written` who translated it and when. Left out where the term has none, and again once its name or its explanation changes without it. |

The body is the term's explanation, a sentence or two on what the term denotes. A translated explanation stands below it under the line `## Translation`, which an explanation cannot hold, as in a reading text:

```markdown
---
name: pawn
described: {by: claude-code/2.1.334, model: claude-opus-5-5, at: 2026-12-03T17:41:02.114Z}
translation:
  language: de
  name: Spielfigur
  written: {by: claude-code/2.1.356, model: claude-sonnet-5-6, at: 2026-12-26T14:05:31.870Z}
---
A person or an animal of the game.

## Translation

Ein Mensch oder ein Tier im Spiel.
```

Each name, `name` and every entry of `names`, holds at least one word that search compares, and no two names in the store, of one term or of two, come to the same words once search has compared them, in whatever order.

## Topic page

```markdown
---
title: Quoting in PowerShell
description: How PowerShell reads quotes and escapes in strings, also called quoting rules or string literals.
built: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-12-03T09:14:02.410Z}
check:
  ages: slow
  judged: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-12-03T09:14:02.410Z}
translation:
  language: de
  title: Anführungszeichen in PowerShell
  written: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-12-03T09:14:02.410Z}
---
PowerShell knows two kinds of string literal and an escape character of its own.

## Double quotes {#sec-b8n3r7tz}

- stm-3fq8wz2k
- stm-h7m2p4xa

## Scope {#sec-x4e7p3jd}

Covers Windows PowerShell 5.1 and PowerShell 7. Calling PowerShell from cmd.exe is covered in [[pg-y6c2w9kt]]. Open: escaping inside here-strings.

## Translation

### Doppelte Anführungszeichen {#sec-b8n3r7tz}

### Umfang {#sec-x4e7p3jd}

Behandelt Windows PowerShell 5.1 und PowerShell 7. Wie man PowerShell aus cmd.exe aufruft, steht in [[pg-y6c2w9kt]]. Offen: Escapes in Here-Strings.
```

| Field | Content |
|---|---|
| `title` | The page's title, which may change. |
| `description` | One line saying what the page answers and naming other terms for its topic, so that search finds it under them. |
| `built` | The page's last change: each write_page of it, a statement that write_statement places on it, a section that moves from it to another page, and a deletion that changes it. A write_page that gives translations alone is none. |
| `check` | The page's last check as a whole: each of its statements at its sources, newer sources where its subject ages, and its cut against the pages beside it. `ages` is how fast the page's subject ages, `fast` or `slow`, left out for a subject that does not age. The page's reads count from the check, and whether it is due again the server computes from the `at` of its `judged`, its `ages` and the settings. Left out until the first check. |
| `translation` | What the page holds in another language: `language` is its code, such as `de`, `title` the title in it, left out where it has none, and `written` who last gave a translation on the page and when. Left out where neither the title nor a section has one. |

The body opens with the page's own introduction. Each section is a heading that carries the section's identifier as `{#sec-…}`. Under the heading may stand text of the page's own, which claims nothing, and the section's statements as a list, one identifier per line, in their order. A link to another page or to a section is its identifier in double square brackets, `[[pg-…]]` or `[[sec-…]]`. The last section says what the page covers, what it leaves out and what is open, a page not yet written included. The page's overview and its sections' texts for people are reading texts, entries of their own, which the web view shows in place of the introduction and above the statements once they are checked.

The translations of the sections stand below the line `## Translation`, which is no section's heading, since it carries no identifier. Each section that has one stands there in the page's order under a heading of the third level with its identifier, followed by the translation of the text under its heading, where the section has a text of its own; the two link to the same pages and sections. A heading or a text of the page's own written anew without its translation loses it, and so does a title.

## Reading text

```markdown
---
of: sec-b8n3r7tz
written: {by: claude-code/2.1.340, model: claude-opus-5-5, at: 2026-12-15T09:12:40.118Z}
rests-on:
  - {id: stm-3fq8wz2k, version: 2, level: probable}
  - {id: stm-h7m2p4xa, version: 1, level: confirmed}
section:
  statements: [stm-3fq8wz2k, stm-h7m2p4xa]
check:
  corrections: 1
  judged: {by: claude-code/2.1.340, model: claude-opus-5-5, at: 2026-12-15T09:14:03.551Z}
translation:
  language: de
  written: {by: claude-code/2.1.340, model: claude-opus-5-5, at: 2026-12-15T09:14:03.551Z}
---
Double quotes expand variables, while single quotes keep them as written [stm-3fq8wz2k]. A backtick escapes the next character inside double quotes [stm-h7m2p4xa].

## Translation

Doppelte Anführungszeichen setzen Variablen ein, einfache lassen sie stehen [stm-3fq8wz2k]. Ein Backtick maskiert innerhalb doppelter Anführungszeichen das nächste Zeichen [stm-h7m2p4xa].
```

| Field | Content |
|---|---|
| `of` | The section whose text it is, or the page whose overview it is. A section or a page has at most one reading text. |
| `written` | Who wrote the text, and when: the last write_text that was no check. |
| `rests-on` | The statements the text and its diagram name, each with the `version` and the trust `level` it had when the text was last written or checked, `unassessed` for a statement without an assessment. |
| `section` | For a section's text, the section's `statements` at that time, in their order. A page's overview has none. |
| `check` | The check by another than the writer: `corrections` is the number of sentences, labels and arrows the checker corrected. Left out until the text is checked, and again once it is written anew. |
| `translation` | The checked text in another language: `language` is its code, such as `de`, and `written` who translated it and when. Left out where the text has none, and again once the text or its diagram is written anew. |

The body is the text, plain paragraphs, each sentence followed by the statements it rests on in square brackets, which the web view leaves out. A diagram lies beside the file as an SVG file of the same name, such as `texts/txt-4k8m2q7w.svg`: a drawing of shapes, text, groups, markers and gradients, without script, embedded content, handlers of events, links that leave it or style sheets, whose elements name the statements they rest on in `data-statements`, identifiers separated by spaces or commas.

A translation stands in the body below the line `## Translation`, which no text can hold, since a reading text has no headings. It has the text's paragraphs and names the same statements in the same order. A diagram with translated labels lies beside the file under the text's name and the language's code, such as `texts/txt-4k8m2q7w.de.svg`; where the text has a diagram and no such file, its own diagram serves the translation as well.

Not stored: whether the text is stale, which the server computes. A text is stale where a statement in `rests-on` is no longer in the store or has another version or trust level now, or where its section's statements differ from `section.statements`; a pending check of a statement alone does not make it stale. A text shows only while it is checked and not stale, and its translation with it.

## Journal entry

The file `journal/2026-11-27/20-34-16-123.md`:

````markdown
---
changed: {by: claude-code/2.1.331, model: claude-opus-5-5, at: 2026-11-27T20:34:16.123Z}
done: true
files:
  - path: statements/stm-3fq8wz2k.md
    existed: true
  - path: statements/stm-h7m2p4xa.md
    existed: false
---
## statements/stm-3fq8wz2k.md

```
---
version: 1
written: {by: claude-code/2.1.330, model: claude-opus-5-5, at: 2026-11-20T09:12:44.210Z}
evidence:
  - id: src-9w4k2m7q
    version: 2
    derivation: stated
    relation: supports
    judged: {by: claude-code/2.1.330, model: claude-opus-5-5, at: 2026-11-20T09:12:44.210Z}
tags:
  ids: [tag-c4n7r2ve]
  judged: {by: claude-code/2.1.330, model: claude-opus-5-5, at: 2026-11-20T09:12:44.210Z}
---
In PowerShell, a string in double quotes expands variables.
```
````

| Field | Content |
|---|---|
| `changed` | Who made the change and when; a change of the settings in the web view has `by: web-view` and no `model`. |
| `done` | `false` while the change is carried out, `true` once every file is written. |
| `files` | Every file the change touches, by its path in the data folder; whether it `existed` before, as taking the change back restores it; and, where the change found the file changed, deleted or created outside the server, `outside` with `changed`, `deleted` or `created`. |

The body holds, for every file that existed before, a heading with its path and then its previous content in a fenced block, whose fence is longer than any run of backticks in that content. A previous content that is no UTF-8 text ending in a line break, such as a copy's content in another format, gets its heading without a block and lies as a file in the change's folder, under the same path, byte for byte. A file that did not exist before has no previous content: taking the change back deletes it. At start, the server takes back a change whose entry is not marked done, and then deletes the entry, since the change never happened.

Before a change touches an entry's file or `settings.yaml`, the server compares the file with the state it last read or wrote. Where something outside the server changed, deleted or created the file meanwhile, the server's state counts: the previous content is the server's own version of the file, written from the entry or the settings it holds, or for a faulty file, which it never took in, the file as it read it at start. The content found stands under a heading `outside:` with the file's path, or, where it is no UTF-8 text ending in a line break, as a file in the folder `outside` of the change's folder; a deleted file has none. Taking the change back restores the previous content, never the content found, while a change that a crash interrupted is taken back to the content found, since the files stood so when it began.

## Settings

The file `settings.yaml` at the top of the data folder:

```yaml
# The language the models translate titles, headings, reading texts and the glossary's terms into, which are written in English; with English nothing is translated.
# Topic pages, the start page, the glossary and the tasks open in it, and the switch in their header shows them in English and back, which stops no translation. Where a translation is missing, the English text shows.
# en for English, de for German.
reading-language: en

# The space the data folder may take on disk, in percent of its drive.
# The journal keeps as much history as fits below it, the oldest days going first.
space-percent: 1

# The journal reaching back fewer days than this goes on the list of waiting work.
journal-reach-days: 30

# The largest file a client may upload, in megabytes of 1,000,000 bytes.
upload-mb: 12

# Thresholds of the observation at start. A number above its threshold goes on the list of waiting work.
observation:
  entries: 75000        # entries in the store
  start-seconds: 120    # time to read the data folder and build its index
  memory-percent: 10    # memory the index takes, in percent of physical memory

# Thresholds of an origin's record.
record:
  confirmations: 3      # an origin not rated reliable with this many confirmations and no contradiction goes on the list
  contradictions: 2     # an origin not rated not-reliable with this many contradictions goes on the list

# Thresholds of the reads since an entry's last check. An entry read this often goes on the list of waiting work.
reads:
  statements: 50        # a statement read this often since its last assessment
  pages: 50             # a topic page read this often since its last check

# Days after its last check at which a statement or topic page whose subject ages goes on the list of waiting work.
ages:
  fast: 30              # a subject that changes fast, such as the newest version of a program
  slow: 365             # a subject that changes slowly, such as a program's behavior
```

When the server first starts in a data folder that holds no such file, it writes the file with the values shown, which are starting values. A value left out takes its starting value. A line `check-percent` in the file sets nothing, and the server passes over it. The user changes the settings in the web view, which writes the file anew in the layout shown, with its comments. The server reads the file at start; a faulty file leaves the starting values in force and goes on the list of waiting work. A file that is empty, holds a NUL character or holds a second YAML document counts as faulty too, while one of comments alone sets nothing. A change of the file from outside the server counts only from the next start, and a save in the web view before then writes over it, the journal keeping the content found.

Once the user restricts the address `/mcp` or gives an application an address of its own, the file ends in one group more, which is left out before:

```yaml
# What each address shows: all, or what is free and the kinds of protection listed.
# An application's address is /mcp/ and its name.
access:
  mcp: all
  applications:
    "copilot": [tag-k4d8w2rm]
```

An application's name holds at most 40 lowercase letters, digits and hyphens and begins with a letter or a digit. Where another part of the file is faulty, this group stays in force, and if it does not name `mcp`, that address shows only what is free in a store with kinds of protection. A faulty file without the group restricts no address only where each of its lines is blank, a comment or one of the other groups and settings with a plain value. Any other faulty file leaves open whether it restricts an address, as with a group that cannot be read, a misspelled or wrongly indented one or a file in another encoding: then no application has an address and, in a store with kinds of protection, `/mcp` shows only what is free, until the user saves the settings anew. A file cut off cleanly before the group cannot be told from one without it.

## Reads

The file `reads.yaml` at the top of the data folder holds how often each statement and topic page was read for use since its last check, and when it was last read:

```yaml
# The reads of each statement and topic page since its last check and the time of its last read, which McDarg keeps and writes here at most once a minute.
pg-h3v8n2qd:
  reads: 12
  checked: 2026-12-03T09:14:02.410Z
  last-read: 2026-12-04T15:20:44.907Z
stm-3fq8wz2k:
  reads: 37
  checked: 2026-11-27T20:10:12.348Z
  last-read: 2026-12-02T08:41:15.220Z
stm-5tq2kz8m:
  last-read: 2026-11-26T17:02:31.055Z
stm-h7m2p4xa:
  reads: 4
  last-read: 2026-12-04T15:20:44.907Z
```

Each entry stands under its identifier, in the order of the identifiers, and only once it was read.

| Field | Content |
|---|---|
| `reads` | How often the entry was read for use since its last check, from 1 on. Left out, together with `checked`, for an entry not read since its last check. |
| `checked` | The time of the check the reads count from: for a statement the `at` of its trust's `judged`, for a page the `at` of its check's `judged`. Left out for an entry not checked yet. |
| `last-read` | The time of the entry's last read for use, which a check leaves as it is. A count may stand without one, which the entry's next read adds. |

The server counts in memory and writes the file anew at most once a minute while a count changed, and when it stops; the file is no part of the journal. An entry checked after the time its count holds counts anew, and the server leaves out the entries no longer in use. A faulty file goes into the server's log, and the counts and the times start anew.

## History

The file `history.yaml` at the top of the data folder holds the readings of the figures that the web view's header shows, one line for each, the oldest first:

```yaml
# The figures of the web view's header, read at each start and at each full hour, kept for a year; sizes in bytes.
2026-12-13T13:37Z: {taken: 145227776, journal: 98304000, drive: 1000202039296, free: 412316860416, memory: 187695104, physical: 34359738368, reach: 16}
2026-12-13T14:00Z: {taken: 145293312, journal: 98369536, drive: 1000202039296, free: 412316811264, memory: 190840832, physical: 34359738368, reach: 16, trimmed: true, waiting: 5144, statements: 10177, up: 12, resting: 30, ended: 107, proposals: 4}
```

Each reading stands under its time in UTC to the minute.

| Field | Content |
|---|---|
| `taken` | The space the data folder takes, in bytes, each file counted in whole blocks of 4,096 bytes. |
| `journal` | The part of `taken` that the journal takes. |
| `drive` | The size of the data folder's drive, in bytes; 0 where it cannot be read, as on a network share. |
| `free` | The space free on that drive, in bytes; 0 where the size cannot be read. |
| `memory` | The server's working set, the part of its memory that lies in physical memory, in bytes. |
| `physical` | The machine's physical memory, in bytes. |
| `reach` | The days the journal reaches back. |
| `trimmed` | `true` where the journal had deleted days to keep to the space limit; left out otherwise. |
| `waiting` | The statements that wait for a check, each counted once: marked, unassessed, read often or due. Left out, together with `statements`, in a reading taken before the server counted them. |
| `statements` | All statements of the store. |
| `up`, `resting`, `ended`, `proposals` | The tasks in each state and the proposals at the time of the reading. Left out together in a reading taken before the server counted them. |

The server reads the figures once it has read the data folder and at each full hour while it runs, writes the whole file anew after each reading, and leaves out the readings older than a year; a reading in the minute of the one before it replaces that one. The file is no part of the journal. A faulty file goes into the server's log, and the history starts anew.

## Backup

A backup that the symbol in the web view's header downloads is a ZIP archive named by the time in UTC to the minute at which it was made, such as `McDarg-backup-2026-12-03T11-52Z.zip`. It holds the files of the data folder under their paths there, with forward slashes and without a top folder, so that the archive unpacked into an empty folder is a data folder:

- in each kind's folder, the files that an identifier of that kind names, a copy's content included;
- in the journal, each day's entries and the folders of the previous contents their changes keep, and `trimmed.yaml`;
- `settings.yaml` and `task-numbers.yaml`;
- `reads.yaml`, with the counts and the times as the server held them in memory, also those it has not written to the file yet;
- `history.yaml`, with the readings as the server held them in memory.

It leaves out the lock file; the temporary files of writes and uploads, whose names end in `.mcdarg-tmp`; a day of the journal that the trimming renamed to delete it, whose name ends in `.trimmed`; and every file that is not McDarg's.

## Checks when the server reads a file

When the server reads a file at start, it checks that the front matter is valid YAML with the fields of its kind, that the values of fixed lists are known ones, that every identifier is well formed and names an existing entry of the kind its field expects, that no supporting entry closes a cycle, and that each name of a term holds a word that search compares and comes to other words than every other name in the store; of two terms whose names come to the same words, the one whose identifier sorts later fails. A file that fails stays out of the index and goes on the list of waiting work. An identifier names an existing entry while that entry's file is present, whether or not the file passes its own checks, so that a faulty file stays out alone and the entries referring to it stay in. Of two areas of one name, whatever its case, and of two tasks of one number, the one whose identifier sorts later fails. A task whose history fails is faulty as well.

## Tasks

This section describes the files of the user's tasks. What the sections above say of entries in general holds for them as well: identifiers, conventions, the answers for the kinds of protection, journal and backup.

### Days and time zones

A day a person means lasts from midnight to midnight where that person is. A task stores it as times in UTC and keeps the time zone beside them, as `zone`, by its name in the IANA database, such as `Europe/Berlin`:

- A day from which something holds is stored as the time at which that day begins in the zone: 2027-02-01 in Europe/Berlin is `2027-01-31T23:00:00.000Z`.
- A day by which something has to be done is stored as the time at which that day ends in the zone, the beginning of the next one: 2027-07-31 in Europe/Berlin is `2027-07-31T22:00:00.000Z`.

Where a zone skips midnight, as at a change of the clocks, the day begins at the first time it has. Where midnight comes twice, the day begins at the first of the two. The server computes with days in the zone and turns them into UTC last, so that neither summer time nor the length of a month shifts a day. All days of a task stand in its one zone, and a call that names another one moves them to it, each the same day there.

### Task

A recurring task:

```markdown
---
number: 12
title: The tax return is filed
written: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-11-03T08:44:19.530Z}
decided: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-01-09T18:02:33.871Z}
area: area-v6q2k8mt
tags:
  ids: [tag-h2m7w4cx]
  judged: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-01-09T18:02:33.871Z}
zone: Europe/Berlin
rhythm:
  every: 1 year
  first: {period: "2025", from: 2026-01-31T23:00:00.000Z, due: 2026-07-31T22:00:00.000Z}
  periods:
    - {period: "2025", settled: done}
    - {period: "2026", due: 2027-09-30T22:00:00.000Z}
refers-to: [pg-h3v8n2qd]
translation:
  language: de
  title: Die Steuererklärung ist abgegeben
  written: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-11-03T08:44:19.530Z}
---
The yearly income tax return. The return for 2026 has until the end of September 2027, since the tax office prolonged it. Next: collect the receipts for the study.

Mind next time: the bank sends its statement only in March.

## Translation

Die jährliche Einkommensteuererklärung. Für 2026 ist bis Ende September 2027 Zeit, da das Finanzamt die Frist verlängert hat. Als Nächstes: die Belege für das Arbeitszimmer sammeln.

Für das nächste Mal: Die Bank schickt ihre Bescheinigung erst im März.
```

A task that waits for an event, but no longer than until a day, and has a deadline:

```markdown
---
number: 31
names: [Household T-7]
title: The insurer has paid for the water damage
written: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2027-01-04T10:12:40.006Z}
decided: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-12-19T08:31:12.440Z}
begun: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-12-20T09:03:55.102Z}
priority: high
zone: Europe/Berlin
due: 2027-02-15T23:00:00.000Z
rests:
  for: the insurer's reply to the letter of 4 January
  until: 2027-01-17T23:00:00.000Z
  judged: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2027-01-04T10:12:40.006Z}
---
The insurer asked for photos and the plumber's invoice; both went out on 4 January. Next: where no reply has come, call them.
```

| Field | Content |
|---|---|
| `number` | The task's number, which the server gives at creation: a whole number from 1 on, one row for all tasks of the store. It never changes and is never given again. |
| `names` | Other names under which the task is found, such as its number in the program it was taken over from, `Household T-7`, or the number of a task merged into it, `19`. Left out where it has none. |
| `title` | What the task is about, in one line. |
| `written` | Who last gave the task's title or summary, and when. |
| `decided` | The record of the call that made it a task at the user's word. Left out for a proposal. |
| `area` | The area the task belongs to; left out for a general task. |
| `tags`, `protection` | As under Statement. The answers for the kinds of protection concern the task's title, its summary, what it waits for and its history together. |
| `priority` | `high` or `low`; left out for any other task. |
| `begun` | The record of the call that reported that work has begun. It goes when the task is done, also for one period, and once a call says that the work has not begun. |
| `zone` | The time zone of the task's days. Left out where the task names no day and has no rhythm. |
| `due` | The end of the day by which the task has to be done. Left out for a task with a rhythm: a calendar rhythm has a deadline for each period, and a distance has none. |
| `rests` | What the task waits for, with `judged`: `for`, an event in words; `until`, the beginning of a day; `tasks`, a list of other tasks; at least one of them. |
| `up-since` | The time at which a call ended the task's rest before what it waited for had occurred by the server's own reckoning, such as when the awaited reply was reported, or took an ended task up again. Left out otherwise. |
| `rhythm` | How the task recurs, as the next section says. Left out for one that does not. |
| `ended` | How the task ended: `as` is `done` or `discarded`, with `judged`. Left out for any other task. |
| `refers-to` | Entries of the knowledge and other tasks that the task refers to. |
| `translation` | What the task holds in the store's reading language: `language`, `title`, left out where the title has no version in it, and `written`, who last gave a translation and when. A title or a summary that changes without its translation loses it, each on its own. Left out where neither has one. |

The body is the summary: what the task is about, what holds now and what comes next, for a recurring task also what to mind next time, and criteria for its end where it needs them. It may be empty. The summary in the reading language stands below the line `## Translation`, which no summary can hold.

### Rhythm

A distance counts from the last time:

```yaml
rhythm:
  after: 3 months
  last: 2026-12-30T17:40:12.000Z
```

`after` is a whole number of `days`, `weeks`, `months` or `years`, in the singular for 1. `last` is the time at which the task was last done, the beginning of the day where only the day is known, and left out until the first. Without it the task is up at once. The task is up again from the beginning of the day that lies that distance after the day of `last`; in Europe/Berlin the example is up from 2027-03-30, which is `2027-03-29T22:00:00.000Z`.

A calendar rhythm owes each period on its own:

- `every` is a whole number of `weeks`, `months`, `quarters` or `years`, in the singular for 1.
- `first` is the first period: its name `period`, the beginning `from` of the day from which it is up, and, where it has a deadline, `due`.
- `periods` lists each period that departs from the computed ones or is settled: with a `from` or `due` of its own, with `settled`, which is `done` or `left-out`, or with both. A new rhythm keeps which of its periods are settled, and no days of their own.

A period's name is a year such as `2026`, a quarter such as `2026-Q4`, a month such as `2026-12` or a week such as `2026-W53`, by the unit of `every`, and the next period's name lies as many of them further as `every` says. The name says what the period is about rather than when it is worked: the tax return for 2026 is up in 2027.

The server computes a later period's days from the first one's days in the zone: the day itself is shifted by the weeks, months, quarters or years that lie between, and where the month it reaches is shorter, its last day counts. Every period is computed from the first, so a deadline on the 31st stays at the month's end, 31 December, 31 March, 30 June, while one on the 30th stays on the 30th. A deadline is shifted by its day, not by the time at which that day ends.

### What the server computes

Not stored is the task's state. The first of these that applies counts:

1. A task with `ended` has ended.
2. A task without `decided` is a proposal.
3. A task with `rests` rests until the first of what it waits for occurs: the time in `until` comes, or the last of `tasks` ends. An event in `for` occurs when a call reports it, which takes `rests` off, so a task that waits for an event alone rests until such a call.
4. A task with a calendar rhythm rests while no period is open. A period is open once its `from` has come and until it is settled.
5. A task with a distance rests until the day that lies the distance after `last`.
6. Any other task is up.

Once what a task waited for has occurred, `rests` stays in the file and no longer keeps the task at rest. It goes once a call marks the task done, discards it, puts it to rest anew or takes it up. Until then its day still says that the task is due, so that a new summary does not make it one without a day. Where a task it waited for is taken up again, it rests again until that one has ended. A task can wait only for a task that can end, so for none with a rhythm, and no circle of tasks may wait for each other.

Not stored either are the time since which a task is up, the latest of `decided`, `up-since` and the time at which its rest or its distance ended or its oldest open period began; its nearest deadline, which for a calendar rhythm is that of its open periods; and whether its history is newer than its summary, which is so where an entry with a text follows the last `written`.

### History

The file `tasks/tsk-d4n8x2qm.history.md`, which exists once it holds an entry:

```markdown
---
of: tsk-d4n8x2qm
---

## 2026-01-09T18:02:33.871Z {by: claude-code/2.1.358, model: claude-opus-5-6, change: [decided]}

## 2026-07-14T16:20:05.118Z {by: claude-code/2.1.358, model: claude-opus-5-6, change: [done 2025]}

Filed through the tax office's portal; the receipt is att-p3w7k9tb. The user checked the figures themselves.

## 2026-11-03T08:44:19.530Z {by: claude-code/2.1.358, model: claude-opus-5-6, change: [period 2026]}
```

Each entry is a heading with its time and its record, then its text, and the newest stands last. `change` lists what the call changed in the task's state: `proposed`, `decided`, `begun`, `not begun`, `rests`, `up`, `done`, `discarded`, `rhythm`, `due`, `area`; for a calendar rhythm `done`, `left-out` or `period`, a period given days of its own, each followed by the period's name; and `merged`, followed by the number of the task merged into this one. It is left out where the call changed none of them, and then the entry has a text. The server writes an entry for every call that changes one of them, whether or not the model gives a text; the one of the task's creation says `decided` or `proposed` alone. An entry is never changed. Where two tasks are merged, the entries of both stand in one history by their times, and the entry `merged` holds the title and the summary of the task that went. A text cannot hold a line that reads as such a heading.

### Attachment

```markdown
---
of: tsk-d4n8x2qm
name: receipt-2025.pdf
media-type: application/pdf
fingerprint: sha256:4c1d7e0a9b2f63e58d17c94a0b6e2f3d815c7a9e04b6d2f1a3c8e57b90d46f12
added: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-07-14T16:20:05.118Z}
---
The tax office's receipt for the return of 2025, with the number it asks for in every letter.
```

| Field | Content |
|---|---|
| `of` | The task the attachment belongs to. |
| `name` | The file's name as it was handed over. |
| `media-type` | The media type, such as `image/png`. |
| `fingerprint` | The fingerprint of the content. |
| `added` | Who added it and when. |
| `protection` | The answers for the kinds of protection, as under Statement; they concern the attachment's name, description and content, apart from the task's. |

The body says what the file shows and why it matters to the task.

### Area

```markdown
---
name: Finance
described: {by: claude-code/2.1.358, model: claude-opus-5-6, at: 2026-01-09T17:58:10.254Z}
---
Taxes, insurance and investments of the household. The project in the folder Taxes works on it.
```

| Field | Content |
|---|---|
| `name` | The area's name, unique in the store whatever its case; `none` is no name for an area, since it stands for the general tasks. |
| `described` | Who created the area or last changed its name or description. |
| `protection` | The answers for the kinds of protection, as under Statement; they concern the area's name and description. |

The body says what belongs to the area.

### The last number

```yaml
# The last number given to a task, so that none is given twice.
last: 31
```

The server writes the file before it writes the new task, and counts on from the highest number that the file, a task or an entry `merged` of a history names. It is no part of the journal, so that taking back a task's creation does not free its number. A missing or faulty file therefore leaves the numbers of the tasks there are, a merged task's included. A former name that is a number comes from another program and counts for nothing.
