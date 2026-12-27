# Builds FileOrganizer.exe for a release: one file for 64-bit Windows, with .NET and the picture model inside.
# Needs the Visual Studio Build Tools, for the Visual C++ files that Microsoft lets apps ship.
param([string]$Output = (Join-Path $PSScriptRoot '..\artifacts\release'))
$ErrorActionPreference = 'Stop'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$root = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
& (Join-Path $PSScriptRoot 'get-model.ps1')

$runtime = Get-Item "$env:ProgramFiles\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\x64\Microsoft.VC14*.CRT",
    "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\x64\Microsoft.VC14*.CRT" -ErrorAction SilentlyContinue |
    Sort-Object { [version](Get-Item (Join-Path $_ 'vcruntime140.dll')).VersionInfo.FileVersionRaw } | Select-Object -Last 1
if (-not $runtime) { throw 'The Visual C++ files are missing. Install the Visual Studio Build Tools with the C++ workload.' }

$build = Join-Path $root 'artifacts\publish'
if (Test-Path $build) { Remove-Item $build -Recurse -Force }
# Everything is unpacked to a temporary folder on the first start, because the model has to be a normal file.
# PathMap and DebugType keep folder names from this PC out of the exe.
dotnet publish (Join-Path $root 'src\App') -c Release -r win-x64 --self-contained --artifacts-path $build `
    -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none -p:DebugSymbols=false -p:SatelliteResourceLanguages=en "-p:PathMap=$root=/" "-p:VcRuntimeFolder=$($runtime.FullName)"
if ($LASTEXITCODE -ne 0) { throw 'The build failed.' }

# Stop if anything inside needs a Visual C++ file that isn't inside too. It would work here, but not on every PC.
$inside = Get-ChildItem (Join-Path $build 'bin\FileOrganizer.App\release_win-x64') -Recurse -Filter *.dll
$missing = foreach ($dll in $inside) {
    $text = [Text.Encoding]::ASCII.GetString([IO.File]::ReadAllBytes($dll.FullName))
    [regex]::Matches($text, '(?i)\b(msvcp|vcruntime|concrt|vcomp|vccorlib)140(_[a-z0-9_]+)?\.dll') | ForEach-Object { $_.Value.ToLower() } |
        Sort-Object -Unique | Where-Object { $inside.Name -notcontains $_ } | ForEach-Object { "$($dll.Name) needs $_" }
}
if ($missing) { throw "Files are missing from the exe: $($missing -join ', ')" }

$made = @(Get-ChildItem (Join-Path $build 'publish') -Recurse -File | Where-Object Extension -ne '.pdb') # Skia adds debug files that aren't needed
$exe = $made | Where-Object Name -eq 'FileOrganizer.App.exe'
if (-not $exe -or $made.Count -ne 1) { throw "Expected one exe, but got: $($made.Name -join ', ')" }
New-Item -ItemType Directory -Force $Output | Out-Null
$target = Join-Path $Output 'FileOrganizer.exe'
Copy-Item $exe.FullName $target -Force
$hash = (Get-FileHash $target -Algorithm SHA256).Hash.ToLower()
"$target, $([math]::Round((Get-Item $target).Length / 1MB)) MB, SHA-256 $hash"
