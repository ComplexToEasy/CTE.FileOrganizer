using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

public enum WindowsMoveOutcome { Moved, DestinationExists, Rejected, Uncertain }

public sealed record WindowsMoveResult(WindowsMoveOutcome Outcome, string Reason);

/// <summary>
/// Handle-relative, same-volume, no-replace rename. The caller must pass directory handles that were
/// already validated and must treat <see cref="WindowsMoveOutcome.Uncertain"/> as recovery-required.
/// A future executor must persist a pending journal record before calling and finalize it afterwards.
/// This primitive is not wired into the application; it is not an executor or a journal.
/// </summary>
public static class WindowsSafeFileMover
{
    /// <summary>
    /// Moves the file object behind <paramref name="sourceFile"/> into the already-open
    /// <paramref name="destinationDirectory"/> under <paramref name="destinationName"/>.
    /// The source handle must have been opened with DELETE access and no-follow semantics.
    /// </summary>
    public static WindowsMoveResult Move(SafeFileHandle sourceFile, SafeFileHandle sourceDirectory,
        string sourceName, SafeFileHandle destinationDirectory, string destinationName,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceFile);
        ArgumentNullException.ThrowIfNull(sourceDirectory);
        ArgumentNullException.ThrowIfNull(destinationDirectory);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (sourceFile.IsInvalid || sourceFile.IsClosed || sourceDirectory.IsInvalid || sourceDirectory.IsClosed ||
            destinationDirectory.IsInvalid || destinationDirectory.IsClosed)
            return new(WindowsMoveOutcome.Rejected, "An open source and destination handle are required.");
        if (!WindowsPathPolicy.IsSafeSegment(sourceName) || !WindowsPathPolicy.IsSafeSegment(destinationName) ||
            sourceName.Length > 255 || destinationName.Length > 255)
            return new(WindowsMoveOutcome.Rejected, "A single valid file name is required.");

        var renamed = false;
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsSafeDirectory(WindowsDirectoryInspection.Inspect(sourceDirectory)) ||
                !IsSafeDirectory(WindowsDirectoryInspection.Inspect(destinationDirectory)))
                return new(WindowsMoveOutcome.Rejected, "A directory is excluded or its properties could not be verified.");

            var sourceFacts = WindowsFileInspection.Inspect(sourceFile);
            var exclusion = WindowsFileInspection.GetExclusionReason(sourceFacts);
            if (exclusion is not null) return new(WindowsMoveOutcome.Rejected, exclusion);

            // Close the common name-swap race before mutating: the name must still resolve to this handle.
            using (var namedSource = WindowsRelativeOpen.OpenChild(sourceDirectory, sourceName, false))
            {
                if (!SameFile(sourceFacts, WindowsFileInspection.Inspect(namedSource)))
                    return new(WindowsMoveOutcome.Rejected, "The source name no longer refers to the verified file.");
            }

            var destinationFacts = WindowsFileInspection.Inspect(destinationDirectory);
            if (!string.Equals(sourceFacts.VolumeId, destinationFacts.VolumeId, StringComparison.OrdinalIgnoreCase))
                return new(WindowsMoveOutcome.Rejected, "Source and destination are not on the same volume.");

            var presence = WindowsDestinationProbe.Check(destinationDirectory, new[] { destinationName }, cancellationToken);
            if (presence == DestinationPresence.Occupied)
                return new(WindowsMoveOutcome.DestinationExists, "The destination already exists.");
            if (presence != DestinationPresence.Missing)
                return new(WindowsMoveOutcome.Rejected, "The destination state could not be verified.");

            cancellationToken.ThrowIfCancellationRequested();
            if (!Rename(sourceFile, destinationDirectory, destinationName, out var error))
            {
                return error is 80 or 183
                    ? new(WindowsMoveOutcome.DestinationExists, "The destination already exists.")
                    : new(WindowsMoveOutcome.Rejected, "The rename was rejected by the filesystem.");
            }
            renamed = true;

            using (var moved = WindowsRelativeOpen.OpenChild(destinationDirectory, destinationName, false))
            {
                if (!SameFile(sourceFacts, WindowsFileInspection.Inspect(moved)))
                    return new(WindowsMoveOutcome.Uncertain, "The file moved but its destination identity could not be verified.");
            }

            // Cancellation must not mask a completed mutation; the post-check always runs.
            var oldName = WindowsDestinationProbe.Check(sourceDirectory, new[] { sourceName }, CancellationToken.None);
            return oldName == DestinationPresence.Missing
                ? new(WindowsMoveOutcome.Moved, "The file was moved without replacement.")
                : new(WindowsMoveOutcome.Uncertain, "The file moved but the original name could not be confirmed absent.");
        }
        catch (OperationCanceledException) when (!renamed && cancellationToken.IsCancellationRequested) { throw; }
        catch (OperationCanceledException)
        {
            return new(WindowsMoveOutcome.Uncertain, "The file may have moved; the operation was interrupted.");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or
                                   ArgumentException or NotSupportedException)
        {
            return renamed
                ? new(WindowsMoveOutcome.Uncertain, "The file may have moved; post-move verification failed.")
                : new(WindowsMoveOutcome.Rejected, "The move could not be completed safely.");
        }
    }

    private static bool IsSafeDirectory(DirectoryFacts facts) =>
        facts.Exists == true && facts.IsDirectory == true && facts.IsReparsePoint == false &&
        facts.IsHiddenOrSystem == false && facts.IsCloudOrSync == false && facts.IsCaseSensitive == false;

    private static bool SameFile(WindowsFileFacts left, WindowsFileFacts right) =>
        string.Equals(left.VolumeId, right.VolumeId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.FileId, right.FileId, StringComparison.OrdinalIgnoreCase);

    private static bool Rename(SafeFileHandle source, SafeFileHandle directory, string name, out int error)
    {
        // FILE_RENAME_INFO: byte ReplaceIfExists, pointer-aligned RootDirectory, byte name length, UTF-16 name.
        var rootOffset = IntPtr.Size == 8 ? 8 : 4;
        var lengthOffset = rootOffset + IntPtr.Size;
        var nameOffset = lengthOffset + sizeof(uint);
        var bytes = Encoding.Unicode.GetBytes(name);
        var size = checked(nameOffset + bytes.Length);
        var buffer = Marshal.AllocHGlobal(size);
        var directoryRef = false;
        try
        {
            for (var i = 0; i < size; i++) Marshal.WriteByte(buffer, i, 0);
            directory.DangerousAddRef(ref directoryRef);
            Marshal.WriteIntPtr(buffer, rootOffset, directory.DangerousGetHandle());
            Marshal.WriteInt32(buffer, lengthOffset, bytes.Length);
            Marshal.Copy(bytes, 0, IntPtr.Add(buffer, nameOffset), bytes.Length);
            var status = NtSetInformationFile(source, out _, buffer, (uint)size, 10);
            error = status >= 0 ? 0 : unchecked((int)RtlNtStatusToDosError(status));
            return status >= 0;
        }
        finally
        {
            if (directoryRef) directory.DangerousRelease();
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock { public IntPtr Status; public UIntPtr Information; }

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationFile(SafeFileHandle handle, out IoStatusBlock status,
        IntPtr info, uint size, int infoClass);

    [DllImport("ntdll.dll")]
    private static extern uint RtlNtStatusToDosError(int status);
}
