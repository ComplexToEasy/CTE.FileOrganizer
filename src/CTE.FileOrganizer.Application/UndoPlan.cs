using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>Handle-derived identities for the two roots involved in a reverse move.</summary>
public interface IUndoRootIdentitySource
{
    Task<DirectoryIdentity?> GetDirectoryIdentityAsync(string directory, CancellationToken cancellationToken);
}

/// <summary>A reverse plan built only from completed operations with a verified SHA-256.</summary>
public sealed record UndoPlan(PlanReview Review, int Eligible, int Skipped);

/// <summary>
/// Builds a reverse plan without touching the filesystem. Only operations that the executor marked
/// Completed with a verified hash are eligible; ambiguous, incomplete or malformed records are never
/// guessed. Every eligible row carries the original SHA-256 so execution re-verifies the exact bytes
/// before moving anything back.
/// </summary>
public static class UndoPlanBuilder
{
    private static readonly IReadOnlySet<string> NoReversedPaths =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Builds a plan when no earlier undo has reversed anything.</summary>
    public static UndoPlan Build(JournalRun run, IReadOnlyList<JournalOperation> operations,
        DirectoryIdentity sourceIdentity, DirectoryIdentity destinationIdentity, DateTimeOffset createdUtc) =>
        Build(run, operations, NoReversedPaths, sourceIdentity, destinationIdentity, createdUtc);

    /// <param name="alreadyReversedOriginalPaths">
    /// Normalized original paths that an earlier undo already moved back. They are never reversed twice.
    /// </param>
    public static UndoPlan Build(JournalRun run, IReadOnlyList<JournalOperation> operations,
        IReadOnlySet<string> alreadyReversedOriginalPaths, DirectoryIdentity sourceIdentity,
        DirectoryIdentity destinationIdentity, DateTimeOffset createdUtc)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(operations);
        ArgumentNullException.ThrowIfNull(alreadyReversedOriginalPaths);
        ArgumentNullException.ThrowIfNull(sourceIdentity);
        ArgumentNullException.ThrowIfNull(destinationIdentity);
        if (run.Status != JournalRunStatus.Completed)
            throw new InvalidOperationException("Only a completed run can be undone.");
        if (run.UndoOfRunId is not null)
            throw new InvalidOperationException("An undo run cannot itself be undone in this build.");
        if (!WindowsPathPolicy.TryNormalize(run.SourceRoot, out var originalRoot) ||
            !WindowsPathPolicy.TryNormalize(run.DestinationRoot, out var organizedRoot))
            throw new InvalidOperationException("The recorded roots are invalid.");

        var completed = operations
            .Where(item => item.Status == JournalOperationStatus.Completed)
            .ToArray();
        var eligible = completed
            .Where(item => IsEligible(item, originalRoot, organizedRoot, sourceIdentity.VolumeId) &&
                           WindowsPathPolicy.TryNormalize(item.OriginalPath, out var originalPath) &&
                           !alreadyReversedOriginalPaths.Contains(originalPath))
            .OrderByDescending(item => item.Sequence)
            .ToArray();

        var planned = eligible.Select(item =>
        {
            var name = Path.GetFileName(item.DestinationPath);
            var snapshot = new FileSnapshot(item.DestinationPath, name, Path.GetExtension(name),
                item.SourceLength, item.SourceLastWriteUtc.ToLocalTime(), item.SourceVolumeId,
                item.SourceFileId);
            return new PlannedOperation(snapshot, item.OriginalPath, item.MatchedRule,
                PlanStatus.Ready, "Undo a completed move; the original path must be free.")
            {
                ExpectedSha256 = item.Sha256
            };
        }).ToArray();

        var plan = new OrganizationPlan(Guid.NewGuid(), createdUtc.ToUniversalTime(),
            run.DestinationRoot, run.SourceRoot, ConflictPolicy.Skip, planned)
        {
            SourceRootIdentity = sourceIdentity,
            DestinationRootIdentity = destinationIdentity
        };
        return new(PlanReview.Create(plan, Guid.NewGuid()), eligible.Length,
            completed.Length - eligible.Length);
    }

    private static bool IsEligible(JournalOperation item, string originalRoot, string organizedRoot,
        string volumeId)
    {
        if (!JournalRules.IsSha256(item.Sha256)) return false;
        if (item.SourceLength < 0) return false;
        if (!string.Equals(item.SourceVolumeId, volumeId, StringComparison.OrdinalIgnoreCase)) return false;
        if (string.IsNullOrWhiteSpace(item.SourceFileId) ||
            item.SourceFileId.Length > JournalRules.MaxIdentityLength) return false;
        if (!WindowsPathPolicy.TryNormalize(item.OriginalPath, out var originalPath) ||
            !WindowsPathPolicy.TryNormalize(item.DestinationPath, out var organizedPath)) return false;
        if (string.Equals(originalPath, organizedPath, StringComparison.OrdinalIgnoreCase)) return false;
        if (!WindowsPathPolicy.IsSameOrDescendant(originalPath, originalRoot) ||
            string.Equals(originalPath, originalRoot, StringComparison.OrdinalIgnoreCase)) return false;
        if (!WindowsPathPolicy.IsSameOrDescendant(organizedPath, organizedRoot) ||
            string.Equals(organizedPath, organizedRoot, StringComparison.OrdinalIgnoreCase)) return false;
        return true;
    }
}
