using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>The implementation must validate roots and collect snapshots without changing user files.</summary>
public interface IReadOnlyScanSource
{
    Task<ScanResult> ScanAsync(string sourceRoot, string destinationRoot, bool recursive,
        IProgress<ScanProgress>? progress, CancellationToken cancellationToken,
        ExclusionRules? exclusions = null);
}

public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed record ScanProgress(int ScannedFiles, long ScannedBytes);
public sealed record ScanIssue(string Path, string Reason);
public sealed record ScanResult(string SourceRoot, string DestinationRoot,
    IReadOnlyList<FileSnapshot> Files, IReadOnlyList<string> OccupiedDestinations,
    IReadOnlyList<ScanIssue> Issues)
{
    public DirectoryIdentity? SourceRootIdentity { get; init; }
    public DirectoryIdentity? DestinationRootIdentity { get; init; }
}
public sealed record PreviewResult(OrganizationPlan Plan, IReadOnlyList<ScanIssue> Issues);

/// <summary>Coordinates read-only scan and planning. The source is responsible for all path safety checks.</summary>
public sealed class PreviewService(IReadOnlyScanSource source, IClock clock)
{
    public async Task<PreviewResult> CreateAsync(string sourceRoot, string destinationRoot, bool recursive,
        IReadOnlyList<OrganizationRule> rules, FolderMode mode, ConflictPolicy conflictPolicy,
        IProgress<ScanProgress>? progress, CancellationToken cancellationToken,
        ExclusionRules? exclusions = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scan = await source.ScanAsync(sourceRoot, destinationRoot, recursive, progress, cancellationToken,
            exclusions).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var plan = OrganizationPlanner.Create(scan.SourceRoot, scan.DestinationRoot, scan.Files, rules,
            scan.OccupiedDestinations, mode, conflictPolicy, clock.UtcNow, cancellationToken);
        plan = plan with
        {
            SourceRootIdentity = scan.SourceRootIdentity,
            DestinationRootIdentity = scan.DestinationRootIdentity
        };
        return new PreviewResult(plan, scan.Issues.ToArray());
    }
}
