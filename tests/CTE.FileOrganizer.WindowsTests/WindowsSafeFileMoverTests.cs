using System.ComponentModel;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Infrastructure;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>Isolated tests for the guarded rename primitive. The application does not call it.</summary>
public sealed class WindowsSafeFileMoverTests
{
    [Fact]
    public void Moves_without_replacement_and_preserves_identity()
    {
        var fixture = CreateFixture();
        var sourceDirectory = Path.Combine(fixture, "source");
        var destinationDirectory = Path.Combine(fixture, "destination");
        Directory.CreateDirectory(sourceDirectory);
        Directory.CreateDirectory(destinationDirectory);
        var source = Path.Combine(sourceDirectory, "file.txt");
        var destination = Path.Combine(destinationDirectory, "moved.txt");
        try
        {
            File.WriteAllText(source, "synthetic content");
            var before = WindowsFileInspection.Inspect(source);
            WindowsMoveResult result;
            using (var sourceFile = OpenFile(source))
            using (var sourceParent = OpenDirectory(sourceDirectory))
            using (var destinationParent = OpenDirectory(destinationDirectory))
            {
                result = WindowsSafeFileMover.Move(sourceFile, sourceParent, "file.txt", destinationParent,
                    "moved.txt", CancellationToken.None);
            }

            Assert.Equal(WindowsMoveOutcome.Moved, result.Outcome);
            Assert.False(File.Exists(source));
            Assert.Equal("synthetic content", File.ReadAllText(destination));
            var after = WindowsFileInspection.Inspect(destination);
            Assert.Equal(before.VolumeId, after.VolumeId);
            Assert.Equal(before.FileId, after.FileId);
        }
        finally { Directory.Delete(fixture, true); }
    }

    [Fact]
    public void Refuses_to_replace_an_existing_destination()
    {
        var fixture = CreateFixture();
        var source = Path.Combine(fixture, "source.txt");
        var destination = Path.Combine(fixture, "destination.txt");
        try
        {
            File.WriteAllText(source, "source");
            File.WriteAllText(destination, "destination");
            var sourceFacts = WindowsFileInspection.Inspect(source);
            WindowsMoveResult result;
            using (var sourceFile = OpenFile(source))
            using (var parent = OpenDirectory(fixture))
            {
                result = WindowsSafeFileMover.Move(sourceFile, parent, "source.txt", parent, "destination.txt",
                    CancellationToken.None);
            }

            Assert.Equal(WindowsMoveOutcome.DestinationExists, result.Outcome);
            Assert.Equal("source", File.ReadAllText(source));
            Assert.Equal("destination", File.ReadAllText(destination));
            Assert.Equal(sourceFacts.FileId, WindowsFileInspection.Inspect(source).FileId);
        }
        finally { Directory.Delete(fixture, true); }
    }

    [Fact]
    public void Rejects_a_hard_linked_source()
    {
        var fixture = CreateFixture();
        var source = Path.Combine(fixture, "source.txt");
        var link = Path.Combine(fixture, "link.txt");
        try
        {
            File.WriteAllText(source, "linked");
            if (!CreateHardLink(link, source, IntPtr.Zero))
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Hard-link fixture could not be created.");
            WindowsMoveResult result;
            using (var sourceFile = OpenFile(source))
            using (var parent = OpenDirectory(fixture))
            {
                result = WindowsSafeFileMover.Move(sourceFile, parent, "source.txt", parent, "moved.txt",
                    CancellationToken.None);
            }

            Assert.Equal(WindowsMoveOutcome.Rejected, result.Outcome);
            Assert.Equal("linked", File.ReadAllText(source));
            Assert.Equal("linked", File.ReadAllText(link));
            Assert.False(File.Exists(Path.Combine(fixture, "moved.txt")));
        }
        finally { Directory.Delete(fixture, true); }
    }

    [Fact]
    public void Rejects_a_name_that_does_not_match_the_open_file()
    {
        var fixture = CreateFixture();
        var first = Path.Combine(fixture, "first.txt");
        var second = Path.Combine(fixture, "second.txt");
        try
        {
            File.WriteAllText(first, "first");
            File.WriteAllText(second, "second");
            WindowsMoveResult result;
            using (var sourceFile = OpenFile(first))
            using (var parent = OpenDirectory(fixture))
            {
                result = WindowsSafeFileMover.Move(sourceFile, parent, "second.txt", parent, "moved.txt",
                    CancellationToken.None);
            }

            Assert.Equal(WindowsMoveOutcome.Rejected, result.Outcome);
            Assert.Equal("first", File.ReadAllText(first));
            Assert.Equal("second", File.ReadAllText(second));
            Assert.False(File.Exists(Path.Combine(fixture, "moved.txt")));
        }
        finally { Directory.Delete(fixture, true); }
    }

    [Fact]
    public void Rejects_invalid_or_reserved_destination_names()
    {
        var fixture = CreateFixture();
        var source = Path.Combine(fixture, "source.txt");
        try
        {
            File.WriteAllText(source, "source");
            using (var sourceFile = OpenFile(source))
            using (var parent = OpenDirectory(fixture))
            {
                foreach (var name in new[] { "..", @"..\escape.txt", "CON", "trailing.", "no\\slash.txt" })
                {
                    var result = WindowsSafeFileMover.Move(sourceFile, parent, "source.txt", parent, name,
                        CancellationToken.None);
                    Assert.Equal(WindowsMoveOutcome.Rejected, result.Outcome);
                }
            }
            Assert.Equal("source", File.ReadAllText(source));
        }
        finally { Directory.Delete(fixture, true); }
    }

    [Fact]
    public void Rejects_a_hidden_destination_directory()
    {
        var fixture = CreateFixture();
        var sourceDirectory = Path.Combine(fixture, "source");
        var hiddenDirectory = Path.Combine(fixture, "hidden");
        Directory.CreateDirectory(sourceDirectory);
        Directory.CreateDirectory(hiddenDirectory);
        var source = Path.Combine(sourceDirectory, "file.txt");
        try
        {
            File.WriteAllText(source, "source");
            File.SetAttributes(hiddenDirectory, FileAttributes.Hidden);
            WindowsMoveResult result;
            using (var sourceFile = OpenFile(source))
            using (var sourceParent = OpenDirectory(sourceDirectory))
            using (var hiddenParent = OpenDirectory(hiddenDirectory))
            {
                result = WindowsSafeFileMover.Move(sourceFile, sourceParent, "file.txt", hiddenParent,
                    "moved.txt", CancellationToken.None);
            }

            Assert.Equal(WindowsMoveOutcome.Rejected, result.Outcome);
            Assert.True(File.Exists(source));
            Assert.False(File.Exists(Path.Combine(hiddenDirectory, "moved.txt")));
        }
        finally
        {
            if (Directory.Exists(hiddenDirectory)) File.SetAttributes(hiddenDirectory, FileAttributes.Directory);
            Directory.Delete(fixture, true);
        }
    }

    private static string CreateFixture()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static SafeFileHandle OpenDirectory(string path)
    {
        var handle = CreateFile(path, 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    private static SafeFileHandle OpenFile(string path)
    {
        const uint delete = 0x00010000, readAttributes = 0x80, openReparsePoint = 0x00200000;
        var handle = CreateFile(path, delete | readAttributes, 7, IntPtr.Zero, 3, openReparsePoint, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new Win32Exception(error);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);
}
