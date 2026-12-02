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

## Crash-injection matrix (automated)

These tests model a process stop by closing the journal without performing the next write. They use
synthetic records and fake recovery evidence; no user file is inspected, moved, deleted or hashed.
Undo boundaries are modelled the same way. They do **not** kill a process, cut power or fill a disk.

| Boundary | Test | Expected durable state |
|---|---|---|
| Before run begin | `PlanExecutorTests.Journal_failure_before_the_run_begins_prevents_prepare_and_move` | No prepare, no pending record, no move; lease released. |
| Before pending append | `PlanExecutorTests.Journal_failure_before_pending_prevents_the_move` | No pending record and no move; no run completion reported. |
| After pending append, before move | `JournalCrashBoundaryTests.Crash_after_pending_before_move_reconciles_as_not_executed` | One Pending operation survives; reconciliation records NotExecuted from original-intact evidence. |
| Move fails after pending | `PlanExecutorTests.Commit_failure_after_pending_is_ambiguous_never_completed_and_disposes_the_move` | Operation is Ambiguous, run is RecoveryRequired, no Completed mark, prepared handle disposed. |
| After move, before Completed mark | `JournalCrashBoundaryTests.Crash_after_move_before_completed_mark_reconciles_from_evidence_not_assumption` | Operation stays Pending after the stop; reconciliation records RecoveredCompleted from destination evidence, never Completed without a verified hash. |
| Completed-mark write fails | `PlanExecutorTests.Journal_failure_after_the_move_leaves_the_operation_pending_for_recovery` | Operation remains Pending for recovery; run is not reported successful. |
| Run-finalization write fails | `PlanExecutorTests.Journal_failure_while_finishing_the_run_does_not_report_success` | Operation outcome is durable, run stays unfinished, caller sees the failure. |
| During reconciliation | `JournalCrashBoundaryTests.Crash_during_reconciliation_keeps_unfinished_records_and_a_second_pass_resolves_them` | First outcome is terminal, the second stays Pending, the run stays Running; a second pass resolves it without rewriting the terminal record. |
| Reconciliation cannot classify | `JournalReconciliationIntegrationTests.Unresolved_evidence_keeps_the_run_in_recovery_required` | Operation becomes Ambiguous and the run stays RecoveryRequired for manual inspection. |
| Undo: after reverse Pending, before reverse move | `JournalCrashBoundaryTests.Undo_crash_after_pending_before_reverse_move_reconciles_as_not_executed` | The linked undo run records NotExecuted; the file stays at its organized path. |
| Undo: after reverse move, before Completed mark | `JournalCrashBoundaryTests.Undo_crash_after_reverse_move_before_completed_mark_reconciles_as_recovered` | The linked undo run records RecoveredCompleted; no hash or normal completion is invented. |

Invariant asserted across these cases: an operation is only `Completed` after a verified move with a
SHA-256, and no durable record is silently dropped when the next write fails.

Current status (2026-11-30): the automated matrix above passes on Windows x64. A real process kill,
power loss and disk-full journal write have **not** been run. The undo cases use the same
crash-boundary model and fake evidence, not a real interrupted undo. This matrix alone does not
satisfy the release gate.

## Undo and execution coverage (automated)

- `WindowsExecutionIntegrationTests.Executor_journals_and_moves_a_real_file_end_to_end` exercises the
  real journal, lease, prepared-move adapter and guarded mover on a synthetic file.
- `Undo_moves_a_verified_file_back_and_records_the_link` reverses the move, checks content, clears the
  destination and links the undo run to the original.
- `Undo_skips_an_occupied_original_path_without_overwriting` preserves both files when the original
  path is re-occupied.
- `Undo_does_not_recreate_a_missing_original_folder` skips instead of creating a removed parent.
- `Partial_undo_can_be_repeated_for_the_remaining_file` proves that a skipped file can be undone by a
  later run while the already-restored file is not moved twice.
- `PlanExecutorTests.Expected_hash_mismatch_is_skipped_without_committing` proves hash binding.
- `UndoServiceTests` covers the refusal rules before a plan is shown: a non-completed run, an undo of
  an undo, a running or recovery-required prior undo, an ambiguous prior undo, missing root identity,
  a fully reversed run, and execution without confirmation. A completed prior undo excludes only the
  paths it already reversed.
- Journal tests cover schema v1 and v2 migration and repeated undo links.

## Performance measurement (this host only)

