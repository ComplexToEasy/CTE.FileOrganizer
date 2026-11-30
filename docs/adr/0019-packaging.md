# ADR 0019 — Self-contained packaging and local checksums

## Status
Accepted for local release-candidate preparation; no artifact has been published or signed.

## Context
Phase 4 requires a portable Windows x64 ZIP, dependency/license review, privacy notice and a SHA-256
checksum. The project targets Windows 11 x64 and must not require a separately installed .NET runtime.

## Decision
- `scripts/publish.ps1` runs a self-contained `win-x64` `dotnet publish` with no PDB files and no
  ReadyToRun precompilation.
- It copies `THIRD-PARTY-NOTICES.md` and `PRIVACY.md` into the package and writes `BUILD-INFO.txt`
  with configuration, runtime, commit, dirty-tree flag, SDK version and explicit `Signed: no` and
  `Uploaded: no` lines.
- It creates one ZIP and a lowercase SHA-256 checksum file next to it.
- It never uploads, signs, installs, launches or modifies user data.
- The generated `artifacts/` directory stays out of version control.

## Consequences
The local package is reproducible in content but not guaranteed bit-for-bit identical across rebuilds
because ZIP metadata and the build environment vary. The recorded checksum identifies the exact
archive produced in one run. Signing and publication still require explicit owner authorization and
external review.
