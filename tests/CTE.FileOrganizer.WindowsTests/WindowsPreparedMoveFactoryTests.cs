using System.ComponentModel;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>Moves only synthetic files in isolated fixtures below Public Documents.</summary>
public sealed class WindowsPreparedMoveFactoryTests
{
    [Fact]
    public async Task Prepares_read_only_then_creates_category_and_moves_without_replacement()
    {
        var root = CreateFixture();
        var sourceRoot = Path.Combine(root, "source");
        var destinationRoot = Path.Combine(root, "destination");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(destinationRoot);
        var source = Path.Combine(sourceRoot, "photo.jpg");
        var content = "synthetic image payload";
        File.WriteAllText(source, content);
        try
        {
            var (plan, operation) = await CreatePlanAsync(sourceRoot, destinationRoot, source);
            var inspection = new WindowsRootInspection();
            var factory = new WindowsPreparedMoveFactory(new RootValidator(inspection), inspection);

            MoveCommitOutcome outcome;
            await using (var prepared = await factory.PrepareAsync(plan, operation, CancellationToken.None))
            {
                Assert.Equal(PreparedMoveOutcome.Ready, prepared.Outcome);
                Assert.True(JournalRules.IsSha256(prepared.Sha256));
                Assert.True(File.Exists(source));
                Assert.False(Directory.Exists(Path.Combine(destinationRoot, "Images")));

                outcome = await prepared.CommitAsync(CancellationToken.None);
            }

            // The prepared move retains the source handle, which denies write/delete sharing until
            // disposal. Read the result only after the handle is released.
            var destination = Path.Combine(destinationRoot, "Images", "photo.jpg");
            Assert.Equal(MoveCommitOutcome.Moved, outcome);
            Assert.False(File.Exists(source));
            Assert.Equal(content, File.ReadAllText(destination));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Execute_time_collision_is_skipped_without_replacing_either_file()
    {
        var root = CreateFixture();
        var sourceRoot = Path.Combine(root, "source");
        var destinationRoot = Path.Combine(root, "destination");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(destinationRoot);
        var source = Path.Combine(sourceRoot, "photo.jpg");
        var content = "source payload";
        File.WriteAllText(source, content);
        try
        {
            var (plan, operation) = await CreatePlanAsync(sourceRoot, destinationRoot, source);
            var category = Path.Combine(destinationRoot, "Images");
            Directory.CreateDirectory(category);
            var destination = Path.Combine(category, "photo.jpg");
            File.WriteAllText(destination, "existing payload");
            var inspection = new WindowsRootInspection();
            var factory = new WindowsPreparedMoveFactory(new RootValidator(inspection), inspection);
            MoveCommitOutcome outcome;
            await using (var prepared = await factory.PrepareAsync(plan, operation, CancellationToken.None))
            {
                outcome = await prepared.CommitAsync(CancellationToken.None);
            }

            // The source handle is retained until disposal, so verify both files afterwards.
            Assert.Equal(MoveCommitOutcome.Rejected, outcome);
            Assert.Equal(content, File.ReadAllText(source));
            Assert.Equal("existing payload", File.ReadAllText(destination));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task A_source_changed_after_scanning_is_rejected_before_destination_creation()
    {
        var root = CreateFixture();
        var sourceRoot = Path.Combine(root, "source");
        var destinationRoot = Path.Combine(root, "destination");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(destinationRoot);
        var source = Path.Combine(sourceRoot, "photo.jpg");
        await File.WriteAllTextAsync(source, "original payload");
        try
        {
            var (plan, operation) = await CreatePlanAsync(sourceRoot, destinationRoot, source);
            await File.AppendAllTextAsync(source, " changed after the scan");
            var inspection = new WindowsRootInspection();
            var factory = new WindowsPreparedMoveFactory(new RootValidator(inspection), inspection);

            await Assert.ThrowsAsync<IOException>(() =>
                factory.PrepareAsync(plan, operation, CancellationToken.None));

            Assert.True(File.Exists(source));
            Assert.False(Directory.Exists(Path.Combine(destinationRoot, "Images")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task A_source_locked_after_scanning_is_rejected_before_destination_creation()
    {
        var root = CreateFixture();
        var sourceRoot = Path.Combine(root, "source");
        var destinationRoot = Path.Combine(root, "destination");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(destinationRoot);
        var source = Path.Combine(sourceRoot, "photo.jpg");
        await File.WriteAllTextAsync(source, "locked payload");
        try
        {
            var (plan, operation) = await CreatePlanAsync(sourceRoot, destinationRoot, source);
            var inspection = new WindowsRootInspection();
            var factory = new WindowsPreparedMoveFactory(new RootValidator(inspection), inspection);
            using (new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                await Assert.ThrowsAsync<Win32Exception>(() =>
                    factory.PrepareAsync(plan, operation, CancellationToken.None));
            }

            Assert.True(File.Exists(source));
            Assert.False(Directory.Exists(Path.Combine(destinationRoot, "Images")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static async Task<(OrganizationPlan Plan, PlannedOperation Operation)> CreatePlanAsync(
        string sourceRoot, string destinationRoot, string source)
    {
        var facts = WindowsFileInspection.Inspect(source);
        var name = Path.GetFileName(source);
        var snapshot = new FileSnapshot(source, name, Path.GetExtension(name), facts.Length,
            facts.LastWriteUtc.ToLocalTime(), facts.VolumeId, facts.FileId);
        using var fileSystem = new WindowsSafeScanFileSystem();
        var sourceIdentity = await fileSystem.GetDirectoryIdentityAsync(sourceRoot, CancellationToken.None);
        var destinationIdentity = await fileSystem.GetDirectoryIdentityAsync(destinationRoot, CancellationToken.None);
        Assert.NotNull(sourceIdentity);
        Assert.NotNull(destinationIdentity);
        var operation = new PlannedOperation(snapshot, Path.Combine(destinationRoot, "Images", name),
            "Images", PlanStatus.Ready, "Ready for review.");
        var plan = new OrganizationPlan(Guid.NewGuid(), DateTimeOffset.UtcNow, sourceRoot, destinationRoot,
            ConflictPolicy.Skip, new[] { operation })
        {
            SourceRootIdentity = sourceIdentity,
            DestinationRootIdentity = destinationIdentity
        };
        return (plan, operation);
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
