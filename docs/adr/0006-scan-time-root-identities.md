# ADR 0006 — Capture selected root identities during scan

Status: accepted as Phase 2 preparation; used by the confirmed execution flow (ADR 0017).

## Context

`OrganizationPlan` contained source and destination paths and per-file identities, but not the
identities of the selected root directories. A later executor could reopen the same paths and find
different safe directories, while believing that the original reviewed roots were still selected.
Path strings alone are not sufficient to detect root replacement.

## Decision

1. `ISafeScanFileSystem` exposes a read-only root identity query. The Windows implementation opens
   the complete path chain with no-follow relative opens, applies the existing directory safety
   checks, and captures volume and file identity from the final directory handle.
2. `ReadOnlyScanner` fails closed if either selected root identity is unavailable or its volume does
   not match the preliminarily validated common volume.
3. `ScanResult` and `OrganizationPlan` carry both identities as immutable review data. `PlanExecutor`
   rejects a plan missing either identity before acquiring a lease or writing a journal record.
4. The future prepared-move adapter must compare the captured root identities with its own validated
   handles before any mutation. This ADR does not implement that adapter or authorize file changes.

## Consequences

- Preview now has the identity information needed to detect source/destination root replacement at
  execution time.
- Destination occupancy and the new identity query open the destination in separate read-only
  passes. The eventual adapter must still verify the exact planned destination with no-replace
  semantics immediately before rename.
- Tests cover fail-closed identity capture and plan propagation; native race behavior remains
  unverified until the Windows execution adapter exists.