`LargeScanPerformanceTests.Scan_and_preview_of_a_large_synthetic_folder_is_read_only_and_cancellable`
creates synthetic files in one folder, scans and plans them, verifies that no file or folder was
added or removed, records elapsed time and memory, then cancels a second scan after 100 progress
reports. The suite runs 10,000 entries by default. Set `CTE_FILE_ORGANIZER_PERF_FILE_COUNT=100000`
to run the 100,000-entry case without changing code:

```powershell
$env:CTE_FILE_ORGANIZER_PERF_FILE_COUNT='100000'
dotnet test tests/CTE.FileOrganizer.WindowsTests/CTE.FileOrganizer.WindowsTests.csproj `
  -c Release --no-build --no-restore --filter "FullyQualifiedName~LargeScanPerformanceTests" `
  --logger "console;verbosity=detailed"
```

Recorded on Windows x64 build 26200 with .NET SDK 11.0.100/runtime 10.0.15, 2026-11-30:

| Entries | Scan + preview | Throughput | Managed heap delta | Working set after | Peak working set |
|---|---|---|---|---|---|
| 10,000 | 1.8 s | 5,415 files/s | +10.8 MB | 80.5 MB | 84.8 MB |
| 100,000 | 18.7 s | 5,336 files/s | +108.3 MB | 193.2 MB | 198.2 MB |

Both runs stayed read-only and cancellation left every source file in place. These are single
developer-host observations, not universal benchmarks or clean-machine results. The 100,000-entry
run created 100,000 tiny synthetic files in one directory; it does not cover large file contents,
deep trees, antivirus interference or low-memory conditions.

## Developer-host UI smoke (2026-11-30)

This is not a clean-machine gate. On Windows x64 build 26200 with .NET SDK 11.0.100/runtime 10.0.15,
the Release build was launched and its top-level windows were captured with `PrintWindow`:

- Main window at 1200x800, plus Rules, Exclusions, Settings, About, History and Recovery at their
  default sizes, all in the system dark theme.
- Every window rendered and closed cleanly; the process exited with code 0.
- `settings.json` did not exist before or after opening and closing Settings and About, so no
  preference was written.
- Fixed a duplicated Rules guidance line, clipped History/Recovery headers and a main-window subtitle
  that still said scanning changes nothing.

Not covered: the Settings reset confirmation or Save path, theme switching, light theme, 150/200%
DPI, keyboard-only and screen-reader use, and any scan, organize or undo action. This used the Release
build output only; the packaged artifact was launched separately, below.

## Packaged artifact smoke (2026-11-30)

Another developer-host check, not a clean-machine gate. `pwsh -NoProfile -File scripts/publish.ps1`
produced a fresh self-contained archive from clean commit `7b43c65`:

- `artifacts/CTE.FileOrganizer-win-x64.zip` — 66,563,165 bytes
- SHA-256 `421f67ffeb66c52437e9a41e24e6d6e08ea4242cbe522a5fff6895ee76d3eb9f`
- `BUILD-INFO.txt` records a clean tree, SDK 11.0.100, `Signed: no`, `Uploaded: no`.

The ZIP was extracted to an isolated temporary folder and its own `CTE.FileOrganizer.App.exe` was
launched. The package contains 254 files, no `.pdb` files and no test assemblies, and ships
`BUILD-INFO.txt`, `PRIVACY.md` and `THIRD-PARTY-NOTICES.md`. A text scan of the shipped `.md`,
`.txt`, `.json`, `.config` and `.xml` files found no `D:\Projects` or `C:\Users` paths.

The packaged main window, Settings and About rendered at their default sizes in the system dark
theme, and the process exited with code 0. No `settings.json` was created. Redirecting
`LOCALAPPDATA` did not change the app's known-folder resolution, so startup recovery again used the
existing local journal: `journal.db` kept its previous timestamp (23:21) while `journal.db.lease` was
locked and released by this run (23:47). No user folder was selected, scanned or modified.

Not covered: a machine without the .NET SDK, network isolation, the reset/Save path, theme switching,
light theme, DPI scaling, keyboard/screen-reader use, any scan/organize/undo action, or code signing.

The `artifacts/` folder is not version-controlled, so a later local rebuild from clean commit
`4effbae` replaced the archive described above. That rebuild produced
`CTE.FileOrganizer-win-x64.zip` (66,563,152 bytes, SHA-256
`3229b55e6a3981190231affb4cedf90179307e01a91dbdeee4a57a432f30a2fe`) with `BUILD-INFO.txt`
recording a clean tree, SDK 11.0.100, `Signed: no` and `Uploaded: no`. It contains 410 files
(254 top-level plus satellite resources), no PDBs and the three notices. **This rebuild was not
launched**, so the launch evidence above applies only to the earlier `7b43c65` package.

