# 01 — Product requirements

## Goals
Help users organize cluttered folders in minutes with predictable categorization, transparent previews and reversible operations. Users retain control of their data. No account or internet required. English UI initially.

## Target and assumptions
Windows 11 x64, standard user account, local fixed NTFS volumes only; source and destination must be on the same volume for each move. No support promise for Windows 10, ARM, network shares, removable drives, cloud-sync folders or other filesystems. File operations are best effort, not a substitute for backups.

## MVP requirements
| ID | Feature | Behavior |
|---|---|---|
| FR-01 | Folder selection | Browse for one explicit source folder and one destination folder; destination defaults to source. Downloads shortcut resolves Windows Known Folder rather than hardcoding paths. Validate both roots. |
| FR-02 | Scan | Non-recursive by default; optional recursive scan. Show file count, size, type and skipped items. Scan is cancellable and read-only. No content inspection by default. |
| FR-03 | Built-in rules | Images, Videos, Audio, Documents, Archives, Installers, Code, Other. Other is disabled by default; unmatched files remain untouched. Case-insensitive extension matching. |
| FR-04 | Custom rules | Create, edit, enable, disable, reorder rules. Conditions: extension list, name contains, size range in bytes, last-modified age/date range. All nonempty conditions within a rule must match; first matching enabled rule wins. Reject empty conditions unless explicitly configured as catch-all. |
| FR-05 | Organization | Move into category folders or optional year/month folders based on local last-modified timestamp captured at scan. Support combined Category/YYYY/MM. Never silently change mode. |
| FR-06 | Preview | Show source, destination, matched rule, size, action, status and reason. Allow excluding rows; search/filter by category/status. Show counts and total bytes. No writes to user folders during preview. |
| FR-07 | Conflicts | Default Skip. Optional Rename incoming file using deterministic `name (1).ext` suffixes. Never replace existing data, even if identical. Reserve planned destinations case-insensitively. |
| FR-08 | Execute | Explicit confirmation of included moves; execute reviewed plan sequentially. Show progress, cancel, per-file outcome. Revalidate each operation; never silently expand the plan. |
| FR-09 | History | Local run history with timestamps, counts, per-file status and error reasons; export a CSV report only on request. |
| FR-10 | Undo | Undo selected completed run in reverse order using journal; restore only verified files when original path is free. Report partial undo and conflicts. |
| FR-11 | Settings | Theme (system/light/dark), rule persistence, conflict policy, recursive preference, exclusions. Restore defaults only after confirmation; never delete history via reset. |
| FR-12 | Recovery | Detect unfinished journal on launch; offer inspect/reconcile, no automatic moves. |

## Default categories
Images: jpg,jpeg,png,gif,bmp,webp,tiff,heic,svg; Videos: mp4,mkv,mov,avi,webm; Audio: mp3,wav,flac,m4a,aac,ogg; Documents: pdf,doc,docx,xls,xlsx,ppt,pptx,txt,rtf,odt,csv; Archives: zip,7z,rar,tar,gz; Installers: exe,msi,msix; Code: cs,js,ts,py,java,html,css,json,xml,sql. Extensionless and unknown files are unmatched unless the user enables Other. Never execute any file. Category names are configurable safe single folder names.

## Nonfunctional requirements
- Scan 10,000 ordinary local files without freezing UI; target first visible results within 2 seconds and scan completion within 10 seconds on a typical SSD, to be measured rather than guaranteed. Virtualize large lists. Test 100,000 entries for bounded memory and cancellation.
- Operate fully offline; no telemetry, ads, tracking, background service or auto-updater. Store application settings and journal under LocalAppData. Display clear errors and continue only when safe.
- Accessible keyboard navigation, readable high-contrast UI and screen-reader labels; respect Windows scaling.
- App must start and work without admin rights, SQL Server or a separately installed runtime when using self-contained release.

## Out of scope
Duplicate scanning/deletion, copy mode, scheduled or live folder watching, shell extensions, cloud synchronization, cross-volume moves, network folders, removable media, AI features, Android, accounts, payments, automatic cleanup, folder deletion, source-control integration. Consider later only after safety and user feedback.

## Success measures
Manual usability test: select folder, preview, organize and undo without help. Zero unauthorized overwrites/deletions in acceptance tests; all attempts tracked or marked ambiguous. Gather optional feedback manually via website, not telemetry. No claims of market demand are implied.
