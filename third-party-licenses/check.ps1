#Requires -Version 7
# Checks before a release that the licenses in this folder match what McDarg ships.
# Run dotnet build and installer/build.ps1 first, since it reads what they restored.
#
#   1. Every package the program ships is named, in the version it ships, by the README.md of its
#      source, as its address on nuget.org.
#   2. No README.md names a package or a version the program no longer ships.
#   3. Every source has its license file, and every license or notice file belongs to a source.
#   4. The license and the notices of the .NET runtimes are, byte for byte, those of the runtime
#      packs the installed SDK puts into the program.
#   5. Every other file is the one at the address that its README.md names as a Source URL. This
#      needs the network; -Offline leaves it out and is not meant for a release.
#
# Exit codes: 0 = all current, 1 = something differs, 2 = the check could not run.

param([switch]$Offline)

$ErrorActionPreference = 'Stop'
trap { Write-Host "[ERROR] $_"; exit 2 }

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/McDarg/McDarg.csproj'
$assets = Join-Path $root 'src/McDarg/obj/project.assets.json'
if (-not (Test-Path $assets)) { throw 'src/McDarg/obj/project.assets.json is missing. Run dotnet build first.' }
$problems = [System.Collections.Generic.List[string]]::new()

# What the program ships: its packages, and the two runtime packs of the self-contained build.
$restored = Get-Content -Raw $assets | ConvertFrom-Json -AsHashtable
$shipped = [System.Collections.Generic.HashSet[string]]::new()
foreach ($target in $restored.targets.Values) {
    foreach ($entry in $target.GetEnumerator()) {
        if ($entry.Value.type -eq 'package' -and $entry.Value.ContainsKey('runtime')) { [void]$shipped.Add($entry.Key) }
    }
}
if ($shipped.Count -eq 0) { throw 'project.assets.json names no package the program ships.' }
$runtime = (& dotnet msbuild $project -getProperty:BundledNETCoreAppPackageVersion).Trim()
if ($LASTEXITCODE -ne 0 -or -not $runtime) { throw 'The SDK did not name the version of its runtime.' }
$packs = 'Microsoft.NETCore.App.Runtime.win-x64', 'Microsoft.AspNetCore.App.Runtime.win-x64'
foreach ($pack in $packs) { [void]$shipped.Add("$pack/$runtime") }

# What the sources' README.md files name.
$sources = Get-ChildItem $PSScriptRoot -Filter '*-README.md'
$named = [System.Collections.Generic.HashSet[string]]::new()
$expected = [System.Collections.Generic.HashSet[string]]::new()
$urls = @()
# Each file compared with its original, so that none passes unseen for want of an address.
$compared = [System.Collections.Generic.HashSet[string]]::new()
foreach ($readme in $sources) {
    $source = $readme.Name -replace '-README\.md$'
    $text = Get-Content -Raw $readme
    foreach ($match in [regex]::Matches($text, 'https://www\.nuget\.org/packages/([\w.-]+)/(\d[\w.-]*\w)')) {
        [void]$named.Add("$($match.Groups[1].Value)/$($match.Groups[2].Value)")
    }
    [void]$expected.Add("$source-LICENSE")
    foreach ($match in [regex]::Matches($text, '(?m)^- Source URL: (https://\S+?),?(?:\s|$)')) {
        $url = $match.Groups[1].Value
        $file = if ($url -match 'THIRD-PARTY-NOTICES') { "$source-THIRD-PARTY-NOTICES" } else { "$source-LICENSE" }
        [void]$expected.Add($file)
        $urls += @{ Url = $url; File = $file }
    }
}
[void]$expected.Add('dotnet-runtime-THIRD-PARTY-NOTICES')
[void]$expected.Add('dotnet-aspnetcore-THIRD-PARTY-NOTICES')

foreach ($package in $shipped) { if (-not $named.Contains($package)) { $problems.Add("The program ships $package, which no README.md here names.") } }
foreach ($package in $named) { if (-not $shipped.Contains($package)) { $problems.Add("A README.md here names $package, which the program does not ship.") } }

$present = (Get-ChildItem $PSScriptRoot -File | Where-Object Name -match '-(LICENSE|THIRD-PARTY-NOTICES)$').Name
foreach ($file in $expected) { if ($file -notin $present) { $problems.Add("$file is missing.") } }
foreach ($file in $present) { if (-not $expected.Contains($file)) { $problems.Add("$file belongs to no source.") } }

$packages = @($restored.packageFolders.Keys)
function Compare-WithPack([string]$pack, [string]$name, [string]$file) {
    $original = $packages | ForEach-Object { Join-Path $_ "$($pack.ToLowerInvariant())/$runtime" } | Where-Object { Test-Path $_ } |
        ForEach-Object { Get-ChildItem $_ -File } | Where-Object Name -eq $name | Select-Object -First 1
    if (-not $original) { throw "$pack $runtime is not among the NuGet packages. Run installer/build.ps1 first." }
    [void]$compared.Add($file)
    $kept = Join-Path $PSScriptRoot $file
    if ((Test-Path $kept) -and (Get-FileHash $original).Hash -ne (Get-FileHash $kept).Hash) {
        $problems.Add("$file differs from $name of $pack $runtime.")
    }
}
Compare-WithPack $packs[0] 'LICENSE.TXT' 'dotnet-LICENSE'
Compare-WithPack $packs[0] 'THIRD-PARTY-NOTICES.TXT' 'dotnet-runtime-THIRD-PARTY-NOTICES'
Compare-WithPack $packs[1] 'THIRD-PARTY-NOTICES.TXT' 'dotnet-aspnetcore-THIRD-PARTY-NOTICES'

foreach ($entry in $urls) { [void]$compared.Add($entry.File) }
foreach ($file in $expected) { if (-not $compared.Contains($file)) { $problems.Add("$file has no line '- Source URL: https://...' in the README.md of its source.") } }

$fetched = 0
if (-not $Offline) {
    foreach ($entry in $urls) {
        $kept = Join-Path $PSScriptRoot $entry.File
        if (-not (Test-Path $kept)) { continue }
        $answer = Invoke-WebRequest $entry.Url -TimeoutSec 30
        $text = [System.Text.Encoding]::UTF8.GetString($answer.RawContentStream.ToArray())
        $fetched++
        # Git stores the files here with LF line ends, whatever their source uses. An ordinal
        # comparison sees characters without a width, which -cne passes over.
        $local = [System.IO.File]::ReadAllText($kept)
        if (-not [string]::Equals($text.TrimStart([char]0xFEFF).Replace("`r`n", "`n"), $local.Replace("`r`n", "`n"), [StringComparison]::Ordinal)) {
            $problems.Add("$($entry.File) differs from $($entry.Url).")
        }
    }
}

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host "[FAIL] $_" }
    exit 1
}
Write-Host "[OK] $($shipped.Count) packages and $($sources.Count) sources are current$($Offline ? ', without a look at their origins' : ", $fetched files compared with their origins")."
