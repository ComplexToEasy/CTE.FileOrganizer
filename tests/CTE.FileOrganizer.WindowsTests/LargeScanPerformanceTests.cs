using System.Diagnostics;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;
using Xunit.Abstractions;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>
/// Synthetic large-scan measurement. It records real elapsed time on this host; it is not a
/// substitute for the clean-machine gate and must not be quoted as a universal benchmark.
/// </summary>
public sealed class LargeScanPerformanceTests(ITestOutputHelper output)
{
    private const int FileCount = 10_000;

    [Fact]
    public async Task Scan_and_preview_of_10k_files_is_read_only_and_cancellable()
    {
        var root = CreateFixture();
        var source = Path.Combine(root, "source");
        Directory.CreateDirectory(source);
        try
        {
            for (var index = 0; index < FileCount; index++)
                await File.WriteAllTextAsync(Path.Combine(source, $"file{index:D5}.jpg"), "x");

            var validator = new RootValidator(new WindowsRootInspection());
            var service = new PreviewService(new WindowsSafeScanSource(validator), new SystemClock());
            var stopwatch = Stopwatch.StartNew();
            var result = await service.CreateAsync(source, source, recursive: false,
                BuiltInRules.Create(), FolderMode.Category, ConflictPolicy.Skip, progress: null,
                CancellationToken.None);
            stopwatch.Stop();

            Assert.Equal(FileCount, result.Plan.Operations.Count);
            Assert.All(result.Plan.Operations, operation => Assert.Equal(PlanStatus.Ready, operation.Status));
            Assert.Equal(FileCount, Directory.EnumerateFiles(source).Count());
            output.WriteLine($"Scan+preview of {FileCount:N0} synthetic files: " +
                             $"{stopwatch.Elapsed.TotalSeconds:F1} s " +
                             $"({FileCount / stopwatch.Elapsed.TotalSeconds:N0} files/s).");

            using var cancellation = new CancellationTokenSource();
            var progress = new CancelAfter(100, cancellation);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync(
                source, source, recursive: false, BuiltInRules.Create(), FolderMode.Category,
                ConflictPolicy.Skip, progress, cancellation.Token));
            Assert.Equal(FileCount, Directory.EnumerateFiles(source).Count());
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private sealed class CancelAfter(int threshold, CancellationTokenSource cancellation)
        : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value)
        {
            if (value.ScannedFiles >= threshold) cancellation.Cancel();
        }
    }

    private static string CreateFixture()
    {
        var baseRoot = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
        Assert.False(string.IsNullOrWhiteSpace(baseRoot), "Public Documents is required for isolated fixtures.");
        var root = Path.Combine(baseRoot, "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
}
