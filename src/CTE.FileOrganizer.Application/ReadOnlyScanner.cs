using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>All fields must be based on validated, no-follow filesystem inspection.</summary>
public sealed record ScanEntry(string FullPath, string Name, bool IsDirectory, bool SafetyVerified,
    FileSnapshot? Snapshot, string? SkipReason);

/// <summary>A provider uses this only for a safe access failure with no uncertain security state.</summary>
public sealed class ScanDirectoryUnavailableException(string message) : IOException(message);

public interface ISafeScanFileSystem
{
    IAsyncEnumerable<ScanEntry> EnumerateDirectoryAsync(string directory, CancellationToken cancellationToken);
    /// <summary>Returns the no-follow handle identity of an already validated directory root.</summary>
    Task<DirectoryIdentity?> GetDirectoryIdentityAsync(string directory, CancellationToken cancellationToken);
    /// <summary>Returns every occupied candidate destination needed by the planner, or fails if completeness cannot be established.</summary>
    Task<IReadOnlyList<string>> GetOccupiedDestinationsAsync(string destinationRoot, CancellationToken cancellationToken);
}

/// <summary>Sequential read-only traversal. A platform implementation must enforce safety at each open.</summary>
public sealed class ReadOnlyScanner(RootValidator validator, ISafeScanFileSystem fileSystem,
    IReadOnlyCollection<string> outputDirectories) : IReadOnlyScanSource
{
    private static readonly HashSet<string> ExcludedNames = new(StringComparer.OrdinalIgnoreCase)
        { ".git", ".svn", ".hg", "node_modules", ".vs" };

    public async Task<ScanResult> ScanAsync(string sourceRoot, string destinationRoot, bool recursive,
        IProgress<ScanProgress>? progress, CancellationToken cancellationToken,
        ExclusionRules? exclusions = null)
    {
        var excluded = exclusions ?? ExclusionRules.None;
        var validation = await validator.ValidateAsync(sourceRoot, destinationRoot, cancellationToken).ConfigureAwait(false);
        if (!validation.IsValid) throw new InvalidOperationException(validation.Reason);
        var source = validation.Source!;
        var destination = validation.Destination!;
        var sourceIdentity = await fileSystem.GetDirectoryIdentityAsync(source, cancellationToken).ConfigureAwait(false);
        var destinationIdentity = await fileSystem.GetDirectoryIdentityAsync(destination, cancellationToken).ConfigureAwait(false);
        if (!ValidIdentity(sourceIdentity, validation.VolumeIdentity) ||
            !ValidIdentity(destinationIdentity, validation.VolumeIdentity))
            throw new InvalidOperationException("A selected root identity could not be verified.");
        var files = new List<FileSnapshot>();
        var issues = new List<ScanIssue>();
        var pending = new Stack<string>();
        pending.Push(source);
        long bytes = 0;
        while (pending.TryPop(out var directory))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
            await foreach (var entry in fileSystem.EnumerateDirectoryAsync(directory, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!WindowsPathPolicy.IsSafeSegment(entry.Name))
                {
                    issues.Add(new(directory, "An entry had an unsupported name and was skipped."));
                    continue;
                }
                if (!WindowsPathPolicy.TryNormalize(entry.FullPath, out var path) ||
                    !string.Equals(path, directory + "\\" + entry.Name, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The scan provider returned an invalid entry path.");
                if (!entry.SafetyVerified)
                {
                    issues.Add(new(path, entry.SkipReason ?? "Safety could not be verified."));
                    continue;
                }
                if (entry.IsDirectory)
                {
                    if (!recursive || ExcludedNames.Contains(entry.Name) || excluded.ExcludesFolder(entry.Name))
                        continue;
                    if (WindowsPathPolicy.IsSameOrDescendant(path, destination) && !string.Equals(source, destination, StringComparison.OrdinalIgnoreCase)) continue;
                    if (string.Equals(directory, source, StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(source, destination, StringComparison.OrdinalIgnoreCase) &&
                        outputDirectories.Contains(entry.Name, StringComparer.OrdinalIgnoreCase)) continue;
                    pending.Push(path);
                    continue;
                }
                if (entry.Snapshot is null || !string.Equals(entry.Snapshot.FullPath, path, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(entry.Snapshot.FileName, entry.Name, StringComparison.Ordinal) || entry.Snapshot.SizeBytes < 0 ||
                    !string.Equals(entry.Snapshot.Extension, Path.GetExtension(entry.Name), StringComparison.OrdinalIgnoreCase) ||
                    string.IsNullOrWhiteSpace(entry.Snapshot.FileId) ||
                    !string.Equals(entry.Snapshot.VolumeId, validation.VolumeIdentity, StringComparison.OrdinalIgnoreCase))
                {
                    issues.Add(new(path, "File metadata or identity could not be verified."));
                    continue;
                }
                if (excluded.ExcludesFile(entry.Snapshot.Extension)) continue;
                files.Add(entry.Snapshot);
                bytes = checked(bytes + entry.Snapshot.SizeBytes);
                progress?.Report(new(files.Count, bytes));
            }
            }
            catch (ScanDirectoryUnavailableException)
            {
                issues.Add(new(directory, "The folder could not be read and was skipped."));
            }
        }
        var occupied = await fileSystem.GetOccupiedDestinationsAsync(destination, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        var sorted = files.OrderBy(file => file.FullPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(file => file.FullPath, StringComparer.Ordinal).ToArray();
        return new ScanResult(source, destination, Array.AsReadOnly(sorted), Array.AsReadOnly(occupied.ToArray()),
            Array.AsReadOnly(issues.ToArray()))
        {
            SourceRootIdentity = sourceIdentity,
            DestinationRootIdentity = destinationIdentity
        };
    }

    private static bool ValidIdentity(DirectoryIdentity? identity, string? expectedVolume) =>
        identity is { FileId.Length: > 0, VolumeId.Length: > 0 } &&
        string.Equals(identity.VolumeId, expectedVolume, StringComparison.OrdinalIgnoreCase);
}
