# ADR 0015 — Theme preference with schema migration

Status: accepted; appearance is cosmetic and never affects scanning, planning or execution.

## Context

`01-PRD.md` FR-11 requires a persisted system/light/dark theme, and `04-UX.md` requires neutral
surfaces and consistent system/light/dark appearance. Settings schema version 1 stored recursive,
layout, conflict policy and rules, but no theme. Existing users already have version 1 files, so a
version bump must migrate them instead of resetting preferences.

## Decision

1. `AppTheme` (`System`, `Light`, `Dark`) is added to `Application`. `AppSettings` schema version is
   now 2 and `CreateDefault` uses `System`.
2. `JsonSettingsStore` accepts schema versions 1 and 2. A version 1 file has no theme field, which
   deserializes as `System`; the loaded settings are normalized to version 2. Versions below 1 or
   above 2 still fall back to safe defaults with a warning.
3. Undefined theme values are rejected like any other invalid enum, so a hand-edited file cannot
   silently select an unintended mode.
4. `ThemeService` maps the preference to the WPF Fluent `ThemeMode` and applies it to the
   application. `ThemeMode` is first-party but still marked experimental in .NET 10, so the
   `WPF0001` diagnostic is suppressed only inside that file.
5. `App.OnStartup` applies the saved theme before the first window is created; the main window
   applies and persists changes through the existing atomic settings store. A theme change does not
   invalidate the preview.
6. The notice banner keeps a fixed dark text colour so it stays readable on its yellow background in
   both themes.

## Consequences

- Existing version 1 preferences survive the upgrade and gain the system theme by default.
- Built-in controls follow the Fluent light/dark theme. Custom colours in this app (banner, some
  grey labels) are intentionally unchanged and were not visually verified on this host.
- The Fluent theme API is marked experimental; a future SDK may change it. The theme remains a
  cosmetic preference and cannot affect file operations.
- Execution and undo remain disabled.
