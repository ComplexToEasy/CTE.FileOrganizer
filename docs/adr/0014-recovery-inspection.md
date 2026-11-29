# ADR 0014 — Read-only recovery inspection window

Status: accepted; inspection never retries, moves, deletes or undoes anything.

## Context

`01-PRD.md` FR-12 requires the app to detect an unfinished journal on launch and offer inspection
without automatic moves. Startup already runs a lease-guarded, evidence-based reconciliation that
marks unresolved operations `Ambiguous` and their runs `RecoveryRequired`, but the only surface was
a banner message. Users could see history, but not focus on the runs that actually need attention.

## Decision

1. `RecoveryInspection` (Application) maps a `JournalRun` and its operations to immutable view
   records. It orders operations by journal sequence, counts unresolved (`Pending` + `Ambiguous`),
   recovered and not-executed operations, and produces plain-language status text. It reads journal
   records only.
2. A run needs attention when it is `Running`, `RecoveryRequired`, or still has unresolved
   operations. A `Reconciled` run with no unresolved operation is not shown.
3. `RecoveryWindow` lists `GetUnfinishedRunsAsync` results, the only runs that can still need
   recovery review. Selecting a run shows its recorded operations, paths, matched rule, update time
   and journal note.
4. The window is strictly read-only. There is no retry, reconcile, move, delete or undo action, and
   it does not invoke `JournalReconciliationService` or any filesystem inspection. `Refresh` re-reads
   the journal only.
5. The main window exposes a `Recovery…` button. When startup recovery reports manual inspection
   required, the notice now points to that window and repeats that no files will be moved.
6. The window never opens user files or folders. Paths are displayed as journal text for manual
   resolution outside the app.

## Consequences

- Unresolved operations are discoverable without re-running reconciliation or touching files.
- Because the view is derived from persisted journal state, it cannot show evidence that was never
  recorded; `Ambiguous` rows rely on the journal note written during reconciliation.
- The view model and window are not covered by automated UI tests. The pure mapping and status text
  are unit-tested.
- Execution and undo remain disabled.
