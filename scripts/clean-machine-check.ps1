<#
.SYNOPSIS
Prepares, compares and cleans up a CTE File Organizer clean-machine test.

.DESCRIPTION
This helper is meant to run on a clean Windows 11 x64 VM with no .NET SDK and no network. It only
writes under the WorkRoot you give it, refuses to delete a folder it did not create, and never
launches, signs or uploads anything.

Modes:
  Prepare  Verifies the package checksum and BUILD-INFO, extracts it, creates a synthetic fixture,
           and saves an initial hash snapshot. It does not start the app.
  Compare  Re-hashes the synthetic fixture and reports any path, content or attribute difference
           from the initial snapshot. Use it after a preview or a cancelled confirmation.
  Cleanup  Removes only the WorkRoot created by Prepare (verified by a marker file).

The GUI steps (scan, organize, undo, settings, themes, DPI, keyboard) are manual. See
docs/clean-machine-test.md. This script does not automate them and cannot certify the release.

.PARAMETER Mode
Prepare, Compare or Cleanup. Defaults to Prepare.

.PARAMETER PackagePath
Path to CTE.FileOrganizer-win-x64.zip. Required for Prepare.

.PARAMETER WorkRoot
An isolated folder for this test. It is created by Prepare and must not be a drive root or inside
Windows/Program Files/ProgramData. Do not point it at a real user folder you care about.

.PARAMETER ExpectedSha256
Optional expected archive hash. If omitted, a sibling .sha256 file is read.

.PARAMETER Force
Replace a non-empty WorkRoot during Prepare. The script still only touches WorkRoot.

.EXAMPLE
pwsh -NoProfile -File .\clean-machine-check.ps1 -Mode Prepare `
  -PackagePath .\CTE.FileOrganizer-win-x64.zip `
  -WorkRoot "$env:PUBLIC\Documents\CTE.CleanMachine.2026-12-02"

.EXAMPLE
pwsh -NoProfile -File .\clean-machine-check.ps1 -Mode Compare `
  -WorkRoot "$env:PUBLIC\Documents\CTE.CleanMachine.2026-12-02"

.EXAMPLE
pwsh -NoProfile -File .\clean-machine-check.ps1 -Mode Cleanup `
  -WorkRoot "$env:PUBLIC\Documents\CTE.CleanMachine.2026-12-02"
