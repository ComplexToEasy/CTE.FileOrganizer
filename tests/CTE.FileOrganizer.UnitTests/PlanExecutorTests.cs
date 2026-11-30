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
    public async Task Journal_failure_before_the_run_begins_prevents_prepare_and_move()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events)
        {
            ThrowOnBegin = new JournalUnavailableException("Synthetic journal failure.")
        };
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();

        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            new PlanExecutor(journal, new FakeLeaseProvider(events, available: true), factory)
                .ExecuteAsync(review, revision, true, null, CancellationToken.None));

        Assert.DoesNotContain("prepare", events);
        Assert.DoesNotContain("pending", events);
        Assert.DoesNotContain("commit", events);
        Assert.Contains("lease:released", events);
        Assert.Equal(0, factory.PrepareCount);
        Assert.Empty(journal.Operations);
    }

    [Fact]
    public async Task Prepare_failure_is_journaled_as_failed_and_never_commits()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved))
        {
            ThrowOnPrepare = _ => new IOException("Synthetic prepare failure.")
        };
        var (review, revision) = CreateReview();

        var report = await new PlanExecutor(journal, new FakeLeaseProvider(events, available: true), factory)
            .ExecuteAsync(review, revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Failed, report.Status);
        Assert.Equal(1, report.Failed);
        Assert.Equal(0, report.Moved);
        var operation = Assert.Single(journal.Operations.Values);
        Assert.Equal(JournalOperationStatus.Failed, operation.Status);
        Assert.Null(operation.Sha256);
        Assert.DoesNotContain("commit", events);
        Assert.DoesNotContain("operation:Completed", events);
    }

    [Fact]
    public async Task Commit_failure_after_pending_is_ambiguous_never_completed_and_disposes_the_move()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        TestPreparedMove? prepared = null;
        var factory = new FakeMoveFactory(events, _ => prepared = new TestPreparedMove(events,
            MoveCommitOutcome.Moved, commitError: new IOException("Synthetic crash after journaling.")));
        var (review, revision) = CreateReview(operationCount: 2);

        var report = await new PlanExecutor(journal, new FakeLeaseProvider(events, available: true), factory)
            .ExecuteAsync(review, revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.RecoveryRequired, report.Status);
        Assert.True(report.RecoveryRequired);
        Assert.Equal(0, report.Moved);
        Assert.Equal(0, report.Failed);
        Assert.Equal(1, factory.PrepareCount);
        var operation = Assert.Single(journal.Operations.Values);
        Assert.Equal(JournalOperationStatus.Ambiguous, operation.Status);
        Assert.Equal(JournalErrorCodes.RecoveryIncomplete, operation.ErrorCode);
        Assert.Null(operation.Sha256);
        Assert.DoesNotContain("operation:Completed", events);
        Assert.True(prepared!.Disposed);
        Assert.Equal(JournalErrorCodes.RecoveryIncomplete, journal.LastRun?.ErrorCode);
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

    [Fact]
    public async Task Prepare_time_root_change_stops_the_batch_without_journaling_an_operation()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved))
        {
            ThrowOnPrepare = _ => new ReviewedRootChangedException("Synthetic root change.")
        };
        var (review, revision) = CreateReview(operationCount: 2);

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Failed, report.Status);
        Assert.True(report.RootChanged);
        Assert.False(report.RecoveryRequired);
        Assert.Equal(1, factory.PrepareCount);
        Assert.Empty(journal.Operations);
        Assert.DoesNotContain("pending", events);
        Assert.DoesNotContain("commit", events);
        Assert.Contains("lease:released", events);
        Assert.Equal(JournalErrorCodes.ScopeChanged, journal.LastRun?.ErrorCode);
    }

    [Fact]
    public async Task Commit_time_root_change_records_not_executed_and_stops_the_batch()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events,
            MoveCommitOutcome.Moved,
            commitError: new ReviewedRootChangedException("Synthetic root change.")));
        var (review, revision) = CreateReview(operationCount: 2);

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Failed, report.Status);
        Assert.True(report.RootChanged);
        Assert.Equal(1, factory.PrepareCount);
        var operation = Assert.Single(journal.Operations.Values);
        Assert.Equal(JournalOperationStatus.NotExecuted, operation.Status);
        Assert.Equal(JournalErrorCodes.ScopeChanged, operation.ErrorCode);
        Assert.Equal(JournalErrorCodes.ScopeChanged, journal.LastRun?.ErrorCode);
        Assert.Contains("lease:released", events);
    }

    [Fact]
    public async Task Safe_rejection_is_skipped_and_the_batch_continues()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, count => new TestPreparedMove(events,
            count == 1 ? MoveCommitOutcome.Rejected : MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview(operationCount: 2);

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Completed, report.Status);
        Assert.Equal(1, report.Skipped);
        Assert.Equal(1, report.Moved);
        Assert.Equal(0, report.Failed);
        Assert.Equal(2, factory.PrepareCount);
        Assert.Equal(2, journal.Operations.Count);
    }

    [Fact]
    public async Task Invalid_prepared_hash_is_failed_without_committing()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events,
            MoveCommitOutcome.Moved, sha256: "not-a-hash"));
        var (review, revision) = CreateReview();

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Failed, report.Status);
        Assert.Equal(1, report.Failed);
        Assert.Equal(JournalOperationStatus.Failed,
            Assert.Single(journal.Operations.Values).Status);
        Assert.DoesNotContain("commit", events);
    }

    [Fact]
    public async Task Journal_failure_while_appending_pending_stops_before_commit()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events)
        {
            ThrowOnAppend = new JournalUnavailableException("Synthetic journal failure.")
        };
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview(operationCount: 2);

        await Assert.ThrowsAsync<JournalUnavailableException>(() => new PlanExecutor(journal, leases, factory)
            .ExecuteAsync(review, revision, true, null, CancellationToken.None));

        Assert.Equal(1, factory.PrepareCount);
        Assert.DoesNotContain("commit", events);
        Assert.DoesNotContain("run:Completed", events);
        Assert.Contains("lease:released", events);
    }

    [Fact]
    public async Task Journal_failure_while_marking_stops_the_batch_and_skips_finalization()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events)
        {
            ThrowOnMarkOperation = new JournalUnavailableException("Synthetic journal failure.")
        };
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview(operationCount: 2);

        await Assert.ThrowsAsync<JournalUnavailableException>(() => new PlanExecutor(journal, leases, factory)
            .ExecuteAsync(review, revision, true, null, CancellationToken.None));

        Assert.Equal(1, factory.PrepareCount);
        Assert.Single(journal.Operations);
        Assert.DoesNotContain("run:Completed", events);
        Assert.DoesNotContain("run:RecoveryRequired", events);
        Assert.Contains("lease:released", events);
    }

    [Fact]
    public async Task All_skipped_operations_finish_the_run_without_claiming_moves()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Rejected));
        var (review, revision) = CreateReview(operationCount: 2);

        var report = await new PlanExecutor(journal, leases, factory).ExecuteAsync(review,
            revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Completed, report.Status);
        Assert.Equal(0, report.Moved);
        Assert.Equal(2, report.Skipped);
        Assert.All(journal.Operations.Values,
            operation => Assert.Equal(JournalOperationStatus.Skipped, operation.Status));
    }

    [Fact]
    public async Task Pre_cancelled_token_stops_before_the_lease_and_journal()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var leases = new FakeLeaseProvider(events, available: true);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events, MoveCommitOutcome.Moved));
        var (review, revision) = CreateReview();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => new PlanExecutor(journal, leases, factory)
            .ExecuteAsync(review, revision, true, null, cancellation.Token));

        Assert.Empty(events);
        Assert.Equal(0, factory.PrepareCount);
    }

    [Fact]
    public async Task Matching_expected_hash_allows_the_move()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events,
            MoveCommitOutcome.Moved, sha256: new string('a', 64)));
        var (review, revision) = CreateReview(expectedHash: new string('a', 64));

        var report = await new PlanExecutor(journal, new FakeLeaseProvider(events, true), factory)
            .ExecuteAsync(review, revision, true, null, CancellationToken.None);

        Assert.Equal(1, report.Moved);
        Assert.Contains("commit", events);
        Assert.Equal(JournalOperationStatus.Completed,
            Assert.Single(journal.Operations.Values).Status);
    }

    [Fact]
    public async Task Expected_hash_mismatch_is_skipped_without_committing()
    {
        var events = new List<string>();
        var journal = new FakeJournal(events);
        var factory = new FakeMoveFactory(events, _ => new TestPreparedMove(events,
            MoveCommitOutcome.Moved, sha256: new string('b', 64)));
        var (review, revision) = CreateReview(expectedHash: new string('a', 64));

        var report = await new PlanExecutor(journal, new FakeLeaseProvider(events, true), factory)
            .ExecuteAsync(review, revision, true, null, CancellationToken.None);

        Assert.Equal(JournalRunStatus.Completed, report.Status);
        Assert.Equal(0, report.Moved);
        Assert.Equal(1, report.Skipped);
        Assert.DoesNotContain("commit", events);
        var stored = Assert.Single(journal.Operations.Values);
        Assert.Equal(JournalOperationStatus.Skipped, stored.Status);
        Assert.Contains("recorded hash", stored.ErrorMessage, StringComparison.Ordinal);
    }

    private static (PlanReview Review, Guid Revision) CreateReview(int operationCount = 1,
        string? expectedHash = null)
    {
        var operations = Enumerable.Range(0, operationCount).Select(index =>
        {
            var name = $"file{index}.txt";
            var source = new FileSnapshot(@"C:\source\" + name, name, ".txt", 8, Now,
                "volume-id", $"file-id-{index}");
            return new PlannedOperation(source, @"C:\destination\Documents\" + name,
                "Documents", PlanStatus.Ready, "Ready for review.")
            {
                ExpectedSha256 = expectedHash
            };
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
        public Func<int, Exception>? ThrowOnPrepare { get; init; }
        public Task<IPreparedMove> PrepareAsync(OrganizationPlan plan, PlannedOperation operation,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            events.Add("prepare");
            var count = ++PrepareCount;
            var error = ThrowOnPrepare?.Invoke(count);
            if (error is not null) throw error;
            return Task.FromResult(create(count));
        }
    }

    private sealed class TestPreparedMove(List<string> events, MoveCommitOutcome outcome,
        Action? onCommit = null, string? sha256 = null, Exception? commitError = null) : IPreparedMove
    {
        public PreparedMoveOutcome Outcome => PreparedMoveOutcome.Ready;
        public string Reason => string.Empty;
        public string? Sha256 => sha256 ?? new string('a', 64);
        public bool Disposed { get; private set; }
        public Task<MoveCommitOutcome> CommitAsync(CancellationToken cancellationToken)
        {
            events.Add("commit");
            onCommit?.Invoke();
            if (commitError is not null) throw commitError;
            return Task.FromResult(outcome);
        }
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeJournal(List<string> events) : IOperationJournal
    {
        private int sequence;
        public List<string> Events => events;
        public Dictionary<Guid, JournalOperation> Operations { get; } = [];
        public Exception? ThrowOnBegin { get; set; }
        public Exception? ThrowOnAppend { get; set; }
        public Exception? ThrowOnMarkOperation { get; set; }
        public bool FailPending { get; set; }
        public bool FailCompletedMark { get; set; }
        public bool FailRunMark { get; set; }
        public JournalRun? LastRun { get; private set; }
        public JournalRunStatus? LastRunStatus => LastRun?.Status;

        public Task InitializeAsync(CancellationToken cancellationToken)
        {
            events.Add("initialize");
            return Task.CompletedTask;
        }

        public Task<JournalRun> BeginRunAsync(NewJournalRun run, CancellationToken cancellationToken)
        {
            events.Add("begin");
            if (ThrowOnBegin is not null) throw ThrowOnBegin;
            return Task.FromResult(new JournalRun(run.RunId, run.SourceRoot, run.DestinationRoot,
                run.ConflictPolicy, JournalRunStatus.Running, Now, Now, null, null));
        }

        public Task<JournalOperation> AppendPendingOperationAsync(NewJournalOperation operation,
            CancellationToken cancellationToken)
        {
            events.Add("pending");
            if (FailPending) throw new JournalUnavailableException("Synthetic journal failure.");
            if (ThrowOnAppend is not null) throw ThrowOnAppend;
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
            if (ThrowOnMarkOperation is not null) throw ThrowOnMarkOperation;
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
            LastRun = new JournalRun(runId, @"C:\source", @"C:\destination",
                ConflictPolicy.Skip, status, Now, Now, errorCode, errorMessage);
            return Task.FromResult(LastRun);
        }

        public Task<JournalRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<JournalRun?>(null);
        public Task<IReadOnlyList<JournalRun>> GetUndoRunsAsync(Guid originalRunId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalRun>>(Array.Empty<JournalRun>());
        public Task<IReadOnlyList<JournalOperation>> GetOperationsAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalOperation>>(Array.Empty<JournalOperation>());
        public Task<IReadOnlyList<JournalRun>> GetUnfinishedRunsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalRun>>(Array.Empty<JournalRun>());
        public Task<IReadOnlyList<JournalOperation>> GetPendingOperationsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<JournalOperation>>(Array.Empty<JournalOperation>());
    }
}
