using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.Infrastructure;

public sealed record NativeDirectoryEntry(string Name, uint Attributes, ulong FileId);

/// <summary>
/// Reads entries from an already-open directory handle. The caller must validate that handle and
/// its ancestors before calling; this class does not open child entries or establish scan safety.
/// </summary>
public static class WindowsDirectoryEnumeration
{
    public static IEnumerable<NativeDirectoryEntry> Enumerate(SafeFileHandle directory, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        if (directory.IsInvalid || directory.IsClosed) throw new ArgumentException("An open directory handle is required.", nameof(directory));
        const int bufferSize = 65536;
        const int nameOffset = 104;
        const int noMoreFiles = 18;
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            var restart = true;
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var success = GetFileInformationByHandleEx(directory, restart ? 11 : 10, buffer, bufferSize);
                restart = false;
                if (!success)
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error == noMoreFiles) break;
                    throw new Win32Exception(error);
                }
                var offset = 0;
                while (true)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (offset < 0 || offset > bufferSize - nameOffset) throw new IOException("Invalid directory entry offset.");
                    var current = IntPtr.Add(buffer, offset);
                    var next = Marshal.ReadInt32(current, 0);
                    var nameBytes = Marshal.ReadInt32(current, 60);
                    var available = next == 0 ? bufferSize - offset : next;
                    if (next < 0 || (next != 0 && (next % 8 != 0 || next > bufferSize - offset)) ||
                        available < nameOffset || nameBytes < 0 || (nameBytes & 1) != 0 || nameBytes > available - nameOffset)
                        throw new IOException("Invalid directory entry data.");
                    var name = Marshal.PtrToStringUni(IntPtr.Add(current, nameOffset), nameBytes / 2)
                        ?? throw new IOException("Invalid directory entry name.");
                    if (name is not "." and not "..")
                        yield return new(name, unchecked((uint)Marshal.ReadInt32(current, 56)), unchecked((ulong)Marshal.ReadInt64(current, 96)));
                    if (next == 0) break;
                    offset = checked(offset + next);
                }
            }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle handle, int infoClass, IntPtr buffer, int size);
}
