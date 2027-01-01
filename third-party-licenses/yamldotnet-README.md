# YamlDotNet

McDarg reads the YAML of its data folder through YamlDotNet, https://github.com/aaubry/YamlDotNet. The build takes it from NuGet as the package `YamlDotNet`, which `src/McDarg/McDarg.csproj` names with its version, and the program ships its library unchanged.

- License: `yamldotnet-LICENSE`, the MIT License, as YamlDotNet's repository carries it as `LICENSE.txt`.
- Source URL: https://raw.githubusercontent.com/aaubry/YamlDotNet/96e95091cd4f554fe0e6b5adfdd78032aed87272/LICENSE.txt, the commit the package's nuspec names.
- Release: YamlDotNet 18.1.2 of 2026-12-20, https://www.nuget.org/packages/YamlDotNet/18.1.2, 816,684 bytes, SHA-256 `96eaebf79675b8a13e6c4add85e1fa1e327adae950aceedcc008fd46d70d33cf`.

## Taking a newer release

1. Read the release notes on https://github.com/aaubry/YamlDotNet/releases for changes to how YAML is read and written.
2. Raise the version of `YamlDotNet` in `src/McDarg/McDarg.csproj`.
3. Replace `yamldotnet-LICENSE` with the `LICENSE.txt` of the commit the new package's nuspec names, and update the release, its address, size and SHA-256, and the Source URL above.
4. Run the tests.
