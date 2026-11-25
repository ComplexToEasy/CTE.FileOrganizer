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
