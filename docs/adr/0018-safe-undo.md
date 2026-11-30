# ADR 0018 — Hash-bound, non-creating, repeatable undo

## Status
Accepted for an unsigned release candidate; real crash and clean-machine gates remain open.

## Context
FR-10 requires undo of a completed run in reverse order, restoring only verified files and reporting
partial undo. `docs/02-SAFETY.md` requires journaled undo, identity/hash/size verification, a free
original path, an existing original parent, no overwrite, no missing-parent creation and no redoing of
files already reversed.

## Decision
- Undo only a `Completed` original run. An undo run itself cannot be undone in v1.
- Reverse only operations marked `Completed` with a valid 64-character SHA-256. Pending, ambiguous,
  skipped, failed, not-executed and recovered-completed records are never guessed.
- Build the reverse plan in descending sequence. Each planned row carries the original SHA-256 in
  `PlannedOperation.ExpectedSha256`; execution hashes the current file and skips it unless the hash
  matches exactly.
- Reverse only paths that still normalize inside the recorded roots, keep the recorded volume, and
  have a non-empty file identity.
- Use the existing journal-first executor and no-replace mover. A new run records `undo_of_run_id`.
- Never create a missing original parent during undo. A missing parent is a skip, not a new folder.
- Never overwrite or delete. An occupied original path is a skip. A changed file is a skip. An
  uncertain move stops the batch and requires Recovery… inspection.
- Allow repeated partial undo only for operations that no earlier completed undo already reversed.
  Refuse to prepare another undo while an earlier undo is running, requires recovery, or contains an
  ambiguous operation.
- Keep the one-undo-run-per-original restriction out of the schema: the undo link index is
  non-unique, and `GetUndoRunsAsync` returns all linked runs oldest first.

## Consequences
Undo is best effort and is not a backup. A partial undo is reported honestly and can be retried for
the remaining files after the user resolves the conflict. The original run is never rewritten. Real
process-kill, power-loss and disk-full undo behavior remains unverified.
