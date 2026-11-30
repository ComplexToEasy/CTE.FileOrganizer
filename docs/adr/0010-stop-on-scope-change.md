# ADR 0010 — Stop the batch when the reviewed scope changes

Status: accepted for the application executor and Windows adapter; execution enabled behind confirmation (ADR 0017).

## Context

`02-SAFETY.md` requires that a root identity change stops the entire batch, not just the current
file. The executor already revalidated roots per operation, but a changed root surfaced as an
ordinary preparation failure: the operation was journaled as `Failed` and the loop continued to the
next file, repeating the same failure. A destination directory replaced by a reparse point could
likewise be treated as a single safe rejection.

## Decision

1. `ReviewedRootChangedException` (an `IOException`) is the explicit signal that a reviewed root, a
   verified ancestor, or the destination scope is no longer the object that was scanned.
2. Adapters may raise it only before any mutation begins. Once a rename is attempted, they must
   report `MoveCommitOutcome.Uncertain` instead, so a scope change can never be mistaken for a
   proven no-op.
3. `WindowsMoveDirectoryChain` raises it for an invalid or replaced anchor identity, a volume
   mismatch, an unsafe or protected ancestor, unverifiable protected-location data, or a path that
   does not pass through the reviewed root.
4. `WindowsPreparedMoveFactory` converts root-chain revalidation failures and unsafe destination
   directories into the same exception. Ordinary per-file failures (missing or changed source,
   occupied destination, permission errors while creating a category) keep their existing
   per-operation outcomes.
5. `PlanExecutor` stops immediately. If no Pending record exists, it writes no operation row and
   marks the run `Failed` with `JournalErrorCodes.ScopeChanged`. If a Pending record exists, it
   marks that operation `NotExecuted` with the same code and then marks the run `Failed`.
   `ExecutionReport.RootChanged` reports the condition to the caller.
6. `JournalErrorCodes.ScopeChanged` is an application code, not a Win32 code.

## Consequences

- A changed root no longer produces one failure per remaining file.
- The `Failed` run is terminal; the user must review and create a new plan. Nothing is retried.
- The adapter contract is stricter: a future adapter that raises this exception after a rename
  would cause an incorrect `NotExecuted` record. The contract is documented on the exception and
  the prepared-move interface.
- Destination-directory revalidation failures now stop the batch. This is deliberately
  conservative; a directory that cannot be proven safe is treated as a scope change.
- Crash injection, real two-process races and Windows 11 NTFS release-gate tests remain
  outstanding, and the app still does not register the executor.
