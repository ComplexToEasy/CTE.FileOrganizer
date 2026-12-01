# ADR 0004 — Execution lease and read-only startup reconciliation

Status: accepted (Phase 2, execution still disabled)

## Context

`02-SAFETY.md` requires that only one execution or undo runs at a time (a named mutex scoped to
the user and app) and that pending journal operations are reconciled on startup by inspecting both
paths. ADR 0003 added the durable journal but left both requirements unimplemented. Nothing may
move during reconciliation, and an uncertain result must never be recorded as success.

## Decision

1. `Application` defines `IExecutionLease` and `IExecutionLeaseProvider`. Acquiring returns `null`
   when a lease cannot be taken; callers must stop rather than continue without one.
2. `WindowsExecutionLeaseProvider` combines two independent guards:
   - a user-scoped named mutex (`Local\CTE.FileOrganizer.Execution.<user hash>`), and
   - an app-owned lock file opened with `FileShare.None` next to the journal.
   Either guard failing returns `null`. Both are released by the operating system when the process
   exits, including a crash, so no stale-state or timeout heuristic is used. The lock file also
   covers a mutex's same-thread reentrancy and separate terminal sessions.
3. Reconciliation is a `Application` service over `IOperationJournal` and an injected
   `IRecoveryEvidenceSource`. It classifies each pending operation with the existing
   `RecoveryDecision` rules: original verified and destination absent is `NotExecuted`; original
   absent and destination verified is `RecoveredCompleted`; everything else is `Ambiguous`. It
   never moves, deletes, retries or recreates anything.
4. A run whose operations are all resolved becomes `Reconciled`, a new terminal status. It is
   deliberately not `Completed`: a run observed only after a crash cannot claim the normal
   completion path. A run with any `Pending` or `Ambiguous` operation stays or becomes
   `RecoveryRequired` with an application error code and a message for manual inspection.
5. `IOperationJournal.GetUnfinishedRunsAsync` returns `Running` and `RecoveryRequired` runs so a
   crash after the last move is still visible even when no operation is pending.
6. `WindowsRecoveryEvidenceSource` verifies the final component through a no-follow handle: volume
   identity, file identity, length, last-write UTC and the normal exclusion rules must all match
   the journaled snapshot. Missing paths are reported as `Missing`; unreadable, replaced, hidden,
   linked or otherwise unverifiable paths are `OtherOrUnknown` and therefore `Ambiguous`.
7. Evidence inspection is read-only. It does not re-validate ancestor handles and is not an
   authorization to move. A future executor must still perform its own containment and reparse
   checks before mutating anything.

## Consequences

- The lease and reconciliation service are called at startup by `StartupRecoveryService` (ADR 0010).
  The executor was later registered in the shell behind confirmation (ADR 0017).
- Reconciliation writes only to the journal. A journal failure propagates as
  `JournalUnavailableException` after any earlier writes have committed, leaving the run unfinished
  and therefore still visible on the next startup.
- Crash injection and a real two-process race are not covered by tests. The lease is tested with
  separate providers and threads inside one process and with synthetic lock files only.
- Ancestor reparse points are not re-checked during evidence inspection. Exact file identity makes
  a false `RecoveredCompleted` implausible, but this is not a security boundary against a
  malicious local administrator.
- `Reconciled` runs cannot later be moved to `Completed`; undo and history must treat it as its own
  outcome rather than as success.
