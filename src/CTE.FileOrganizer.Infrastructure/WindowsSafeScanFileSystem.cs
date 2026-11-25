using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Read-only scan provider. Every directory is opened one component at a time from the drive root
/// using no-follow relative opens, so reparse points, hidden/system directories and unverifiable
/// ancestors are rejected instead of traversed. This type never creates, writes or moves files.
/// </summary>
public sealed class WindowsSafeScanFileSystem : ISafeScanFileSystem, IDisposable
{
    private const uint DirectoryAttribute = 0x10;
    private const uint ExcludedDirectoryAttributes = 0x2 | 0x4 | 0x400 | 0x1000 | 0x40000 | 0x100000 | 0x400000;

    private readonly Dictionary<string, SafeFileHandle> openDirectories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ulong> expectedDirectoryIds = new(StringComparer.OrdinalIgnoreCase);
    private string? volumeIdentity;
    private bool disposed;

    public async IAsyncEnumerable<ScanEntry> EnumerateDirectoryAsync(string directory,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!WindowsPathPolicy.TryNormalize(directory, out var normalized))
            throw new ScanDirectoryUnavailableException("The folder path is not supported.");

        SafeFileHandle handle;
        try
        {
            handle = OpenDirectory(normalized);
        }
        catch (ScanDirectoryUnavailableException) { throw; }
        catch (Exception ex) when (IsExpectedFileError(ex))
        {
            throw new ScanDirectoryUnavailableException("The folder could not be safely opened.");
        }

        foreach (var entry in WindowsDirectoryEnumeration.Enumerate(handle, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fullPath = normalized + "\\" + entry.Name;
            if (!WindowsPathPolicy.IsSafeSegment(entry.Name))
            {
                yield return new(fullPath, entry.Name, false, false, null, "Unsupported entry name.");
                continue;
            }

            if ((entry.Attributes & DirectoryAttribute) != 0)
            {
                if ((entry.Attributes & ExcludedDirectoryAttributes) != 0)
                {
                    yield return new(fullPath, entry.Name, true, false, null, "The folder is excluded by its attributes.");
                    continue;
                }
                expectedDirectoryIds[fullPath] = entry.FileId;
                yield return new(fullPath, entry.Name, true, true, null, null);
                continue;
            }

            WindowsFileFacts? facts = null;
            string? reason = null;
            try
            {
                using var child = WindowsRelativeOpen.OpenChild(handle, entry.Name, false);
                facts = WindowsFileInspection.Inspect(child);
                reason = WindowsFileInspection.GetExclusionReason(facts);
                if (!string.Equals(facts.VolumeId, EnsureVolume(normalized), StringComparison.OrdinalIgnoreCase) ||
                    !string.Equals(facts.FileId, entry.FileId.ToString("X16"), StringComparison.OrdinalIgnoreCase))
                    reason = "File identity or volume changed during inspection.";
            }
            catch (Exception ex) when (IsExpectedFileError(ex))
            {
                reason = "File could not be safely inspected.";
            }

            yield return reason is null
                ? new(fullPath, entry.Name, false, true, Snapshot(fullPath, entry.Name, facts!), null)
                : new(fullPath, entry.Name, false, false, null, reason);
        }
    }

    public Task<DirectoryIdentity?> GetDirectoryIdentityAsync(string directory,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        if (!WindowsPathPolicy.TryNormalize(directory, out var normalized))
            throw new ScanDirectoryUnavailableException("The folder path is not supported.");
        try
        {
            using var handle = OpenDirectoryChain(normalized, cancellationToken);
            var facts = WindowsDirectoryInspection.Inspect(handle);
            if (facts.Exists != true || facts.IsDirectory != true || facts.IsReparsePoint != false ||
                facts.IsHiddenOrSystem != false || facts.IsCloudOrSync != false || facts.IsCaseSensitive != false)
                throw new ScanDirectoryUnavailableException("A selected root is excluded or could not be verified.");
            var identity = WindowsFileInspection.Inspect(handle);
            if (!string.Equals(identity.VolumeId, EnsureVolume(normalized), StringComparison.OrdinalIgnoreCase))
                throw new ScanDirectoryUnavailableException("A selected root volume could not be verified.");
            return Task.FromResult<DirectoryIdentity?>(new(identity.VolumeId, identity.FileId));
        }
        catch (ScanDirectoryUnavailableException) { throw; }
        catch (Exception ex) when (IsExpectedFileError(ex))
        {
            throw new ScanDirectoryUnavailableException("A selected root identity could not be verified.");
        }
    }

