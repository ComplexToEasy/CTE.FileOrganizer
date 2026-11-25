using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

public sealed class WindowsRecoveryEvidenceSourceTests
{
    [Fact]
    public async Task Intact_original_and_missing_destination_are_classified()
    {
        var folder = CreateFixture();
        var original = Path.Combine(folder, "source.txt");
        var destination = Path.Combine(folder, "moved.txt");
        try
        {
            File.WriteAllText(original, "synthetic content");
            var operation = OperationFor(original, destination, WindowsFileInspection.Inspect(original));
            var evidence = new WindowsRecoveryEvidenceSource();
            Assert.Equal(PathEvidence.VerifiedExpectedFile,
                await evidence.InspectOriginalAsync(operation, CancellationToken.None));
            Assert.Equal(PathEvidence.Missing,
                await evidence.InspectDestinationAsync(operation, CancellationToken.None));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Moved_file_is_missing_at_the_original_and_verified_at_the_destination()
    {
        var folder = CreateFixture();
        var original = Path.Combine(folder, "source.txt");
        var destination = Path.Combine(folder, "moved.txt");
        try
        {
            File.WriteAllText(original, "synthetic content");
            var operation = OperationFor(original, destination, WindowsFileInspection.Inspect(original));
            File.Move(original, destination);
            var evidence = new WindowsRecoveryEvidenceSource();
            Assert.Equal(PathEvidence.Missing,
                await evidence.InspectOriginalAsync(operation, CancellationToken.None));
            Assert.Equal(PathEvidence.VerifiedExpectedFile,
                await evidence.InspectDestinationAsync(operation, CancellationToken.None));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Changed_content_is_not_verified()
    {
        var folder = CreateFixture();
        var original = Path.Combine(folder, "source.txt");
        try
        {
            File.WriteAllText(original, "original");
            var operation = OperationFor(original, Path.Combine(folder, "moved.txt"),
                WindowsFileInspection.Inspect(original));
            File.WriteAllText(original, "changed content with a different length");
            Assert.Equal(PathEvidence.OtherOrUnknown,
                await new WindowsRecoveryEvidenceSource().InspectOriginalAsync(operation,
                    CancellationToken.None));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task A_replacement_with_a_different_identity_is_not_verified()
    {
        var folder = CreateFixture();
        var original = Path.Combine(folder, "source.txt");
        try
        {
            File.WriteAllText(original, "original");
            var operation = OperationFor(original, Path.Combine(folder, "moved.txt"),
                WindowsFileInspection.Inspect(original));
            File.Delete(original);
            File.WriteAllText(original, "replacement");
            Assert.Equal(PathEvidence.OtherOrUnknown,
                await new WindowsRecoveryEvidenceSource().InspectOriginalAsync(operation,
                    CancellationToken.None));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Changed_write_time_is_not_verified()
    {
        var folder = CreateFixture();
        var original = Path.Combine(folder, "source.txt");
        try
        {
            File.WriteAllText(original, "synthetic content");
            var facts = WindowsFileInspection.Inspect(original);
            var operation = OperationFor(original, Path.Combine(folder, "moved.txt"), facts);
            File.SetLastWriteTimeUtc(original, facts.LastWriteUtc.UtcDateTime.AddMinutes(-1));
            Assert.Equal(PathEvidence.OtherOrUnknown,
                await new WindowsRecoveryEvidenceSource().InspectOriginalAsync(operation,
                    CancellationToken.None));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public async Task Hidden_or_missing_paths_are_not_treated_as_verified()
    {
        var folder = CreateFixture();
        var original = Path.Combine(folder, "source.txt");
        var missing = Path.Combine(folder, "missing.txt");
        try
        {
            File.WriteAllText(original, "synthetic content");
            var operation = OperationFor(original, missing, WindowsFileInspection.Inspect(original));
            File.SetAttributes(original, FileAttributes.Hidden);
            var evidence = new WindowsRecoveryEvidenceSource();
            Assert.Equal(PathEvidence.OtherOrUnknown,
                await evidence.InspectOriginalAsync(operation, CancellationToken.None));
            Assert.Equal(PathEvidence.Missing,
                await evidence.InspectDestinationAsync(operation, CancellationToken.None));
        }
        finally
        {
            if (File.Exists(original)) File.SetAttributes(original, FileAttributes.Normal);
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public async Task A_directory_is_not_treated_as_a_verified_file()
    {
        var folder = CreateFixture();
        var directory = Path.Combine(folder, "subfolder");
        var factsFile = Path.Combine(folder, "facts.txt");
        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(factsFile, "facts");
            var operation = OperationFor(directory, Path.Combine(folder, "moved"),
                WindowsFileInspection.Inspect(factsFile));
            Assert.Equal(PathEvidence.OtherOrUnknown,
                await new WindowsRecoveryEvidenceSource().InspectOriginalAsync(operation,
                    CancellationToken.None));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Inspection_does_not_change_the_file_and_honors_cancellation()
    {
        var folder = CreateFixture();
        var original = Path.Combine(folder, "source.txt");
        try
        {
            File.WriteAllText(original, "synthetic content");
            var facts = WindowsFileInspection.Inspect(original);
            var operation = OperationFor(original, Path.Combine(folder, "moved.txt"), facts);
            var before = File.ReadAllText(original);
            Assert.Equal(PathEvidence.VerifiedExpectedFile,
                WindowsRecoveryEvidenceSource.Inspect(original, operation, CancellationToken.None));
            Assert.Equal(before, File.ReadAllText(original));
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Assert.Throws<OperationCanceledException>(() =>
                WindowsRecoveryEvidenceSource.Inspect(original, operation, cancellation.Token));
        }
        finally { Directory.Delete(folder, true); }
    }

    private static JournalOperation OperationFor(string originalPath, string destinationPath,
        WindowsFileFacts facts) => new(Guid.NewGuid(), Guid.NewGuid(), 1, originalPath, destinationPath,
        facts.VolumeId, facts.FileId, facts.Length, facts.LastWriteUtc, null, "Documents",
        JournalOperationStatus.Pending, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null);

    private static string CreateFixture()
    {
        var folder = Path.Combine(Path.GetTempPath(), "CTEFileOrganizerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }
}
