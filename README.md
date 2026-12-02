# CTE File Organizer — Codex specification pack

Version 1.0 | Complex To Easy | Windows desktop utility

Read AGENTS.md first, then docs in numeric order. This repository now contains an unsigned Windows 11 x64 release candidate: a read-only preview, journaled execution behind explicit confirmation, recovery inspection, history, settings, rules, exclusions, themes and hash-bound repeatable undo. Real crash, clean-machine, signing and publication gates remain open; see docs/05-TESTING.md. In a conflict, safety rules override functional requirements, which override UI preferences. Ask for approval before weakening safety or adding scope.

## Build, test and package

```powershell
dotnet restore CTE.FileOrganizer.sln --locked-mode
dotnet build CTE.FileOrganizer.sln -c Release --no-restore
dotnet test CTE.FileOrganizer.sln -c Release --no-build --no-restore
pwsh -NoProfile -File scripts/publish.ps1
```

The publish script writes an unsigned self-contained ZIP and SHA-256 checksum under `artifacts/`. It
never uploads, signs, installs or launches the app. Tests use synthetic fixtures; never point them at
real user folders. The release gate is documented in `docs/clean-machine-test.md`, with a helper at
`scripts/clean-machine-check.ps1`.

## Documents
- AGENTS.md — mandatory instructions for coding agents
- docs/01-PRD.md — product requirements, features and boundaries
- docs/02-SAFETY.md — file-operation rules and recovery
- docs/03-ARCHITECTURE.md — technology, structure and contracts
- docs/04-UX.md — screens, design and accessibility
- docs/05-TESTING.md — acceptance criteria and release gates
- docs/06-ROADMAP.md — staged implementation and distribution
- CODEX_START.md — initial prompt
