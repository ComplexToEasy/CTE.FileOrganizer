using System.Globalization;

namespace CTE.FileOrganizer.Core;

public enum FolderMode { Category, YearMonth, CategoryYearMonth }
public enum ConflictPolicy { Skip, RenameIncoming }
public enum PlanStatus { Ready, Unmatched, Conflict, Invalid }
public enum DestinationOccupancy { Free, Occupied, Unknown }
public sealed record DirectoryIdentity(string VolumeId, string FileId);

/// <summary>Metadata captured by a future validated scan. No files are read by the planner.</summary>
public sealed record FileSnapshot(string FullPath, string FileName, string Extension, long SizeBytes,
    DateTimeOffset LastModifiedLocal, string VolumeId, string FileId);

public sealed record PlannedOperation(FileSnapshot Source, string? Destination, string? MatchedRule,
    PlanStatus Status, string Reason)
{
    /// <summary>
    /// Optional SHA-256 captured earlier (for example by the original run being undone). When set,
    /// execution skips the file unless the prepared source still matches this hash exactly.
    /// </summary>
    public string? ExpectedSha256 { get; init; }
}

public sealed record OrganizationPlan(Guid Id, DateTimeOffset CreatedUtc, string SourceRoot,
    string DestinationRoot, ConflictPolicy ConflictPolicy, IReadOnlyList<PlannedOperation> Operations)
{
    /// <summary>Handle-derived identities captured during scan; required before execution.</summary>
    public DirectoryIdentity? SourceRootIdentity { get; init; }
    public DirectoryIdentity? DestinationRootIdentity { get; init; }
}

/// <summary>
/// Builds a preview from an already validated, immutable scan and an occupancy snapshot.
/// This is not a path-safety validator or authorization to execute a move.
/// </summary>
public static class OrganizationPlanner
{
    public static OrganizationPlan Create(string sourceRoot, string destinationRoot,
        IEnumerable<FileSnapshot> snapshots, IEnumerable<OrganizationRule> rules,
        IEnumerable<string> occupiedDestinations, FolderMode mode, ConflictPolicy conflictPolicy,
        DateTimeOffset createdUtc, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(occupiedDestinations);
        var occupied = new HashSet<string>(occupiedDestinations, StringComparer.OrdinalIgnoreCase);
        return Create(sourceRoot, destinationRoot, snapshots, rules,
            path => occupied.Contains(path) ? DestinationOccupancy.Occupied : DestinationOccupancy.Free,
            mode, conflictPolicy, createdUtc, cancellationToken);
    }

    /// <summary>Unknown destination states are skipped and never treated as free.</summary>
    public static OrganizationPlan Create(string sourceRoot, string destinationRoot,
        IEnumerable<FileSnapshot> snapshots, IEnumerable<OrganizationRule> rules,
        Func<string, DestinationOccupancy> inspectDestination, FolderMode mode, ConflictPolicy conflictPolicy,
        DateTimeOffset createdUtc, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationRoot);
        ArgumentNullException.ThrowIfNull(snapshots);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(inspectDestination);
        if (!Enum.IsDefined(mode) || !Enum.IsDefined(conflictPolicy)) throw new ArgumentOutOfRangeException(nameof(mode));
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DestinationOccupancy GetOccupancy(string path)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (reserved.Contains(path)) return DestinationOccupancy.Occupied;
            var result = inspectDestination(path);
            return Enum.IsDefined(result) ? result : DestinationOccupancy.Unknown;
        }
        var ruleList = rules.ToArray();
        var invalid = ruleList.Select(RuleMatcher.Validate).FirstOrDefault(error => error is not null);
        if (invalid is not null) throw new ArgumentException(invalid, nameof(rules));
        var operations = new List<PlannedOperation>();
        foreach (var file in snapshots)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var rule = RuleMatcher.Match(file, ruleList);
            if (rule is null)
            {
                operations.Add(new(file, null, null, PlanStatus.Unmatched, "No enabled rule matched."));
                continue;
            }
            if (!WindowsPathPolicy.IsSafeSegment(file.FileName) || !WindowsPathPolicy.IsSafeSegment(rule.Category))
            {
                operations.Add(new(file, null, rule.Name, PlanStatus.Invalid, "Invalid file or category name."));
                continue;
            }
            var year = file.LastModifiedLocal.ToString("yyyy", CultureInfo.InvariantCulture);
            var month = file.LastModifiedLocal.ToString("MM", CultureInfo.InvariantCulture);
            var folder = mode switch
            {
                FolderMode.Category => Path.Combine(destinationRoot, rule.Category),
                FolderMode.YearMonth => Path.Combine(destinationRoot, year, month),
                FolderMode.CategoryYearMonth => Path.Combine(destinationRoot, rule.Category, year, month),
                _ => throw new InvalidOperationException()
            };
            var destination = Path.Combine(folder, file.FileName);
            if (string.Equals(file.FullPath, destination, StringComparison.OrdinalIgnoreCase))
            {
                operations.Add(new(file, destination, rule.Name, PlanStatus.Invalid, "Source and destination are identical."));
                continue;
            }
            var occupancy = GetOccupancy(destination);
            if (occupancy == DestinationOccupancy.Unknown)
            {
                operations.Add(new(file, destination, rule.Name, PlanStatus.Conflict, "Destination could not be verified."));
                continue;
            }
            if (occupancy == DestinationOccupancy.Occupied)
            {
                if (conflictPolicy == ConflictPolicy.Skip)
                {
                    operations.Add(new(file, destination, rule.Name, PlanStatus.Conflict, "Destination is occupied or already reserved."));
                    continue;
                }
                var extension = Path.GetExtension(file.FileName);
                var stem = Path.GetFileNameWithoutExtension(file.FileName);
                var suffix = 1;
                do
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    destination = Path.Combine(folder, $"{stem} ({suffix++}){extension}");
                    occupancy = GetOccupancy(destination);
                } while (occupancy == DestinationOccupancy.Occupied && suffix < 100_000);
                if (occupancy == DestinationOccupancy.Unknown)
                {
                    operations.Add(new(file, destination, rule.Name, PlanStatus.Conflict, "Destination could not be verified."));
                    continue;
                }
                if (occupancy == DestinationOccupancy.Occupied)
                {
                    operations.Add(new(file, null, rule.Name, PlanStatus.Conflict, "No available suffix within the planning limit."));
                    continue;
                }
            }
            if (string.Equals(file.FullPath, destination, StringComparison.OrdinalIgnoreCase))
            {
                operations.Add(new(file, destination, rule.Name, PlanStatus.Invalid, "Source and destination are identical."));
                continue;
            }
            reserved.Add(destination);
            operations.Add(new(file, destination, rule.Name, PlanStatus.Ready, "Ready for review."));
        }
        return new(Guid.NewGuid(), createdUtc.ToUniversalTime(), sourceRoot, destinationRoot, conflictPolicy,
            Array.AsReadOnly(operations.ToArray()));
    }

}
