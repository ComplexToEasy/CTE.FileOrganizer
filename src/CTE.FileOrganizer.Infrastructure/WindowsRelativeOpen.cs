using System.ComponentModel;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

/// <summary>Experimental relative open. The caller must validate the parent and resulting handle.</summary>
public static class WindowsRelativeOpen
{
    public static SafeFileHandle OpenChild(SafeFileHandle parent, string name, bool directory)
    {
        const uint readAttributes = 0x80, synchronize = 0x100000, listDirectory = 1;
        return OpenChildCore(parent, name, directory,
            readAttributes | synchronize | (directory ? listDirectory : 0), shareAccess: 7, verifySingleLink: false);
    }

    /// <summary>
    /// Opens a source file relative to a validated parent with read and delete access while denying
    /// write sharing. This keeps the hashed file contents stable through the later rename; callers
    /// must still compare captured identity and metadata and retain the handle until move completion.
    /// </summary>
    public static SafeFileHandle OpenFileForMove(SafeFileHandle parent, string name)
    {
        const uint readData = 1, readAttributes = 0x80, delete = 0x10000, synchronize = 0x100000;
        const uint shareReadAndDelete = 1 | 4;
        return OpenChildCore(parent, name, directory: false,
            readData | readAttributes | delete | synchronize, shareReadAndDelete, verifySingleLink: true);
    }

    /// <summary>
    /// Opens a child directory relative to a validated parent while denying delete sharing. Retain
    /// this handle with the rest of the ancestor chain during an operation so directory renames or
    /// removal fail while descendant handles are in use. It does not prevent entry creation.
    /// </summary>
    public static SafeFileHandle OpenDirectoryForMove(SafeFileHandle parent, string name)
    {
        const uint readAttributes = 0x80, synchronize = 0x100000, listDirectory = 1;
        const uint shareReadAndWrite = 1 | 2;
        return OpenChildCore(parent, name, directory: true,
            readAttributes | synchronize | listDirectory, shareReadAndWrite, verifySingleLink: false);
    }

    /// <summary>
    /// Creates one new directory relative to an already validated parent handle. It never opens an
    /// existing entry or replaces anything. Call only after the operation's Pending journal record
    /// is durable; retain and validate the returned handle before creating further descendants.
    /// </summary>
    public static SafeFileHandle CreateDirectoryChildForMove(SafeFileHandle parent, string name)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        ArgumentNullException.ThrowIfNull(parent);
        if (parent.IsClosed || parent.IsInvalid) throw new ArgumentException("An open parent handle is required.", nameof(parent));
        if (!WindowsPathPolicy.IsSafeSegment(name) || name.Length > 255)
            throw new ArgumentException("A single valid directory name is required.", nameof(name));

