# ADR 0012 — Ordered rule editor with pure validation

Status: accepted; rules affect preview only and never execute a move.

## Context

`01-PRD.md` FR-04 requires creating, editing, enabling, disabling and reordering custom rules with
extension, name, size and modified-date conditions. `02-SAFETY.md` requires an invalid rule to be
rejected rather than silently changing the plan. The planner already validates categories with
`WindowsPathPolicy.IsSafeSegment`, but that check happened only at plan time and produced per-file
`Invalid` rows.

## Decision

1. `RuleSetValidation` (Application) validates one rule or an ordered set: `RuleMatcher.Validate`
   for conditions, a safe single-segment category, and a case-insensitive unique rule name.
   `replacingIndex` lets an edited rule keep its own name.
2. `RuleDraft` (Application) parses the text form used by the editor. Extensions are split on comma,
   semicolon or whitespace, a leading dot is removed and duplicates are dropped case-insensitively.
   Sizes must be whole, non-negative byte counts. Dates must parse as local dates; empty fields mean
   no condition. Parsing errors are returned, not thrown.
3. The WPF `RulesWindow` edits an in-memory ordered list. Add/remove/move and the enable switch do
   not touch the settings file. `Save rules` validates every row and refuses to close on the first
   problem, selecting the offending row and showing the reason.
4. On success the shell receives an immutable list, invalidates any preview built with the previous
   rules, and persists the list through `ISettingsStore`. A save failure is shown in the notice
   banner and the previous settings file remains intact.
5. `Restore built-in rules` requires confirmation and still only changes the in-memory list until the
   user saves.
6. The editor performs no scan, no filesystem access and no move. A catch-all rule is opt-in and is
   never created by default.

## Consequences

- Invalid categories and duplicate names are caught before a plan exists.
- Reordering is explicit; the first enabled match still wins.
- Renaming a category changes future destinations only. Existing folders are not renamed, moved or
  deleted, and no retroactive plan is created.
- The dialog is not covered by automated UI tests because test projects must not reference the App
  assembly; the pure parsing and validation logic is unit-tested instead.
- Execution and undo remain disabled.
