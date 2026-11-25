using System.ComponentModel;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Infrastructure;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.WindowsTests;

public class WindowsDestinationProbeTests
{
    [Fact]
    public void Planner_can_preview_a_missing_category_without_creating_it()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            using var root = CreateFile(folder, 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (root.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var snapshot = new FileSnapshot(Path.Combine(folder, "note.txt"), "note.txt", ".txt", 5,
                DateTimeOffset.UnixEpoch, "volume", "id");
            var plan = WindowsPlanBuilder.Create(folder, folder, root, new[] { snapshot }, BuiltInRules.Create(),
                FolderMode.Category, ConflictPolicy.Skip, DateTimeOffset.UtcNow, CancellationToken.None);
            Assert.Equal(PlanStatus.Ready, Assert.Single(plan.Operations).Status);
            Assert.False(Directory.Exists(Path.Combine(folder, "Documents")));
        }
        finally { Directory.Delete(folder); }
    }

    [Fact]
    public void Planner_does_not_treat_an_unverifiable_destination_as_free()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        var output = Path.Combine(folder, "output");
        var documents = Path.Combine(output, "Documents");
        var existing = Path.Combine(documents, "note.txt");
        Directory.CreateDirectory(documents);
        try
        {
            File.WriteAllText(existing, "existing content");
            using var root = CreateFile(output, 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (root.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var snapshot = new FileSnapshot(Path.Combine(folder, "note.txt"), "note.txt", ".txt", 10,
                DateTimeOffset.UnixEpoch, "volume", "id");
            var plan = WindowsPlanBuilder.Create(folder, output, root, new[] { snapshot }, BuiltInRules.Create(),
                FolderMode.Category, ConflictPolicy.Skip, DateTimeOffset.UtcNow, CancellationToken.None);
            Assert.Equal(PlanStatus.Conflict, Assert.Single(plan.Operations).Status);
            Assert.Equal("existing content", File.ReadAllText(existing));
        }
        finally { File.Delete(existing); Directory.Delete(documents); Directory.Delete(output); Directory.Delete(folder); }
    }

    [Fact]
    public void Finds_existing_and_missing_names_without_creating_or_replacing_files()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "exists.txt");
        try
        {
            File.WriteAllText(file, "existing content");
            using var root = CreateFile(folder, 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (root.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            Assert.Equal(DestinationPresence.Occupied, WindowsDestinationProbe.Check(root, new[] { "exists.txt" }, CancellationToken.None));
            Assert.Equal(DestinationPresence.Missing, WindowsDestinationProbe.Check(root, new[] { "missing.txt" }, CancellationToken.None));
            Assert.Equal(DestinationPresence.Missing, WindowsDestinationProbe.Check(root, new[] { "missing-folder", "file.txt" }, CancellationToken.None));
            Assert.Equal(DestinationPresence.Unknown, WindowsDestinationProbe.Check(root, new[] { "..", "file.txt" }, CancellationToken.None));
            Assert.Equal("existing content", File.ReadAllText(file));
            Assert.False(File.Exists(Path.Combine(folder, "missing.txt")));
        }
        finally { File.Delete(file); Directory.Delete(folder); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
}
