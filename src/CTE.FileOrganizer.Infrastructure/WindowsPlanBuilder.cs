using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Builds a read-only plan against a destination handle already validated by the caller.
/// The plan is a snapshot; execution must revalidate it and never replace an existing file.
/// </summary>
public static class WindowsPlanBuilder
{
    public static OrganizationPlan Create(string sourceRoot, string destinationRoot, SafeFileHandle destinationHandle,
        IEnumerable<FileSnapshot> files, IEnumerable<OrganizationRule> rules, FolderMode mode,
        ConflictPolicy conflictPolicy, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!WindowsPathPolicy.TryNormalize(destinationRoot, out var normalizedRoot))
            throw new ArgumentException("A valid destination path is required.", nameof(destinationRoot));
        DestinationOccupancy Inspect(string candidate)
        {
            if (!WindowsPathPolicy.TryNormalize(candidate, out var normalized) ||
                !WindowsPathPolicy.IsSameOrDescendant(normalized, normalizedRoot) ||
                string.Equals(normalized, normalizedRoot, StringComparison.OrdinalIgnoreCase))
                return DestinationOccupancy.Unknown;
            var relative = normalized[(normalizedRoot.Length + 1)..];
            var parts = relative.Split('\\');
            return WindowsDestinationProbe.Check(destinationHandle, parts, cancellationToken) switch
            {
                DestinationPresence.Missing => DestinationOccupancy.Free,
                DestinationPresence.Occupied => DestinationOccupancy.Occupied,
                _ => DestinationOccupancy.Unknown
            };
        }
        return OrganizationPlanner.Create(sourceRoot, normalizedRoot, files, rules, Inspect, mode, conflictPolicy, now, cancellationToken);
    }
}
