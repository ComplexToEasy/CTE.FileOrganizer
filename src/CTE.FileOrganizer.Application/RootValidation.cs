using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>Facts must come from the operating system. Null means that a property could not be verified.</summary>
public sealed record DirectoryFacts(bool? Exists, bool? IsDirectory, bool? IsReparsePoint,
    bool? IsHiddenOrSystem, bool? IsCloudOrSync, bool? IsCaseSensitive);
public sealed record VolumeFacts(bool? IsFixed, bool? IsNtfs, string? Identity);
public sealed record ProtectedLocations(IReadOnlyList<string> Subtrees, IReadOnlyList<string> ExactRoots);
public sealed record RootValidationResult(bool IsValid, string Reason, string? Source = null,
    string? Destination = null, string? VolumeIdentity = null);

public interface IRootInspection
{
    Task<ProtectedLocations?> GetProtectedLocationsAsync(CancellationToken cancellationToken);
    Task<VolumeFacts?> GetVolumeAsync(string driveRoot, CancellationToken cancellationToken);
    Task<DirectoryFacts?> GetDirectoryAsync(string absolutePath, CancellationToken cancellationToken);
}

/// <summary>
/// Rejects unverifiable facts. This is preliminary validation, not a substitute for stable handles
/// or validation immediately before filesystem operations.
/// </summary>
public sealed class RootValidator(IRootInspection inspection)
{
    /// <summary>
    /// Validates the two roots. <paramref name="allowDestinationAboveSource"/> is used only by undo,
    /// where the reverse of a previously journaled move can legitimately place the original source
    /// above the current location. Every other check still applies.
    /// </summary>
    public async Task<RootValidationResult> ValidateAsync(string source, string destination,
        CancellationToken cancellationToken, bool allowDestinationAboveSource = false)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!WindowsPathPolicy.TryNormalize(source, out var s) || !WindowsPathPolicy.TryNormalize(destination, out var d))
                return Reject("A selected path is not a supported absolute folder path.");
            if (!allowDestinationAboveSource &&
                !string.Equals(s, d, StringComparison.OrdinalIgnoreCase) && WindowsPathPolicy.IsSameOrDescendant(s, d))
                return Reject("The destination cannot be an ancestor of the source.");
            var protectedLocations = await inspection.GetProtectedLocationsAsync(cancellationToken).ConfigureAwait(false);
            if (protectedLocations is null || protectedLocations.Subtrees.Count == 0 || protectedLocations.ExactRoots.Count == 0)
                return Reject("Protected locations could not be verified.");
            foreach (var path in protectedLocations.Subtrees)
            {
                if (!WindowsPathPolicy.TryNormalize(path, out var root)) return Reject("Protected locations could not be verified.");
                if (WindowsPathPolicy.IsSameOrDescendant(s, root) || WindowsPathPolicy.IsSameOrDescendant(d, root))
                    return Reject("A selected folder is in a protected location.");
            }
            foreach (var path in protectedLocations.ExactRoots)
            {
                if (!WindowsPathPolicy.TryNormalize(path, out var root)) return Reject("Protected locations could not be verified.");
                if (string.Equals(s, root, StringComparison.OrdinalIgnoreCase) || string.Equals(d, root, StringComparison.OrdinalIgnoreCase))
                    return Reject("A selected folder is a protected root.");
            }
            var sourceVolume = await inspection.GetVolumeAsync(s[..3], cancellationToken).ConfigureAwait(false);
            var destinationVolume = await inspection.GetVolumeAsync(d[..3], cancellationToken).ConfigureAwait(false);
            if (!Supported(sourceVolume) || !Supported(destinationVolume) ||
                !string.Equals(sourceVolume!.Identity, destinationVolume!.Identity, StringComparison.OrdinalIgnoreCase))
                return Reject("Folders must be on the same verified local fixed NTFS volume.");
            foreach (var path in Ancestors(s).Concat(Ancestors(d)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                cancellationToken.ThrowIfCancellationRequested();
                var facts = await inspection.GetDirectoryAsync(path, cancellationToken).ConfigureAwait(false);
                if (facts is null || facts.Exists != true || facts.IsDirectory != true || facts.IsReparsePoint != false ||
                    facts.IsHiddenOrSystem != false || facts.IsCaseSensitive != false)
                    return Reject("A folder or ancestor is unsafe, inaccessible, or could not be verified.");
                if (facts.IsCloudOrSync is null) return Reject("Sync-root status could not be verified.");
                if (facts.IsCloudOrSync == true) return Reject("A folder or ancestor is a known sync or cloud location.");
            }
            return new(true, "Roots passed preliminary checks; handle-based checks remain required.", s, d, sourceVolume.Identity);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException or System.ComponentModel.Win32Exception)
        {
            return Reject("A folder or its safety properties could not be inspected.");
        }
    }

    private static bool Supported(VolumeFacts? volume) => volume is { IsFixed: true, IsNtfs: true } && !string.IsNullOrWhiteSpace(volume.Identity);
    private static RootValidationResult Reject(string reason) => new(false, reason);

    private static IEnumerable<string> Ancestors(string path)
    {
        var index = 3;
        while (true)
        {
            index = path.IndexOf('\\', index);
            if (index < 0) { yield return path; yield break; }
            yield return path[..index];
            index++;
        }
    }
}
