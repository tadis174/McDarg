# Snowball

McDarg's search finds other forms of a word through the English stemmer and, in copies, the German stemmer of the Snowball project, https://snowballstem.org/. The folder `src/Snowball` holds them as Snowball's C# library delivers it.

- License: `snowball-LICENSE`, the 3-clause BSD License, which Snowball's repository and its C# library carry as `COPYING`.
- Source URL: https://raw.githubusercontent.com/snowballstem/snowball/v3.2.0/COPYING
- Release: libstemmer_csharp 3.2.0 of 2026-10-17, https://snowballstem.org/dist/libstemmer_csharp-3.2.0.tar.gz, 157,524 bytes, SHA-256 `0a4b7a7cda92a82401c8d9e5b8769cd5f1469ab0f3dc57bc02173c98c544c74c`. Snowball's download page offers it as all one needs to include its stemming algorithms into a C# project of one's own.
- Taken unchanged from it: `COPYING`, `README`, `csharp/Snowball/Among.cs`, `csharp/Snowball/Stemmer.cs`, `csharp/Snowball/AssemblyInfo.cs`, `csharp/Snowball/Algorithms/englishStemmer.generated.cs` and `csharp/Snowball/Algorithms/germanStemmer.generated.cs`. The stemmers of other languages, the example program in `csharp/Stemwords` and `NEWS` are left out, since McDarg stems English and German alone.
- `src/Snowball/Snowball.csproj` is McDarg's own: it builds those files into the library `Snowball.dll`, as Snowball's README describes with `mcs -target:library`.

## Taking a newer release

1. Download the newer libstemmer_csharp from https://snowballstem.org/download.html, and read its `NEWS` for changes of the English and the German stemmer.
2. Replace the files listed above in `src/Snowball` with the release's, unchanged.
3. Replace `snowball-LICENSE` with the release's `COPYING`, and update the release, its address, size and SHA-256, and the Source URL above.
4. Run the tests.
