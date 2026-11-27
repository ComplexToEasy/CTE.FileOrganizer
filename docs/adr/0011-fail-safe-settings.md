# ADR 0011 — Fail-safe local preference storage

Status: accepted; preferences are read-only inputs to the preview and never affect execution.

## Context

`01-PRD.md` FR-11 requires persisted theme, rule, conflict, recursive and exclusion preferences,
and `03-ARCHITECTURE.md` requires JSON saved through a temporary file with atomic replacement.
Settings must never be able to erase or corrupt the journal, and a malformed file must not stop the
app or silently change a plan.

## Decision

1. `AppSettings` is an immutable application record with an explicit `SchemaVersion`. Version 1
   stores `Recursive`, `Mode`, `ConflictPolicy` and `Rules`.
2. `AppSettings.Validate` rejects an unsupported schema, undefined enum values, a null rule list,
   and any rule that fails `RuleMatcher.Validate`. An invalid rule is never dropped silently.
3. `ISettingsStore.Load` returns `SettingsLoadResult`. A missing file returns defaults with no
   warning. A corrupt, unreadable, unsupported or invalid file returns defaults plus a plain-language
   warning; it never throws.
4. `JsonSettingsStore` writes to `settings.json.tmp` in the app-owned LocalAppData directory, flushes
   to disk, then replaces `settings.json`. On failure it deletes only its temporary file and rethrows
   `IOException`/`UnauthorizedAccessException`; the previous settings remain intact.
5. The store only reads and writes `settings.json`. The journal database is a separate file and is
   never opened by this class.
6. The WPF shell applies saved preferences before the first scan and saves recursive/layout/conflict
   changes. Save failures appear in the local notice banner and do not change the current session.
7. Theme and user exclusions are deferred until theme switching and exclusion filtering exist, so the
   app does not persist settings that it does not honor. The schema version allows adding them later.

## Consequences

- Preferences survive restarts without touching user folders or the journal.
- A hand-edited or damaged settings file degrades to built-in defaults with a visible warning.
- `settings.json` contains full rule definitions but no file paths from scans and no history.
- The rules are now loaded from settings, but there is still no rules editor; editing requires a
  future UI step. Execution and undo remain disabled.
