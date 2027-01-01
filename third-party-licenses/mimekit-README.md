# MimeKit

McDarg reads the text of a mail kept as an .eml file and of its attachments, which search cuts into passages and read with as_text delivers, through MimeKit, https://github.com/jstedfast/MimeKit. The build takes it from NuGet as the package `MimeKit.Core`, MimeKit without its cryptography, which `src/McDarg/McDarg.csproj` names with its version, and the program ships its library unchanged.

- License: `mimekit-LICENSE`, the MIT License, as MimeKit's repository carries it as `LICENSE`.
- Source URL: https://raw.githubusercontent.com/jstedfast/MimeKit/f716be0bf5685bc42f2a2ad1ab6e58db77238839/LICENSE, the commit of the tag 5.2.0.
- Release: MimeKit.Core 5.2.0 of 2026-12-22, https://www.nuget.org/packages/MimeKit.Core/5.2.0, 9,027,267 bytes, SHA-256 `bb840f7489ef718d1d3194aab3431e065e0592da890fd1c9736b9c57064a250c`.

## Taking a newer release

1. Read MimeKit's `ReleaseNotes.md` for changes to how mails are parsed and HTML is turned into text.
2. Raise the version of `MimeKit.Core` in `src/McDarg/McDarg.csproj`.
3. Replace `mimekit-LICENSE` with the `LICENSE` of the commit of the new release's tag, and update the release, its address, size and SHA-256, and the Source URL above.
4. Run the tests.
