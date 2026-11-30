# ADR 0020 — Settings and About screens

Status: accepted; both screens are local-only and never touch user files.

## Context

`04-UX.md` lists Settings and About as first-class navigation items. FR-11 requires theme, rule,
conflict-policy, recursive and exclusion preferences plus a reset that cannot erase history. The
main window already exposed most preferences inline, but there was no screen for local data
locations, privacy text, a whole-preference reset or product/build information. Adding a reset must
not create a path that deletes the journal.

## Decision

1. `SettingsWindow` edits the theme, recursive default, folder layout and conflict policy. It shows
   the app-owned preferences, journal and lease paths as read-only text.
2. The window contains an explicit **Reset all preferences** action. It asks for confirmation and
   then shows `AppSettings.CreateDefault()`: system theme, recursive enabled, category layout, skip
   conflicts, built-in rules and no exclusions. Nothing is written until **Save settings**. The
   journal, history and user files are never opened or changed by the reset.
3. `SettingsWindow` returns a complete `AppSettings` value and the shell persists it through the
   existing atomic `JsonSettingsStore`. Normal saves preserve the current rules and exclusions.
4. `OrganizerViewModel.ApplySettings` accepts an `invalidatePreviewOnScanChange` flag. A changed
   rule, exclusion, recursive option, layout or conflict policy invalidates the preview so an older
   review cannot remain actionable. A theme-only change keeps the current review.
5. `AboutWindow` is read-only and shows the assembly version, brand, privacy summary, file/undo/
   recovery behaviour, an unsigned-build warning and a third-party notice summary. It has no file,
   network, journal or external-link action.
6. Both windows are launched from the main toolbar. Neither performs a scan, move, delete or journal
   write.

## Consequences

- Preferences can now be reset as a whole without risking history; the journal remains a separate
  store.
- The About screen tells users honestly that this release candidate is unsigned and that undo is not
  a backup.
- The assembly version currently comes from the default project version. A release build should set
  an explicit product version before packaging.
- The App assembly is intentionally not referenced by test projects, so these dialogs are compiled
  but not covered by automated UI tests. Both dialogs were launched and captured in a developer-host
  smoke test; save/reset interaction, DPI variants and the light theme were not exercised.
- No telemetry, network request, external link or proprietary UI dependency is added.
