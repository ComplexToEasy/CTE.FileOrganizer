# ADR 0010 — Lease-guarded startup reconciliation

Status: implemented and wired to the shell; execution enabled behind confirmation (ADR 0017).

## Context

Pending journal operations from a terminated process must be reconciled before another run can be
trusted. Reconciliation inspects paths and records evidence, but must not compete with an active
executor or undo and must not move files.

## Decision

1. `StartupRecoveryService` acquires the same user-scoped execution/undo lease used by the executor
   before opening or initializing the journal. No lease means no journal write and no inspection.
2. It initializes the SQLite journal and delegates to `JournalReconciliationService`. That service
   records `NotExecuted`, `RecoveredCompleted` or `Ambiguous` per pending operation and finalizes
   eligible runs as `Reconciled`; unresolved work stays in `RecoveryRequired`.
3. A journal-open or journal-write failure returns `JournalUnavailable` and releases the lease. It
   does not throw into the UI and does not fall back to path-based guesses.
4. The WPF shell runs the pass once after window load and shows a notice for manual inspection,
   journal or lease problems. It does not create an executor or enable Organize.
5. Reconciliation is read-only with respect to user files. It may write journal status transitions,
   each in its own verified transaction.

## Consequences and remaining risks

- Startup adds a small LocalAppData journal open on every launch and can create the database when
  absent.
- Two processes can each reconcile at different times because the lease is held only for the pass.
  The journal transitions are idempotent for terminal records; real two-process contention and
  post-crash timing still need release-gate tests.
- An empty or resolved pass is not shown to the user; unresolved work is shown as a banner, but no
  history or detailed recovery UI exists yet.
- Crash injection at journal boundaries, multi-process contention, undo reconciliation and Windows 11
  NTFS certification remain outstanding. Execution must stay disabled until those gates pass.
