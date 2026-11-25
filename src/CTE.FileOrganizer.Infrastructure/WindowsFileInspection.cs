using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

public sealed record WindowsFileFacts(string VolumeId, string FileId, long Length, DateTimeOffset LastWriteUtc,
    uint LinkCount, uint Attributes);

/// <summary>
/// Reads metadata through a no-follow handle. It does not validate ancestors or authorize scanning or moving.
/// </summary>
public static class WindowsFileInspection
{
    /// <summary>Filters inspected metadata only; ancestor and sync-root checks are still required.</summary>
    public static string? GetExclusionReason(WindowsFileFacts? facts)
    {
        if (facts is null) return "File identity could not be verified.";
        const uint excludedAttributes = 0x2 | 0x4 | 0x10 | 0x400 | 0x1000 | 0x40000 | 0x100000 | 0x400000;
        if ((facts.Attributes & excludedAttributes) != 0) return "File is hidden, system, a reparse point, a directory, or a cloud placeholder.";
        if (facts.LinkCount != 1) return "File has multiple links or its link count is unavailable.";
        if (string.IsNullOrWhiteSpace(facts.VolumeId) || string.IsNullOrWhiteSpace(facts.FileId)) return "File identity could not be verified.";
        return null;
    }

    public static WindowsFileFacts Inspect(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        using var handle = CreateFile(path, 0x80, 7, IntPtr.Zero, 3, 0x00200000, IntPtr.Zero);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
        return Inspect(handle);
    }

    public static WindowsFileFacts Inspect(SafeFileHandle handle)
    {
        ArgumentNullException.ThrowIfNull(handle);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (handle.IsInvalid || handle.IsClosed) throw new ArgumentException("An open file handle is required.", nameof(handle));
        if (!GetFileInformationByHandle(handle, out var info)) throw new Win32Exception(Marshal.GetLastWin32Error());
        var pathBuffer = new StringBuilder(1024);
        var length = GetFinalPathNameByHandle(handle, pathBuffer, (uint)pathBuffer.Capacity, 1);
        if (length == 0) throw new Win32Exception(Marshal.GetLastWin32Error());
        if (length >= pathBuffer.Capacity)
        {
            pathBuffer.EnsureCapacity(checked((int)length + 1));
            length = GetFinalPathNameByHandle(handle, pathBuffer, (uint)pathBuffer.Capacity, 1);
            if (length == 0 || length >= pathBuffer.Capacity) throw new IOException("Unable to obtain a stable volume path.");
        }
        var finalPath = pathBuffer.ToString();
        var volumeEnd = finalPath.IndexOf("}\\", StringComparison.Ordinal);
        if (!finalPath.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase) || volumeEnd < 0)
            throw new IOException("The file volume identity could not be verified.");
        var size = ((ulong)info.FileSizeHigh << 32) | info.FileSizeLow;
        if (size > long.MaxValue) throw new IOException("File size is outside the supported range.");
        var timestamp = ((long)info.LastWriteTime.dwHighDateTime << 32) | (uint)info.LastWriteTime.dwLowDateTime;
        return new(finalPath[..(volumeEnd + 2)], $"{info.FileIndexHigh:X8}{info.FileIndexLow:X8}", (long)size,
            new DateTimeOffset(DateTime.FromFileTimeUtc(timestamp)), info.NumberOfLinks, info.Attributes);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
    private static extern uint GetFinalPathNameByHandle(SafeFileHandle handle, StringBuilder path, uint length, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }
}
