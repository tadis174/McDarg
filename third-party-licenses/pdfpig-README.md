# PdfPig

McDarg reads the text of a PDF copy, which search cuts into passages and read with as_text delivers, through PdfPig, https://github.com/UglyToad/PdfPig. The build takes it from NuGet as the package `PdfPig`, which `src/McDarg/McDarg.csproj` names with its version, and the program ships its libraries unchanged.

- License: `pdfpig-LICENSE`, the Apache License 2.0, with the notices of the works PdfPig builds on, PDFBox and Adobe's font metrics, at its end, as PdfPig's repository carries it as `LICENSE`. The repository holds no file `NOTICE`.
- Source URL: https://raw.githubusercontent.com/UglyToad/PdfPig/a7bb35662bbbf405efddad50aedc9bcdcf515afc/LICENSE, the commit the package's nuspec names.
- Release: PdfPig 0.1.16 of 2026-08-22, https://www.nuget.org/packages/PdfPig/0.1.16, 16,710,625 bytes, SHA-256 `d67171846ea8c28f50359137065fec4514266d7a32b23eae6c5f2ebed8ffcfc4`.

## Taking a newer release

1. Read the release notes on https://github.com/UglyToad/PdfPig/releases for changes to text extraction.
2. Raise the version of `PdfPig` in `src/McDarg/McDarg.csproj`.
3. Replace `pdfpig-LICENSE` with the `LICENSE` of the commit the new package's nuspec names, and update the release, its address, size and SHA-256, and the Source URL above.
4. Run the tests.
