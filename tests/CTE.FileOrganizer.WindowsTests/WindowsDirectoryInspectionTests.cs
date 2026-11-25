using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

public sealed class WindowsDirectoryInspectionTests
{
    [Fact]
    public async Task Volume_probe_provides_identity_for_temporary_fixture_volume()
    {
        var root = Path.GetPathRoot(Path.GetTempPath())!;
        var facts = await new WindowsRootInspection().GetVolumeAsync(root, CancellationToken.None);
        Assert.NotNull(facts);
        Assert.False(string.IsNullOrWhiteSpace(facts.Identity));
    }

    [Fact]
    public void Unmarked_synthetic_directory_is_not_reported_as_a_sync_root()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var result = WindowsDirectoryInspection.Inspect(folder);
            Assert.True(result.Exists);
            Assert.True(result.IsDirectory);
            Assert.False(result.IsReparsePoint);
            // Positive evidence only: an ordinary directory carries no cloud marker. Registered
            // providers are still excluded separately by path (see ADR 0002).
            Assert.False(result.IsCloudOrSync);
        }
        finally { Directory.Delete(folder); }
    }
}
