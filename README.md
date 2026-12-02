# CTE File Organizer

Organize cluttered Windows folders with a transparent preview, ordered rules, and journaled
moves that can be undone.

**Download the latest release**:
<https://github.com/ComplexToEasy/CTE.FileOrganizer/releases/latest>

> **Status: unsigned beta.** Windows 11 x64 only. The build is not code-signed, and the real
> process-kill, power-loss, disk-full, clean-machine and multi-process release gates are still
> open. Undo is best effort, not a backup. See [Known limitations](#known-limitations) and
> [`docs/05-TESTING.md`](docs/05-TESTING.md) before you move important files.

## What it does

- **Read-only preview.** Scan a folder, see the matched category, destination, size and reason,
  and exclude rows before anything moves. Scanning never changes a file.
- **Ordered rules.** Built-in categories for images, video, audio, documents, archives,
  installers and code, plus custom rules by extension, name, size and modified date. First
  enabled match wins.
- **Safe execution.** Moving requires a reviewed plan and a separate confirmation. Moves are
  sequential, same-volume, no-replace, and journaled before they happen. The app never
  overwrites or deletes a file and never follows reparse points.
- **Undo and recovery.** A completed run can be reversed in reverse order using the journal.
  Undo is hash-bound, refuses an occupied original path, and reports a partial result instead
  of guessing. An unfinished run is shown for manual inspection on the next launch.
- **Local history.** Inspect past runs and per-file outcomes, and export a CSV only when you ask.
- **Local-only settings.** Rules, exclusions, theme, layout and conflict policy are stored in
  your own app-data folder.

## Safety model

- Dry-run is the default. A scan or preview never mutates user files.
- Every execution needs a reviewed plan and explicit confirmation; Cancel is focused by default.
- No overwrite, no delete, no cross-volume move, no copy/delete fallback.
- Reparse points, hard links, protected roots, network paths, device paths and cloud-sync roots
  are rejected or skipped.
- The app never requests elevation and never executes a file it organizes.
- No account, telemetry, advertising, auto-updater or runtime network request.

These rules reduce risk; they are not a substitute for a backup.

## Download and verify

1. Open the [latest release](https://github.com/ComplexToEasy/CTE.FileOrganizer/releases/latest).
2. Download `CTE.FileOrganizer-win-x64.zip` and its `.sha256` checksum.
3. Verify the archive before extracting:

   ```powershell
   Get-FileHash .\CTE.FileOrganizer-win-x64.zip -Algorithm SHA256
   Get-Content .\CTE.FileOrganizer-win-x64.sha256
   ```

4. Extract the ZIP to a folder you control and run `CTE.FileOrganizer.App.exe`.

The build is unsigned, so Windows may show a SmartScreen or publisher prompt. **Do not disable
security protections.** Verify the checksum and the publisher instead, and read the release
notes for the exact version and known limitations.

## Requirements

| Item | Requirement |
|---|---|
| OS | Windows 11 x64 |
| Runtime | None; the package is self-contained (.NET 10) |
| Disk | Local fixed NTFS volume; source and destination must be on the same volume |
| Account | Standard user; no administrator rights |
| Network | Not required, and the app makes no network requests |

Windows 10, ARM, network shares, removable media, cloud-sync folders and other filesystems are
not supported in v1.

## Build from source

Requires the .NET 10 SDK on Windows.

```powershell
dotnet restore CTE.FileOrganizer.sln --locked-mode
dotnet build CTE.FileOrganizer.sln -c Release --no-restore
dotnet test CTE.FileOrganizer.sln -c Release --no-build --no-restore
pwsh -NoProfile -File scripts/publish.ps1
```

The publish script writes an unsigned self-contained ZIP and SHA-256 checksum under
`artifacts/`. It never uploads, signs, installs or launches the app.

Tests use synthetic fixtures in isolated temporary folders. Never point them at real user
folders.

## Documentation

- [`docs/01-PRD.md`](docs/01-PRD.md) - product requirements and boundaries
- [`docs/02-SAFETY.md`](docs/02-SAFETY.md) - file-operation and recovery rules
- [`docs/03-ARCHITECTURE.md`](docs/03-ARCHITECTURE.md) - technology and contracts
- [`docs/04-UX.md`](docs/04-UX.md) - screens, accessibility and themes
- [`docs/05-TESTING.md`](docs/05-TESTING.md) - acceptance criteria and release-gate status
- [`docs/06-ROADMAP.md`](docs/06-ROADMAP.md) - phases and distribution
- [`docs/clean-machine-test.md`](docs/clean-machine-test.md) - the open Windows 11 gate
- [`docs/RELEASING.md`](docs/RELEASING.md) - how a release is built and published
- [`CHANGELOG.md`](CHANGELOG.md) and [`IMPLEMENTATION_STATUS.md`](IMPLEMENTATION_STATUS.md) -
  what changed and what is verified

## Known limitations

- **Unsigned beta.** Expect a SmartScreen or publisher prompt. There is no code-signing
  certificate yet.
- **Not fully certified.** Automated tests pass on the development host, but a real process
  kill, power loss, disk-full journal write, true two-process race and a Windows 11
  clean-machine run have not been performed. See the gate table in `docs/05-TESTING.md`.
- **Windows 11 x64 only.** Same-volume local NTFS moves only.
- **Undo is best effort.** It never overwrites, so an occupied original path is skipped. It
  cannot restore a file whose content changed after the move.
- **No auto-update.** Download a new release manually.
- **English UI** in this beta.

## Privacy

The app has no account, telemetry, advertising or network request. Preferences and the operation
journal stay under `%LOCALAPPDATA%\ComplexToEasy\CTEFileOrganizer`. The journal stores paths,
metadata and errors, not file contents. CSV export is opt-in and contains full paths, so treat it
as personal data. See [`PRIVACY.md`](PRIVACY.md).

## Security

Please report vulnerabilities privately; see [`SECURITY.md`](SECURITY.md). Do not include real
personal file paths or file contents in a public issue.

## License

MIT. See [`LICENSE`](LICENSE). Third-party components and their licenses are listed in
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md).
