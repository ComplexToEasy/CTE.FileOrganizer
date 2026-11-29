# 05 — Acceptance criteria and test plan

All tests use synthetic data in dedicated temporary folders, never real user folders. Unit tests use fake filesystem and clock; Windows integration tests exercise real NTFS and native APIs. Record command, OS, runtime and outcome. Automated tests must assert file contents, identity where supported and journal state, not only UI messages.

| ID | Scenario | Expected result |
|---|---|---|
| AC-01 | Preview mixed extensions | Correct case-insensitive mapping; no source/destination mutations. |
| AC-02 | Rules overlap | First enabled match wins; disabled rules ignored; empty or invalid conditions rejected. |
| AC-03 | Unknown extension | Untouched by default; Other works only when enabled. |
| AC-04 | Existing destination | Skip by default, explicit rename preview chooses free suffix, no overwrite. |
| AC-05 | Two incoming same names | Deterministic distinct names or skip; reservation case-insensitive. |
| AC-06 | Destination appears after preview | Skip; no unreviewed rename or overwrite. |
| AC-07 | Source changes/disappears/locks | Skip with reason; original/replacement data untouched. |
| AC-08 | Protected root, UNC, device path, traversal, ADS | Reject; no writes. |
| AC-09 | Junction/symlink/reparse ancestor, hard link, case-sensitive directory | Reject/skip; never move outside approved root. |
| AC-10 | Destination/source substitution during execute | Fail closed; no write outside approved root. |
| AC-11 | Recursive source with output subtree | Output excluded; repeated scan does not repeatedly nest outputs. |
| AC-12 | Same-volume constraint | Reject cross-volume and unsupported filesystem; no copy/delete fallback. |
| AC-13 | Cancel preview or execution | Preview unchanged; execution stops after current safe journal finalization. |
| AC-14 | Journal unavailable/disk full | No new moves; stop on uncertainty. |
| AC-15 | Crash before rename / after rename before completed | Reconcile Pending correctly using identities; no automatic moves. |
| AC-16 | Crash during undo | Reconcile reverse direction without redoing successful move. |
| AC-17 | Undo normal run | Restore original verified files in reverse order, no overwrite. |
| AC-18 | Undo with edited file or occupied original | Skip and report; data intact. |
| AC-19 | Settings corrupted | Safe defaults/warning; history preserved. |
| AC-20 | Two app instances | Only one executor can operate. |
| AC-21 | CSV export with formula-like names | Proper escaping; opt-in only. |
| AC-22 | 10k/100k synthetic entries | UI remains responsive; record throughput and memory; cancellation works. |
| AC-23 | Offline standard-user Windows 11 | App launches and core workflows work without admin or network. |
| AC-24 | Themes, DPI 100/150/200%, keyboard | Controls readable, usable, accessible, no clipped critical actions. |
| AC-25 | Plan changed after preview | Execute disabled until new preview/confirmation. |

## Crash-injection matrix (automated)

These tests model a process stop by closing the journal without performing the next write. They use
synthetic records and fake recovery evidence; no user file is inspected, moved, deleted or hashed.
They do **not** kill a process, cut power, fill a disk or exercise undo.

| Boundary | Test | Expected durable state |
|---|---|---|
| Before run begin | `PlanExecutorTests.Journal_failure_before_the_run_begins_prevents_prepare_and_move` | No prepare, no pending record, no move; lease released. |
| Before pending append | `PlanExecutorTests.Journal_failure_before_pending_prevents_the_move` | No pending record and no move; no run completion reported. |
| After pending append, before move | `JournalCrashBoundaryTests.Crash_after_pending_before_move_reconciles_as_not_executed` | One Pending operation survives; reconciliation records NotExecuted from original-intact evidence. |
| Move fails after pending | `PlanExecutorTests.Commit_failure_after_pending_is_ambiguous_never_completed_and_disposes_the_move` | Operation is Ambiguous, run is RecoveryRequired, no Completed mark, prepared handle disposed. |
| After move, before Completed mark | `JournalCrashBoundaryTests.Crash_after_move_before_completed_mark_reconciles_from_evidence_not_assumption` | Operation stays Pending after the stop; reconciliation records RecoveredCompleted from destination evidence, never Completed without a verified hash. |
| Completed-mark write fails | `PlanExecutorTests.Journal_failure_after_the_move_leaves_the_operation_pending_for_recovery` | Operation remains Pending for recovery; run is not reported successful. |
| Run-finalization write fails | `PlanExecutorTests.Journal_failure_while_finishing_the_run_does_not_report_success` | Operation outcome is durable, run stays unfinished, caller sees the failure. |
| During reconciliation | `JournalCrashBoundaryTests.Crash_during_reconciliation_keeps_unfinished_records_and_a_second_pass_resolves_them` | First outcome is terminal, the second stays Pending, the run stays Running; a second pass resolves it without rewriting the terminal record. |
| Reconciliation cannot classify | `JournalReconciliationIntegrationTests.Unresolved_evidence_keeps_the_run_in_recovery_required` | Operation becomes Ambiguous and the run stays RecoveryRequired for manual inspection. |

Invariant asserted across these cases: an operation is only `Completed` after a verified move with a
SHA-256, and no durable record is silently dropped when the next write fails.

Current status (2026-11-29): the automated matrix above passes on Windows x64. A real process kill,
power loss, disk-full journal write and undo crash have **not** been run. This matrix alone does not
satisfy the release gate.

## Clean-machine gate checklist

Not yet run. Execute on a clean Windows 11 x64 VM with no .NET SDK, no developer tools and no network.

- [ ] Publish the self-contained x64 build; record the exact command and output.
- [ ] Verify the package starts with no installed .NET runtime and no network access.
- [ ] Scan and preview a synthetic folder; confirm no source or destination file changes.
- [ ] Confirm Organize remains disabled and no executor is registered.
- [ ] Open the main window, Rules, Exclusions, History and Recovery; confirm they render and close cleanly.
- [ ] Switch all three themes at 100/150/200% DPI; confirm no clipped critical action.
- [ ] Confirm a corrupt settings file falls back to defaults with a warning and preserves history.
- [ ] Record the package checksum and license/privacy notices actually shipped.
- [ ] Record every deviation as a release blocker; do not mark the gate passed from a developer machine.

## Release gates
- All safety-related tests pass on actual Windows 11 NTFS; no known critical data-loss defects. Native safe rename feasibility validated before enabling real execute.
- Release build and automated tests pass; run manual smoke tests on clean Windows 11 x64 machine with no .NET SDK installed.
- Exercise crash injection at journal boundaries and undo, report partial failures accurately.
- Verify self-contained package and dependencies, license notices, privacy notice, README and checksum. Do not claim code signing unless actually signed.
- No automatic release or upload. User approves distribution after reviewing evidence.

### Gate status (2026-11-29)

| Gate | Status | Evidence / blocker |
|---|---|---|
| Safety tests on Windows 11 NTFS | Partial | Automated unit, integration and Windows tests pass; real execute path is still disabled and unproven. |
| Crash injection at journal boundaries | Partial | Automated journal-boundary matrix passes; no real process kill, power loss or disk-full run. |
| Crash injection during undo | Blocked | Undo is not implemented. |
| Clean-machine smoke test | Not run | Checklist above is unexecuted. |
| Packaging, signing and notices | Not run | No published package or checksum reviewed. |
| Execution and undo enabled | No | Execution stays disabled; no executor is registered. |
