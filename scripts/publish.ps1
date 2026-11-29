# Publishes a self-contained Windows x64 build and writes a SHA-256 checksum.
# This script never uploads, signs or installs anything. Review the output before distribution.
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$OutputRoot = (Join-Path $PSScriptRoot '..\artifacts')
)

$ErrorActionPreference = 'Stop'
$repository = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$project = Join-Path $repository 'src\CTE.FileOrganizer.App\CTE.FileOrganizer.App.csproj'
$publishDirectory = Join-Path $OutputRoot "publish\$Runtime"
$archive = Join-Path $OutputRoot "CTE.FileOrganizer-$Runtime.zip"
$checksumFile = Join-Path $OutputRoot "CTE.FileOrganizer-$Runtime.sha256"

if (-not (Test-Path $project)) { throw "App project not found: $project" }
if (Test-Path $publishDirectory) { Remove-Item $publishDirectory -Recurse -Force }
New-Item -ItemType Directory -Path $publishDirectory -Force | Out-Null

dotnet publish $project -c $Configuration -r $Runtime --self-contained true `
    -p:PublishReadyToRun=false -p:DebugType=None -p:DebugSymbols=false `
    -o $publishDirectory
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }

if (Test-Path $archive) { Remove-Item $archive -Force }
Compress-Archive -Path (Join-Path $publishDirectory '*') -DestinationPath $archive `
    -CompressionLevel Optimal
$hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $archive -Leaf)" | Set-Content -Path $checksumFile -Encoding ascii

$executable = Join-Path $publishDirectory 'CTE.FileOrganizer.App.exe'
if (-not (Test-Path $executable)) { throw "Published executable is missing: $executable" }
$size = (Get-Item $archive).Length

Write-Host "Published: $publishDirectory"
Write-Host "Archive:   $archive ($size bytes)"
Write-Host "SHA-256:   $hash"
Write-Host "Checksum:  $checksumFile"
Write-Host "No upload, signing or installation was performed."
