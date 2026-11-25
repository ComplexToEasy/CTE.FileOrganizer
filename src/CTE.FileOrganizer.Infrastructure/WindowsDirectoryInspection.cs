using System.ComponentModel;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Application;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>
/// Partial native probe. The final component of the path is opened without following a reparse point.
/// This does not establish safe ancestor traversal or detect every sync root; it is not a scan provider.
/// </summary>
public static class WindowsDirectoryInspection
{
    private const uint ReadAttributes = 0x80;
    private const uint OpenExisting = 3;
    private const uint BackupSemantics = 0x02000000;
    private const uint OpenReparsePoint = 0x00200000;
    private const uint CloudFlags = 0x00001000 | 0x00040000 | 0x00100000 | 0x00400000;

    public static DirectoryFacts Inspect(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var handle = CreateFile(path, ReadAttributes, 7, IntPtr.Zero, OpenExisting,
            BackupSemantics | OpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        return Inspect(handle);
    }

    public static DirectoryFacts Inspect(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (handle.IsInvalid || handle.IsClosed) throw new ArgumentException("An open directory handle is required.", nameof(handle));
        if (!GetFileInformationByHandle(handle, out var info)) throw new Win32Exception(Marshal.GetLastWin32Error());
        bool? caseSensitive = null;
        if (GetFileInformationByHandleEx(handle, 23, out var flags, sizeof(uint))) caseSensitive = (flags & 1) != 0;
        var attributes = info.Attributes;
        var markedCloud = (attributes & CloudFlags) != 0;
        // Positive evidence only: cloud attributes or a successful Cloud Files query. A failed
        // query is not proof of "unknown" on an ordinary directory (it returns E_INVALIDARG for
        // non-cloud handles), and other providers may not use Cloud Files registration at all.
        // Known/registered sync roots are excluded separately by path. See ADR 0002.
        var cloudOrSync = markedCloud || IsRegisteredCloudRoot(handle);
        return new(true, (attributes & 0x10) != 0, (attributes & 0x400) != 0,
            (attributes & 0x6) != 0, cloudOrSync, caseSensitive);
    }

    private static bool IsRegisteredCloudRoot(SafeFileHandle handle)
    {
        try
        {
            var syncInfo = new byte[4096];
            return CfGetSyncRootInfoByHandle(handle, 0, syncInfo, (uint)syncInfo.Length, out _) >= 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // The path-based exclusions remain in force; detection is intentionally not exhaustive.
            return false;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, out uint info, uint size);
    [DllImport("cldapi.dll")]
    private static extern int CfGetSyncRootInfoByHandle(SafeFileHandle handle, int infoClass,
        [Out] byte[] info, uint size, out uint returnedLength);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }
}
