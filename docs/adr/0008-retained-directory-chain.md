# ADR 0008 — Retain and verify directory ancestor chains

Status: accepted as a Windows infrastructure primitive; used by the confirmed execution flow (ADR 0017).

## Context

The guarded mover accepts already-open source and destination directory handles. A production
prepared-move adapter needs to reopen paths without following reparse points, verify the scanned root
identity, and keep ancestor directories stable while the move is prepared and committed.

## Decision

1. `WindowsMoveDirectoryChain.OpenAsync` opens a directory path from the drive root, one component
   at a time, using `OpenDirectoryForMove` for children and retaining every handle.
2. Each opened directory must be a normal, non-reparse, non-hidden/system, non-cloud, non-case-
   sensitive directory on the same verified volume. Protected and registered sync-root subtrees are
   rejected based on the current protected-location snapshot.
3. The path must be the reviewed anchor root or its descendant, and the handle at the anchor path
   must match the scan-time volume and file identity. An identity mismatch fails closed.
4. The returned chain owns all handles and must remain alive during any operation that relies on its
   containment. The leaf is exposed for relative child opens. The helper does not verify file
   identity, create missing directories, hash content, or move anything.
5. `WindowsRelativeOpen.CreateDirectoryChildForMove` may create one child with create-new semantics
   under a retained parent handle. It rejects occupied names, validates the new directory, and checks
   that its volume matches the parent. Callers may use it only after the operation's Pending record
   is durable; they must retain the returned handle and validate every created component.

## Consequences

- Synthetic Windows tests cover anchor replacement detection, parent rename blocking, and permitted
  child creation while the chain is held.
- The current host test runner stalls before cases execute; these tests are not verified as passing.
- The executor adapter must open separate chains for source and destination, ensure both captured
  anchor identities and volumes agree, create missing destination descendants only after Pending is
  journaled, then open/hash the source and invoke the no-replace mover while retaining both chains.
- This primitive is not wired to the app. It is not a security boundary against a malicious
  administrator and needs race testing on Windows NTFS before execution can be enabled.

## Verification update (2026-11-26)

The anchor-replacement, parent-rename-blocking and permitted-child-creation fixtures now pass on
Windows x64 build 26200. The anchor-replacement fixture now asserts the dedicated
`ReviewedRootChangedException` (ADR 0010). Race behavior remains unverified.