#>
[CmdletBinding()]
param(
    [ValidateSet('Prepare', 'Compare', 'Cleanup')]
    [string]$Mode = 'Prepare',
    [string]$PackagePath,
    [string]$WorkRoot,
    [string]$ExpectedSha256,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$markerName = '.cte-clean-machine-workroot'

function Stop-Test([string]$message) {
    Write-Host "FAIL: $message" -ForegroundColor Red
    exit 1
}

function Write-Ok([string]$message) { Write-Host "OK:   $message" -ForegroundColor Green }
function Write-Info([string]$message) { Write-Host "INFO: $message" }

function Resolve-SafeWorkRoot([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { Stop-Test 'WorkRoot is required.' }
    $full = [System.IO.Path]::GetFullPath($path).TrimEnd('\')
    if ($full -ieq ([System.IO.Path]::GetPathRoot($full).TrimEnd('\'))) {
        Stop-Test 'WorkRoot must not be a drive root.'
    }
    $blocked = @($env:WINDIR, $env:ProgramFiles, ${env:ProgramFiles(x86)}, $env:ProgramData) |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        ForEach-Object { [System.IO.Path]::GetFullPath($_).TrimEnd('\') }
    foreach ($root in $blocked) {
        if ($full -ieq $root -or $full -ilike "$root\*") {
            Stop-Test "WorkRoot must not be inside a protected system folder: $root"
        }
    }
    return $full
}

function Get-TreeSnapshot([string]$path) {
    if (-not (Test-Path -LiteralPath $path)) { return @() }
    $base = (Resolve-Path -LiteralPath $path).Path
    $items = Get-ChildItem -LiteralPath $base -Recurse -Force -File | ForEach-Object {
        $relative = $_.FullName.Substring($base.Length).TrimStart('\')
        [pscustomobject]@{
            RelativePath = $relative
            Length           = $_.Length
            Sha256           = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            LastWriteUtc     = $_.LastWriteTimeUtc.ToString('o')
            LastWriteUtcTicks = $_.LastWriteTimeUtc.Ticks
            Attributes       = [string]$_.Attributes
        }
    }
    return @($items | Sort-Object RelativePath)
}

function ConvertTo-SnapshotArray($value) {
    return @($value | Where-Object { $null -ne $_ })
}

if ($Mode -eq 'Prepare') {
    if ([string]::IsNullOrWhiteSpace($PackagePath)) { Stop-Test 'PackagePath is required for Prepare.' }
    if (-not (Test-Path -LiteralPath $PackagePath -PathType Leaf)) {
        Stop-Test "Package not found: $PackagePath"
    }
    $work = Resolve-SafeWorkRoot $WorkRoot
    if (Test-Path -LiteralPath $work) {
        $hasContent = [bool](Get-ChildItem -LiteralPath $work -Force | Select-Object -First 1)
        if ($hasContent -and -not $Force) {
            Stop-Test "WorkRoot already exists and is not empty. Use -Force to replace it: $work"
        }
        Remove-Item -LiteralPath $work -Recurse -Force
    }
    New-Item -ItemType Directory -Path $work -Force | Out-Null
    Set-Content -LiteralPath (Join-Path $work $markerName) `
        -Value 'CTE File Organizer clean-machine work root' -Encoding utf8

    try {
        $os = Get-CimInstance Win32_OperatingSystem
        Write-Info "OS: $($os.Caption) version $($os.Version) $($os.OSArchitecture)"
        if ($os.OSArchitecture -notmatch '64') {
            Stop-Test "A 64-bit OS is required; found $($os.OSArchitecture)."
        }
        if ($os.Caption -notmatch 'Windows 11') {
            Write-Info 'WARNING: the OS is not reported as Windows 11. Record the actual OS; this is not a Windows 11 gate.'
        }
    } catch {
        Write-Info "Could not query Win32_OperatingSystem: $($_.Exception.Message)"
        if (-not [Environment]::Is64BitOperatingSystem) {
            Stop-Test 'A 64-bit OS is required.'
        }
        Write-Info "OS (fallback): $([System.Environment]::OSVersion)"
    }

    $expected = $ExpectedSha256
    if ([string]::IsNullOrWhiteSpace($expected)) {
        $shaFile = [System.IO.Path]::ChangeExtension($PackagePath, '.sha256')
        if (Test-Path -LiteralPath $shaFile) {
            $expected = ((Get-Content -LiteralPath $shaFile -TotalCount 1) -split '\s+')[0]
        }
    }
    if ([string]::IsNullOrWhiteSpace($expected)) {
        Stop-Test 'No expected SHA-256. Pass -ExpectedSha256 or put a .sha256 file next to the package.'
    }
    $actual = (Get-FileHash -LiteralPath $PackagePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -ne $expected.Trim().ToLowerInvariant()) {
        Stop-Test "Checksum mismatch. Expected $expected, got $actual."
    }
    Write-Ok "Package SHA-256 matches: $actual"
    Write-Info "Package size: $((Get-Item -LiteralPath $PackagePath).Length) bytes"

    $app = Join-Path $work 'app'
    Expand-Archive -LiteralPath $PackagePath -DestinationPath $app
    foreach ($required in 'CTE.FileOrganizer.App.exe', 'BUILD-INFO.txt', 'PRIVACY.md',
        'THIRD-PARTY-NOTICES.md') {
        if (-not (Test-Path -LiteralPath (Join-Path $app $required))) {
            Stop-Test "Extracted package is missing $required."
        }
    }
    $pdb = @(Get-ChildItem -LiteralPath $app -Recurse -File -Filter *.pdb)
    if ($pdb.Count -gt 0) { Stop-Test "Extracted package contains $($pdb.Count) PDB file(s)." }
    $buildInfo = Get-Content -LiteralPath (Join-Path $app 'BUILD-INFO.txt') -Raw
    foreach ($needle in 'Signed:        no', 'Uploaded:      no') {
        if ($buildInfo -notmatch [regex]::Escape($needle)) {
            Stop-Test "BUILD-INFO.txt is missing the expected line: $needle"
        }
    }
    $fileCount = @(Get-ChildItem -LiteralPath $app -Recurse -File).Count
    Write-Ok "Extracted $fileCount files; no PDBs; notices and BUILD-INFO present."

    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($dotnet) {
        Write-Info "dotnet is present at $($dotnet.Source). A strict clean-machine run should have no .NET SDK; record this."
    } else {
        Write-Ok 'No dotnet on PATH; the package must use its bundled runtime.'
    }

    $fixture = Join-Path $work 'fixture'
    $source = Join-Path $fixture 'source'
    $organized = Join-Path $fixture 'organized'
    New-Item -ItemType Directory -Path $source, $organized -Force | Out-Null
    $files = [ordered]@{
        'photo.JPG'   = 'synthetic image bytes'
        'notes.txt'   = 'synthetic notes'
        'song.mp3'    = 'synthetic audio'
        'archive.zip' = 'synthetic archive'
        'unknown.xyz' = 'synthetic unknown extension'
    }
    foreach ($name in $files.Keys) {
        Set-Content -LiteralPath (Join-Path $source $name) -Value $files[$name] -Encoding utf8 -NoNewline
    }
    $hidden = Join-Path $source 'hidden.txt'
    Set-Content -LiteralPath $hidden -Value 'synthetic hidden file' -Encoding utf8 -NoNewline
    (Get-Item -LiteralPath $hidden -Force).Attributes = [System.IO.FileAttributes]::Hidden

    $snapshotPath = Join-Path $work 'snapshot-initial.json'
    [pscustomobject]@{
        CapturedUtc = (Get-Date).ToUniversalTime().ToString('o')
        Source      = @(Get-TreeSnapshot $source)
        Organized   = @(Get-TreeSnapshot $organized)
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath $snapshotPath -Encoding utf8
    Write-Ok "Synthetic fixture created and initial snapshot saved."

    Write-Host ''
    Write-Host 'NEXT STEPS' -ForegroundColor Cyan
    Write-Host "1. Launch:     $(Join-Path $app 'CTE.FileOrganizer.App.exe')"
    Write-Host "2. Source:     $source"
    Write-Host "3. Destination:$organized"
    Write-Host '4. Follow docs/clean-machine-test.md for the manual matrix.'
    Write-Host '5. After the preview/cancel checks, compare the fixture:'
    Write-Host "   pwsh -NoProfile -File .\clean-machine-check.ps1 -Mode Compare -WorkRoot `"$work`""
    Write-Host '6. When finished, remove only this synthetic folder:'
    Write-Host "   pwsh -NoProfile -File .\clean-machine-check.ps1 -Mode Cleanup -WorkRoot `"$work`""
    exit 0
}

if ($Mode -eq 'Compare') {
    $work = Resolve-SafeWorkRoot $WorkRoot
    if (-not (Test-Path -LiteralPath $work)) { Stop-Test "WorkRoot not found: $work" }
    if (-not (Test-Path -LiteralPath (Join-Path $work $markerName))) {
        Stop-Test 'Marker missing; refusing to compare a folder this script did not create.'
    }
    $initialPath = Join-Path $work 'snapshot-initial.json'
    if (-not (Test-Path -LiteralPath $initialPath)) {
        Stop-Test 'snapshot-initial.json is missing. Run Prepare first.'
    }
    $initial = Get-Content -LiteralPath $initialPath -Raw | ConvertFrom-Json
    $source = Join-Path $work 'fixture\source'
    $organized = Join-Path $work 'fixture\organized'
    $currentSource = @(Get-TreeSnapshot $source)
    $currentOrganized = @(Get-TreeSnapshot $organized)

    $differences = 0
    $warnings = 0
    foreach ($tree in @(
        @{ Name = 'Source'; Before = @(ConvertTo-SnapshotArray $initial.Source); After = $currentSource },
        @{ Name = 'Organized'; Before = @(ConvertTo-SnapshotArray $initial.Organized); After = $currentOrganized }
    )) {
        $beforeMap = @{}
        foreach ($entry in $tree.Before) { $beforeMap[$entry.RelativePath] = $entry }
        $afterMap = @{}
        foreach ($entry in $tree.After) { $afterMap[$entry.RelativePath] = $entry }

        foreach ($path in @($beforeMap.Keys | Sort-Object)) {
            if (-not $afterMap.ContainsKey($path)) {
                Write-Host "CHANGED [$($tree.Name)] removed: $path" -ForegroundColor Yellow
                $differences++
                continue
            }
            $before = $beforeMap[$path]
            $after = $afterMap[$path]
            if ($before.Length -ne $after.Length -or $before.Sha256 -ne $after.Sha256) {
                Write-Host "CHANGED [$($tree.Name)] content: $path" -ForegroundColor Yellow
                $differences++
            } elseif ($before.Attributes -ne $after.Attributes) {
                Write-Host "CHANGED [$($tree.Name)] attributes: $path ($($before.Attributes) -> $($after.Attributes))" -ForegroundColor Yellow
                $differences++
            }
            # ConvertFrom-Json may turn an ISO string into a DateTime, so compare raw ticks.
            if ([long]$before.LastWriteUtcTicks -ne [long]$after.LastWriteUtcTicks) {
                Write-Host "WARN    [$($tree.Name)] timestamp moved: $path" -ForegroundColor DarkYellow
                $warnings++
            }
        }
        foreach ($path in @($afterMap.Keys | Sort-Object)) {
            if (-not $beforeMap.ContainsKey($path)) {
                Write-Host "CHANGED [$($tree.Name)] added: $path" -ForegroundColor Yellow
                $differences++
            }
        }
    }

    [pscustomobject]@{
        CapturedUtc = (Get-Date).ToUniversalTime().ToString('o')
        Source      = $currentSource
        Organized   = $currentOrganized
    } | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath (Join-Path $work 'snapshot-current.json') -Encoding utf8

    if ($differences -eq 0) {
        Write-Ok "Fixture matches the initial snapshot (paths, content, attributes). Warnings: $warnings."
        exit 0
    }
    Stop-Test "$differences difference(s) found. Review snapshot-initial.json and snapshot-current.json."
}

if ($Mode -eq 'Cleanup') {
    $work = Resolve-SafeWorkRoot $WorkRoot
    if (-not (Test-Path -LiteralPath $work)) { Write-Ok 'WorkRoot does not exist; nothing to remove.'; exit 0 }
    if (-not (Test-Path -LiteralPath (Join-Path $work $markerName))) {
        Stop-Test 'Marker missing; refusing to delete a folder this script did not create.'
    }
    Remove-Item -LiteralPath $work -Recurse -Force
    Write-Ok "Removed the synthetic work root: $work"
    exit 0
}
