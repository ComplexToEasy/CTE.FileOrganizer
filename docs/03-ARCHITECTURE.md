# 03 — Technical design

## Stack
C# / .NET 10 LTS, WPF (net10.0-windows), MVVM using CommunityToolkit.Mvvm, Microsoft.Extensions.DependencyInjection, SQLite via Microsoft.Data.Sqlite, System.Text.Json for settings/rules, xUnit for tests. Prefer built-in WPF controls with custom resource dictionaries; use Windows APIs for file identity, Known Folders, no-replace same-volume rename, reparse checks and safe path handling. Verify current compatible package versions, pin them centrally and check licenses before adding dependencies. No EF Core, web API or remote DB required.

## Solution layout
```
CTE.FileOrganizer.sln
src/
  CTE.FileOrganizer.App/            # WPF views, viewmodels, composition root
  CTE.FileOrganizer.Core/           # entities, rules, planner, interfaces
  CTE.FileOrganizer.Application/    # scan, preview, execute, undo use cases
  CTE.FileOrganizer.Infrastructure/ # Windows filesystem, SQLite, JSON, logging
 tests/
  CTE.FileOrganizer.UnitTests/
  CTE.FileOrganizer.IntegrationTests/
  CTE.FileOrganizer.WindowsTests/
```
Dependencies: App -> Application/Core/Infrastructure (composition only); Application -> Core; Infrastructure -> Core and Application contracts as needed; Core -> no platform/UI dependencies. No circular references. Tests use isolated temp fixtures.

## Contracts and data
- FileSnapshot: FullPath, RelativePath, Extension, SizeBytes, LastWriteUtc, Attributes, VolumeId, FileId.
- OrganizationRule: Id, Name, Enabled, Order, Extensions, NameContains, MinBytes?, MaxBytes?, ModifiedFromUtc?, ModifiedToUtc?, DestinationCategory, FolderMode. Age condition normalized to fixed UTC bounds at scan time; use inclusive bounds and validate ranges.
- OrganizationPlan: Id, CreatedUtc, SourceRoot, DestinationRoot, handle-derived source and destination directory identities captured during scan, ConflictPolicy, immutable list of PlannedOperation. Each operation contains snapshot, exact destination, matched rule, inclusion status and reason. Execution rejects plans without both root identities and revalidates them through stable handles.
- Run, Operation, UndoAttempt: persisted journal records and status transitions per safety document.
- AppSettings: schemaVersion, Theme, Recursive, ConflictPolicy, exclusions, rules. Save JSON via temp file and atomic replacement of app-owned settings only; malformed settings produce warning and safe defaults, not lost journal.
- Services: IFileSystem (safe platform capabilities), IPathSafety, IFileScanner, IRuleMatcher, IOrganizationPlanner, IOperationExecutor, IJournal, IUndoService, ISettingsStore, IClock. APIs use CancellationToken and IProgress where applicable. No filesystem mutations in scanner/planner.

## Flow
Select roots -> validate -> scan immutable snapshots and root identities -> evaluate first-match rules -> compute deterministic destinations and conflicts -> review/exclude -> confirm -> acquire execution lease -> open and retain verified source/destination ancestor handles -> verify and hash the stable source handle -> journal pending -> create approved destination folders -> safe no-replace rename -> verify identity and hash -> journal completed -> summary/history -> optional undo. Changing roots, rules, mode or conflict policy invalidates preview; exclusions update reviewed plan. Execution controls locked during batch; close requests cancel safely and wait for current operation finalization. Production wiring remains gated on race/crash tests.

## Persistence
SQLite migrations versioned transactionally. Runs, Operations, UndoAttempts with FK constraints and status indexes; use parameterized SQL. Use UTC ISO timestamps in journal, local formatting in UI. Keep schema migrations additive where possible and preserve data. Avoid destructive migrations; recovery required if migration fails. Logs restricted to local app data; no telemetry. Local settings are not encrypted; do not store secrets. No unnecessary file content caches.

## Build commands (Windows SDK installed)
`dotnet restore --locked-mode` after lock files generated; `dotnet build -c Release --no-restore`; `dotnet test -c Release --no-build`; `dotnet publish src/CTE.FileOrganizer.App -c Release -r win-x64 --self-contained true -o artifacts/win-x64` (portable folder, no trimming). Set EnableWindowsTargeting only if needed for compilation on other OS; WPF runtime tests still require Windows. Validate native SQLite assets in release. Use a Windows CI runner; do not sign or publish automatically.
