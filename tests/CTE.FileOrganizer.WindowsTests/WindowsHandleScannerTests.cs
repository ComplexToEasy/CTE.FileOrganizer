using System.ComponentModel;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Infrastructure;
using CTE.FileOrganizer.Core;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.WindowsTests;

public class WindowsHandleScannerTests
{
    [Fact]
    public async Task Synthetic_metadata_can_produce_a_read_only_preview()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "photo.JPG");
        try
        {
            File.WriteAllText(file, "synthetic image");
            using var parent = CreateFile(folder, 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (parent.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var volume = await new WindowsRootInspection().GetVolumeAsync(Path.GetPathRoot(folder)!, CancellationToken.None);
            var inspected = Assert.Single(WindowsHandleScanner.ScanFiles(parent, volume!.Identity!, CancellationToken.None));
            var facts = Assert.IsType<WindowsFileFacts>(inspected.Facts);
            var snapshot = new FileSnapshot(file, inspected.Name, Path.GetExtension(inspected.Name), facts.Length,
                facts.LastWriteUtc.ToLocalTime(), facts.VolumeId, facts.FileId);
            var destination = Path.Combine(folder, "output");
            var plan = OrganizationPlanner.Create(folder, destination, new[] { snapshot }, BuiltInRules.Create(),
                Array.Empty<string>(), FolderMode.Category, ConflictPolicy.Skip, DateTimeOffset.UtcNow);
            var row = Assert.Single(plan.Operations);
            Assert.Equal(PlanStatus.Ready, row.Status);
            Assert.Equal(Path.Combine(destination, "Images", "photo.JPG"), row.Destination);
            Assert.False(Directory.Exists(destination));
            Assert.Equal("synthetic image", File.ReadAllText(file));
        }
        finally { File.Delete(file); Directory.Delete(folder); }
    }

    [Fact]
    public async Task Reads_synthetic_file_metadata_and_skips_hard_links_without_modifying_content()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var regular = Path.Combine(folder, "regular.txt");
        var linked = Path.Combine(folder, "linked.txt");
        var alias = Path.Combine(folder, "alias.txt");
        try
        {
            File.WriteAllText(regular, "ordinary");
            File.WriteAllText(linked, "linked");
            if (!CreateHardLink(alias, linked, IntPtr.Zero)) throw new Win32Exception(Marshal.GetLastWin32Error());
            using var parent = CreateFile(folder, 1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (parent.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var volume = await new WindowsRootInspection().GetVolumeAsync(Path.GetPathRoot(folder)!, CancellationToken.None);
            var results = WindowsHandleScanner.ScanFiles(parent, volume!.Identity!, CancellationToken.None).ToArray();
            Assert.Equal(3, results.Length);
            var accepted = Assert.Single(results, r => r.Facts is not null);
            Assert.Equal("regular.txt", accepted.Name);
            Assert.Equal(8, accepted.Facts!.Length);
            Assert.Equal(2, results.Count(r => r.SkipReason is not null));
            Assert.Equal("ordinary", File.ReadAllText(regular));
            Assert.Equal("linked", File.ReadAllText(linked));
        }
        finally
        {
            File.Delete(alias); File.Delete(linked); File.Delete(regular); Directory.Delete(folder);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateHardLinkW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);
}
