# 06 — Implementation and release roadmap

## Phase 0 — Feasibility and setup
Create solution, projects, dependency boundaries, CI and test harness. Validate Windows file identity, safe no-replace rename relative to validated directory handles, NTFS/reparse/hard-link checks, and crash journal design using synthetic test files. If safety cannot be achieved, keep execution disabled and report blocker. Commit architecture decision records.

## Phase 1 — Read-only organizer
Build rule engine, path validation, scanner, immutable plan, collision logic, WPF shell, folder selection and preview UI. Unit tests and Windows scan tests. Deliver a working dry-run only.

## Phase 2 — Execution and recovery
Implement SQLite journal, durable state transitions, validated move service, progress and cancellation, startup reconciliation, summary and history. Run crash/race/conflict tests before enabling Execute.

## Phase 3 — Undo and configuration
Undo journal and recovery, rule editor, settings persistence, filters, CSV export, accessibility and themes. Run full acceptance suite.

## Phase 4 — Release candidate
Performance measurements, clean machine test, dependency/license/security review, documentation, screenshots and portable Windows x64 ZIP. Publish versioned build with SHA-256 checksum. Optional installer and code signing later; signing certificate may cost money. Warn users honestly about unsigned publisher/SmartScreen prompts; never instruct them to disable security protections.

## Current status (2026-11-30)
Phases 1–3 are implemented in source: read-only preview, journaled execution behind explicit
confirmation, recovery inspection, history, CSV export, settings, rules, exclusions, themes and
hash-bound repeatable undo. Phase 4 is partly prepared: a self-contained x64 ZIP, SHA-256 checksum,
privacy notice and third-party notices are produced locally. The package is unsigned and has only been
launched on a developer host, not a clean machine. Real process-kill, power-loss, disk-full,
multi-process and Windows 11 clean-machine gates remain open. See `docs/05-TESTING.md` for the exact
gate status.

## Distribution proposal
Product page on https://www.complextoeasy.com with download, screenshots, changelog, system requirements, privacy notice, support/feedback contact and checksum. GitHub Releases optional; decide source-code visibility and product license with owner. No auto-update in MVP. User approves all external publication.

## Future candidates (not v1)
- v1.1: saved profiles, safe category templates, duplicate detection (read-only), richer reports.
- v1.2: opt-in folder monitoring/scheduling with new consent and recovery design, copy mode with separate safety specification.
- v2: Android organizer redesigned for scoped storage and user-selected document access; shared rule semantics, not assumed Windows API parity. Optional premium features and local-network integration after demand validation.

## Definition of done per phase
Source changes, tests, build results, docs updates, known limitations and next steps. No speculative features. Keep a CHANGELOG.md and an implementation status checklist in the repo. Estimate effort only after native safety feasibility is proven.
