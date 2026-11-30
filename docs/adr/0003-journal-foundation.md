# ADR 0003 — Durable journal foundation

Status: accepted (Phase 2); execution is now enabled behind confirmation (ADR 0017) and extended by ADR 0004 for the execution lease
and startup reconciliation.

## Context

`02-SAFETY.md` requires a durable record before any filesystem mutation, explicit state
transitions, fail-closed behavior when the journal is unavailable, and startup reconciliation of
unresolved operations. The guarded mover exists, but it has no application caller and no journal.

SQLite is already the chosen journal store. The first Phase 2 increment therefore adds the store and
its contracts without wiring a mover, executor, recovery service or UI action.

## Decision

1. Journal models and legal transitions live in `Core` and are platform independent.
2. `Application` exposes `IOperationJournal`. A write failure or unverifiable read-back raises
   `JournalUnavailableException`; callers must stop before mutating files.
3. `Infrastructure` provides `SqliteJournal`:
   - Schema version 1 is created transactionally and recorded in `PRAGMA user_version`.
   - Every write runs in its own transaction and is read back after commit.
   - Connections use `synchronous=FULL`, `foreign_keys=ON`, a busy timeout and WAL mode.
   - A newer or incomplete schema is rejected rather than guessed.
   - Operations receive a monotonically increasing per-run sequence under the journal lock.
4. An operation is appended as `Pending` before a move. It may become `Completed`, `Skipped`,
   `Failed`, `NotExecuted`, `RecoveredCompleted` or `Ambiguous`. Only pending operations may
   transition, so a terminal record cannot be rewritten as a different outcome.
5. `Completed` requires a 64-character hexadecimal SHA-256 value. A run may finish normally only
   when it has no pending operations; unresolved work forces `RecoveryRequired`.
6. `GetPendingOperationsAsync` returns unresolved records for a future read-only reconciliation
   service. This increment performs no reconciliation and moves no files.
7. The default database path is app-owned under `%LOCALAPPDATA%/ComplexToEasy/CTEFileOrganizer/`.

## Consequences

- Execution now has a production caller in the WPF shell (ADR 0017), enabled only after a reviewed
  plan and an explicit confirmation.
- `IJournalHistoryReader` now provides read-only run summaries for the local history window; it
  does not change records.
- History CSV export is opt-in and only writes a new file (`FileMode.CreateNew`); it never
  overwrites and does not modify the journal. Undo and execution UI remain unimplemented.
- The journal is tested against isolated temporary databases, not against the final Windows
  installation path or a crash-injected process.
- A future executor must persist `Pending`, perform the guarded move, verify the result, then
  persist the outcome. It must never treat a journal failure as permission to continue.
- SQLite and the filesystem do not share an atomic transaction. Pending records therefore remain
  the source of truth for recovery, and an uncertain outcome must stop the batch.
