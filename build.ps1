# Builds everything and packs the release zip into dist\ (requires the .NET 8 SDK or newer).
param([string]$Version = "1.0.0")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$dist = Join-Path $root "dist"
$stage = Join-Path $dist "GameShelf"

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

function Invoke-DotNet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args -join ' ') failed" }
}

Invoke-DotNet publish "$root\GameShelf.Widget" -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $stage

$plugins = @{
    "GameShelf.Plugin" = @("GameShelfExporter", "GameShelfExporter.dll")
    "SteamSlideshow"   = @("SteamSlideshow_973c4098-563e-4b96-a43b-356ffa3922da", "SteamSlideshow.dll")
}
foreach ($project in $plugins.Keys) {
    $folder, $dll = $plugins[$project]
    Invoke-DotNet build "$root\$project" -c Release -p:DebugType=none
    $target = Join-Path $stage "Extensions\$folder"
    New-Item -ItemType Directory -Force $target | Out-Null
    Copy-Item "$root\$project\bin\Release\$dll", "$root\$project\bin\Release\extension.yaml" $target
}

Copy-Item "$root\LICENSE", "$root\README.md" $stage
Compress-Archive -Path "$stage\*" -DestinationPath "$dist\GameShelf-v$Version.zip"
Get-Item "$dist\GameShelf-v$Version.zip"
