# ADR 0009 — Prepared move adapter foundation

Status: implementation added but not accepted for production execution; app wiring and execution remain disabled.

## Context

The application executor requires a prepared move that holds a stable source handle, hashes it, then
commits after a Pending journal record. Windows now has primitives for no-follow root chains,
write-denying source opens, handle-relative destination directory creation, and no-replace rename.

## Decision

1. `WindowsPreparedMoveFactory` repeats selected-root validation and opens source-parent and
   destination-root chains against scan-time identities.
2. It opens the source file relative to the retained parent handle with write sharing denied, compares
   volume/file identity, length and last-write UTC with the immutable snapshot, and hashes through
   that handle before returning a prepared move. Preparation performs no filesystem writes.
3. The prepared move creates only missing destination directories, with create-new semantics, after
   its caller has journaled Pending. It validates each returned handle and refuses protected paths.
4. It invokes `WindowsSafeFileMover` with retained source/destination handles and the exact reviewed
   name. Collision or proven pre-mutation rejection is a safe rejection. An uncertain mover result,
   or any exception after the rename call begins, is returned as uncertain. After a reported move, it
   rechecks source metadata and hashes the retained handle again before returning success.
5. The class is not registered in the WPF app. The contract is not approved for live use until the
   Windows integration tests, crash/race tests, and independent safety review pass.

## Consequences and remaining risks

- Isolated Windows tests cover a successful synthetic move with directory creation and an
  execute-time destination collision that preserves both files; both pass after test handles are
  released before content assertions.
- End-to-end Windows tests now exercise the real journal, executor, factory and mover together,
  including crash-like reconciliation. These are synthetic fixtures, not release-gate NTFS or
  timeout/crash-injection certification.
- Missing category directories may remain empty after a safe failure or crash; v1 never removes
  directories automatically.
- Root/ancestor substitution races, failures between journal/mkdir/rename/finalization, multiple
  processes, and real Windows 11 NTFS behavior still require runtime testing.
- The UI remains preview-only; history, user-facing progress, recovery integration and undo remain
  outstanding.

## Verification update (2026-11-26)

The isolated Windows fixtures for this adapter were executed on Windows x64 build 26200 with .NET
SDK 11.0.100. Both pass after correcting the fixtures to dispose the prepared move before reading
the files: the adapter deliberately retains the source handle with delete access and write-sharing
denied until disposal, which also blocks an ordinary reader. No production path, crash injection or
race test was performed, so the class remains unregistered and execution remains disabled.
