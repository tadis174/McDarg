# Microsoft.Extensions.AI.Abstractions

The MCP C# SDK builds on Microsoft.Extensions.AI.Abstractions, part of https://github.com/dotnet/extensions, and brings it as a dependency of its packages, so McDarg ships its library unchanged. `src/McDarg/McDarg.csproj` does not name it; its version follows from the SDK's.

- License: `microsoft-extensions-ai-LICENSE`, the MIT License, as the repository carries it as `LICENSE`.
- Source URL: https://raw.githubusercontent.com/dotnet/extensions/25f07afa51034e37b334210642d7dc5f191c142d/LICENSE, the commit the package's nuspec names.
- Release: Microsoft.Extensions.AI.Abstractions 10.11.0 of 2026-10-14, https://www.nuget.org/packages/Microsoft.Extensions.AI.Abstractions/10.11.0, 1,478,711 bytes, SHA-256 `87e1367f89d8a4957ff281df09703c860a93786830930fb2ba1f5d0af3ad2245`.

## Taking a newer release

The release changes when a new release of the MCP C# SDK asks for another. Then read the version from `src/McDarg/obj/project.assets.json` after a build, replace `microsoft-extensions-ai-LICENSE` with the `LICENSE` of the commit the new package's nuspec names, and update the release, its address, size and SHA-256, and the Source URL above.
