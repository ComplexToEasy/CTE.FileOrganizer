using System.ComponentModel;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

public enum DestinationPresence { Missing, Occupied, Unknown }

/// <summary>
/// Inspects a candidate relative to an already-validated destination handle, without creating anything.
/// This is a preview observation only. Changes can occur immediately after this method returns.
/// </summary>
public static class WindowsDestinationProbe
{
    public static DestinationPresence Check(SafeFileHandle validatedRoot, IReadOnlyList<string> segments,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(validatedRoot);
        ArgumentNullException.ThrowIfNull(segments);
        if (validatedRoot.IsInvalid || validatedRoot.IsClosed || segments.Count == 0 ||
            segments.Any(segment => !WindowsPathPolicy.IsSafeSegment(segment))) return DestinationPresence.Unknown;
        var owned = new List<SafeFileHandle>();
        var parent = validatedRoot;
        try
        {
            for (var i = 0; i < segments.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var isDirectory = i < segments.Count - 1;
                SafeFileHandle child;
                try { child = WindowsRelativeOpen.OpenChild(parent, segments[i], isDirectory); }
                catch (Win32Exception ex) when (ex.NativeErrorCode is 2 or 3) { return DestinationPresence.Missing; }
                catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
                { return DestinationPresence.Unknown; }
                owned.Add(child);
                if (!isDirectory) return DestinationPresence.Occupied;
                var facts = WindowsDirectoryInspection.Inspect(child);
                if (facts.Exists != true || facts.IsDirectory != true || facts.IsReparsePoint != false ||
                    facts.IsHiddenOrSystem != false || facts.IsCloudOrSync != false || facts.IsCaseSensitive != false)
                    return DestinationPresence.Unknown;
                parent = child;
            }
            return DestinationPresence.Unknown;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException)
        { return DestinationPresence.Unknown; }
        finally
        {
            for (var i = owned.Count - 1; i >= 0; i--) owned[i].Dispose();
        }
    }
}
