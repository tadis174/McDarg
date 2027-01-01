![Tadis](tadis.svg)

# McDarg

MCP server for a knowledge base and a task list that AI models keep for you.

> **McDarg is an experiment.** It is built for its author's own use, and its development can stop at any time. Updates, fixes and answers to questions are not promised. Please do not rely on it.
>
> McDarg is under the MIT License, so anyone can run it and develop it further on their own. Your knowledge and tasks lie in plain text files, so you can still read them if McDarg is given up.

## Purpose and limits

AI applications forget. What a model worked out in one conversation is gone in the next one, or it stands in notes nobody checks again. McDarg gives your AI applications one common memory, and it keeps track of where each piece of knowledge comes from.

A model reads a source, such as a mail, a file or a web page, and writes down what is worth keeping. Every claim becomes a statement of its own. Each statement names the sources it rests on and how far it can be trusted. Topic pages put the statements in order. When a source changes, McDarg marks the statements that rest on it for a check.

McDarg also keeps your tasks. You tell a model what there is to do, and ask it what is up. A task can rest until a day, for an event or until another task is done, and it can come back every year or every three months. What only waits stays out of your way until then.

Your AI applications reach McDarg over MCP, the Model Context Protocol. You read the knowledge and your tasks in your browser.

- McDarg judges nothing by itself. It stores, searches and enforces fixed rules. The quality of the knowledge depends on the model that writes it.
- McDarg holds no AI model. You need an AI application that can use MCP servers, such as Claude Code or GitHub Copilot.
- McDarg is for one person on one machine. Other machines cannot reach it, and it sends nothing to the internet. What a model reads from it goes to the maker of that model, like everything else in the conversation.
- McDarg does not remind you of a task. It answers when you ask.
- The models write the knowledge and the tasks in English. The titles, the headings and the texts that connect the statements of a page can also be translated into German, and so can the glossary. The copies of your sources stay in their own language.
- McDarg is used and tested by hand only on Windows. On macOS and Linux, it is checked by reading the code and by automated tests. Expect faults there that Windows does not show.

## Installation

McDarg needs Windows 10 or 11 on an x64 processor. You do not have to install .NET, and you need no administrator rights.

1. Download the installer, `McDarg-1-setup.exe`, from the [latest release](https://github.com/tadis174/McDarg/releases/latest) and start it.
2. Choose the folder for your knowledge, and keep the port 48800.
3. Click the button that connects McDarg with Claude Code or GitHub Copilot. The installer shows it for each of the two that it finds.

The installer is not signed, so Windows can warn of it or block it. The guide [explains the warning](https://tadis174.github.io/McDarg/guide.html#trouble-smartscreen) and [the block](https://tadis174.github.io/McDarg/guide.html#trouble-smart-app-control).

McDarg starts at once, and again each time you log on. On macOS and Linux, you can [run it from the source](https://tadis174.github.io/McDarg/guide.html#build-from-source). The guide also says how to connect [other applications](https://tadis174.github.io/McDarg/guide.html#setup-other).

## First steps

1. Start a **new** session in your AI application.
2. Give the model a source: "Take this mail into McDarg." At the end of a conversation, say: "Record in McDarg what we learned."
3. Open `http://127.0.0.1:48800/` in your browser and read what the model wrote.
4. Ask in another conversation: "What does McDarg hold about this?"
5. Name something to do: "Note that the gutter has to be cleaned, but let it rest until 1 March." Later, ask: "What is up?"

## Documentation

- The [user guide](https://tadis174.github.io/McDarg/guide.html) covers installation, setup, typical tasks, security, backup and troubleshooting.
- The [tool reference](https://tadis174.github.io/McDarg/reference.html) describes each tool in detail and explains the error messages.

For developers, two documents describe the [format of the data folder](docs/format.md) and the [interface for clients](docs/interface.md).

## Building from source

You need the .NET 10 SDK, with the runtime 10.0.15 or later.

```
dotnet build
dotnet test
dotnet run --project src/McDarg
```

The tests start the built program on a free port with a folder of their own. So they run beside an installed McDarg. Each run writes a report into the folder `TestResults`, which names each failed test with its message.

The installer for Windows needs Inno Setup 7. The second command builds the installer into `artifacts/installer`. Its option `-ExecutionPolicy Bypass` lets Windows PowerShell run this one script and changes no setting.

```
winget install JRSoftware.InnoSetup.7 --scope user
powershell -ExecutionPolicy Bypass -File installer/build.ps1
```

## Credits

McDarg builds on the work of others:

- [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) connects McDarg with AI applications. It is under the Apache License 2.0, and older contributions are under the MIT License.
- [Microsoft.Extensions.AI.Abstractions](https://github.com/dotnet/extensions) is a library that the MCP C# SDK builds on. It is under the MIT License.
- [YamlDotNet](https://github.com/aaubry/YamlDotNet) reads the YAML in the files of the store. It is under the MIT License.
- [Snowball](https://snowballstem.org/) lets the search find other forms of a word, in English and German. It is under the 3-clause BSD License. `src/Snowball` holds it as Snowball's C# library delivers it.
- [MimeKit](https://github.com/jstedfast/MimeKit) reads mails and their attachments. It is under the MIT License.
- [PdfPig](https://github.com/UglyToad/PdfPig) reads the text of PDF files. It is under the Apache License 2.0.
- [.NET](https://github.com/dotnet/dotnet) is the platform McDarg runs on. The installer brings its runtime with it. It is under the MIT License.
- [Inno Setup](https://jrsoftware.org/isinfo.php) builds the installer for Windows.
- [Noto Sans and Noto Sans Mono](https://github.com/notofonts/latin-greek-cyrillic) are the fonts of the guide and the reference. They are under the SIL Open Font License 1.1.

The folder [third-party-licenses](third-party-licenses) holds the license of each library and says where it comes from.

## Reporting a fault

You can [report a fault](https://github.com/tadis174/McDarg/issues). An answer is not promised. McDarg takes no pull requests and no code in reports, see [Contributing](.github/CONTRIBUTING.md).

## License

McDarg is released under the [MIT License](LICENSE).
