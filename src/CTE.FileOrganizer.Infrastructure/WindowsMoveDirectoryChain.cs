using System.ComponentModel;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Opens and retains a validated directory path from its volume root. Every child is opened
/// relative to its already-open parent without following reparse points; the captured anchor root
/// identity must be encountered unchanged. This is a handle resolver, not a move authorization.
/// </summary>
public sealed class WindowsMoveDirectoryChain : IDisposable
{
    private readonly List<SafeFileHandle> handles;
    private bool disposed;

    public string TargetPath { get; }
    public DirectoryIdentity AnchorIdentity { get; }
    public SafeFileHandle Leaf
    {
        get
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return handles[^1];
        }
    }

    private WindowsMoveDirectoryChain(string targetPath, DirectoryIdentity anchorIdentity,
        List<SafeFileHandle> handles)
    {
        TargetPath = targetPath;
        AnchorIdentity = anchorIdentity;
        this.handles = handles;
    }

    public static async Task<WindowsMoveDirectoryChain> OpenAsync(string anchorRoot,
        DirectoryIdentity expectedAnchorIdentity, string targetDirectory,
        IRootInspection? inspection = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(expectedAnchorIdentity);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (!WindowsPathPolicy.TryNormalize(anchorRoot, out var anchor) ||
            !WindowsPathPolicy.TryNormalize(targetDirectory, out var target) ||
            !WindowsPathPolicy.IsSameOrDescendant(target, anchor))
            throw new IOException("The target directory is outside the reviewed root.");
        if (string.IsNullOrWhiteSpace(expectedAnchorIdentity.VolumeId) ||
            string.IsNullOrWhiteSpace(expectedAnchorIdentity.FileId))
            throw new ReviewedRootChangedException("The reviewed root identity is invalid.");

        var rootInspection = inspection ?? new WindowsRootInspection();
        var protectedLocations = await rootInspection.GetProtectedLocationsAsync(cancellationToken)
            .ConfigureAwait(false);
        if (protectedLocations is null || protectedLocations.Subtrees.Count == 0 ||
            protectedLocations.ExactRoots.Count == 0)
            throw new ReviewedRootChangedException("Protected path information could not be verified.");
        var subtrees = NormalizeProtected(protectedLocations.Subtrees);
        var exactRoots = NormalizeProtected(protectedLocations.ExactRoots);
        if (exactRoots.Any(path => string.Equals(path, target, StringComparison.OrdinalIgnoreCase)))
            throw new ReviewedRootChangedException("The target directory is a protected root.");

        cancellationToken.ThrowIfCancellationRequested();
        var handles = new List<SafeFileHandle>();
        try
        {
            var driveRoot = target[..3];
            var volume = WindowsRootInspection.GetVolumeIdentity(driveRoot);
            if (!string.Equals(volume, expectedAnchorIdentity.VolumeId, StringComparison.OrdinalIgnoreCase))
                throw new ReviewedRootChangedException("The target is not on the reviewed volume.");
            var currentHandle = OpenDriveRoot(driveRoot);
            handles.Add(currentHandle);
            VerifyDirectory(currentHandle, driveRoot, volume, subtrees, isDriveRoot: true);

            var relative = target[3..];
            var segments = relative.Split('\\');
            var currentPath = driveRoot;
            var anchorSeen = false;
            foreach (var segment in segments)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!WindowsPathPolicy.IsSafeSegment(segment)) throw new IOException("The target path is unsupported.");
                var child = WindowsRelativeOpen.OpenDirectoryForMove(currentHandle, segment);
                handles.Add(child);
                currentHandle = child;
                currentPath = currentPath + segment + "\\";
                var comparisonPath = currentPath.TrimEnd('\\');
                VerifyDirectory(child, comparisonPath, volume, subtrees, isDriveRoot: false);
                if (string.Equals(comparisonPath, anchor, StringComparison.OrdinalIgnoreCase))
                {
                    var identity = WindowsFileInspection.Inspect(child);
                    if (!string.Equals(identity.VolumeId, expectedAnchorIdentity.VolumeId, StringComparison.OrdinalIgnoreCase) ||
                        !string.Equals(identity.FileId, expectedAnchorIdentity.FileId, StringComparison.OrdinalIgnoreCase))
                        throw new ReviewedRootChangedException("The selected root changed since scanning.");
                    anchorSeen = true;
                }
            }
            if (!anchorSeen) throw new ReviewedRootChangedException("The target path did not pass through the reviewed root.");
            return new(target, expectedAnchorIdentity, handles);
        }
        catch
        {
            for (var i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        for (var i = handles.Count - 1; i >= 0; i--) handles[i].Dispose();
        handles.Clear();
    }

    private static void VerifyDirectory(SafeFileHandle handle, string path, string volume,
        IReadOnlyList<string> protectedSubtrees, bool isDriveRoot)
    {
        var facts = WindowsDirectoryInspection.Inspect(handle);
        if (facts.Exists != true || facts.IsDirectory != true || facts.IsReparsePoint != false ||
            facts.IsCloudOrSync != false || facts.IsCaseSensitive != false ||
            (!isDriveRoot && facts.IsHiddenOrSystem != false))
            throw new ReviewedRootChangedException("An ancestor is excluded or its properties could not be verified.");
        if (!isDriveRoot && protectedSubtrees.Any(root => WindowsPathPolicy.IsSameOrDescendant(path, root)))
            throw new ReviewedRootChangedException("The target is within a protected location.");
        if (!isDriveRoot)
        {
            var identity = WindowsFileInspection.Inspect(handle);
            if (!string.Equals(identity.VolumeId, volume, StringComparison.OrdinalIgnoreCase))
                throw new ReviewedRootChangedException("An ancestor changed volume during path opening.");
        }
    }

    private static string[] NormalizeProtected(IEnumerable<string> paths)
    {
        var normalized = new List<string>();
        foreach (var path in paths)
        {
            if (!WindowsPathPolicy.TryNormalize(path, out var value))
                throw new ReviewedRootChangedException("Protected path information is invalid.");
            normalized.Add(value);
        }
        return normalized.ToArray();
    }

    private static SafeFileHandle OpenDriveRoot(string driveRoot)
    {
        const uint listDirectory = 1, readAttributes = 0x80, shareAll = 7, openExisting = 3;
        const uint backupSemantics = 0x02000000, openReparsePoint = 0x00200000;
        var handle = CreateFile(@"\\?\" + driveRoot, listDirectory | readAttributes,
            shareAll, IntPtr.Zero, openExisting, backupSemantics | openReparsePoint, IntPtr.Zero);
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
