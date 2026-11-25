using System.ComponentModel;
using System.Runtime.InteropServices;
using CTE.FileOrganizer.Infrastructure;
using Microsoft.Win32.SafeHandles;

namespace CTE.FileOrganizer.WindowsTests;

public class WindowsDirectoryEnumerationTests
{
    [Fact]
    public void Reads_names_and_ids_from_an_open_synthetic_directory_handle()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "fixture.txt");
        try
        {
            File.WriteAllText(file, "fixture");
            using var handle = CreateFile(folder, 0x1, 7, IntPtr.Zero, 3, 0x02200000, IntPtr.Zero);
            if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error());
            var entry = Assert.Single(WindowsDirectoryEnumeration.Enumerate(handle, CancellationToken.None));
            Assert.Equal("fixture.txt", entry.Name);
            Assert.NotEqual(0ul, entry.FileId);
            Assert.Equal("fixture", File.ReadAllText(file));
            using var cancelled = new CancellationTokenSource();
            cancelled.Cancel();
            Assert.Throws<OperationCanceledException>(() => WindowsDirectoryEnumeration.Enumerate(handle, cancelled.Token).ToArray());
        }
        finally { File.Delete(file); Directory.Delete(folder); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    private static extern SafeFileHandle CreateFile(string path, uint access, uint share, IntPtr security,
        uint creation, uint flags, IntPtr template);
}
