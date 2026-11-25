# Agent instructions — mandatory

Read README.md and every file under docs/ before implementation. Follow the approved MVP only. Treat 02-SAFETY.md as authoritative. Do not implement destructive shortcuts, automated scheduling, duplicate deletion, telemetry, cloud, accounts or paid features in v1.

- Use C#, .NET 10 LTS, WPF, MVVM, nullable reference types, async operations and dependency injection. Target Windows 11 x64; Windows 10 is not a supported target for v1.
- Domain and planning logic must not depend on WPF or the real filesystem. Inject filesystem, clock and journal abstractions. Keep UI responsive, use cancellation tokens and bounded concurrency (execution is sequential in MVP).
- Default to dry-run. A scan or preview must not mutate user files. Every execution requires a reviewed plan and explicit user confirmation. Never overwrite, delete user data, follow reparse points, request elevation or operate on protected roots.
- Use tests with synthetic fixtures in isolated temporary directories. Never test against real user Downloads, Desktop, Documents or personal data. Do not run broad filesystem cleanup commands.
- Pin compatible dependencies and commit lock files. Verify licenses; avoid proprietary UI libraries. No secrets or absolute developer-machine paths in source. No network requests in runtime MVP.
- Implement in phases from 06-ROADMAP.md. Before each phase explain design and files to change. After each phase run available build/tests, report exact commands and results, and record remaining risks. Never claim Windows tests passed on a non-Windows host.
- Keep changes focused; do not silently rewrite unrelated files. Do not publish, sign, upload or deploy releases without user authorization. Do not fabricate benchmark or test results.
- If requirements are ambiguous, choose the safer behavior (skip/no change) and document the decision. Do not remove guards to make tests pass.
