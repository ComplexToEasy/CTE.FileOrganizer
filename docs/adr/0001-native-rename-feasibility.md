# ADR 0001: Handle-relative rename remains experimental

Status: guarded primitive validated on synthetic fixtures; execution still disabled.

The application must move only within a verified volume, never replace a destination and minimize substitution races. A path-based check followed by a path-based move does not establish those properties.

An isolated test using `SetFileInformationByHandle` with a directory handle returned Windows error 87; this observation alone does not identify the rejected argument. A separate experiment using `NtSetInformationFile` with a relative name and directory handle successfully moved a synthetic file to a sibling directory and rejected an existing target.

That experiment is now implemented as `WindowsSafeFileMover`, a guarded primitive with no application caller:

- Requires open, caller-validated source and destination directory handles.
- Requires a source handle opened with DELETE and no-follow semantics.
- Rejects hidden/system/reparse/cloud/case-sensitive directories, hidden/system/reparse/cloud files and hard-linked files.
- Verifies the source name still resolves to the supplied file identity before mutating.
- Requires the same volume, verifies the destination is absent, and uses `FILE_RENAME_INFO` with replacement disabled.
- Verifies destination identity after the rename and confirms the old name is absent. Post-rename verification failures return `Uncertain`, never success.

Tests on Windows build 26300 cover identity-preserving moves, no-replace behavior, hard-linked sources, source-name mismatch, invalid/reserved names and hidden destination directories. They do not establish safety against root or ancestor substitution, every check/use race, crash boundaries, journal recovery or case-sensitive filesystems. The temporary volume's filesystem has not been independently confirmed. The application must not enable execution until the journal, recovery and end-to-end race tests are implemented and pass.

Before any implementation is enabled, validate target and source handle identity and containment, volume and directory semantics, no-replace behavior, access checks and races; exercise journal crash/recovery and undo on Windows 11 NTFS. Review API support and maintenance implications. If a required guarantee cannot be established, fail closed.

References: [Microsoft FILE_RENAME_INFO](https://learn.microsoft.com/en-us/windows/win32/api/winbase/ns-winbase-file_rename_info), [Microsoft FILE_RENAME_INFORMATION](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/ntifs/ns-ntifs-_file_rename_information).
