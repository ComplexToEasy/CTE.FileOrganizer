# Clean-machine acceptance test (Windows 11 x64)

This is the release gate the developer host cannot satisfy. Run it on a fresh Windows 11 x64 VM with a
standard user account, no .NET SDK, no developer tools and no network. Record every step; a developer
machine run does **not** pass this gate.

The helper `scripts/clean-machine-check.ps1` only verifies the package, extracts it, creates a
synthetic fixture, and hashes that fixture. It never launches the app, moves your files, signs,
uploads or deletes anything outside its own work root. The GUI steps below are manual.

## What this test proves, and what it does not

- Proves the self-contained package starts and works without an installed .NET runtime or network.
- Proves preview and a cancelled confirmation leave the synthetic files untouched.
- Proves organize and undo work on synthetic NTFS files and report honestly.
- Does **not** prove real process-kill, power-loss, disk-full or multi-process behavior.
- Does **not** prove code signing. The package is unsigned and may show SmartScreen; never tell a
  tester to disable security protections.

## 1. VM requirements

| Item | Requirement |
|---|---|
| OS | Windows 11 x64, fully updated, NTFS system volume |
| Account | Standard user, **not** administrator; do not elevate the app |
| Network | Disabled for the whole test |
| .NET | No .NET SDK installed. If a runtime happens to exist, record it; the app must not need it |
| Data | Only the synthetic fixture created below. Never point the app at real Documents/Desktop/Downloads |

## 2. Stage the files

Copy these into one folder on the VM (for example `C:\Users\Public\Documents\CTE.CleanMachine`):

- `CTE.FileOrganizer-win-x64.zip`
- `CTE.FileOrganizer-win-x64.sha256`
- `clean-machine-check.ps1` (from `scripts/`)
- this document (optional, for reference)

Do not unzip by hand; the script verifies the checksum first.

## 3. Record the baseline

Run in PowerShell and paste the output into your evidence file:

```powershell
winver
Get-CimInstance Win32_OperatingSystem | Select-Object Caption, Version, OSArchitecture
$PSVersionTable.PSVersion
Get-Command dotnet -ErrorAction SilentlyContinue | Select-Object Source
```

Expected: Windows 11 x64, PowerShell 7 (or Windows PowerShell 5.1), and no `dotnet` source. If
`dotnet` exists, record its version; the test must still pass without it being used.

## 4. Prepare the package and fixture

```powershell
$work = "$env:PUBLIC\Documents\CTE.CleanMachine.$(Get-Date -Format yyyyMMdd-HHmm)"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clean-machine-check.ps1 `
  -Mode Prepare -PackagePath .\CTE.FileOrganizer-win-x64.zip -WorkRoot $work
```

`pwsh` also works if PowerShell 7 is installed, but a clean Windows 11 VM ships with Windows
PowerShell 5.1, which is sufficient.

Expected:

- `Package SHA-256 matches`
- `Extracted ... files; no PDBs; notices and BUILD-INFO present.`
- `No dotnet on PATH` (or a recorded warning)
- `Synthetic fixture created and initial snapshot saved.`

The script prints the app path, source and destination. Keep `$work` for later steps.

## 5. Launch, first-run behavior, and preview (manual)

Launch the printed `app\CTE.FileOrganizer.App.exe`.

| # | Action | Expected |
|---|---|---|
| 5.1 | Wait for the main window | It renders without a missing-runtime or download prompt. |
| 5.2 | Check **Organize** before scanning | Disabled. No files change. |
| 5.3 | Choose the printed `fixture\source` as source and `fixture\organized` as destination; click **Check folders**, then **Scan & Preview** | Rows appear for known extensions; `unknown.xyz` and `hidden.txt` are not organized. No error dialog. |
| 5.4 | Read the preview counts | Included count/bytes match the ready rows; the hidden file is excluded. |
| 5.5 | Close the app **without** organizing | Process exits cleanly. |

Then verify the fixture is byte-identical:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clean-machine-check.ps1 `
  -Mode Compare -WorkRoot $work
