using CTE.FileOrganizer.Application;

namespace CTE.FileOrganizer.UnitTests;

public class RootValidatorTests
{
    private const string Source = @"C:\Users\example\Downloads";
    private const string Destination = @"C:\Users\example\Output";

    [Fact]
    public async Task Allows_only_verified_ordinary_subfolders()
    {
        var result = await new RootValidator(new FakeInspection()).ValidateAsync(Source, Destination, CancellationToken.None);
        Assert.True(result.IsValid);
        Assert.Equal("volume-1", result.VolumeIdentity);
    }

    [Fact]
    public async Task Whole_profile_is_rejected_but_its_ordinary_subfolders_are_not_automatically_protected()
    {
        var validator = new RootValidator(new FakeInspection());
        Assert.False((await validator.ValidateAsync(@"C:\Users\example", Destination, CancellationToken.None)).IsValid);
        Assert.True((await validator.ValidateAsync(Source, Destination, CancellationToken.None)).IsValid);
    }

    [Fact]
    public async Task Rejects_reparse_or_unverifiable_ancestor()
    {
        var fake = new FakeInspection { UnsafePath = @"C:\Users\example", Facts = SafeFacts with { IsReparsePoint = true } };
        Assert.False((await new RootValidator(fake).ValidateAsync(Source, Destination, CancellationToken.None)).IsValid);
        fake.Facts = SafeFacts with { IsCaseSensitive = null };
        Assert.False((await new RootValidator(fake).ValidateAsync(Source, Destination, CancellationToken.None)).IsValid);
    }

    [Fact]
    public async Task Rejects_different_volume_and_unknown_protected_locations()
    {
        var fake = new FakeInspection { DifferentVolume = true };
        Assert.False((await new RootValidator(fake).ValidateAsync(Source, @"D:\Output", CancellationToken.None)).IsValid);
        fake.MissingProtectedLocations = true;
        Assert.False((await new RootValidator(fake).ValidateAsync(Source, Destination, CancellationToken.None)).IsValid);
    }

    [Fact]
    public async Task Reports_unknown_sync_status_as_unverified()
    {
        var fake = new FakeInspection { UnsafePath = @"C:\Users\example", Facts = SafeFacts with { IsCloudOrSync = null } };
        var result = await new RootValidator(fake).ValidateAsync(Source, Destination, CancellationToken.None);
        Assert.False(result.IsValid);
        Assert.Equal("Sync-root status could not be verified.", result.Reason);
    }

    [Fact]
    public async Task Rejects_a_sync_marked_ancestor()
    {
        var fake = new FakeInspection { UnsafePath = @"C:\Users\example", Facts = SafeFacts with { IsCloudOrSync = true } };
        var result = await new RootValidator(fake).ValidateAsync(Source, Destination, CancellationToken.None);
        Assert.False(result.IsValid);
        Assert.Equal("A folder or ancestor is a known sync or cloud location.", result.Reason);
    }

    [Fact]
    public async Task Observes_cancellation()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new RootValidator(new FakeInspection()).ValidateAsync(Source, Destination, cts.Token));
    }

    private static readonly DirectoryFacts SafeFacts = new(true, true, false, false, false, false);
    private sealed class FakeInspection : IRootInspection
    {
        public string? UnsafePath { get; init; }
        public DirectoryFacts Facts { get; set; } = SafeFacts;
        public bool DifferentVolume { get; init; }
        public bool MissingProtectedLocations { get; set; }
        public Task<ProtectedLocations?> GetProtectedLocationsAsync(CancellationToken token) => Task.FromResult<ProtectedLocations?>(
            MissingProtectedLocations ? null : new ProtectedLocations(new[] { @"C:\Windows", @"C:\Users\example\AppData" }, new[] { @"C:\Users\example" }));
        public Task<VolumeFacts?> GetVolumeAsync(string root, CancellationToken token) => Task.FromResult<VolumeFacts?>(
            new VolumeFacts(true, true, DifferentVolume && root.StartsWith('D') ? "volume-2" : "volume-1"));
        public Task<DirectoryFacts?> GetDirectoryAsync(string path, CancellationToken token) => Task.FromResult<DirectoryFacts?>(
            string.Equals(path, UnsafePath, StringComparison.OrdinalIgnoreCase) ? Facts : SafeFacts);
    }
}
