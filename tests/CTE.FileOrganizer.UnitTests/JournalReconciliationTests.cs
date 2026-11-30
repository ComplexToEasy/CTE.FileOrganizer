using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class JournalReconciliationTests
{
    [Fact]
    public async Task Not_executed_is_recorded_and_the_run_is_reconciled()
    {
        var run = NewRun();
        var operation = NewOperation(run);
        var journal = JournalWith(run, operation);
        var evidence = new FakeEvidence((_, original) =>
            original ? PathEvidence.VerifiedExpectedFile : PathEvidence.Missing);

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalOperationStatus.NotExecuted, journal.Operations[operation.OperationId].Status);
        Assert.Equal(JournalRunStatus.Reconciled, journal.Runs[run.RunId].Status);
        Assert.Equal(new[] { "operation:NotExecuted", "run:Reconciled" }, journal.Writes);
        var item = Assert.Single(report.Operations);
        Assert.Equal(RecoveryOutcome.NotExecuted, item.Outcome);
        Assert.False(report.RequiresManualInspection);
    }

    [Fact]
    public async Task Recovered_completed_is_recorded_and_the_run_is_reconciled()
    {
        var run = NewRun();
        var operation = NewOperation(run);
        var journal = JournalWith(run, operation);
        var evidence = new FakeEvidence((_, original) =>
            original ? PathEvidence.Missing : PathEvidence.VerifiedExpectedFile);

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalOperationStatus.RecoveredCompleted,
            journal.Operations[operation.OperationId].Status);
        Assert.Equal(JournalRunStatus.Reconciled, journal.Runs[run.RunId].Status);
        Assert.Equal(RecoveryOutcome.RecoveredCompleted, Assert.Single(report.Operations).Outcome);
        Assert.False(report.RequiresManualInspection);
    }

    [Fact]
    public async Task Ambiguous_evidence_keeps_the_run_in_recovery_required()
    {
        var run = NewRun();
        var operation = NewOperation(run);
        var journal = JournalWith(run, operation);
        var evidence = new FakeEvidence((_, _) => PathEvidence.OtherOrUnknown);

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalOperationStatus.Ambiguous, journal.Operations[operation.OperationId].Status);
        Assert.Equal(JournalRunStatus.RecoveryRequired, journal.Runs[run.RunId].Status);
        Assert.Equal(RecoveryOutcome.Ambiguous, Assert.Single(report.Operations).Outcome);
        Assert.True(report.RequiresManualInspection);
        var runReport = Assert.Single(report.Runs);
        Assert.Equal(1, runReport.Ambiguous);
        Assert.Equal(0, runReport.RecoveredCompleted);
        Assert.Equal(0, runReport.NotExecuted);
    }

    [Fact]
    public async Task A_running_run_without_pending_operations_is_reconciled()
    {
        var run = NewRun();
        var operation = NewOperation(run, JournalOperationStatus.Completed);
        var journal = JournalWith(run, operation);
        var evidence = new FakeEvidence((_, _) => throw new InvalidOperationException("must not inspect"));

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalRunStatus.Reconciled, journal.Runs[run.RunId].Status);
        Assert.Equal(new[] { "run:Reconciled" }, journal.Writes);
        Assert.Empty(report.Operations);
        Assert.False(report.RequiresManualInspection);
    }

    [Fact]
    public async Task A_recovery_required_run_with_an_ambiguous_operation_is_not_rewritten()
    {
        var run = NewRun(JournalRunStatus.RecoveryRequired);
        var operation = NewOperation(run, JournalOperationStatus.Ambiguous);
        var journal = JournalWith(run, operation);
        var evidence = new FakeEvidence((_, _) => throw new InvalidOperationException("must not inspect"));

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalRunStatus.RecoveryRequired, journal.Runs[run.RunId].Status);
        Assert.Empty(journal.Writes);
        Assert.True(report.RequiresManualInspection);
        Assert.Equal(1, Assert.Single(report.Runs).Ambiguous);
    }

    [Fact]
    public async Task Evidence_failure_is_treated_as_ambiguous()
    {
        var run = NewRun();
        var operation = NewOperation(run);
        var journal = JournalWith(run, operation);
        var evidence = new ThrowingEvidence();

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalOperationStatus.Ambiguous, journal.Operations[operation.OperationId].Status);
        Assert.Equal(JournalRunStatus.RecoveryRequired, journal.Runs[run.RunId].Status);
        Assert.Equal(PathEvidence.OtherOrUnknown, Assert.Single(report.Operations).Original);
    }

    [Fact]
    public async Task Undefined_evidence_is_treated_as_ambiguous()
    {
        var run = NewRun();
        var operation = NewOperation(run);
        var journal = JournalWith(run, operation);
        var evidence = new FakeEvidence((_, original) =>
            original ? (PathEvidence)99 : PathEvidence.Missing);

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalOperationStatus.Ambiguous, journal.Operations[operation.OperationId].Status);
        Assert.Equal(PathEvidence.OtherOrUnknown, Assert.Single(report.Operations).Original);
    }

    [Fact]
    public async Task Journal_write_failure_stops_before_the_run_is_finalized()
    {
        var run = NewRun();
        var operation = NewOperation(run);
        var journal = JournalWith(run, operation);
        journal.FailOperationWrite = true;
        var evidence = new FakeEvidence((_, original) =>
            original ? PathEvidence.VerifiedExpectedFile : PathEvidence.Missing);

        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            new JournalReconciliationService(journal, evidence).ReconcileAsync(CancellationToken.None));

        Assert.Equal(JournalRunStatus.Running, journal.Runs[run.RunId].Status);
        Assert.Equal(new[] { "operation:NotExecuted" }, journal.Writes);
    }

    [Fact]
    public async Task Cancellation_before_inspection_prevents_journal_writes()
    {
        var run = NewRun();
        var operation = NewOperation(run);
        var journal = JournalWith(run, operation);
        var evidence = new FakeEvidence((_, _) => throw new InvalidOperationException("must not inspect"));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new JournalReconciliationService(journal, evidence).ReconcileAsync(cancellation.Token));

        Assert.Empty(journal.Writes);
    }

    [Fact]
    public async Task Empty_journal_produces_an_empty_report()
    {
        var journal = new FakeJournal();
        var evidence = new FakeEvidence((_, _) => throw new InvalidOperationException("must not inspect"));

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Empty(report.Operations);
        Assert.Empty(report.Runs);
        Assert.False(report.RequiresManualInspection);
        Assert.Empty(journal.Writes);
    }

    [Fact]
    public async Task Multiple_operations_are_counted_per_run()
    {
        var run = NewRun();
        var first = NewOperation(run, sequence: 1);
        var second = NewOperation(run, sequence: 2);
        var journal = JournalWith(run, first, second);
        var evidence = new FakeEvidence((operation, original) => operation.OperationId == first.OperationId
            ? original ? PathEvidence.VerifiedExpectedFile : PathEvidence.Missing
            : original ? PathEvidence.Missing : PathEvidence.VerifiedExpectedFile);

        var report = await new JournalReconciliationService(journal, evidence)
            .ReconcileAsync(CancellationToken.None);

        Assert.Equal(JournalRunStatus.Reconciled, journal.Runs[run.RunId].Status);
        var runReport = Assert.Single(report.Runs);
        Assert.Equal(1, runReport.NotExecuted);
        Assert.Equal(1, runReport.RecoveredCompleted);
        Assert.Equal(0, runReport.Ambiguous);
        Assert.Equal(0, runReport.Pending);
    }

    private static FakeJournal JournalWith(JournalRun run, params JournalOperation[] operations)
    {
        var journal = new FakeJournal();
        journal.Runs[run.RunId] = run;
        foreach (var operation in operations) journal.Operations[operation.OperationId] = operation;
        return journal;
    }

    private static JournalRun NewRun(JournalRunStatus status = JournalRunStatus.Running) =>
        new(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip, status,
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null);

    private static JournalOperation NewOperation(JournalRun run,
        JournalOperationStatus status = JournalOperationStatus.Pending, int sequence = 1) =>
        new(Guid.NewGuid(), run.RunId, sequence, @"C:\Source\a.txt", @"C:\Destination\Documents\a.txt",
            @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 12,
            DateTimeOffset.UnixEpoch, status == JournalOperationStatus.Completed ? new string('a', 64) : null,
            "Documents", status, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, null);

    private sealed class FakeEvidence(Func<JournalOperation, bool, PathEvidence> inspect)
        : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(inspect(operation, true));

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(inspect(operation, false));
    }

    private sealed class ThrowingEvidence : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) => throw new IOException("Synthetic read failure.");

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(PathEvidence.Missing);
    }

    private sealed class FakeJournal : IOperationJournal
    {
        public Dictionary<Guid, JournalRun> Runs { get; } = [];
        public Dictionary<Guid, JournalOperation> Operations { get; } = [];
        public List<string> Writes { get; } = [];
        public bool FailOperationWrite { get; set; }

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<JournalRun> BeginRunAsync(NewJournalRun run, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JournalOperation> AppendPendingOperationAsync(NewJournalOperation operation,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JournalOperation> MarkOperationAsync(Guid operationId, JournalOperationStatus status,
            string? sha256, int? errorCode, string? errorMessage, CancellationToken cancellationToken)
        {
            Writes.Add($"operation:{status}");
            if (FailOperationWrite) throw new JournalUnavailableException("Synthetic journal failure.");
            var current = Operations[operationId];
            var updated = current with
            {
                Status = status,
                Sha256 = sha256 ?? current.Sha256,
                ErrorCode = errorCode,
                ErrorMessage = errorMessage
            };
            Operations[operationId] = updated;
            return Task.FromResult(updated);
        }

        public Task<JournalRun> MarkRunAsync(Guid runId, JournalRunStatus status, int? errorCode,
            string? errorMessage, CancellationToken cancellationToken)
        {
            Writes.Add($"run:{status}");
            var current = Runs[runId];
            var updated = current with { Status = status, ErrorCode = errorCode, ErrorMessage = errorMessage };
            Runs[runId] = updated;
            return Task.FromResult(updated);
        }

        public Task<JournalRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult(Runs.GetValueOrDefault(runId));
        public Task<IReadOnlyList<JournalRun>> GetUndoRunsAsync(Guid originalRunId,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JournalRun>>(
            Runs.Values.Where(run => run.UndoOfRunId == originalRunId).ToArray());

        public Task<IReadOnlyList<JournalOperation>> GetOperationsAsync(Guid runId,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JournalOperation>>(
            Operations.Values.Where(item => item.RunId == runId).OrderBy(item => item.Sequence).ToArray());

        public Task<IReadOnlyList<JournalRun>> GetUnfinishedRunsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalRun>>(Runs.Values
                .Where(run => run.Status is JournalRunStatus.Running or JournalRunStatus.RecoveryRequired)
                .OrderBy(run => run.CreatedUtc).ToArray());

        public Task<IReadOnlyList<JournalOperation>> GetPendingOperationsAsync(
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JournalOperation>>(
            Operations.Values.Where(item => item.Status == JournalOperationStatus.Pending)
                .OrderBy(item => item.CreatedUtc).ThenBy(item => item.Sequence).ToArray());
    }
}