```

Expected: `Fixture matches the initial snapshot (paths, content, attributes).` Any difference is a
release blocker — stop and record it.

## 6. Confirmation Cancel (manual)

1. Relaunch the app, scan the same roots, click **Organize files**.
2. Confirm the dialog shows the exact source and destination, included count/bytes and policy.
3. Click **Cancel** (it has focus by default). No file moves.
4. Close the app and run `-Mode Compare` again.

Expected: identical to the initial snapshot.

## 7. Organize and verify (manual)

1. Relaunch, scan, click **Organize files**, read the confirmation and confirm with **Organize files**.
2. Observe progress and the final report. It must show exact moved/skipped/failed counts and must not
   claim success when something was skipped or uncertain.

Expected on disk:

- `fixture\source` no longer contains the organized known-extension files.
- `fixture\organized\Images` (and the other categories) contain them.
- `unknown.xyz` and `hidden.txt` remain in `source`.
- Open **History**: the run is listed with its real counts and status.

Record the report text verbatim.

## 8. Undo and verify (manual)

1. In **History**, select the completed run and click **Undo selected run?**.
2. Read the confirmation and confirm with **Undo run**.
3. Observe the report: moved-back/skipped/failed counts.

Expected:

- Organized files return to `fixture\source`.
- `fixture\organized` is empty again.
- `unknown.xyz` and `hidden.txt` were never moved.
- History shows the undo run linked to the original.

Run `-Mode Compare`. Expected: identical to the initial snapshot.

### 8a. Partial undo with an occupied path

1. Organize a fresh run (**Scan & Preview**, **Organize files**, confirm). The known files leave
   `fixture\source`.
2. Now create a new file at an original path, for example `fixture\source\photo.JPG`, containing
   different text. This re-occupies the path while the organized copy is still at the destination.
3. Undo the run (**History** → **Undo selected run?** → **Undo run**).
4. The occupied path must be **skipped**, the new file must be preserved, and the report must not
   claim it was overwritten. The other files return.

Record what was skipped and what remains.

## 9. Settings, About, reset and save (manual)

1. Open **Settings**. Note the preferences, journal and lease paths; do not change them here.
2. Change only the theme, click **Cancel**, reopen Settings: the theme is unchanged.
3. Change only the theme, click **Save**. The preview (if any) is not invalidated by a theme-only change.
4. Change a scan-affecting option (recursive/layout/conflict policy) and save: an existing preview is
   invalidated with a clear message.
5. Use **Reset** and confirm. Expected: built-in rules and empty exclusions are restored; the theme
   and scan defaults return to safe defaults. **History must still show previous runs** because the
   reset never opens or deletes the journal.
6. Open **About**: version, privacy summary, undo/recovery limits, unsigned-build warning and
   third-party notice summary are present.

## 10. Themes, DPI, keyboard and screen reader (manual)

| # | Action | Expected |
|---|---|---|
| 10.1 | Switch System / Light / Dark | All windows update and remain readable. |
| 10.2 | Set display scaling to 100%, 150%, 200% and reopen the windows | No clipped primary action, count, path or warning. |
| 10.3 | Navigate with Tab/Shift+Tab, Enter, Space and arrow keys only | Every action is reachable; focus is visible; Cancel is safe. |
| 10.4 | Enable Narrator and move through the main window and dialogs | Controls have usable names; destructive/confirmed actions are announced. |

## 11. Corrupt settings fallback (manual)

1. Close the app. Copy `%LOCALAPPDATA%\ComplexToEasy\CTEFileOrganizer\settings.json` aside.
2. Replace it with invalid JSON (for example `{ not json`).
3. Relaunch. Expected: a warning, safe defaults, and **History still lists previous runs**.
4. Restore the copied settings file.

## 12. Package contents and notices

Confirm from the prepared work root:

```powershell
Get-Content "$work\app\BUILD-INFO.txt"
Get-ChildItem "$work\app" -Filter *.md | Select-Object Name
(Get-ChildItem "$work\app" -Recurse -File).Count
```

Expected: `Signed: no`, `Uploaded: no`, a recorded commit, `PRIVACY.md`,
`THIRD-PARTY-NOTICES.md`, and the file count printed by Prepare.

## 13. Clean up

Only after recording all evidence:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\clean-machine-check.ps1 `
  -Mode Cleanup -WorkRoot $work
```

This removes only the marked synthetic work root. It never touches real user folders.

## Results record

Copy this table into your release evidence and fill it in.

| Check | Expected | Observed | Pass/Fail | Evidence |
|---|---|---|---|---|
| Package SHA-256 | matches `.sha256` | | | |
| No SDK needed | app launches offline | | | |
| Organize disabled before preview | disabled | | | |
| Preview read-only | Compare identical | | | |
| Confirmation Cancel | Compare identical | | | |
| Organize | files move, counts honest | | | |
| Undo | files return, Compare identical | | | |
| Partial undo / occupied path | skip, no overwrite | | | |
| Settings cancel/save/reset | correct, History preserved | | | |
| About | notices and limits shown | | | |
| Themes | all three readable | | | |
| DPI 100/150/200% | no clipped action | | | |
| Keyboard only | all actions reachable | | | |
| Narrator | usable names | | | |
| Corrupt settings | safe fallback, History kept | | | |
| Package contents | notices, no PDBs, checksum | | | |

## If something fails

1. Stop. Do not retry a destructive step and do not delete files by hand.
2. Capture the window, the exact report text, `snapshot-initial.json` and `snapshot-current.json`.
3. Run `-Mode Cleanup` only for the synthetic work root.
4. Record the failure as a release blocker. Do not mark the gate passed from a developer machine or
   from an unobserved run.
