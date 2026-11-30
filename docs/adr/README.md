# Architecture decision records

ADRs record the context and decision at the time they were accepted. A status line such as
"execution remains disabled" describes that historical point, not the current build. For the current
implementation and gate status see `IMPLEMENTATION_STATUS.md` and `docs/05-TESTING.md`.

Superseding decisions:

- ADR 0017 enables the journaled executor in the WPF shell; ADR 0005, 0009 and 0010 remain the
  execution and scope-change design records.
- ADR 0018 defines hash-bound, non-creating, repeatable partial undo.
- ADR 0019 defines the self-contained local package and checksum workflow.
- ADR 0020 adds local-only Settings and About screens, including a preference reset that cannot erase
  the journal.
