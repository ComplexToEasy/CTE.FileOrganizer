using System.Diagnostics;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;
using Xunit.Abstractions;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>
/// Synthetic large-scan measurement. It records real elapsed time and memory on this host; it is not
/// a substitute for the clean-machine gate and must not be quoted as a universal benchmark.
/// Set <c>CTE_FILE_ORGANIZER_PERF_FILE_COUNT=100000</c> to run the 100,000-entry case. CI keeps the
/// smaller default so the ordinary suite stays fast.
/// </summary>
public sealed class LargeScanPerformanceTests(ITestOutputHelper output)
{
    private const int DefaultFileCount = 10_000;
    private const int MaximumFileCount = 100_000;
    private const string FileCountVariable = "CTE_FILE_ORGANIZER_PERF_FILE_COUNT";

    [Fact]
    public async Task Scan_and_preview_of_a_large_synthetic_folder_is_read_only_and_cancellable()
    {
        var fileCount = ReadFileCount();
        var root = CreateFixture();
        var source = Path.Combine(root, "source");
        Directory.CreateDirectory(source);
        try
        {
            for (var index = 0; index < fileCount; index++)
                await File.WriteAllTextAsync(Path.Combine(source, $"file{index:D6}.jpg"), "x");

            var validator = new RootValidator(new WindowsRootInspection());
            var service = new PreviewService(new WindowsSafeScanSource(validator), new SystemClock());
            var beforeManaged = ManagedBytes();
            var beforeWorkingSet = CurrentWorkingSetBytes();
            var stopwatch = Stopwatch.StartNew();
            var result = await service.CreateAsync(source, source, recursive: false,
                BuiltInRules.Create(), FolderMode.Category, ConflictPolicy.Skip, progress: null,
                CancellationToken.None);
            stopwatch.Stop();
            var afterManaged = ManagedBytes();
            var afterWorkingSet = CurrentWorkingSetBytes();
            using var process = Process.GetCurrentProcess();
            process.Refresh();
            var peakWorkingSet = process.PeakWorkingSet64;

            Assert.Equal(fileCount, result.Plan.Operations.Count);
            Assert.All(result.Plan.Operations, operation => Assert.Equal(PlanStatus.Ready, operation.Status));
            Assert.Equal(fileCount, Directory.EnumerateFiles(source).Count());
            Assert.Empty(Directory.EnumerateDirectories(source));
            output.WriteLine($"Scan+preview of {fileCount:N0} synthetic files: " +
                             $"{stopwatch.Elapsed.TotalSeconds:F1} s " +
                             $"({fileCount / stopwatch.Elapsed.TotalSeconds:N0} files/s).");
            output.WriteLine($"Managed heap: {Megabytes(beforeManaged):F1} MB before, " +
                             $"{Megabytes(afterManaged):F1} MB after " +
                             $"(+{Megabytes(afterManaged - beforeManaged):F1} MB).");
            output.WriteLine($"Working set: {Megabytes(beforeWorkingSet):F1} MB before, " +
                             $"{Megabytes(afterWorkingSet):F1} MB after, " +
                             $"peak {Megabytes(peakWorkingSet):F1} MB.");

            using var cancellation = new CancellationTokenSource();
            var progress = new CancelAfter(100, cancellation);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync(
                source, source, recursive: false, BuiltInRules.Create(), FolderMode.Category,
                ConflictPolicy.Skip, progress, cancellation.Token));
            Assert.Equal(fileCount, Directory.EnumerateFiles(source).Count());
            Assert.Empty(Directory.EnumerateDirectories(source));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static int ReadFileCount()
    {
        var raw = Environment.GetEnvironmentVariable(FileCountVariable);
        if (string.IsNullOrWhiteSpace(raw)) return DefaultFileCount;
        if (!int.TryParse(raw, out var count) || count < 1 || count > MaximumFileCount)
            throw new InvalidOperationException(
                $"{FileCountVariable} must be a whole number from 1 to {MaximumFileCount:N0}.");
        return count;
    }

    private static long ManagedBytes()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }

    private static long CurrentWorkingSetBytes()
    {
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        return process.WorkingSet64;
    }

    private static double Megabytes(long bytes) => bytes / 1024d / 1024d;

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
