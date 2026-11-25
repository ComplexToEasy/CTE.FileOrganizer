using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>Isolated feasibility experiment only; it is not the production safety implementation.</summary>
public sealed class HandleRenameFeasibilityTests
{
    [Fact]
    public void Relative_handle_rename_moves_to_an_open_sibling_directory()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        var destination = Path.Combine(folder, "destination");
        Directory.CreateDirectory(destination);
        var source = Path.Combine(folder, "source.txt");
        var target = Path.Combine(destination, "target.txt");
        try
        {
            File.WriteAllText(source, "synthetic content");
            using (var sourceHandle = Open(source, 0x00010000, 0x00200000))
            using (var directoryHandle = Open(destination, 0x00000080, 0x02200000))
            {
                var renamed = Rename(sourceHandle, directoryHandle, "target.txt", out var error);
                Assert.True(renamed, $"Windows error: {error}");
            }
            Assert.False(File.Exists(source));
            Assert.Equal("synthetic content", File.ReadAllText(target));
        }
        finally
        {
            File.Delete(source);
            File.Delete(target);
            Directory.Delete(destination);
            Directory.Delete(folder);
        }
    }

    [Fact]
    public void Relative_handle_rename_does_not_replace_existing_file()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "source.txt");
        var target = Path.Combine(folder, "target.txt");
        try
        {
            File.WriteAllText(source, "source");
            File.WriteAllText(target, "target");
            using (var sourceHandle = Open(source, 0x00010000, 0x00200000))
            using (var directoryHandle = Open(folder, 0x00000080, 0x02200000))
            {
                var renamed = Rename(sourceHandle, directoryHandle, "target.txt", out var error);
                Assert.False(renamed);
                Assert.True(error is 80 or 183, $"Unexpected Windows error: {error}");
            }
            Assert.Equal("source", File.ReadAllText(source));
            Assert.Equal("target", File.ReadAllText(target));
        }
        finally
        {
            File.Delete(source);
            File.Delete(target);
            Directory.Delete(folder);
        }
    }

    private static SafeFileHandle Open(string path, uint access, uint flags)
    {
        var handle = CreateFile(path, access, 7, IntPtr.Zero, 3, flags, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    private static bool Rename(SafeFileHandle source, SafeFileHandle directory, string name, out int error)
    {
        // FILE_RENAME_INFO contains a byte BOOL, a pointer-aligned directory handle, a byte count and UTF-16 name.
        var rootOffset = IntPtr.Size == 8 ? 8 : 4;
        var lengthOffset = rootOffset + IntPtr.Size;
        var nameOffset = lengthOffset + sizeof(uint);
        var bytes = Encoding.Unicode.GetBytes(name);
        var size = nameOffset + bytes.Length;
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            for (var i = 0; i < size; i++) Marshal.WriteByte(buffer, i, 0);
            Marshal.WriteIntPtr(buffer, rootOffset, directory.DangerousGetHandle());
            Marshal.WriteInt32(buffer, lengthOffset, bytes.Length);
            Marshal.Copy(bytes, 0, IntPtr.Add(buffer, nameOffset), bytes.Length);
            var status = NtSetInformationFile(source, out _, buffer, (uint)size, 10);
            error = status >= 0 ? 0 : unchecked((int)RtlNtStatusToDosError(status));
            return status >= 0;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock { public IntPtr Status; public UIntPtr Information; }

    [DllImport("ntdll.dll")]
    private static extern int NtSetInformationFile(SafeFileHandle handle, out IoStatusBlock status,
        IntPtr info, uint size, int infoClass);

    [DllImport("ntdll.dll")]
    private static extern uint RtlNtStatusToDosError(int status);
}
