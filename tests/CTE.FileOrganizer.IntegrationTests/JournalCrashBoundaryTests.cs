using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.IntegrationTests;

/// <summary>
/// Simulates a process stop at each journal boundary and asserts the durable state a restart would
/// observe. It uses synthetic records and fake evidence; no user file is inspected, moved or deleted.
/// A "crash" is modelled by closing the journal without performing the next write.
/// </summary>
public sealed class JournalCrashBoundaryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "CTE.FileOrganizer.Tests",
        Guid.NewGuid().ToString("N"));
    private readonly MutableClock clock = new(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

    public JournalCrashBoundaryTests() => Directory.CreateDirectory(root);

    private string DatabasePath => Path.Combine(root, "journal.db");

    public void Dispose()
    {
        try { Directory.Delete(root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Crash_before_pending_append_reconciles_an_empty_running_run()
    {
        var run = NewRun();
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            // Simulated crash: no operation was appended and no move was attempted.
        }

        using var reopened = CreateJournal();
        await reopened.InitializeAsync(CancellationToken.None);
        Assert.Equal(JournalRunStatus.Running,
            (await reopened.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
        Assert.Empty(await reopened.GetOperationsAsync(run.RunId, CancellationToken.None));

        var report = await new JournalReconciliationService(reopened, new UnexpectedEvidence())
            .ReconcileAsync(CancellationToken.None);

        Assert.Empty(report.Operations);
        Assert.Equal(JournalRunStatus.Reconciled,
            (await reopened.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
        Assert.Empty(await reopened.GetPendingOperationsAsync(CancellationToken.None));
        Assert.Empty(await reopened.GetUnfinishedRunsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Crash_after_pending_before_move_reconciles_as_not_executed()
    {
        var run = NewRun();
        var operation = NewOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            await journal.AppendPendingOperationAsync(operation, CancellationToken.None);
            // Simulated crash: the pending record is durable but no move and no completion mark occurred.
        }

        using var reopened = CreateJournal();
        await reopened.InitializeAsync(CancellationToken.None);
        var pending = Assert.Single(await reopened.GetPendingOperationsAsync(CancellationToken.None));
        Assert.Equal(JournalOperationStatus.Pending, pending.Status);
        Assert.Null(pending.Sha256);

        var report = await new JournalReconciliationService(reopened,
                new FixedEvidence(PathEvidence.VerifiedExpectedFile, PathEvidence.Missing))
            .ReconcileAsync(CancellationToken.None);

        var outcome = Assert.Single(report.Operations);
        Assert.Equal(RecoveryOutcome.NotExecuted, outcome.Outcome);
        var stored = Assert.Single(await reopened.GetOperationsAsync(run.RunId, CancellationToken.None));
        Assert.Equal(JournalOperationStatus.NotExecuted, stored.Status);
        Assert.NotEqual(JournalOperationStatus.Completed, stored.Status);
        Assert.Null(stored.Sha256);
        Assert.Equal(JournalRunStatus.Reconciled,
            (await reopened.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
        Assert.Empty(await reopened.GetPendingOperationsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Crash_after_move_before_completed_mark_reconciles_from_evidence_not_assumption()
    {
        var run = NewRun();
        var operation = NewOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            await journal.AppendPendingOperationAsync(operation, CancellationToken.None);
            // Simulated crash after the rename but before the Completed mark: the journal still says Pending.
        }

        using var reopened = CreateJournal();
        await reopened.InitializeAsync(CancellationToken.None);
        var report = await new JournalReconciliationService(reopened,
                new FixedEvidence(PathEvidence.Missing, PathEvidence.VerifiedExpectedFile))
            .ReconcileAsync(CancellationToken.None);

        var outcome = Assert.Single(report.Operations);
        Assert.Equal(RecoveryOutcome.RecoveredCompleted, outcome.Outcome);
        var stored = Assert.Single(await reopened.GetOperationsAsync(run.RunId, CancellationToken.None));
        Assert.Equal(JournalOperationStatus.RecoveredCompleted, stored.Status);
        // Recovery must not invent a normal completion or a hash that was never verified by the executor.
        Assert.NotEqual(JournalOperationStatus.Completed, stored.Status);
        Assert.Null(stored.Sha256);
        Assert.Equal(JournalRunStatus.Reconciled,
            (await reopened.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
        Assert.Empty(await reopened.GetPendingOperationsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Crash_during_reconciliation_keeps_unfinished_records_and_a_second_pass_resolves_them()
    {
        var run = NewRun();
        var first = NewOperation(run.RunId);
        var second = NewOperation(run.RunId);
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        await journal.AppendPendingOperationAsync(first, CancellationToken.None);
        await journal.AppendPendingOperationAsync(second, CancellationToken.None);
        var evidence = new FixedEvidence(PathEvidence.VerifiedExpectedFile, PathEvidence.Missing);

        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            new JournalReconciliationService(new FailAfterFirstMarkJournal(journal), evidence)
                .ReconcileAsync(CancellationToken.None));

        var afterCrash = await journal.GetOperationsAsync(run.RunId, CancellationToken.None);
        var firstRecord = afterCrash.Single(item => item.OperationId == first.OperationId);
        Assert.Equal(JournalOperationStatus.NotExecuted, firstRecord.Status);
        Assert.Equal(JournalOperationStatus.Pending,
            afterCrash.Single(item => item.OperationId == second.OperationId).Status);
        Assert.Equal(JournalRunStatus.Running,
            (await journal.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
        Assert.Single(await journal.GetPendingOperationsAsync(CancellationToken.None));

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Single(report.Operations);
        Assert.Equal(JournalRunStatus.Reconciled,
            (await journal.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
        var final = await journal.GetOperationsAsync(run.RunId, CancellationToken.None);
        Assert.All(final, item => Assert.Equal(JournalOperationStatus.NotExecuted, item.Status));
        Assert.Equal(firstRecord.UpdatedUtc,
            final.Single(item => item.OperationId == first.OperationId).UpdatedUtc);
        Assert.Empty(await journal.GetPendingOperationsAsync(CancellationToken.None));
        Assert.Empty(await journal.GetUnfinishedRunsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Undo_crash_after_pending_before_reverse_move_reconciles_as_not_executed()
    {
        var originalRunId = Guid.NewGuid();
        var run = NewUndoRun(originalRunId);
        var operation = NewUndoOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            await journal.AppendPendingOperationAsync(operation, CancellationToken.None);
            // Simulated crash: the reverse Pending record is durable but no reverse move occurred.
        }

        using var reopened = CreateJournal();
        await reopened.InitializeAsync(CancellationToken.None);
        var report = await new JournalReconciliationService(reopened,
                new FixedEvidence(PathEvidence.VerifiedExpectedFile, PathEvidence.Missing))
            .ReconcileAsync(CancellationToken.None);

        var outcome = Assert.Single(report.Operations);
        Assert.Equal(RecoveryOutcome.NotExecuted, outcome.Outcome);
        var stored = Assert.Single(await reopened.GetOperationsAsync(run.RunId, CancellationToken.None));
        Assert.Equal(JournalOperationStatus.NotExecuted, stored.Status);
        Assert.Null(stored.Sha256);
        var storedRun = await reopened.GetRunAsync(run.RunId, CancellationToken.None);
        Assert.Equal(originalRunId, storedRun?.UndoOfRunId);
        Assert.Equal(JournalRunStatus.Reconciled, storedRun?.Status);
    }

    [Fact]
    public async Task Undo_crash_after_reverse_move_before_completed_mark_reconciles_as_recovered()
    {
        var originalRunId = Guid.NewGuid();
        var run = NewUndoRun(originalRunId);
        var operation = NewUndoOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            await journal.AppendPendingOperationAsync(operation, CancellationToken.None);
            // Simulated crash after the reverse rename but before the Completed mark.
        }

        using var reopened = CreateJournal();
        await reopened.InitializeAsync(CancellationToken.None);
        var report = await new JournalReconciliationService(reopened,
                new FixedEvidence(PathEvidence.Missing, PathEvidence.VerifiedExpectedFile))
            .ReconcileAsync(CancellationToken.None);

        var outcome = Assert.Single(report.Operations);
        Assert.Equal(RecoveryOutcome.RecoveredCompleted, outcome.Outcome);
        var stored = Assert.Single(await reopened.GetOperationsAsync(run.RunId, CancellationToken.None));
        Assert.Equal(JournalOperationStatus.RecoveredCompleted, stored.Status);
        Assert.NotEqual(JournalOperationStatus.Completed, stored.Status);
        Assert.Null(stored.Sha256);
        var storedRun = await reopened.GetRunAsync(run.RunId, CancellationToken.None);
        Assert.Equal(originalRunId, storedRun?.UndoOfRunId);
        Assert.Equal(JournalRunStatus.Reconciled, storedRun?.Status);
    }

    private SqliteJournal CreateJournal() => new(DatabasePath, clock);

    private static NewJournalRun NewRun() =>
        new(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip);

    private static NewJournalRun NewUndoRun(Guid originalRunId) =>
        new(Guid.NewGuid(), @"C:\Destination", @"C:\Source", ConflictPolicy.Skip, originalRunId);

    private static NewJournalOperation NewUndoOperation(Guid runId) => new(Guid.NewGuid(), runId,
        $@"C:\Destination\Images\{Guid.NewGuid():N}.txt", $@"C:\Source\{Guid.NewGuid():N}.txt",
        @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 1_234,
        new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), "Images");

    private static NewJournalOperation NewOperation(Guid runId) => new(Guid.NewGuid(), runId,
        $@"C:\Source\{Guid.NewGuid():N}.txt", $@"C:\Destination\Documents\{Guid.NewGuid():N}.txt",
        @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 1_234,
        new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), "Documents");

    private sealed class FixedEvidence(PathEvidence original, PathEvidence destination)
        : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(original);

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(destination);
    }

    /// <summary>Fails the test if reconciliation inspects a path when no operation is pending.</summary>
    private sealed class UnexpectedEvidence : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No operation should be inspected.");

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("No operation should be inspected.");
    }

    /// <summary>Persists the first outcome, then fails as if the process stopped between writes.</summary>
    private sealed class FailAfterFirstMarkJournal(IOperationJournal inner) : IOperationJournal
    {
        private int marks;

        public Task InitializeAsync(CancellationToken cancellationToken) =>
            inner.InitializeAsync(cancellationToken);

        public Task<JournalRun> BeginRunAsync(NewJournalRun run, CancellationToken cancellationToken) =>
            inner.BeginRunAsync(run, cancellationToken);

        public Task<JournalOperation> AppendPendingOperationAsync(NewJournalOperation operation,
            CancellationToken cancellationToken) =>
            inner.AppendPendingOperationAsync(operation, cancellationToken);

        public async Task<JournalOperation> MarkOperationAsync(Guid operationId,
            JournalOperationStatus status, string? sha256, int? errorCode, string? errorMessage,
            CancellationToken cancellationToken)
        {
            var result = await inner.MarkOperationAsync(operationId, status, sha256, errorCode,
                errorMessage, cancellationToken).ConfigureAwait(false);
            if (Interlocked.Increment(ref marks) == 1)
                throw new JournalUnavailableException("Synthetic crash during reconciliation.");
            return result;
        }

        public Task<JournalRun> MarkRunAsync(Guid runId, JournalRunStatus status, int? errorCode,
            string? errorMessage, CancellationToken cancellationToken) =>
            inner.MarkRunAsync(runId, status, errorCode, errorMessage, cancellationToken);

        public Task<JournalRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken) =>
            inner.GetRunAsync(runId, cancellationToken);

        public Task<IReadOnlyList<JournalRun>> GetUndoRunsAsync(Guid originalRunId,
            CancellationToken cancellationToken) => inner.GetUndoRunsAsync(originalRunId, cancellationToken);

        public Task<IReadOnlyList<JournalOperation>> GetOperationsAsync(Guid runId,
            CancellationToken cancellationToken) => inner.GetOperationsAsync(runId, cancellationToken);

        public Task<IReadOnlyList<JournalRun>> GetUnfinishedRunsAsync(
            CancellationToken cancellationToken) => inner.GetUnfinishedRunsAsync(cancellationToken);

        public Task<IReadOnlyList<JournalOperation>> GetPendingOperationsAsync(
            CancellationToken cancellationToken) => inner.GetPendingOperationsAsync(cancellationToken);
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}
