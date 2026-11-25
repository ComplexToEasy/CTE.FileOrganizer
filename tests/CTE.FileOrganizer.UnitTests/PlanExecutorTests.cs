using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class PlanExecutorTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UnixEpoch;

    [Fact]
    public async Task Confirmation_and_current_review_are_required_before_acquiring_lease()
    {
        var journal = new FakeJournal([]);
        var leases = new FakeLeaseProvider([], available: true);
        var factory = new FakeMoveFactory([], _ => new TestPreparedMove([], MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();
        var executor = new PlanExecutor(journal, leases, factory);

        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(review,
            revision, false, null, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => executor.ExecuteAsync(review,
            Guid.NewGuid(), true, null, CancellationToken.None));

        Assert.Empty(leases.Events);
        Assert.Empty(journal.Events);
        Assert.Equal(0, factory.PrepareCount);
    }

    [Fact]
    public async Task Success_journals_pending_before_commit_and_completed_after_commit()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview(operationCount: 1);

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Completed, report.Status);
        Assert.Equal(1, report.Moved);
        Assert.Equal(JournalOperationStatus.Completed, Assert.Single(journal.Operations.Values).Status);
        Assert.True(events.IndexOf("pending") < events.IndexOf("commit"));
        Assert.True(events.IndexOf("commit") < events.IndexOf("operation:Completed"));
        Assert.True(events.IndexOf("operation:Completed") < events.IndexOf("run:Completed"));
    }

    [Fact]
    public async Task Uncertain_move_is_ambiguous_and_stops_the_batch_for_recovery()
    {
        var journal = new FakeJournal([]);
        var leases = new FakeLeaseProvider([], available: true);
        var factory = new FakeMoveFactory([], _ => new TestPreparedMove([], MoveCommitOutcome.Uncertain));
        var (review, revision) = CreateReview(operationCount: 2);

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.RecoveryRequired, report.Status);
        Assert.True(report.RecoveryRequired);
        Assert.Equal(1, factory.PrepareCount);
        Assert.Equal(JournalOperationStatus.Ambiguous, Assert.Single(journal.Operations.Values).Status);
    }

    [Fact]
    public async Task Cancellation_is_observed_between_files_after_current_operation_finalizes()
    {
        using var cancellation = new CancellationTokenSource();
        var journal = new FakeJournal([]);
        var leases = new FakeLeaseProvider([], available: true);
        var factory = new FakeMoveFactory([], _ => new TestPreparedMove([], MoveCommitOutcome.Moved,
            () => cancellation.Cancel()));
        var (review, revision) = CreateReview(operationCount: 2);

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, cancellation.Token);

        Assert.True(report.Cancelled);
        Assert.Equal(JournalRunStatus.Cancelled, report.Status);
        Assert.Equal(1, report.Moved);
        Assert.Equal(1, factory.PrepareCount);
        Assert.Single(journal.Operations.Values);
    }

    [Fact]
    public async Task Lease_contention_prevents_journal_and_move_work()
    {
        var journal = new FakeJournal([]);
        var leases = new FakeLeaseProvider([], available: false);
        var factory = new FakeMoveFactory([], _ => new TestPreparedMove([], MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();

        await Assert.ThrowsAsync<InvalidOperationException>(() => new PlanExecutor(journal, leases, factory)
            .ExecuteAsync(review, revision, true, null, CancellationToken.None));

        Assert.Empty(journal.Events);
        Assert.Equal(0, factory.PrepareCount);
    }

    [Fact]
    public async Task Journal_failure_before_pending_prevents_the_move()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events) { FailPending = true };
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();

        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            new PlanExecutor(journal, new FakeLeaseProvider(events, available: true), factory)
                .ExecuteAsync(review, revision, true, null, CancellationToken.None));

        Assert.Contains("prepare", events);
        Assert.DoesNotContain("commit", events);
        Assert.Empty(journal.Operations);
        Assert.DoesNotContain(events, item => item.StartsWith("run:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Journal_failure_after_the_move_leaves_the_operation_pending_for_recovery()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events) { FailCompletedMark = true };
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();

        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            new PlanExecutor(journal, new FakeLeaseProvider(events, available: true), factory)
                .ExecuteAsync(review, revision, true, null, CancellationToken.None));

        Assert.Contains("commit", events);
        Assert.Equal(JournalOperationStatus.Pending, Assert.Single(journal.Operations.Values).Status);
        Assert.DoesNotContain("run:Completed", events);
    }

    [Fact]
    public async Task Journal_failure_while_finishing_the_run_does_not_report_success()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events) { FailRunMark = true };
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();

        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            new PlanExecutor(journal, new FakeLeaseProvider(events, available: true), factory)
                .ExecuteAsync(review, revision, true, null, CancellationToken.None));

        Assert.Equal(JournalOperationStatus.Completed, Assert.Single(journal.Operations.Values).Status);
        Assert.Contains("run:Completed", events);
        Assert.Null(journal.LastRunStatus);
    }

    [Fact]
    public async Task Missing_root_identity_prevents_execution_before_lease()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();
        var plan = review.Plan with { SourceRootIdentity = null };
        var identitylessReview = PlanReview.Create(plan, revision);

        await Assert.ThrowsAsync<InvalidOperationException>(() => new PlanExecutor(journal, leases, factory)
            .ExecuteAsync(identitylessReview, revision, true, null, CancellationToken.None));

        Assert.Empty(events);
    }

    [Fact]
    public async Task Operation_outside_the_reviewed_roots_is_rejected_before_lease()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();
        var operation = review.Plan.Operations[0] with
        {
            Source = review.Plan.Operations[0].Source with { FullPath = @"C:\outside\file0.txt" }
        };
        var plan = review.Plan with { Operations = new[] { operation } };
        var changedReview = PlanReview.Create(plan, revision);

        await Assert.ThrowsAsync<InvalidOperationException>(() => new PlanExecutor(journal, leases, factory)
            .ExecuteAsync(changedReview, revision, true, null, CancellationToken.None));

        Assert.Empty(events);
    }

    private static (PlanReview Review, Guid Revision) CreateReview(int operationCount = 1)
    {
        var operations = Enumerable.Range(0, operationCount).Select(index =>
        {
            var name = $"file{index}.txt";
            var source = new FileSnapshot(@"C:\source\" + name, name, ".txt", 8, Now,
                "volume-id", $"file-id-{index}");
            return new PlannedOperation(source, @"C:\destination\Documents\" + name,
                "Documents", PlanStatus.Ready, "Ready for review.");
        }).ToArray();
        var plan = new OrganizationPlan(Guid.NewGuid(), Now, @"C:\source", @"C:\destination",
            ConflictPolicy.Skip, operations)
        {
            SourceRootIdentity = new("volume-id", "source-root-id"),
            DestinationRootIdentity = new("volume-id", "destination-root-id")
        };
        var revision = Guid.NewGuid();
        return (PlanReview.Create(plan, revision), revision);
    }

    private sealed class FakeLeaseProvider(List<string> events, bool available) : IExecutionLeaseProvider
    {
        public List<string> Events => events;
        public IExecutionLease? TryAcquire()
        {
            events.Add("lease");
            return available ? new FakeLease(events) : null;
        }
    }

    private sealed class FakeLease(List<string> events) : IExecutionLease
    {
        public bool IsHeld => true;
        public void Dispose() => events.Add("lease:released");
    }

    private sealed class FakeMoveFactory(List<string> events, Func<int, IPreparedMove> create) : IPreparedMoveFactory
    {
        public int PrepareCount { get; private set; }
        public Task<IPreparedMove> PrepareAsync(OrganizationPlan plan, PlannedOperation operation,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            events.Add("prepare");
            return Task.FromResult(create(++PrepareCount));
        }
    }

    private sealed class TestPreparedMove(List<string> events, MoveCommitOutcome outcome,
        Action? onCommit = null) : IPreparedMove
    {
        public PreparedMoveOutcome Outcome => PreparedMoveOutcome.Ready;
        public string Reason => string.Empty;
        public string? Sha256 => new string('a', 64);
        public Task<MoveCommitOutcome> CommitAsync(CancellationToken cancellationToken)
        {
            events.Add("commit");
            onCommit?.Invoke();
            return Task.FromResult(outcome);
        }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeJournal(List<string> events) : IOperationJournal
    {
        private int sequence;
        public List<string> Events => events;
        public Dictionary<Guid, JournalOperation> Operations { get; } = [];
        public JournalRunStatus? LastRunStatus { get; private set; }
        public bool FailPending { get; init; }
        public bool FailCompletedMark { get; init; }
        public bool FailRunMark { get; init; }

        public Task InitializeAsync(CancellationToken cancellationToken)
        {
            events.Add("initialize");
            return Task.CompletedTask;
        }

        public Task<JournalRun> BeginRunAsync(NewJournalRun run, CancellationToken cancellationToken)
        {
            events.Add("begin");
            return Task.FromResult(new JournalRun(run.RunId, run.SourceRoot, run.DestinationRoot,
                run.ConflictPolicy, JournalRunStatus.Running, Now, Now, null, null));
        }

        public Task<JournalOperation> AppendPendingOperationAsync(NewJournalOperation operation,
            CancellationToken cancellationToken)
        {
            events.Add("pending");
            if (FailPending) throw new JournalUnavailableException("Synthetic journal failure.");
            var record = new JournalOperation(operation.OperationId, operation.RunId, ++sequence,
                operation.OriginalPath, operation.DestinationPath, operation.SourceVolumeId,
                operation.SourceFileId, operation.SourceLength, operation.SourceLastWriteUtc, null,
                operation.MatchedRule, JournalOperationStatus.Pending, Now, Now, null, null);
            Operations.Add(record.OperationId, record);
            return Task.FromResult(record);
        }

        public Task<JournalOperation> MarkOperationAsync(Guid operationId, JournalOperationStatus status,
            string? sha256, int? errorCode, string? errorMessage, CancellationToken cancellationToken)
        {
            events.Add($"operation:{status}");
            if (FailCompletedMark && status == JournalOperationStatus.Completed)
                throw new JournalUnavailableException("Synthetic journal failure.");
            var updated = Operations[operationId] with
            {
                Status = status, Sha256 = sha256, ErrorCode = errorCode, ErrorMessage = errorMessage
            };
            Operations[operationId] = updated;
            return Task.FromResult(updated);
        }

        public Task<JournalRun> MarkRunAsync(Guid runId, JournalRunStatus status, int? errorCode,
            string? errorMessage, CancellationToken cancellationToken)
        {
            events.Add($"run:{status}");
            if (FailRunMark) throw new JournalUnavailableException("Synthetic journal failure.");
            LastRunStatus = status;
            return Task.FromResult(new JournalRun(runId, @"C:\source", @"C:\destination",
                ConflictPolicy.Skip, status, Now, Now, errorCode, errorMessage));
        }

        public Task<JournalRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<JournalRun?>(null);
        public Task<IReadOnlyList<JournalOperation>> GetOperationsAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalOperation>>(Array.Empty<JournalOperation>());
        public Task<IReadOnlyList<JournalRun>> GetUnfinishedRunsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalRun>>(Array.Empty<JournalRun>());
        public Task<IReadOnlyList<JournalOperation>> GetPendingOperationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalOperation>>(Array.Empty<JournalOperation>());
    }
}
