using System.Runtime.CompilerServices;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class ReadOnlyScannerTests
{
    [Fact]
    public async Task Recursive_scan_excludes_output_and_metadata_and_reports_unsafe_entries()
    {
        const string root = @"C:\work";
        var fake = new FakeScan();
        fake.Entries[root] = new[]
        {
            new ScanEntry(root + @"\Images", "Images", true, true, null, null),
            new ScanEntry(root + @"\.git", ".git", true, true, null, null),
            new ScanEntry(root + @"\nested", "nested", true, true, null, null),
            new ScanEntry(root + @"\unsafe.txt", "unsafe.txt", false, false, null, "Reparse point")
        };
        fake.Entries[root + @"\nested"] = new[] { File(root + @"\nested\photo.jpg", "photo.jpg") };
        var scanner = new ReadOnlyScanner(new RootValidator(new SafeRoots()), fake, new[] { "Images" });
        var result = await scanner.ScanAsync(root, root, true, null, CancellationToken.None);
        Assert.Single(result.Files);
        Assert.NotNull(result.SourceRootIdentity);
        Assert.Equal(result.SourceRootIdentity, result.DestinationRootIdentity);
        Assert.Equal("Reparse point", Assert.Single(result.Issues).Reason);
        Assert.DoesNotContain(root + @"\Images", fake.Visited);
        Assert.DoesNotContain(root + @"\.git", fake.Visited);
        Assert.Contains(root + @"\nested", fake.Visited);
    }

    [Fact]
    public async Task Rejects_entries_that_escape_the_directory()
    {
        const string root = @"C:\work";
        var fake = new FakeScan();
        fake.Entries[root] = new[] { new ScanEntry(@"C:\other\file.txt", "file.txt", false, true, null, null) };
        var scanner = new ReadOnlyScanner(new RootValidator(new SafeRoots()), fake, Array.Empty<string>());
        await Assert.ThrowsAsync<InvalidOperationException>(() => scanner.ScanAsync(root, root, false, null, CancellationToken.None));
    }

    [Fact]
    public async Task Inaccessible_subfolder_is_reported_and_other_files_are_retained()
    {
        const string root = @"C:\work";
        var fake = new FakeScan { Unavailable = root + @"\private" };
        fake.Entries[root] = new[]
        {
            new ScanEntry(root + @"\private", "private", true, true, null, null),
            File(root + @"\photo.jpg", "photo.jpg")
        };
        var scanner = new ReadOnlyScanner(new RootValidator(new SafeRoots()), fake, Array.Empty<string>());
        var result = await scanner.ScanAsync(root, root, true, null, CancellationToken.None);
        Assert.Single(result.Files);
        Assert.Equal(root + @"\private", Assert.Single(result.Issues).Path);
    }

    [Fact]
    public async Task Snapshot_with_mismatched_extension_is_skipped()
    {
        const string root = @"C:\work";
        var fake = new FakeScan();
        var item = File(root + @"\photo.jpg", "photo.jpg");
        fake.Entries[root] = new[] { item with { Snapshot = item.Snapshot! with { Extension = ".exe" } } };
        var scanner = new ReadOnlyScanner(new RootValidator(new SafeRoots()), fake, Array.Empty<string>());
        var result = await scanner.ScanAsync(root, root, false, null, CancellationToken.None);
        Assert.Empty(result.Files);
        Assert.Single(result.Issues);
    }

    [Fact]
    public async Task User_exclusions_skip_matching_files_and_folders_without_touching_others()
    {
        const string root = @"C:\work";
        var fake = new FakeScan();
        fake.Entries[root] = new[]
        {
            new ScanEntry(root + @"\Archive", "Archive", true, true, null, null),
            new ScanEntry(root + @"\keep", "keep", true, true, null, null),
            File(root + @"\photo.jpg", "photo.jpg"),
            File(root + @"\debug.tmp", "debug.tmp", ".tmp")
        };
        fake.Entries[root + @"\keep"] = new[] { File(root + @"\keep\notes.txt", "notes.txt", ".txt") };
        var scanner = new ReadOnlyScanner(new RootValidator(new SafeRoots()), fake, Array.Empty<string>());
        var exclusions = ExclusionRules.Create(["tmp"], ["archive"]);

        var result = await scanner.ScanAsync(root, root, true, null, CancellationToken.None, exclusions);

        Assert.Equal(new[] { root + @"\keep\notes.txt", root + @"\photo.jpg" },
            result.Files.Select(file => file.FullPath));
        Assert.DoesNotContain(root + @"\Archive", fake.Visited);
    }

    [Fact]
    public async Task Missing_root_identity_fails_closed_before_scanning()
    {
        const string root = @"C:\work";
        var fake = new FakeScan { IdentityUnavailable = true };
        var scanner = new ReadOnlyScanner(new RootValidator(new SafeRoots()), fake, Array.Empty<string>());

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scanner.ScanAsync(root, root, false, null, CancellationToken.None));

        Assert.Empty(fake.Visited);
    }

    private static ScanEntry File(string path, string name, string extension = ".jpg") => new(path, name, false, true,
        new FileSnapshot(path, name, extension, 3, DateTimeOffset.UnixEpoch, "volume", "id"), null);

    private sealed class FakeScan : ISafeScanFileSystem
    {
        public Dictionary<string, ScanEntry[]> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> Visited { get; } = new();
        public string? Unavailable { get; init; }
        public bool IdentityUnavailable { get; init; }
        public async IAsyncEnumerable<ScanEntry> EnumerateDirectoryAsync(string directory, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Visited.Add(directory);
            await Task.CompletedTask;
            if (string.Equals(directory, Unavailable, StringComparison.OrdinalIgnoreCase))
                throw new ScanDirectoryUnavailableException("Synthetic access failure");
            foreach (var entry in Entries.GetValueOrDefault(directory) ?? Array.Empty<ScanEntry>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                yield return entry;
            }
        }
        public Task<IReadOnlyList<string>> GetOccupiedDestinationsAsync(string destinationRoot, CancellationToken cancellationToken)
            => Task.FromResult<IReadOnlyList<string>>(Array.Empty<string>());
        public Task<DirectoryIdentity?> GetDirectoryIdentityAsync(string directory, CancellationToken cancellationToken) =>
            Task.FromResult<DirectoryIdentity?>(IdentityUnavailable ? null : new("volume", directory));
    }

    private sealed class SafeRoots : IRootInspection
    {
        public Task<ProtectedLocations?> GetProtectedLocationsAsync(CancellationToken token) => Task.FromResult<ProtectedLocations?>(
            new ProtectedLocations(new[] { @"C:\Windows" }, new[] { @"C:\Users\example" }));
        public Task<VolumeFacts?> GetVolumeAsync(string root, CancellationToken token) => Task.FromResult<VolumeFacts?>(new(true, true, "volume"));
        public Task<DirectoryFacts?> GetDirectoryAsync(string path, CancellationToken token) => Task.FromResult<DirectoryFacts?>(new(true, true, false, false, false, false));
    }
}
