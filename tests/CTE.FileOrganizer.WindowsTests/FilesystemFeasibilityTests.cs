using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.WindowsTests;

// These experiments are not an implementation of the guarded move operation.
public sealed class FilesystemFeasibilityTests
{
    [Fact]
    public void Identity_remains_stable_after_a_same_directory_rename()
    {
        using var fixture = new Fixture();
        var original = fixture.File("source.txt", "synthetic source");
        var renamed = Path.Combine(fixture.Path, "renamed.txt");
        var before = Identity(original);
        File.Move(original, renamed);
        var after = Identity(renamed);
        Assert.Equal((before.Volume, before.Index), (after.Volume, after.Index));
        Assert.Equal("synthetic source", File.ReadAllText(renamed));
    }

    [Fact]
    public void Existing_destination_is_not_replaced_by_default_move()
    {
        using var fixture = new Fixture();
        var source = fixture.File("source.txt", "source data");
        var destination = fixture.File("destination.txt", "destination data");
        Assert.ThrowsAny<IOException>(() => File.Move(source, destination));
        Assert.Equal("source data", File.ReadAllText(source));
        Assert.Equal("destination data", File.ReadAllText(destination));
    }

    [Fact]
    public void Native_file_information_detects_multiple_hard_links()
    {
        using var fixture = new Fixture();
        var source = fixture.File("source.txt", "synthetic source");
        var link = Path.Combine(fixture.Path, "link.txt");
        if (!CreateHardLink(link, source, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Hard-link feasibility could not be established on the fixture volume.");
        var first = Identity(source);
        var second = Identity(link);
        Assert.True(first.Links >= 2);
        Assert.Equal((first.Volume, first.Index), (second.Volume, second.Index));
    }

    private static (uint Volume, ulong Index, uint Links) Identity(string path)
    {
        using SafeFileHandle handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (!GetFileInformationByHandle(handle, out var info))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        return (info.VolumeSerialNumber, ((ulong)info.FileIndexHigh << 32) | info.FileIndexLow, info.NumberOfLinks);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandle(SafeFileHandle handle, out FileInformation info);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInformation
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime, LastAccessTime, LastWriteTime;
        public uint VolumeSerialNumber, FileSizeHigh, FileSizeLow, NumberOfLinks, FileIndexHigh, FileIndexLow;
    }

    private sealed class Fixture : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        public Fixture() => Directory.CreateDirectory(Path);
        public string File(string name, string content)
        {
            var path = System.IO.Path.Combine(Path, name);
            System.IO.File.WriteAllText(path, content);
            return path;
        }
        public void Dispose()
        {
            // Only names created by these tests are removed; no recursive cleanup.
            foreach (var name in new[] { "source.txt", "destination.txt", "renamed.txt", "link.txt" })
                System.IO.File.Delete(System.IO.Path.Combine(Path, name));
            Directory.Delete(Path);
        }
    }
}