## Clean-machine gate checklist

Not yet run. Execute on a clean Windows 11 x64 VM with no .NET SDK, no developer tools and no network.
A tested helper and a detailed manual matrix are in `scripts/clean-machine-check.ps1` and
`docs/clean-machine-test.md`; the helper verifies the package and fixture but does not automate the
GUI steps.

- [ ] Verify the prebuilt self-contained x64 ZIP against its `.sha256`; record the hash, size and
      `BUILD-INFO.txt` (`Signed: no`, `Uploaded: no`). Publishing happens on the developer host.
- [ ] Verify the package starts with no installed .NET runtime and no network access.
- [ ] Scan and preview a synthetic folder; confirm no source or destination file changes.
- [ ] Confirm Organize is disabled before a preview and that the confirmation dialog's Cancel changes
      no file. Confirm a cancelled execution reports partial counts honestly.
- [ ] Organize a synthetic run, then undo it; confirm the original content returns and the original
      path is never overwritten. Repeat undo after re-occupying one original path; confirm only the
      remaining files move.
- [ ] Open the main window, Rules, Exclusions, Settings, About, History and Recovery; confirm they render and close cleanly.
- [ ] In Settings, confirm Cancel changes nothing, a theme-only save keeps the preview, and a confirmed reset restores built-in rules and empty exclusions while the History window still shows previous runs.
- [ ] Switch all three themes at 100/150/200% DPI; confirm no clipped critical action.
- [ ] Confirm a corrupt settings file falls back to defaults with a warning and preserves history.
- [ ] Record the package checksum and license/privacy notices actually shipped.
- [ ] Record every deviation as a release blocker; do not mark the gate passed from a developer machine.

## Release gates
- All safety-related tests pass on actual Windows 11 NTFS; no known critical data-loss defects. Native safe rename feasibility validated before enabling real execute.
- Release build and automated tests pass; run manual smoke tests on clean Windows 11 x64 machine with no .NET SDK installed.
- Exercise crash injection at journal boundaries and undo, report partial failures accurately.
- Verify self-contained package and dependencies, license notices, privacy notice, README and checksum. Do not claim code signing unless actually signed.
- No automatic release or upload. User approves distribution after reviewing evidence.

### Gate status (2026-11-30)

| Gate | Status | Evidence / blocker |
|---|---|---|
| Safety tests on Windows 11 NTFS | Partial | 199 unit, 54 integration and 67 Windows cases pass on this host (re-verified 2026-12-01). The tests use synthetic fixtures; a real Windows 11 clean-machine run is unexecuted. |
| Crash injection at journal boundaries | Partial | The automated matrix, including two undo boundaries, passes; no real process kill, power loss or disk-full run. |
| Crash injection during undo | Partial | Two modelled undo boundaries pass; no real interrupted undo, power loss or disk-full run. |
| 10k/100k scan performance and memory | Partial | Both sizes pass read-only and cancellation checks on this host; 100k took 18.7 s, +108.3 MB managed heap and 198.2 MB peak working set. No clean-machine or low-memory run. |
| Developer-host UI smoke | Partial | All top-level windows opened and closed cleanly at default size in the system dark theme; no preference was written. Reset/save, DPI, keyboard, screen-reader, light-theme and execution flows are unexercised. |
| Clean-machine smoke test | Not run | Checklist above is unexecuted. |
| Packaging, signing and notices | Partial | A self-contained local ZIP, checksum, privacy notice and third-party notices were produced from a clean tree. The earlier `7b43c65` package was launched on this host; the current `4effbae` rebuild was not. The package is unsigned and has not run on a clean machine. |
| Execution and undo enabled | Yes, unsigned RC | The app registers the executor and undo service; both require explicit confirmation. Not certified for release. |

Local package retained on 2026-12-01 (rebuilt from clean commit `4effbae`; not uploaded or signed):

- `artifacts/CTE.FileOrganizer-win-x64.zip` — 66,563,152 bytes (410 files, 254 top-level)
- SHA-256 `3229b55e6a3981190231affb4cedf90179307e01a91dbdeee4a57a432f30a2fe`
- `BUILD-INFO.txt` records commit `4effbae`, a clean tree, SDK 11.0.100, `Signed: no`,
  `Uploaded: no`.

The earlier `7b43c65` package was 66,563,165 bytes with SHA-256 `421f67ff…`; it was launched on
this host (see above). The archive checksum changes if the build is repeated; the current value
identifies only the retained local artifact.
