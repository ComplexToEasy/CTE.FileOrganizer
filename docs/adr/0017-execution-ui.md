# ADR 0017 — Execution UI and explicit confirmation

## Status
Accepted for an unsigned release candidate; release gates remain open.

## Context
The journaled `PlanExecutor`, lease, prepared-move adapter and guarded mover existed but were not
registered in the WPF app. The Organize button was hard-disabled, so the reviewed plan could not be
executed even though the safety primitives were tested.

## Decision
- Register one `PlanExecutor` in the shell with the real `WindowsPreparedMoveFactory`.
- Keep Organize disabled until a fresh preview exists, the preview is not stale, and at least one
  row is included.
- Require a separate modal confirmation that shows the exact source and destination roots, included
  count and bytes, and the conflict policy. Cancel has focus by default.
- Report progress and allow cooperative cancellation between files. The current rename and journal
  finalization always finish before cancellation is observed.
- Clear the preview after any execution attempt because files may have moved, even on cancellation.
- Show an explicit Recovery… instruction when the outcome is uncertain, and never describe a partial
  run as successful.
- Do not add automatic retries, scheduling, elevation or overwrite behavior.

## Consequences
Execution is reachable in the app after explicit confirmation. The release still cannot claim
Windows 11 clean-machine, real process-kill, power-loss, disk-full or multi-process certification.
Unsigned builds may trigger SmartScreen; users must not be told to disable security protections.
