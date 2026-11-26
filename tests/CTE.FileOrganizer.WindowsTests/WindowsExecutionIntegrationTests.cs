using System.Security.Cryptography;
using System.Text;
using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.WindowsTests;

/// <summary>
/// End-to-end checks over the real journal, executor, prepared-move adapter and guarded mover.
/// All files and databases live in isolated fixtures below Public Documents.
/// </summary>
public sealed class WindowsExecutionIntegrationTests
{
    [Fact]
    public async Task Executor_journals_and_moves_a_real_file_end_to_end()
    {
        var root = CreateFixture();
        var sourceRoot = Path.Combine(root, "source");
        var destinationRoot = Path.Combine(root, "destination");
        Directory.CreateDirectory(sourceRoot);
        Directory.CreateDirectory(destinationRoot);
        var source = Path.Combine(sourceRoot, "photo.jpg");
        var content = "synthetic image payload";
        await File.WriteAllTextAsync(source, content);
        var database = Path.Combine(root, "journal.db");
        try
        {
            var (plan, operation) = await CreatePlanAsync(sourceRoot, destinationRoot, source);
            var revision = Guid.NewGuid();
            var review = PlanReview.Create(plan, revision);
            var inspection = new WindowsRootInspection();
            using var journal = new SqliteJournal(database, new SystemClock());
            var executor = new PlanExecutor(journal,
                new WindowsExecutionLeaseProvider(Path.Combine(root, "execution.lease"),
                    $@"Local\CTE.FileOrganizer.Tests.{Guid.NewGuid():N}"),
                new WindowsPreparedMoveFactory(new RootValidator(inspection), inspection));

            var report = await executor.ExecuteAsync(review, revision, true, null, CancellationToken.None);

            var destination = operation.Destination!;
            Assert.Equal(JournalRunStatus.Completed, report.Status);
            Assert.Equal(1, report.Moved);
            Assert.Equal(0, report.Skipped);
            Assert.False(report.RecoveryRequired);
            Assert.False(File.Exists(source));
            Assert.Equal(content, await File.ReadAllTextAsync(destination));

            var stored = Assert.Single(await journal.GetOperationsAsync(report.RunId!.Value,
                CancellationToken.None));
            Assert.Equal(JournalOperationStatus.Completed, stored.Status);
            Assert.Equal(destination, stored.DestinationPath);
            Assert.Equal(source, stored.OriginalPath);
            var expectedHash = Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(content)));
            Assert.Equal(expectedHash, stored.Sha256?.ToUpperInvariant());
            var storedRun = await journal.GetRunAsync(report.RunId.Value, CancellationToken.None);
            Assert.NotNull(storedRun);
            Assert.Equal(JournalRunStatus.Completed, storedRun.Status);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Reconciliation_marks_an_untouched_pending_operation_not_executed()
    {
        var root = CreateFixture();
        var source = Path.Combine(root, "source.txt");
        var destination = Path.Combine(root, "Images", "source.txt");
        await File.WriteAllTextAsync(source, "untouched source");
        var database = Path.Combine(root, "journal.db");
        try
        {
            using var journal = new SqliteJournal(database, new SystemClock());
            await journal.InitializeAsync(CancellationToken.None);
            var run = await journal.BeginRunAsync(
                new(Guid.NewGuid(), root, root, ConflictPolicy.Skip), CancellationToken.None);
            await journal.AppendPendingOperationAsync(NewOperation(run.RunId, source, destination),
                CancellationToken.None);

            var report = await new JournalReconciliationService(journal,
                new WindowsRecoveryEvidenceSource()).ReconcileAsync(CancellationToken.None);

            var operation = Assert.Single(report.Operations);
            Assert.Equal(RecoveryOutcome.NotExecuted, operation.Outcome);
            Assert.Equal(PathEvidence.VerifiedExpectedFile, operation.Original);
            Assert.Equal(PathEvidence.Missing, operation.Destination);
            Assert.False(report.RequiresManualInspection);
            var stored = Assert.Single(await journal.GetOperationsAsync(run.RunId, CancellationToken.None));
            Assert.Equal(JournalOperationStatus.NotExecuted, stored.Status);
            var storedRun = await journal.GetRunAsync(run.RunId, CancellationToken.None);
            Assert.Equal(JournalRunStatus.Reconciled, storedRun?.Status);
            Assert.Equal("untouched source", await File.ReadAllTextAsync(source));
            Assert.False(File.Exists(destination));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Reconciliation_marks_an_already_moved_file_recovered_completed()
    {
        var root = CreateFixture();
        var source = Path.Combine(root, "source.txt");
        var destination = Path.Combine(root, "Images", "source.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllTextAsync(source, "moved before crash");
        var database = Path.Combine(root, "journal.db");
        try
        {
            using var journal = new SqliteJournal(database, new SystemClock());
            await journal.InitializeAsync(CancellationToken.None);
            var run = await journal.BeginRunAsync(
                new(Guid.NewGuid(), root, root, ConflictPolicy.Skip), CancellationToken.None);
            await journal.AppendPendingOperationAsync(NewOperation(run.RunId, source, destination),
                CancellationToken.None);
            File.Move(source, destination);

            var report = await new JournalReconciliationService(journal,
                new WindowsRecoveryEvidenceSource()).ReconcileAsync(CancellationToken.None);

            var operation = Assert.Single(report.Operations);
            Assert.Equal(RecoveryOutcome.RecoveredCompleted, operation.Outcome);
            Assert.False(report.RequiresManualInspection);
            var stored = Assert.Single(await journal.GetOperationsAsync(run.RunId, CancellationToken.None));
            Assert.Equal(JournalOperationStatus.RecoveredCompleted, stored.Status);
            var storedRun = await journal.GetRunAsync(run.RunId, CancellationToken.None);
            Assert.Equal(JournalRunStatus.Reconciled, storedRun?.Status);
            Assert.False(File.Exists(source));
            Assert.Equal("moved before crash", await File.ReadAllTextAsync(destination));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task Reconciliation_reports_ambiguous_evidence_without_touching_files()
    {
        var root = CreateFixture();
        var source = Path.Combine(root, "source.txt");
        var destination = Path.Combine(root, "Images", "source.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        await File.WriteAllTextAsync(source, "source content");
        await File.WriteAllTextAsync(destination, "different destination content");
        var database = Path.Combine(root, "journal.db");
        try
        {
            using var journal = new SqliteJournal(database, new SystemClock());
            await journal.InitializeAsync(CancellationToken.None);
            var run = await journal.BeginRunAsync(
                new(Guid.NewGuid(), root, root, ConflictPolicy.Skip), CancellationToken.None);
            await journal.AppendPendingOperationAsync(NewOperation(run.RunId, source, destination),
                CancellationToken.None);

            var report = await new JournalReconciliationService(journal,
                new WindowsRecoveryEvidenceSource()).ReconcileAsync(CancellationToken.None);

            var operation = Assert.Single(report.Operations);
            Assert.Equal(RecoveryOutcome.Ambiguous, operation.Outcome);
            Assert.True(report.RequiresManualInspection);
            var stored = Assert.Single(await journal.GetOperationsAsync(run.RunId, CancellationToken.None));
            Assert.Equal(JournalOperationStatus.Ambiguous, stored.Status);
            var storedRun = await journal.GetRunAsync(run.RunId, CancellationToken.None);
            Assert.Equal(JournalRunStatus.RecoveryRequired, storedRun?.Status);
            Assert.Equal("source content", await File.ReadAllTextAsync(source));
            Assert.Equal("different destination content", await File.ReadAllTextAsync(destination));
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

    private static NewJournalOperation NewOperation(Guid runId, string original, string destination)
    {
        var facts = WindowsFileInspection.Inspect(original);
        return new(Guid.NewGuid(), runId, original, destination, facts.VolumeId, facts.FileId,
            facts.Length, facts.LastWriteUtc, "Images");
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
