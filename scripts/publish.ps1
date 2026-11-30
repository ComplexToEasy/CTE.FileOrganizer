# Publishes a self-contained Windows x64 build and writes a SHA-256 checksum.
# This script never uploads, signs, installs or launches anything. Review the output before distribution.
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

# Ship the notices with the binaries so a recipient can review them offline.
foreach ($notice in 'THIRD-PARTY-NOTICES.md', 'PRIVACY.md') {
    $source = Join-Path $repository $notice
    if (-not (Test-Path $source)) { throw "Required notice is missing: $source" }
    Copy-Item $source -Destination $publishDirectory -Force
}

$commit = try { (git -C $repository rev-parse HEAD 2>$null).Trim() } catch { 'unknown' }
if ([string]::IsNullOrWhiteSpace($commit)) { $commit = 'unknown' }
$dirty = try { if (git -C $repository status --porcelain 2>$null) { 'yes' } else { 'no' } }
    catch { 'unknown' }
$sdk = (dotnet --version).Trim()
@(
    'CTE File Organizer self-contained build'
    "Configuration: $Configuration"
    "Runtime:       $Runtime"
    "Commit:        $commit"
    "Dirty tree:    $dirty"
    "SDK:           $sdk"
    'Signed:        no'
    'Uploaded:      no'
) | Set-Content -Path (Join-Path $publishDirectory 'BUILD-INFO.txt') -Encoding utf8

$executable = Join-Path $publishDirectory 'CTE.FileOrganizer.App.exe'
if (-not (Test-Path $executable)) { throw "Published executable is missing: $executable" }
if (Test-Path $archive) { Remove-Item $archive -Force }
Compress-Archive -Path (Join-Path $publishDirectory '*') -DestinationPath $archive `
    -CompressionLevel Optimal
$hash = (Get-FileHash $archive -Algorithm SHA256).Hash.ToLowerInvariant()
"$hash  $(Split-Path $archive -Leaf)" | Set-Content -Path $checksumFile -Encoding ascii
$size = (Get-Item $archive).Length

Write-Host "Published: $publishDirectory"
Write-Host "Archive:   $archive ($size bytes)"
Write-Host "SHA-256:   $hash"
Write-Host "Checksum:  $checksumFile"
Write-Host "No upload, signing, installation or launch was performed."
