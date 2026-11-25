using System.ComponentModel;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

public sealed record InspectedChild(string Name, WindowsFileFacts? Facts, string? SkipReason);

/// <summary>
/// Reads direct child file metadata from an already-validated directory handle. The caller must
/// validate roots, ancestry, sync status, and directory identity; this is not an application scanner.
/// </summary>
public static class WindowsHandleScanner
{
    public static IEnumerable<InspectedChild> ScanFiles(SafeFileHandle directory, string expectedVolume,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(expectedVolume);
        const uint excluded = 0x2 | 0x4 | 0x10 | 0x400 | 0x1000 | 0x40000 | 0x100000 | 0x400000;
        foreach (var entry in WindowsDirectoryEnumeration.Enumerate(directory, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!WindowsPathPolicy.IsSafeSegment(entry.Name) || (entry.Attributes & excluded) != 0)
            {
                yield return new(entry.Name, null, "Unsupported or excluded entry.");
                continue;
            }
            WindowsFileFacts? facts = null;
            string? reason = null;
            try
            {
                using var child = WindowsRelativeOpen.OpenChild(directory, entry.Name, false);
                facts = WindowsFileInspection.Inspect(child);
                reason = WindowsFileInspection.GetExclusionReason(facts);
                if (!string.Equals(facts.VolumeId, expectedVolume, StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(facts.FileId, entry.FileId.ToString("X16"), StringComparison.OrdinalIgnoreCase))
                    reason = "File identity or volume changed during inspection.";
            }
            catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
            {
                reason = "File could not be safely inspected.";
            }
            yield return reason is null ? new(entry.Name, facts, null) : new(entry.Name, null, reason);
        }
    }
}
