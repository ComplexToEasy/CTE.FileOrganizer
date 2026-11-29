# ADR 0016 — Safe scan-time exclusions

Status: accepted; exclusions only skip entries during a read-only scan.

## Context

`01-PRD.md` FR-11 requires persisted exclusions. Allowing arbitrary paths would let a saved
preference widen or redirect a scan, duplicate the root-safety rules and complicate validation.
Exclusions must never delete or move anything, and an invalid saved value must not silently change
which files are shown.

## Decision

1. `ExclusionRules` (Application) holds two case-insensitive sets: file extensions and folder names.
   Neither accepts a path, wildcard or separator, so an exclusion cannot escape the selected roots.
2. `ExclusionRules.Validate` uses `WindowsPathPolicy.IsSafeSegment` for both lists. Extensions are
   trimmed and a leading dot is removed; folder names keep leading dots because they are meaningful
   (for example `.git`). Empty, reserved, relative (`..`) and separator-containing entries are
   rejected.
3. `Create` normalizes and deduplicates. A saved invalid exclusion makes the whole settings file fall
   back to safe defaults with a warning, consistent with invalid rules; nothing is silently dropped.
4. Settings schema is now version 3. Versions 1 and 2 are accepted and migrate with empty exclusion
   lists; versions below 1 or above 3 still fall back to defaults.
5. `IReadOnlyScanSource.ScanAsync` and `PreviewService.CreateAsync` accept optional exclusions. The
   scanner skips a matching file only after its metadata and safety have been verified, and prunes a
   matching folder without descending into it. Built-in noise folders (`.git`, `node_modules`, …)
   remain excluded independently.
6. The shell has an Exclusions dialog. Saving validates in memory, invalidates the current preview,
   and persists through the existing atomic settings store. A change during a scan triggers the
   existing "scan again" message.
7. No wildcard matching, regular expressions, absolute paths or content inspection are supported.

## Consequences

- Exclusions can only reduce the scanned set; they cannot move, delete, rename or read file content.
- A folder exclusion prunes its entire subtree, which is predictable and avoids unnecessary traversal.
- Renaming a folder or changing an extension does not retroactively affect an existing preview; the
  user must scan again.
- The dialog is not covered by automated UI tests; matching, parsing and validation are unit-tested,
  and scanner behaviour is covered with a synthetic filesystem.
- Execution and undo remain disabled.
