# Security policy

## Supported versions

Only the latest public beta release is supported. This project does not provide a security
guarantee for older builds.

## Reporting a vulnerability

Please use GitHub's private vulnerability reporting:

1. Open the **Security** tab of this repository.
2. Choose **Report a vulnerability**.
3. Describe the issue, the version, and the smallest safe reproduction you can provide.

If private reporting is unavailable, open a short issue asking for a private channel and do not
post exploit details. Never include real personal file paths, file contents, journal databases or
other private data.

This is a volunteer project with no bug-bounty program. Reports are handled on a best-effort
basis.

## In scope

- Path traversal or escaping the reviewed source/destination roots
- Reparse-point, junction, symlink or hard-link escapes
- Overwriting, deleting or moving a file outside the reviewed plan
- Time-of-check/time-of-use races in scan, execution or undo
- Journal corruption or a false "completed" result
- CSV formula injection in history export
- Privilege escalation or an unexpected elevation request
- Any network request, telemetry or hidden data collection

## Out of scope

- SmartScreen or publisher warnings caused by the intentionally unsigned build
- Data loss caused by using the app without a backup
- Issues that require a malicious administrator or a already-compromised machine
- Feature requests, including code signing, installers and auto-update