    /// <summary>
    /// Returns every file path below the destination so the planner can reserve occupied names.
    /// Any folder that cannot be verified aborts the scan instead of producing an incomplete answer.
    /// </summary>
    public Task<IReadOnlyList<string>> GetOccupiedDestinationsAsync(string destinationRoot,
        CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!WindowsPathPolicy.TryNormalize(destinationRoot, out var root))
            throw new ScanDirectoryUnavailableException("The destination path is not supported.");

        var files = new List<string>();
        var pending = new Stack<(string Path, SafeFileHandle Handle)>();
        SafeFileHandle rootHandle;
        try
        {
            rootHandle = OpenDirectoryChain(root, cancellationToken);
        }
        catch (ScanDirectoryUnavailableException) { throw; }
        catch (Exception ex) when (IsExpectedFileError(ex))
        {
            throw new ScanDirectoryUnavailableException("The destination could not be safely opened.");
        }

        pending.Push((root, rootHandle));
        try
        {
            while (pending.TryPop(out var current))
            {
                using (current.Handle)
                {
                    foreach (var entry in WindowsDirectoryEnumeration.Enumerate(current.Handle, cancellationToken))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!WindowsPathPolicy.IsSafeSegment(entry.Name)) continue;
                        var fullPath = current.Path + "\\" + entry.Name;
                        if ((entry.Attributes & DirectoryAttribute) == 0)
                        {
                            // Reparse or hidden files still occupy their name; only folders are traversed.
                            files.Add(fullPath);
                            continue;
                        }
                        if ((entry.Attributes & ExcludedDirectoryAttributes) != 0)
                            throw new ScanDirectoryUnavailableException("Destination occupancy could not be verified.");

                        SafeFileHandle child;
                        try { child = WindowsRelativeOpen.OpenChild(current.Handle, entry.Name, true); }
                        catch (Exception ex) when (IsExpectedFileError(ex))
                        {
                            throw new ScanDirectoryUnavailableException("Destination occupancy could not be verified.");
                        }
                        try { VerifyDirectoryHandle(child, fullPath, entry.FileId, isDriveRoot: false); }
                        catch (Exception ex) when (IsExpectedFileError(ex))
                        {
                            child.Dispose();
                            throw new ScanDirectoryUnavailableException("Destination occupancy could not be verified.");
                        }
                        pending.Push((fullPath, child));
                    }
                }
            }
        }
        finally
        {
            while (pending.TryPop(out var remaining)) remaining.Handle.Dispose();
        }

        files.Sort(StringComparer.OrdinalIgnoreCase);
        return Task.FromResult<IReadOnlyList<string>>(files.AsReadOnly());
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var handle in openDirectories.Values) handle.Dispose();
        openDirectories.Clear();
        expectedDirectoryIds.Clear();
    }

    private SafeFileHandle OpenDirectory(string path)
    {
        if (openDirectories.TryGetValue(path, out var existing)) return existing;

        SafeFileHandle handle;
        ulong? expectedId = null;
        try
        {
            if (IsDriveRoot(path))
            {
                handle = OpenDriveRoot(path);
            }
            else if (Path.GetDirectoryName(path) is string parentPath &&
                     openDirectories.ContainsKey(parentPath) &&
                     expectedDirectoryIds.TryGetValue(path, out var id))
            {
                var parent = openDirectories[parentPath];
                expectedId = id;
                handle = WindowsRelativeOpen.OpenChild(parent, Path.GetFileName(path), true);
            }
            else
            {
                // The first directory of a scan is not a relative child yet; open and verify its chain.
                handle = OpenDirectoryChain(path, CancellationToken.None);
            }

            try
            {
                VerifyDirectoryHandle(handle, path, expectedId, IsDriveRoot(path));
            }
            catch
            {
                handle.Dispose();
                throw;
            }
        }
        catch (ScanDirectoryUnavailableException) { throw; }
        catch (Exception ex) when (IsExpectedFileError(ex))
        {
            throw new ScanDirectoryUnavailableException("The folder could not be safely opened.");
        }

        openDirectories[path] = handle;
        return handle;
    }

    private SafeFileHandle OpenDirectoryChain(string path, CancellationToken cancellationToken)
    {
        var handle = OpenDriveRoot(path[..3]);
        try
        {
            VerifyDirectoryHandle(handle, path[..3], expectedId: null, isDriveRoot: true);
            var remainder = path[3..];
            if (remainder.Length == 0) return handle;
            foreach (var segment in remainder.Split('\\'))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!WindowsPathPolicy.IsSafeSegment(segment))
                    throw new ScanDirectoryUnavailableException("The folder path is not supported.");
                SafeFileHandle next;
                try { next = WindowsRelativeOpen.OpenChild(handle, segment, true); }
                catch (Exception ex) when (IsExpectedFileError(ex))
                {
                    throw new ScanDirectoryUnavailableException("An ancestor could not be safely opened.");
                }
                try { VerifyDirectoryHandle(next, path, expectedId: null, isDriveRoot: false); }
                catch { next.Dispose(); throw; }
                handle.Dispose();
                handle = next;
            }
            return handle;
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    private void VerifyDirectoryHandle(SafeFileHandle handle, string path, ulong? expectedId, bool isDriveRoot)
    {
        var facts = WindowsDirectoryInspection.Inspect(handle);
        if (facts.Exists != true || facts.IsDirectory != true || facts.IsReparsePoint != false ||
            facts.IsCloudOrSync != false || facts.IsCaseSensitive != false ||
            (!isDriveRoot && facts.IsHiddenOrSystem != false))
            throw new ScanDirectoryUnavailableException("A folder is excluded or its properties could not be verified.");

        var volume = EnsureVolume(path);
        WindowsFileFacts? identity = null;
        if (!isDriveRoot)
        {
            try { identity = WindowsFileInspection.Inspect(handle); }
            catch (Exception ex) when (IsExpectedFileError(ex))
            {
                throw new ScanDirectoryUnavailableException("A folder's identity could not be verified.");
            }
            if (identity is null || !string.Equals(identity.VolumeId, volume, StringComparison.OrdinalIgnoreCase))
                throw new ScanDirectoryUnavailableException("A folder's volume changed during scanning.");
        }
        if (expectedId is ulong id &&
            (identity is null || !string.Equals(identity.FileId, id.ToString("X16"), StringComparison.OrdinalIgnoreCase)))
            throw new ScanDirectoryUnavailableException("A folder was replaced during scanning.");
    }

    private string EnsureVolume(string path)
    {
        var current = volumeIdentity;
        if (current is null)
        {
            current = WindowsRootInspection.GetVolumeIdentity(path[..3]);
            volumeIdentity = current;
        }
        return current;
    }

    private static bool IsDriveRoot(string path) => path.Length == 3 && path[1] == ':' && path[2] == '\\';

    private static FileSnapshot Snapshot(string fullPath, string name, WindowsFileFacts facts) =>
        new(fullPath, name, Path.GetExtension(name), facts.Length, facts.LastWriteUtc.ToLocalTime(),
            facts.VolumeId, facts.FileId);

    private static bool IsExpectedFileError(Exception ex) =>
        ex is Win32Exception or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    private static SafeFileHandle OpenDriveRoot(string driveRoot)
    {
        const uint listDirectory = 0x1, readAttributes = 0x80, shareAll = 7, openExisting = 3;
        const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        var handle = CreateFile(@"\\?\" + driveRoot, listDirectory | readAttributes, shareAll, IntPtr.Zero,
            openExisting, backupSemantics | openReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new Win32Exception(error);
        }
        return handle;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
}
