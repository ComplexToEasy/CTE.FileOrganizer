# 05 — Acceptance criteria and test plan

All tests use synthetic data in dedicated temporary folders, never real user folders. Unit tests use fake filesystem and clock; Windows integration tests exercise real NTFS and native APIs. Record command, OS, runtime and outcome. Automated tests must assert file contents, identity where supported and journal state, not only UI messages.

| ID | Scenario | Expected result |
|---|---|---|
| AC-01 | Preview mixed extensions | Correct case-insensitive mapping; no source/destination mutations. |
| AC-02 | Rules overlap | First enabled match wins; disabled rules ignored; empty or invalid conditions rejected. |
| AC-03 | Unknown extension | Untouched by default; Other works only when enabled. |
| AC-04 | Existing destination | Skip by default, explicit rename preview chooses free suffix, no overwrite. |
| AC-05 | Two incoming same names | Deterministic distinct names or skip; reservation case-insensitive. |
| AC-06 | Destination appears after preview | Skip; no unreviewed rename or overwrite. |
| AC-07 | Source changes/disappears/locks | Skip with reason; original/replacement data untouched. |
| AC-08 | Protected root, UNC, device path, traversal, ADS | Reject; no writes. |
| AC-09 | Junction/symlink/reparse ancestor, hard link, case-sensitive directory | Reject/skip; never move outside approved root. |
| AC-10 | Destination/source substitution during execute | Fail closed; no write outside approved root. |
| AC-11 | Recursive source with output subtree | Output excluded; repeated scan does not repeatedly nest outputs. |
| AC-12 | Same-volume constraint | Reject cross-volume and unsupported filesystem; no copy/delete fallback. |
| AC-13 | Cancel preview or execution | Preview unchanged; execution stops after current safe journal finalization. |
| AC-14 | Journal unavailable/disk full | No new moves; stop on uncertainty. |
| AC-15 | Crash before rename / after rename before completed | Reconcile Pending correctly using identities; no automatic moves. |
| AC-16 | Crash during undo | Reconcile reverse direction without redoing successful move. |
| AC-17 | Undo normal run | Restore original verified files in reverse order, no overwrite. |
| AC-18 | Undo with edited file or occupied original | Skip and report; data intact. |
| AC-19 | Settings corrupted | Safe defaults/warning; history preserved. |
| AC-20 | Two app instances | Only one executor can operate. |
| AC-21 | CSV export with formula-like names | Proper escaping; opt-in only. |
| AC-22 | 10k/100k synthetic entries | UI remains responsive; record throughput and memory; cancellation works. |
| AC-23 | Offline standard-user Windows 11 | App launches and core workflows work without admin or network. |
| AC-24 | Themes, DPI 100/150/200%, keyboard | Controls readable, usable, accessible, no clipped critical actions. |
| AC-25 | Plan changed after preview | Execute disabled until new preview/confirmation. |

## Release gates
- All safety-related tests pass on actual Windows 11 NTFS; no known critical data-loss defects. Native safe rename feasibility validated before enabling real execute.
- Release build and automated tests pass; run manual smoke tests on clean Windows 11 x64 machine with no .NET SDK installed.
- Exercise crash injection at journal boundaries and undo, report partial failures accurately.
- Verify self-contained package and dependencies, license notices, privacy notice, README and checksum. Do not claim code signing unless actually signed.
- No automatic release or upload. User approves distribution after reviewing evidence.
