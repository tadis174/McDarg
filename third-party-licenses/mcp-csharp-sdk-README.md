# MCP C# SDK

McDarg serves its tools and prompts over the Model Context Protocol through the MCP C# SDK, https://github.com/modelcontextprotocol/csharp-sdk. The build takes it from NuGet as the package `ModelContextProtocol.AspNetCore`, which `src/McDarg/McDarg.csproj` names with its version and which brings the packages `ModelContextProtocol` and `ModelContextProtocol.Core` of the same release, and the program ships their libraries unchanged.

- License: `mcp-csharp-sdk-LICENSE`, as the SDK's repository carries it as `LICENSE`. The project is moving from the MIT License to the Apache License 2.0: new contributions are under the Apache License 2.0, contributions whose authors have not agreed to the change stay under the MIT License, and documentation is under CC-BY-4.0. The file holds the texts of the Apache License 2.0 and the MIT License and points to CC-BY-4.0's.
- Source URL: https://raw.githubusercontent.com/modelcontextprotocol/csharp-sdk/4cbf42ef107763f0bc75c358af8cb2dfe47a769a/LICENSE, the commit the packages' nuspecs name.
- Notices: `mcp-csharp-sdk-THIRD-PARTY-NOTICES`, as the repository carries it as `THIRD-PARTY-NOTICES.txt`. The SDK's code grew from mcpdotnet, whose MIT License asks that its notice goes with every copy, and neither the `LICENSE` nor the packages carry it. The repository holds no file `NOTICE`.
- Source URL: https://raw.githubusercontent.com/modelcontextprotocol/csharp-sdk/4cbf42ef107763f0bc75c358af8cb2dfe47a769a/THIRD-PARTY-NOTICES.txt
- Release: MCP C# SDK 2.4.0 of 2026-11-07, three packages:
  - https://www.nuget.org/packages/ModelContextProtocol.AspNetCore/2.4.0, 252,886 bytes, SHA-256 `86eff21da4acd223a70fd53b6239c99c87c4381247482540dd6e56f5521432b4`.
  - https://www.nuget.org/packages/ModelContextProtocol/2.4.0, 228,031 bytes, SHA-256 `163fe0d45ae6a0ee906f65afac21e5c01088ace5c5bec5b603dcb25e26df7cad`.
  - https://www.nuget.org/packages/ModelContextProtocol.Core/2.4.0, 2,346,052 bytes, SHA-256 `3b600797816a51297df17869249f7c710f24b7cc7e6434371d838863415d5986`.

## Taking a newer release

1. Read the release notes on https://github.com/modelcontextprotocol/csharp-sdk/releases for changes to the server side.
2. Raise the version of `ModelContextProtocol.AspNetCore` in `src/McDarg/McDarg.csproj`.
3. Replace `mcp-csharp-sdk-LICENSE` and `mcp-csharp-sdk-THIRD-PARTY-NOTICES` with the two files of the commit the new packages' nuspecs name, and update the release, the packages' addresses, sizes and SHA-256, and the two Source URLs above.
4. Run `check.ps1` and the tests.
