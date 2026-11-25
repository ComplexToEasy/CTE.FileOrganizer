using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

public class WindowsFileInspectionTests
{
    [Fact]
    public async Task Synthetic_file_has_handle_identity_and_matching_volume()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "fixture.txt");
        try
        {
            File.WriteAllText(file, "fixture");
            var facts = WindowsFileInspection.Inspect(file);
            var volume = await new WindowsRootInspection().GetVolumeAsync(Path.GetPathRoot(file)!, CancellationToken.None);
            Assert.Equal(volume!.Identity, facts.VolumeId, ignoreCase: true);
            Assert.Equal(7, facts.Length);
            Assert.Equal(1u, facts.LinkCount);
            Assert.False(string.IsNullOrWhiteSpace(facts.FileId));
            Assert.Null(WindowsFileInspection.GetExclusionReason(facts));
        }
        finally { File.Delete(file); Directory.Delete(folder); }
    }

    [Fact]
    public void Multiple_hard_links_are_excluded()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "fixture.txt");
        var link = Path.Combine(folder, "link.txt");
        try
        {
            File.WriteAllText(file, "fixture");
            if (!CreateHardLink(link, file, IntPtr.Zero)) throw new System.ComponentModel.Win32Exception(System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            var facts = WindowsFileInspection.Inspect(file);
            Assert.True(facts.LinkCount >= 2);
            Assert.NotNull(WindowsFileInspection.GetExclusionReason(facts));
        }
        finally { File.Delete(link); File.Delete(file); Directory.Delete(folder); }
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newName, string existingName, IntPtr securityAttributes);
}
