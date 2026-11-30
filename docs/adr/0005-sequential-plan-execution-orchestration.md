# ADR 0005 — Sequential reviewed-plan execution orchestration

Status: accepted as an application-only Phase 2 increment; later wired to the app by ADR 0017.

## Context

The SQLite journal, execution lease, startup reconciliation and guarded rename primitive exist, but
there was no application-level sequence connecting a user-reviewed plan to those components. The
Windows rename primitive deliberately accepts already validated handles and is not itself a safe
path resolver or executor.

## Decision

1. `PlanExecutor` accepts a `PlanReview`, the current settings revision and an explicit confirmation
   flag. It rejects unconfirmed, stale, empty and invalid selections, or plans missing source and
   destination directory identities, before creating a run. It also checks lexical containment of
   each selected source and destination under the reviewed roots and consistency of volume IDs.
2. It acquires the execution lease and processes only included rows sequentially. Cancellation is
   checked between operations; once a move commit begins, the adapter must finish verification and
   journal finalization without honoring cancellation mid-mutation.
3. `IPreparedMoveFactory` is an infrastructure boundary. Its implementation must safely reopen and
   validate root, source and destination handles, compare captured source identity and metadata, hash
   the stable source handle, and return a prepared object that retains the verified handles for the
   no-replace rename. It must not create directories implicitly.
4. The executor persists Pending before calling `CommitAsync`. A verified move is recorded Completed
   with its SHA-256. A safe rejection is Skipped. An exception after Pending or an uncertain move is
   marked Ambiguous and the run becomes RecoveryRequired; processing stops. Journal failures
   propagate and prevent the batch from continuing. `Completed` means the batch finished with no
   unresolved operations; it does not mean every file moved, so callers must use the report counts.
5. The application service is not registered in the WPF composition root and no implementation of
   `IPreparedMoveFactory` exists. This orchestration therefore cannot currently mutate files.

## Consequences and remaining work

- The contract makes the required ordering testable, but it does not prove Windows path safety.
- Root identity changes now stop the batch through `ReviewedRootChangedException`; see ADR 0010.
- Root identities are captured from no-follow handles by the scan. A platform adapter must compare
  those identities against the handles it uses at execution time.
- Implement and independently test the Windows adapter before registration or enabling UI execution.
- Add executor tests for confirmation, stale review, lease contention, journal ordering, cancellation,
  safe rejection, journal failure and ambiguous outcomes.
- Add Windows synthetic tests for source substitution, destination races, root/ancestor replacement,
  no-replace behavior and post-move identity/hash verification, plus crash injection.
- History, user-facing progress/summary, undo and CSV export remain future work.
