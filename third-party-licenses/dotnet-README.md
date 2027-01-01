# .NET and ASP.NET Core runtimes

McDarg's installer for Windows carries the .NET runtime and the ASP.NET Core runtime, https://github.com/dotnet/dotnet, inside the program's one file, since `installer/build.ps1` publishes it self-contained. The build takes them from NuGet as the runtime packs `Microsoft.NETCore.App.Runtime.win-x64` and `Microsoft.AspNetCore.App.Runtime.win-x64`, whose version follows from the installed .NET SDK.

- License: `dotnet-LICENSE`, the MIT License, as both packs carry it, the first as `LICENSE.TXT` and the second as `LICENSE.txt`, with the same bytes.
- Notices of the third-party work the runtimes build on: `dotnet-runtime-THIRD-PARTY-NOTICES` from the .NET runtime pack and `dotnet-aspnetcore-THIRD-PARTY-NOTICES` from the ASP.NET Core runtime pack, each its pack's `THIRD-PARTY-NOTICES.TXT`.
- The three files keep the CRLF line ends of the packs; `.gitattributes` keeps git from changing them.
- Release: .NET 10.0.16 of 2026-12-08:
  - https://www.nuget.org/packages/Microsoft.NETCore.App.Runtime.win-x64/10.0.16, 39,991,624 bytes, SHA-256 `e5ecd16b22cc7e7268a7974845e343f893749e17d60a0c5af3913401c534bcfc`.
  - https://www.nuget.org/packages/Microsoft.AspNetCore.App.Runtime.win-x64/10.0.16, 12,809,343 bytes, SHA-256 `063a62b6b69c8c7bcbaf06cb3fdd3679a804724d00745c57dc624637ee88d97c`.

## Taking a newer release

The runtimes change with each update of the .NET SDK that builds the installer. After such an update, build the installer, take the three files anew from the two packs of the new version in the NuGet package folder, `%USERPROFILE%\.nuget\packages`, and update the release and the packs' addresses, sizes and SHA-256 above. `check.ps1` says whether all of it fits.
