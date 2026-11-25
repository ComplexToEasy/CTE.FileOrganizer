# Changelog

## Unreleased

- Started Phase 0 solution scaffold. File operations are not implemented.
- Added initial isolated Windows filesystem experiments, assembly-reference checks and Windows build workflow. These do not validate safe execution.
- Started the read-only organizer with built-in extension rules and an inactive preview shell.
- Added preliminary pure preview planning with case-insensitive destination reservations and conflict policies; it is not connected to a scanner or execution.
- Added injectable preview coordination, conservative recovery evidence classification and initial unit tests.
- Added fail-closed root-validation and read-only traversal coordinators with fake-provider tests; no production scanner is enabled.
- Added a partial Windows directory attribute and case-sensitivity probe; unknown sync status fails closed.
- Added preliminary protected-location and volume-identity inspection with explicit unknown-sync errors.
- Added positive Cloud Files sync-root detection and conservative known-folder exclusions; unverified status remains fail-closed.
- Added native file identity and hard-link metadata inspection with isolated Windows tests; real scanning remains disabled.
- Added immutable review selection and discovery of Windows-registered sync-root paths.
- Improved read-only scan coordination for safe directory failures and inconsistent snapshot metadata.
- Added streaming Windows directory enumeration from an already-open handle with an isolated fixture test.
- Added experimental handle-relative child opens and a synthetic parent-path replacement test; scanner remains disabled.
- Connected native direct-child metadata inspection to the planner in an isolated fixture; the application scanner is not yet enabled.
- Reject excluded or unexpected entry types after handle-relative opens.
- Added read-only handle-relative destination probing and planner support for unknown destination states.
- Connected preliminary asynchronous folder validation to the WPF shell; scanning and execution remain unavailable.
- Added a read-only Windows scan provider with handle-relative, no-follow ancestor traversal, identity/volume checks, exclusion rules and recursive destination occupancy.
- Connected Scan & Preview, layout/conflict options, summary counts and preview rows to the WPF shell; Organize remains disabled.
- Classified sync roots using positive evidence only and documented the decision in ADR 0002; execution remains unimplemented.
- Added immutable per-row include selection with select all/none, live included counts and a cooperative Cancel button; Organize remains disabled.
- Added a guarded handle-relative no-replace rename primitive with pre/post identity checks and isolated Windows tests; it is not wired to the app and execution remains disabled.
- Added a durable SQLite journal foundation with versioned schema, verified writes, explicit run/operation transitions, pending-operation queries and fail-closed journal errors; execution remains disabled.
- Enforced project-file dependency boundaries for the App composition project and added journal rule/integration tests.
- Added a single execution/undo lease using a user-scoped named mutex plus an exclusive app-owned lock file, and a read-only startup reconciliation service that records NotExecuted, RecoveredCompleted or Ambiguous without moving files; a `Reconciled` run status distinguishes observation after a crash from normal completion. Neither component has a production caller and execution remains disabled.
- Added sequential `PlanExecutor` orchestration for explicitly confirmed, non-stale `PlanReview` selections, with lease acquisition, pending-first journaling, cancellation between operations and fail-closed handling of uncertain outcomes. No production prepared-move adapter is registered, and execution remains disabled.
- Added synthetic executor unit tests for confirmation and stale-plan rejection, lease contention, journal-before-move ordering, cancellation between files, and ambiguous outcomes.
- Captured source and destination directory identities during read-only scan, carried them into reviewed plans, and made execution reject plans without them; documented in ADR 0006.
- Added executor preflight checks that included file paths remain inside the reviewed roots and that source/root volume identities agree.
- Added `WindowsRelativeOpen.OpenFileForMove`, which opens one source relative to a caller-validated parent with read/delete access, denies write sharing, and rejects unsafe or multi-link files; synthetic tests cover reading, write exclusion and hard links.
- Added `WindowsRelativeOpen.OpenDirectoryForMove`, which denies delete sharing while retaining a directory handle, to help pin an ancestor chain during later execution work.
- Added `WindowsMoveDirectoryChain` to reopen a path component-by-component, retain no-delete-share ancestor handles, reject unsafe/protected/sync-root paths, and compare the reviewed anchor identity; documented in ADR 0008.
- Added handle-relative `CreateDirectoryChildForMove`, which creates only a new safe child directory, refuses occupied names, verifies same-volume identity, and requires a durable Pending operation first.
- Added an unregistered `WindowsPreparedMoveFactory` foundation that revalidates roots and source metadata, hashes a stable no-write-shared handle, creates approved destination folders during commit, invokes the no-replace mover, and rehashes after a reported move; documented in ADR 0009.
- Added synthetic checks that missing root identity fails closed and Windows scan fixtures return root identities. Test execution remains blocked by the current host test-runner stall.
