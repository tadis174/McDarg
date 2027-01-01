# Builds McDarg's installer for Windows: publishes the program for 64-bit Windows as one
# file that carries the .NET runtime, and compiles McDarg.iss beside this script with
# Inno Setup 7. The installer lands in artifacts\installer.

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\McDarg\McDarg.csproj'
$published = Join-Path $root 'artifacts\publish\win-x64'
$output = Join-Path $root 'artifacts\installer'

$version = (dotnet msbuild $project -getProperty:Version).Trim()
if ($LASTEXITCODE -ne 0) { throw 'The version could not be read from the project.' }

if (Test-Path $published) { Remove-Item -Recurse -Force $published }
dotnet publish $project --configuration Release --runtime win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:DebugType=none --output $published
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

# Inno Setup 7 as winget installs it for the user alone, unless ISCC.exe is on the path.
$iscc = Get-Command ISCC.exe -ErrorAction SilentlyContinue
$compiler = if ($iscc) { $iscc.Source } else { Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 7\ISCC.exe' }
if (-not (Test-Path $compiler)) { throw "Inno Setup 7 is missing: $compiler" }

& $compiler "/DAppVersion=$version" "/DProgramFolder=$published" "/DRepositoryFolder=$root" "/DOutputFolder=$output" (Join-Path $PSScriptRoot 'McDarg.iss')
if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed.' }
