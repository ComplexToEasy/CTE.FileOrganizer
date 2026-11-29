# ADR 0013 — Display-only preview filters

Status: accepted; filters never change the plan, include state or the filesystem.

## Context

`01-PRD.md` FR-06 requires the preview to show source, destination, matched rule, size, action,
status and reason, allow excluding rows, support search/filter by category and status, and show
counts and total bytes. The preview already exposed a `PlanReview` with immutable include state, but
there was no way to narrow a large plan.

## Decision

1. `PreviewFilter` (Application) is a pure record of `Text`, `Status` and `Category`. It is
   display-only: it is evaluated by the WPF collection view and never mutates `PlanReview`,
   `OrganizationPlan` or any file.
2. `Text` matches the file name, source path, destination, matched rule and reason
   case-insensitively. Whitespace is treated as no text.
3. `Status` maps to `PlanStatus`. `All` disables the status condition; an undefined enum value throws
   rather than silently matching everything.
4. `Category` compares against `PlannedOperation.MatchedRule`, the value already shown in the
   preview's Category column. It is the rule name recorded by the planner, not a destination path
   parsed back out of the plan.
5. The WPF view model owns a `CollectionView` over the existing rows. Filter changes call
   `Refresh()`; they never rebuild rows, toggle `IsIncluded`, or change `SettingsRevision`.
6. `Select all` applies only to rows that pass the current filter. This prevents a filter from
   silently including hidden files. With no filter the behaviour is unchanged. `Select none` clears
   every inclusion.
7. The summary line adds the total scanned bytes and, while a filter is active, how many rows are
   shown. Included counts and bytes always describe the whole plan, not the visible subset, so a
   hidden inclusion is never misreported.
8. Invalidating the preview (folder, rule or preference change) clears rows and rebuilds the
   category list. The text filter is kept so the user can rescan with the same search.

## Consequences

- Filtering cannot move, include or exclude anything by itself.
- A filtered `Select all` may include fewer files than the user expects; the status line says so and
  `Clear filters` restores the full list.
- The filter logic is unit-tested; the WPF binding itself is not covered by automated UI tests.
- Execution and undo remain disabled.
