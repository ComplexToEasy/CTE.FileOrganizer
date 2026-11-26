# ADR 0007 — Stable source handle for hashing and rename

Status: accepted as a Windows infrastructure primitive; no production executor uses it yet.

## Context

The executor needs to hash the exact file object that it later renames. Reopening by path between
hash and move would allow substitution, while sharing write access would allow content changes after
hash verification.

## Decision

1. `WindowsRelativeOpen.OpenFileForMove` opens one named file relative to a caller-validated parent
   handle, with no-follow semantics, read-data and delete access, and sharing for read/delete only.
2. The open rejects hidden, system, cloud-placeholder, reparse, directory and multi-link files using
   handle-derived attributes and identity facts. Failure to inspect is a failed open.
3. Callers must compare volume/file identity, length and last-write UTC to the scan snapshot, hash
   through the returned handle, and retain that handle through the guarded rename. This helper does
   not validate its parent or ancestor chain and does not itself authorize a move.
4. Denying write sharing makes later writes fail while the handle remains open. If an existing
   writer prevents this open, the operation fails closed.
5. `WindowsRelativeOpen.OpenDirectoryForMove` opens each child directory with read/write sharing
   and without delete sharing. Retaining the full validated chain prevents those directories from
   being renamed or removed while the move is in progress, while allowing destination entry creation.

## Consequences

- A future prepared-move adapter can hash and rename one stable source file handle.
- Windows tests use synthetic temporary files to check content reading, write-sharing exclusion and
  hard-link rejection. These tests have not passed in the current host because its test runner stalls.
- Root/ancestor revalidation, safe destination directory opening/creation, adapter integration,
  substitution-race tests and crash recovery tests remain outstanding.
- The directory-handle sharing behavior has a synthetic Windows test but has not been run in this
  host.

## Verification update (2026-11-26)

The synthetic write-sharing and hard-link tests now pass on Windows x64 build 26200. They remain
isolated fixtures; no release-gate NTFS race test has been performed.
