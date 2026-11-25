using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.IntegrationTests;

/// <summary>
/// Exercises startup reconciliation against the real SQLite journal with synthetic evidence.
/// The evidence source is fake, so no file is inspected or moved.
/// </summary>
public sealed class JournalReconciliationIntegrationTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "CTE.FileOrganizer.Tests",
        Guid.NewGuid().ToString("N"));
    private readonly MutableClock clock = new(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

    public JournalReconciliationIntegrationTests() => Directory.CreateDirectory(root);

    private string DatabasePath => Path.Combine(root, "journal.db");

    public void Dispose()
    {
        try { Directory.Delete(root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Reconciliation_persists_outcomes_and_finishes_the_run()
    {
        var run = NewRun();
        var notExecuted = NewOperation(run.RunId);
        var recovered = NewOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            await journal.AppendPendingOperationAsync(notExecuted, CancellationToken.None);
            await journal.AppendPendingOperationAsync(recovered, CancellationToken.None);
        }

        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            var report = await new JournalReconciliationService(journal,
                    new FakeEvidence(notExecuted.OperationId))
                .ReconcileAsync(CancellationToken.None);
            Assert.Equal(2, report.Operations.Count);
            Assert.False(report.RequiresManualInspection);
            Assert.Equal(JournalRunStatus.Reconciled,
                (await journal.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
        }

        using (var reopened = CreateJournal())
        {
            await reopened.InitializeAsync(CancellationToken.None);
            var operations = await reopened.GetOperationsAsync(run.RunId, CancellationToken.None);
            Assert.Equal(JournalOperationStatus.NotExecuted,
                operations.Single(item => item.OperationId == notExecuted.OperationId).Status);
            Assert.Equal(JournalOperationStatus.RecoveredCompleted,
                operations.Single(item => item.OperationId == recovered.OperationId).Status);
            Assert.Empty(await reopened.GetPendingOperationsAsync(CancellationToken.None));
            Assert.Empty(await reopened.GetUnfinishedRunsAsync(CancellationToken.None));
        }
    }

    [Fact]
    public async Task Unresolved_evidence_keeps_the_run_in_recovery_required()
    {
        var run = NewRun();
        var operation = NewOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            await journal.AppendPendingOperationAsync(operation, CancellationToken.None);
        }

        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            var report = await new JournalReconciliationService(journal, new UnknownEvidence())
                .ReconcileAsync(CancellationToken.None);
            Assert.True(report.RequiresManualInspection);
        }

        using (var reopened = CreateJournal())
        {
            await reopened.InitializeAsync(CancellationToken.None);
            var stored = await reopened.GetRunAsync(run.RunId, CancellationToken.None);
            Assert.Equal(JournalRunStatus.RecoveryRequired, stored!.Status);
            Assert.NotNull(stored.ErrorMessage);
            var unfinished = Assert.Single(await reopened.GetUnfinishedRunsAsync(CancellationToken.None));
            Assert.Equal(run.RunId, unfinished.RunId);
            Assert.Equal(JournalOperationStatus.Ambiguous,
                (await reopened.GetOperationsAsync(run.RunId, CancellationToken.None)).Single().Status);
        }
    }

    [Fact]
    public async Task Already_completed_work_is_preserved_while_pending_work_is_reconciled()
    {
        var run = NewRun();
        var completed = NewOperation(run.RunId);
        var pending = NewOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            var storedCompleted = await journal.AppendPendingOperationAsync(completed,
                CancellationToken.None);
            await journal.MarkOperationAsync(storedCompleted.OperationId,
                JournalOperationStatus.Completed, new string('a', 64), null, null,
                CancellationToken.None);
            await journal.AppendPendingOperationAsync(pending, CancellationToken.None);
        }

        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            var report = await new JournalReconciliationService(journal,
                    new FakeEvidence(pending.OperationId))
                .ReconcileAsync(CancellationToken.None);
            var runReport = Assert.Single(report.Runs);
            Assert.Equal(1, runReport.NotExecuted);
            Assert.Equal(0, runReport.RecoveredCompleted);
            Assert.Equal(JournalRunStatus.Reconciled, runReport.Status);
            var stored = await journal.GetOperationsAsync(run.RunId, CancellationToken.None);
            Assert.Equal(new string('a', 64),
                stored.Single(item => item.OperationId == completed.OperationId).Sha256);
        }
    }

    [Fact]
    public async Task Repeating_reconciliation_does_not_rewrite_terminal_records()
    {
        var run = NewRun();
        var operation = NewOperation(run.RunId);
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        await journal.AppendPendingOperationAsync(operation, CancellationToken.None);
        var service = new JournalReconciliationService(journal, new FakeEvidence(operation.OperationId));

        var first = await service.ReconcileAsync(CancellationToken.None);
        var second = await service.ReconcileAsync(CancellationToken.None);

        Assert.Single(first.Operations);
        Assert.Empty(second.Operations);
        Assert.Empty(second.Runs);
        Assert.Equal(JournalRunStatus.Reconciled,
            (await journal.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
    }

    private SqliteJournal CreateJournal() => new(DatabasePath, clock);

    private static NewJournalRun NewRun() =>
        new(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip);

    private static NewJournalOperation NewOperation(Guid runId) => new(Guid.NewGuid(), runId,
        $@"C:\Source\{Guid.NewGuid():N}.txt", $@"C:\Destination\Documents\{Guid.NewGuid():N}.txt",
        @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 1_234,
        new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), "Documents");

    /// <summary>The given operation is intact at the original and absent at the destination.</summary>
    private sealed class FakeEvidence(Guid notExecutedId) : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(
            operation.OperationId == notExecutedId ? PathEvidence.VerifiedExpectedFile : PathEvidence.Missing);

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(
            operation.OperationId == notExecutedId ? PathEvidence.Missing : PathEvidence.VerifiedExpectedFile);
    }

    private sealed class UnknownEvidence : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(PathEvidence.OtherOrUnknown);

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(PathEvidence.OtherOrUnknown);
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}
