# ADR 0002 — Sync-root classification during root validation

Status: accepted (Phase 1)

## Context

`02-SAFETY.md` requires conservative exclusion of known sync roots and cloud placeholder
attributes, and explicitly notes that detection is not exhaustive. An earlier implementation
required every ancestor to be *positively proven* not synchronized. It called
`CfGetSyncRootInfoByHandle` and treated any failure as "unknown", then rejected the folder.

On the test machine (`Windows 11`, `cldflt` running, no `SyncRootManager` entries) the API returns
`0x80070001` (`ERROR_INVALID_FUNCTION`) for ordinary non-cloud directories. As a result every real
folder was rejected and no read-only preview was possible.

## Decision

A directory is treated as a sync/cloud location only on positive evidence:

1. cloud/placeholder file attributes are present, or
2. `CfGetSyncRootInfoByHandle` succeeds for the handle.

Registered `SyncRootManager` paths, OneDrive environment paths and common provider folder names are
still excluded separately by path before ancestor facts are evaluated. A missing
`SyncRootManager` key means "no registered roots", not an unverifiable state.

API failure on a non-cloud handle is not treated as unknown. It is the normal result for ordinary
NTFS directories and cannot distinguish "no provider" from "provider using another mechanism".

## Consequences

- Root validation can accept ordinary local folders, enabling a read-only preview.
- Detection remains intentionally non-exhaustive, as the safety specification states. A provider
  that neither registers a sync root nor sets cloud attributes may be missed.
- No execution, journal or move capability is enabled by this decision. Execution still requires
  the Phase 0/2 safety work and explicit confirmation.
- Revisit before Phase 2 if a reliable provider-independent check becomes available.