        var text = Marshal.StringToHGlobalUni(name);
        var unicodePtr = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        var parentRef = false;
        try
        {
            var length = checked((ushort)(name.Length * sizeof(char)));
            Marshal.StructureToPtr(new UnicodeString { Length = length, MaximumLength = length, Buffer = text }, unicodePtr, false);
            parent.DangerousAddRef(ref parentRef);
            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(), RootDirectory = parent.DangerousGetHandle(),
                ObjectName = unicodePtr, Attributes = 0x1040
            };
            const uint readAttributes = 0x80, synchronize = 0x100000, listDirectory = 1;
            const uint shareReadAndWrite = 1 | 2, createNew = 2;
            const uint synchronousNonAlert = 0x20, directoryFile = 1, openReparsePoint = 0x00200000;
            var status = NtCreateFile(out var handle, readAttributes | synchronize | listDirectory,
                ref attributes, out _, IntPtr.Zero, 0x10, shareReadAndWrite, createNew,
                synchronousNonAlert | directoryFile | openReparsePoint, IntPtr.Zero, 0);
            if (status < 0 || handle.IsInvalid)
            {
                handle?.Dispose();
                throw new Win32Exception(unchecked((int)RtlNtStatusToDosError(status)),
                    "A new destination directory could not be created safely.");
            }
            try
            {
                var facts = WindowsDirectoryInspection.Inspect(handle);
                if (facts.Exists != true || facts.IsDirectory != true || facts.IsReparsePoint != false ||
                    facts.IsHiddenOrSystem != false || facts.IsCloudOrSync != false || facts.IsCaseSensitive != false)
                    throw new IOException("The created directory is excluded or its properties could not be verified.");
                var parentIdentity = WindowsFileInspection.Inspect(parent);
                var childIdentity = WindowsFileInspection.Inspect(handle);
                if (!string.Equals(parentIdentity.VolumeId, childIdentity.VolumeId, StringComparison.OrdinalIgnoreCase))
                    throw new IOException("The created directory is not on its parent's verified volume.");
                return handle;
            }
            catch { handle.Dispose(); throw; }
        }
        finally
        {
            if (parentRef) parent.DangerousRelease();
            Marshal.FreeHGlobal(unicodePtr);
            Marshal.FreeHGlobal(text);
        }
    }

    private static SafeFileHandle OpenChildCore(SafeFileHandle parent, string name, bool directory,
        uint desiredAccess, uint shareAccess, bool verifySingleLink)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        ArgumentNullException.ThrowIfNull(parent);
        if (parent.IsClosed || parent.IsInvalid) throw new ArgumentException("An open parent handle is required.", nameof(parent));
        if (!WindowsPathPolicy.IsSafeSegment(name) || name.Length > 255) throw new ArgumentException("A single valid name is required.", nameof(name));
        var text = Marshal.StringToHGlobalUni(name);
        var unicodePtr = Marshal.AllocHGlobal(Marshal.SizeOf<UnicodeString>());
        var parentRef = false;
        try
        {
            var length = checked((ushort)(name.Length * sizeof(char)));
            Marshal.StructureToPtr(new UnicodeString { Length = length, MaximumLength = length, Buffer = text }, unicodePtr, false);
            parent.DangerousAddRef(ref parentRef);
            var attributes = new ObjectAttributes
            {
                Length = Marshal.SizeOf<ObjectAttributes>(), RootDirectory = parent.DangerousGetHandle(),
                ObjectName = unicodePtr, Attributes = 0x1040 // case-insensitive and do not reparse
            };
            const uint openExisting = 1, synchronousNonAlert = 0x20, openReparsePoint = 0x200000;
            var options = synchronousNonAlert | openReparsePoint | (directory ? 1u : 0x40u);
            var status = NtCreateFile(out var handle, desiredAccess,
                ref attributes, out _, IntPtr.Zero, 0, shareAccess, openExisting, options, IntPtr.Zero, 0);
            if (status >= 0 && !handle.IsInvalid)
            {
                try
                {
                    if (!GetFileInformationByHandle(handle, out var info))
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "Opened entry could not be inspected.");
                    const uint excluded = 0x2 | 0x4 | 0x400 | 0x1000 | 0x40000 | 0x100000 | 0x400000;
                    if ((info.Attributes & excluded) != 0 || ((info.Attributes & 0x10) != 0) != directory)
                        throw new IOException("Opened entry is excluded or has an unexpected type.");
                    if (verifySingleLink)
                    {
                        var exclusion = WindowsFileInspection.GetExclusionReason(WindowsFileInspection.Inspect(handle));
                        if (exclusion is not null) throw new IOException(exclusion);
                    }
                    return handle;
                }
                catch { handle.Dispose(); throw; }
            }
            handle?.Dispose();
            throw new Win32Exception(unchecked((int)RtlNtStatusToDosError(status)), "A relative open could not be completed.");
        }
        finally
        {
            if (parentRef) parent.DangerousRelease();
            Marshal.FreeHGlobal(unicodePtr);
            Marshal.FreeHGlobal(text);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct UnicodeString { public ushort Length, MaximumLength; public IntPtr Buffer; }
    [StructLayout(LayoutKind.Sequential)]
    private struct ObjectAttributes
    {
        public int Length; public IntPtr RootDirectory, ObjectName; public uint Attributes;
        public IntPtr SecurityDescriptor, SecurityQualityOfService;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock { public IntPtr Status; public UIntPtr Information; }
    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation information);
    [DllImport("ntdll.dll")]
    private static extern int NtCreateFile(out SafeFileHandle file, uint desiredAccess, ref ObjectAttributes objectAttributes,
        out IoStatusBlock ioStatusBlock, IntPtr allocationSize, uint fileAttributes, uint shareAccess,
        uint createDisposition, uint createOptions, IntPtr eaBuffer, uint eaLength);
    [DllImport("ntdll.dll")]
    private static extern uint RtlNtStatusToDosError(int status);
}
