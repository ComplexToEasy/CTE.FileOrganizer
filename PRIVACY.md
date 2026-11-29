# Privacy notice

CTE File Organizer is a local Windows desktop utility. It does not require an account, does not
contact a server and does not include telemetry, advertising, analytics or an auto-updater.

## Data the app stores locally

- Preferences: `%LOCALAPPDATA%\ComplexToEasy\CTEFileOrganizer\settings.json`
- Operation journal: `%LOCALAPPDATA%\ComplexToEasy\CTEFileOrganizer\journal.db`
- Optional history export: a CSV file the user explicitly chooses with a save dialog.

The journal stores file paths, file identity metadata, sizes, timestamps, matched rule names,
operation status and error messages. It does not store file contents. History is retained until the
user removes the application data; the app does not prune it automatically in v1.

## Network and sharing

The runtime application makes no network requests. History CSV export is opt-in and local. Exported
files contain full paths, so treat them as personal data and share them only when necessary.

## User control

Settings reset does not delete the journal. Uninstalling the application does not automatically
remove the local application data folder; the user may remove it manually after reviewing history.
File operations are best effort and are not a substitute for backups.
