# Releasing

This document describes how an official build is produced. Publishing, signing, uploading and
deploying are owner actions; a coding agent must not perform them without explicit authorization.

## Before you build

1. Confirm the release gate status in [`05-TESTING.md`](05-TESTING.md). Do not describe a build
   as certified, signed or clean-machine tested unless it actually is.
2. Start from a clean working tree on `master`.
3. Run the full verification:

   ```powershell
   dotnet restore CTE.FileOrganizer.sln --locked-mode
   dotnet build CTE.FileOrganizer.sln -c Release --no-restore
   dotnet test CTE.FileOrganizer.sln -c Release --no-build --no-restore
   ```

4. Update `CHANGELOG.md` and `IMPLEMENTATION_STATUS.md` with what changed and what was verified.
5. Commit every change. The package records the commit and refuses to claim a clean tree when the
   tree is dirty.

## Build the package

```powershell
pwsh -NoProfile -File scripts/publish.ps1
```

This writes, under `artifacts/`:

- `CTE.FileOrganizer-win-x64.zip` - self-contained, unsigned, no PDBs
- `CTE.FileOrganizer-win-x64.sha256` - lowercase SHA-256

The script does not upload, sign, install or launch anything. Record the exact hash and size.

## Tag and publish

Use a pre-release tag while the build is unsigned and the gates are open, for example
`v1.0.0-beta.1`.

```powershell
git tag -a v1.0.0-beta.1 -m "CTE File Organizer v1.0.0-beta.1"
git push origin master
git push origin v1.0.0-beta.1
```

Create the GitHub release for that tag and attach both files:

- `CTE.FileOrganizer-win-x64.zip`
- `CTE.FileOrganizer-win-x64.sha256`

Put the version, SHA-256, size and known limitations in the release body. Mark it **pre-release**
while the build is unsigned. The notes in `docs/release-notes/` are the source text.

With the GitHub CLI:

```powershell
gh release create v1.0.0-beta.1 `
  artifacts/CTE.FileOrganizer-win-x64.zip `
  artifacts/CTE.FileOrganizer-win-x64.sha256 `
  --title "CTE File Organizer v1.0.0-beta.1 (unsigned beta)" `
  --notes-file docs/release-notes/v1.0.0-beta.1.md `
  --prerelease
```

Without the CLI, create the release in the GitHub web UI and upload the same two files.

## Make the repository public

A private repository's release assets are not downloadable by the public. If this is the first
public release, change visibility under **Settings > General > Danger Zone** and confirm the
repository name. Do this only after the license, README, security policy and release notes are in
place.

## Update the website

The product page lives in the separate `ComplexToEasyWeb` repository at
`/products/cte-file-organizer`. Update:

- the download link and version
- the SHA-256 and file size
- the changelog entry
- any known-limitation text

Then build and deploy the site through its normal process. Verify the published page downloads the
exact asset and that the checksum matches.

## After publishing

- Verify the asset downloads without authentication and its hash matches the `.sha256`.
- Confirm the release is marked pre-release while unsigned.
- Do not claim code signing, a clean-machine pass or crash certification unless it happened.
- Keep `artifacts/` out of git; it is ignored.
