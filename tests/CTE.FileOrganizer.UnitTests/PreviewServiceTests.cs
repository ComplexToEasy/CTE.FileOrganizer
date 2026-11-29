using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public class PreviewServiceTests
{
    [Fact]
    public async Task Preview_uses_injected_snapshot_and_clock_and_preserves_issues()
    {
        var now = new DateTimeOffset(2025, 4, 1, 0, 0, 0, TimeSpan.Zero);
        var file = new FileSnapshot(@"C:\source\note.txt", "note.txt", ".txt", 12, now, "volume", "file");
        var issue = new ScanIssue(@"C:\source\restricted", "Access denied");
        var scan = new ScanResult(@"C:\source", @"C:\destination", new[] { file }, Array.Empty<string>(), new[] { issue })
        {
            SourceRootIdentity = new("volume", "source-id"),
            DestinationRootIdentity = new("volume", "destination-id")
        };
        var source = new FakeSource(scan);
        var service = new PreviewService(source, new FakeClock(now));

        var result = await service.CreateAsync(scan.SourceRoot, scan.DestinationRoot, false, BuiltInRules.Create(),
            FolderMode.Category, ConflictPolicy.Skip, null, CancellationToken.None);

        Assert.Equal(now, result.Plan.CreatedUtc);
        Assert.Equal(@"C:\destination\Documents\note.txt", Assert.Single(result.Plan.Operations).Destination);
        Assert.Equal(scan.SourceRootIdentity, result.Plan.SourceRootIdentity);
        Assert.Equal(scan.DestinationRootIdentity, result.Plan.DestinationRootIdentity);
        Assert.Equal(issue, Assert.Single(result.Issues));
        Assert.Equal(1, source.Calls);
    }

    [Fact]
    public async Task Preview_forwards_exclusions_to_the_scan_source()
    {
        var now = new DateTimeOffset(2025, 4, 1, 0, 0, 0, TimeSpan.Zero);
        var scan = new ScanResult(@"C:\source", @"C:\destination", Array.Empty<FileSnapshot>(),
            Array.Empty<string>(), Array.Empty<ScanIssue>());
        var source = new FakeSource(scan);
        var service = new PreviewService(source, new FakeClock(now));
        var exclusions = ExclusionRules.Create(["tmp"], ["Archive"]);

        await service.CreateAsync(scan.SourceRoot, scan.DestinationRoot, false, BuiltInRules.Create(),
            FolderMode.Category, ConflictPolicy.Skip, null, CancellationToken.None, exclusions);

        Assert.Same(exclusions, source.LastExclusions);
    }

    private sealed class FakeClock(DateTimeOffset now) : IClock { public DateTimeOffset UtcNow => now; }
    private sealed class FakeSource(ScanResult result) : IReadOnlyScanSource
    {
        public int Calls { get; private set; }
        public ExclusionRules? LastExclusions { get; private set; }
        public Task<ScanResult> ScanAsync(string sourceRoot, string destinationRoot, bool recursive,
            IProgress<ScanProgress>? progress, CancellationToken cancellationToken,
            ExclusionRules? exclusions = null)
        {
            Calls++;
            LastExclusions = exclusions;
            return Task.FromResult(result);
        }
    }
}
