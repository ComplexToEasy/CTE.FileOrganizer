# Third-party notices

CTE File Organizer is built with .NET 10 and the packages below. Versions are pinned centrally in
`Directory.Packages.props`; the resolved dependency graph is recorded in the project lock files.
This list is a summary, not legal advice. Verify the current license text in each package before
distribution.

| Component | Version | License | Project |
|---|---|---|---|
| .NET runtime and WPF | 10.0 | MIT | https://github.com/dotnet/runtime |
| Microsoft.Data.Sqlite | 10.0.15 | MIT | https://github.com/dotnet/efcore |
| Microsoft.Data.Sqlite.Core | 10.0.15 | MIT | https://github.com/dotnet/efcore |
| SQLitePCLRaw.bundle_e_sqlite3 | 2.1.13 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.core | 2.1.13 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.lib.e_sqlite3 | 2.1.13 | Apache-2.0 (package); SQLite is public domain | https://github.com/ericsink/SQLitePCL.raw |
| SQLitePCLRaw.provider.e_sqlite3 | 2.1.13 | Apache-2.0 | https://github.com/ericsink/SQLitePCL.raw |

Test-only packages (xUnit, Microsoft.NET.Test.Sdk and their transitive dependencies) are not part of
the published application.

The self-contained publish includes the .NET runtime and the native SQLite library. No proprietary
UI library, telemetry SDK, analytics package or network client is referenced by the application.
