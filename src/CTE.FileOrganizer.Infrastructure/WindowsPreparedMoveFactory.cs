using System.Security.Cryptography;
using System.ComponentModel;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Prepares a stable source handle and, only after the executor has journaled Pending, optionally
/// creates missing destination folders and invokes the guarded no-replace mover. Undo sets
/// <paramref name="createDestinationDirectories"/> to false so a removed original folder is a skip,
/// not a new directory. This factory still requires NTFS race/crash validation before release.
/// </summary>
public sealed class WindowsPreparedMoveFactory(RootValidator rootValidator, IRootInspection inspection,
    bool createDestinationDirectories = true, bool allowDestinationAboveSource = false)
    : IPreparedMoveFactory
{
    public async Task<IPreparedMove> PrepareAsync(OrganizationPlan plan, PlannedOperation operation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(operation);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (plan.SourceRootIdentity is null || plan.DestinationRootIdentity is null ||
            operation.Status != PlanStatus.Ready || string.IsNullOrWhiteSpace(operation.Destination))
            throw new InvalidOperationException("The reviewed operation is missing required safety data.");

        RootValidationResult validation;
        ProtectedLocations protectedLocations;
        try
        {
            validation = await rootValidator.ValidateAsync(plan.SourceRoot, plan.DestinationRoot,
                cancellationToken, allowDestinationAboveSource).ConfigureAwait(false);
            if (!validation.IsValid || validation.VolumeIdentity is null)
                throw new ReviewedRootChangedException("The reviewed roots no longer pass safety checks.");
            protectedLocations = await inspection.GetProtectedLocationsAsync(cancellationToken).ConfigureAwait(false)
                ?? throw new ReviewedRootChangedException("Protected destination paths could not be verified.");
            if (protectedLocations.Subtrees.Count == 0 || protectedLocations.ExactRoots.Count == 0)
                throw new ReviewedRootChangedException("Protected destination paths could not be verified.");
        }
        catch (ReviewedRootChangedException) { throw; }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException or
                                   NotSupportedException or System.Security.SecurityException)
        {
            throw new ReviewedRootChangedException("The reviewed roots could not be revalidated.", ex);
        }
        var protectedSubtrees = NormalizeProtectedSubtrees(protectedLocations.Subtrees);
        var protectedExactRoots = NormalizeProtectedSubtrees(protectedLocations.ExactRoots);
        var sourceParentPath = Path.GetDirectoryName(operation.Source.FullPath);
        var destinationParentPath = Path.GetDirectoryName(operation.Destination);
        if (sourceParentPath is null || destinationParentPath is null)
            throw new IOException("A planned file path has no parent directory.");

        WindowsMoveDirectoryChain? sourceChain = null;
        WindowsMoveDirectoryChain? destinationChain = null;
        SafeFileHandle? sourceHandle = null;
        FileStream? sourceStream = null;
        try
        {
            try
            {
                sourceChain = await WindowsMoveDirectoryChain.OpenAsync(plan.SourceRoot,
                    plan.SourceRootIdentity, sourceParentPath, inspection, cancellationToken).ConfigureAwait(false);
                destinationChain = await WindowsMoveDirectoryChain.OpenAsync(plan.DestinationRoot,
                    plan.DestinationRootIdentity, plan.DestinationRoot, inspection, cancellationToken).ConfigureAwait(false);
            }
            catch (ReviewedRootChangedException) { throw; }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException or
                                       NotSupportedException or System.Security.SecurityException)
            {
                throw new ReviewedRootChangedException(
                    "A reviewed root or ancestor could not be revalidated.", ex);
            }
            if (!string.Equals(plan.SourceRootIdentity.VolumeId, validation.VolumeIdentity, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(plan.DestinationRootIdentity.VolumeId, validation.VolumeIdentity, StringComparison.OrdinalIgnoreCase))
                throw new ReviewedRootChangedException("The reviewed roots changed volume.");

            sourceHandle = WindowsRelativeOpen.OpenFileForMove(sourceChain.Leaf, operation.Source.FileName);
            var before = WindowsFileInspection.Inspect(sourceHandle);
            if (!MatchesSnapshot(before, operation.Source))
                throw new IOException("The source file changed after scanning.");

            sourceStream = new FileStream(sourceHandle, FileAccess.Read, 128 * 1024, isAsync: false);
            sourceHandle = null; // The stream now owns the stable handle.
            var hash = await HashAsync(sourceStream, cancellationToken).ConfigureAwait(false);
            var afterHash = WindowsFileInspection.Inspect(sourceStream.SafeFileHandle);
            if (!MatchesSnapshot(afterHash, operation.Source))
                throw new IOException("The source file changed while it was being verified.");

            return new PreparedMove(plan, operation, sourceChain, destinationChain, sourceStream, hash,
                protectedSubtrees, protectedExactRoots, createDestinationDirectories);
        }
        catch
        {
            sourceStream?.Dispose();
            sourceHandle?.Dispose();
            sourceChain?.Dispose();
            destinationChain?.Dispose();
            throw;
        }
    }

    private sealed class PreparedMove(OrganizationPlan plan, PlannedOperation operation,
        WindowsMoveDirectoryChain sourceChain, WindowsMoveDirectoryChain destinationChain,
        FileStream sourceStream, string sha256, IReadOnlyList<string> protectedSubtrees,
        IReadOnlyList<string> protectedExactRoots, bool createDestinationDirectories) : IPreparedMove
    {
        private readonly List<SafeFileHandle> destinationChildren = [];
        private bool committed;
        private bool disposed;

        public PreparedMoveOutcome Outcome => PreparedMoveOutcome.Ready;
        public string Reason => "Source identity, metadata and hash were verified.";
        public string? Sha256 => sha256;

        public async Task<MoveCommitOutcome> CommitAsync(CancellationToken cancellationToken)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (committed) throw new InvalidOperationException("A prepared move can only be committed once.");
            committed = true;
            var moveAttempted = false;
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                // Revalidate before creating any destination folder or mutating either tree.
                var current = WindowsFileInspection.Inspect(sourceStream.SafeFileHandle);
                if (!MatchesSnapshot(current, operation.Source)) return MoveCommitOutcome.Rejected;
                var parent = await OpenOrCreateDestinationParentAsync(cancellationToken).ConfigureAwait(false);

                moveAttempted = true;
                var result = WindowsSafeFileMover.Move(sourceStream.SafeFileHandle, sourceChain.Leaf,
                    operation.Source.FileName, parent, Path.GetFileName(operation.Destination!), CancellationToken.None);
                if (result.Outcome == WindowsMoveOutcome.DestinationExists || result.Outcome == WindowsMoveOutcome.Rejected)
                    return MoveCommitOutcome.Rejected;
                if (result.Outcome != WindowsMoveOutcome.Moved) return MoveCommitOutcome.Uncertain;

                var movedFacts = WindowsFileInspection.Inspect(sourceStream.SafeFileHandle);
                if (!MatchesSnapshot(movedFacts, operation.Source)) return MoveCommitOutcome.Uncertain;
                var afterMoveHash = await HashAsync(sourceStream, CancellationToken.None).ConfigureAwait(false);
                return string.Equals(afterMoveHash, sha256, StringComparison.OrdinalIgnoreCase)
                    ? MoveCommitOutcome.Moved
                    : MoveCommitOutcome.Uncertain;
            }
            catch (ReviewedRootChangedException) when (!moveAttempted) { throw; }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return MoveCommitOutcome.Rejected;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or
                                       ArgumentException or NotSupportedException or System.Security.SecurityException)
            {
                return moveAttempted ? MoveCommitOutcome.Uncertain : MoveCommitOutcome.Rejected;
            }
            catch (Exception)
            {
                return moveAttempted ? MoveCommitOutcome.Uncertain : MoveCommitOutcome.Rejected;
            }
        }

        public ValueTask DisposeAsync()
        {
            if (disposed) return ValueTask.CompletedTask;
            disposed = true;
            for (var i = destinationChildren.Count - 1; i >= 0; i--) destinationChildren[i].Dispose();
            sourceStream.Dispose();
            sourceChain.Dispose();
            destinationChain.Dispose();
            return ValueTask.CompletedTask;
        }

        private Task<SafeFileHandle> OpenOrCreateDestinationParentAsync(CancellationToken cancellationToken)
        {
            var destinationParent = Path.GetDirectoryName(operation.Destination!)!;
            var relative = Path.GetRelativePath(plan.DestinationRoot, destinationParent);
            if (relative == ".") return Task.FromResult(destinationChain.Leaf);
            if (!WindowsPathPolicy.TryNormalize(destinationParent, out var normalizedParent) ||
                !WindowsPathPolicy.IsSameOrDescendant(normalizedParent, plan.DestinationRoot))
                throw new IOException("The destination parent is outside the reviewed root.");

            var current = destinationChain.Leaf;
            var currentPath = plan.DestinationRoot;
            foreach (var segment in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!WindowsPathPolicy.IsSafeSegment(segment)) throw new IOException("The destination path is unsupported.");
                var nextPath = currentPath + "\\" + segment;
                if (protectedSubtrees.Any(root => WindowsPathPolicy.IsSameOrDescendant(nextPath, root)))
                    throw new IOException("The planned destination is within a protected location.");
                if (protectedExactRoots.Any(root => string.Equals(nextPath, root, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException("The planned destination is a protected root.");
                SafeFileHandle child;
                try { child = WindowsRelativeOpen.OpenDirectoryForMove(current, segment); }
                catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3)
                {
                    if (!createDestinationDirectories)
                        throw new IOException(
                            "The destination folder is missing; undo does not create folders.");
                    child = WindowsRelativeOpen.CreateDirectoryChildForMove(current, segment);
                }
                try { VerifyDestinationDirectory(child, nextPath, plan.DestinationRootIdentity!.VolumeId); }
                catch { child.Dispose(); throw; }
                destinationChildren.Add(child);
                current = child;
                currentPath = nextPath;
            }
            return Task.FromResult(current);
        }

        private static void VerifyDestinationDirectory(SafeFileHandle handle, string path, string volume)
        {
            var facts = WindowsDirectoryInspection.Inspect(handle);
            if (facts.Exists != true || facts.IsDirectory != true || facts.IsReparsePoint != false ||
                facts.IsHiddenOrSystem != false || facts.IsCloudOrSync != false || facts.IsCaseSensitive != false)
                throw new ReviewedRootChangedException(
                    "A destination directory is unsafe or could not be verified.");
            var identity = WindowsFileInspection.Inspect(handle);
            if (!string.Equals(identity.VolumeId, volume, StringComparison.OrdinalIgnoreCase))
                throw new ReviewedRootChangedException("A destination directory changed volume.");
            if (string.IsNullOrWhiteSpace(path)) throw new IOException("A destination directory path is invalid.");
        }
    }

    private static bool MatchesSnapshot(WindowsFileFacts facts, FileSnapshot snapshot) =>
        string.Equals(facts.VolumeId, snapshot.VolumeId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(facts.FileId, snapshot.FileId, StringComparison.OrdinalIgnoreCase) &&
        facts.Length == snapshot.SizeBytes &&
        facts.LastWriteUtc == snapshot.LastModifiedLocal.ToUniversalTime();

    private static string[] NormalizeProtectedSubtrees(IEnumerable<string> paths)
    {
        var normalized = new List<string>();
        foreach (var path in paths)
        {
            if (!WindowsPathPolicy.TryNormalize(path, out var value))
                throw new IOException("Protected destination path information is invalid.");
            normalized.Add(value);
        }
        return normalized.ToArray();
    }

    private static async Task<string> HashAsync(FileStream stream, CancellationToken cancellationToken)
    {
        stream.Position = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = await stream.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false);
            if (read == 0) break;
            hash.AppendData(buffer, 0, read);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
