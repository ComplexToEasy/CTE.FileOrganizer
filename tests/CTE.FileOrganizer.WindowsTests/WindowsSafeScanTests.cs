using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>
/// Fixtures live below Public Documents because the scan provider rejects hidden ancestors such as
/// %LOCALAPPDATA%. Files are synthetic and deleted after each test.
/// </summary>
public class WindowsSafeScanTests
{
    [Fact]
    public async Task Scans_direct_files_and_skips_hidden_files_without_modifying_content()
    {
        var root = CreateFixture();
        var visible = Path.Combine(root, "photo.JPG");
        var hidden = Path.Combine(root, "hidden.txt");
        try
        {
            File.WriteAllText(visible, "synthetic image");
            File.WriteAllText(hidden, "hidden content");
            File.SetAttributes(hidden, FileAttributes.Hidden);
            using var fileSystem = new WindowsSafeScanFileSystem();
            var entries = await ReadAll(fileSystem, root);
            var accepted = Assert.Single(entries, entry => entry.SafetyVerified && !entry.IsDirectory);
            Assert.Equal("photo.JPG", accepted.Name);
            Assert.NotNull(accepted.Snapshot);
            Assert.Equal(15, accepted.Snapshot!.SizeBytes);
            Assert.Equal(".JPG", accepted.Snapshot.Extension);
            Assert.Contains(entries, entry => entry.Name == "hidden.txt" && !entry.SafetyVerified);
            Assert.Equal("synthetic image", File.ReadAllText(visible));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Occupied_destinations_include_nested_files_without_creating_folders()
    {
        var root = CreateFixture();
        var destination = Path.Combine(root, "destination");
        var nested = Path.Combine(destination, "Documents", "2026");
        var rootFile = Path.Combine(destination, "keep.txt");
        var nestedFile = Path.Combine(nested, "inside.pdf");
        try
        {
            Directory.CreateDirectory(nested);
            File.WriteAllText(rootFile, "kept");
            File.WriteAllText(nestedFile, "inside");
            using var fileSystem = new WindowsSafeScanFileSystem();
            var occupied = await fileSystem.GetOccupiedDestinationsAsync(destination, CancellationToken.None);
            Assert.Equal(2, occupied.Count);
            Assert.Contains(rootFile, occupied, StringComparer.OrdinalIgnoreCase);
            Assert.Contains(nestedFile, occupied, StringComparer.OrdinalIgnoreCase);
            Assert.True(Directory.Exists(nested));
            Assert.Equal("inside", File.ReadAllText(nestedFile));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Scanner_traverses_subfolders_and_skips_the_destination_subtree()
    {
        var root = CreateFixture();
        var source = Path.Combine(root, "source");
        var destination = Path.Combine(source, "output");
        var top = Path.Combine(source, "a.txt");
        var nested = Path.Combine(source, "sub", "b.txt");
        var existing = Path.Combine(destination, "c.txt");
        try
        {
            Directory.CreateDirectory(Path.Combine(source, "sub"));
            Directory.CreateDirectory(destination);
            File.WriteAllText(top, "a");
            File.WriteAllText(nested, "bb");
            File.WriteAllText(existing, "ccc");
            var volume = await new WindowsRootInspection().GetVolumeAsync(Path.GetPathRoot(root)!, CancellationToken.None);
            var validator = new RootValidator(new ApprovedInspection(volume!.Identity!));
            var scan = await new WindowsSafeScanSource(validator)
                .ScanAsync(source, destination, recursive: true, progress: null, CancellationToken.None);
            Assert.Equal(2, scan.Files.Count);
            Assert.NotNull(scan.SourceRootIdentity);
            Assert.NotNull(scan.DestinationRootIdentity);
            Assert.Equal(scan.SourceRootIdentity!.VolumeId, scan.DestinationRootIdentity!.VolumeId);
            Assert.Equal(new[] { top, nested }, scan.Files.Select(file => file.FullPath).ToArray());
            Assert.DoesNotContain(scan.Files, file => file.FullPath == existing);
            Assert.Contains(existing, scan.OccupiedDestinations, StringComparer.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Preview_service_plans_ready_rows_without_writing()
    {
        var root = CreateFixture();
        var source = Path.Combine(root, "source");
        var destination = Path.Combine(root, "destination");
        var file = Path.Combine(source, "photo.jpg");
        try
        {
            Directory.CreateDirectory(source);
            Directory.CreateDirectory(destination);
            File.WriteAllText(file, "synthetic image");
            var validator = new RootValidator(new WindowsRootInspection());
            var service = new PreviewService(new WindowsSafeScanSource(validator), new SystemClock());
            var result = await service.CreateAsync(source, destination, recursive: true, BuiltInRules.Create(),
                FolderMode.Category, ConflictPolicy.Skip, progress: null, CancellationToken.None);
            var row = Assert.Single(result.Plan.Operations);
            Assert.Equal(PlanStatus.Ready, row.Status);
            Assert.Equal(Path.Combine(destination, "Images", "photo.jpg"), row.Destination);
            Assert.False(Directory.Exists(Path.Combine(destination, "Images")));
            Assert.Equal("synthetic image", File.ReadAllText(file));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task Real_root_validation_accepts_an_isolated_public_fixture()
    {
        var root = CreateFixture();
        var destination = Path.Combine(root, "output");
        Directory.CreateDirectory(destination);
        try
        {
            var result = await new RootValidator(new WindowsRootInspection())
                .ValidateAsync(root, destination, CancellationToken.None);
            Assert.True(result.IsValid, result.Reason);
        }
        finally { Directory.Delete(root, true); }
    }

    private static async Task<List<ScanEntry>> ReadAll(WindowsSafeScanFileSystem fileSystem, string directory)
    {
        var entries = new List<ScanEntry>();
        await foreach (var entry in fileSystem.EnumerateDirectoryAsync(directory, CancellationToken.None))
            entries.Add(entry);
        return entries;
    }

    private static string CreateFixture()
    {
        var baseRoot = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
        Assert.False(string.IsNullOrWhiteSpace(baseRoot), "Public Documents is required for isolated fixtures.");
        var root = Path.Combine(baseRoot, "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private sealed class ApprovedInspection(string volumeIdentity) : IRootInspection
    {
        public Task<ProtectedLocations?> GetProtectedLocationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<ProtectedLocations?>(new(new[] { @"C:\Windows" },
                new[] { Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) }));

        public Task<VolumeFacts?> GetVolumeAsync(string driveRoot, CancellationToken cancellationToken) =>
            Task.FromResult<VolumeFacts?>(new VolumeFacts(true, true, volumeIdentity));

        public Task<DirectoryFacts?> GetDirectoryAsync(string absolutePath, CancellationToken cancellationToken) =>
            Task.FromResult<DirectoryFacts?>(new DirectoryFacts(true, true, false, false, false, false));
    }
}
