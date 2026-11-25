using System.ComponentModel;
using System.Security;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Read-only reconciliation evidence for Windows. A path counts as the expected file only when its
/// volume, file identity, length and last-write time match the journaled snapshot and the file is
/// not excluded by the normal metadata rules. It never mutates either path.
/// </summary>
public sealed class WindowsRecoveryEvidenceSource : IRecoveryEvidenceSource
{
    public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return Task.Run(() => Inspect(operation.OriginalPath, operation, cancellationToken), cancellationToken);
    }

    public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(operation);
        return Task.Run(() => Inspect(operation.DestinationPath, operation, cancellationToken), cancellationToken);
    }

    public static PathEvidence Inspect(string path, JournalOperation expected,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(expected);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var facts = WindowsFileInspection.Inspect(path);
            return Matches(facts, expected) ? PathEvidence.VerifiedExpectedFile : PathEvidence.OtherOrUnknown;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3) { return PathEvidence.Missing; }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or
                                   NotSupportedException or SecurityException)
        {
            return PathEvidence.OtherOrUnknown;
        }
    }

    private static bool Matches(WindowsFileFacts facts, JournalOperation expected) =>
        string.Equals(facts.VolumeId, expected.SourceVolumeId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(facts.FileId, expected.SourceFileId, StringComparison.OrdinalIgnoreCase) &&
        facts.Length == expected.SourceLength &&
        facts.LastWriteUtc == expected.SourceLastWriteUtc.ToUniversalTime() &&
        WindowsFileInspection.GetExclusionReason(facts) is null;
}
