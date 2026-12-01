using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

/// <summary>
/// Covers the refusal rules that run before any undo plan is shown. These never touch a real file:
/// the journal and identity source are fakes, and the executor is never called.
/// </summary>
public sealed class UndoServiceTests
{
    private const string Hash = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
    private static readonly DirectoryIdentity SourceIdentity = new("VOL1", "SRCROOT");
    private static readonly DirectoryIdentity DestinationIdentity = new("VOL1", "DESTROOT");

    [Fact]
    public async Task Non_completed_run_is_refused()
    {
        var journal = new FakeJournal();
        var run = journal.AddRun(JournalRunStatus.Cancelled);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(journal).PrepareAsync(run.RunId, CancellationToken.None));

        Assert.Contains("completed run", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Undo_run_cannot_itself_be_undone()
    {
        var journal = new FakeJournal();
        var run = journal.AddRun(JournalRunStatus.Completed, undoOf: Guid.NewGuid());

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(journal).PrepareAsync(run.RunId, CancellationToken.None));

        Assert.Contains("cannot itself be undone", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(JournalRunStatus.Running)]
    [InlineData(JournalRunStatus.RecoveryRequired)]
    public async Task Unfinished_prior_undo_blocks_another_undo(JournalRunStatus status)
    {
        var journal = new FakeJournal();
        var original = journal.AddRun(JournalRunStatus.Completed);
        journal.AddRun(status, undoOf: original.RunId);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(journal).PrepareAsync(original.RunId, CancellationToken.None));

        Assert.Contains("unfinished", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Ambiguous_prior_undo_blocks_another_undo()
    {
        var journal = new FakeJournal();
        var original = journal.AddRun(JournalRunStatus.Completed);
        var priorUndo = journal.AddRun(JournalRunStatus.Completed, undoOf: original.RunId);
        journal.AddOperation(priorUndo.RunId, 1, @"C:\Destination\Images\a.txt", @"C:\Source\a.txt",
            JournalOperationStatus.Ambiguous);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(journal).PrepareAsync(original.RunId, CancellationToken.None));

        Assert.Contains("uncertain outcome", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Missing_root_identity_is_refused()
    {
        var journal = new FakeJournal();
        var original = journal.AddRun(JournalRunStatus.Completed);
        journal.AddOperation(original.RunId, 1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(journal, sourceIdentity: null).PrepareAsync(original.RunId,
                CancellationToken.None));

        Assert.Contains("identity", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_completed_prior_undo_excludes_only_the_reversed_path()
    {
        var journal = new FakeJournal();
        var original = journal.AddRun(JournalRunStatus.Completed);
        journal.AddOperation(original.RunId, 1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed);
        journal.AddOperation(original.RunId, 2, @"C:\Source\b.txt", @"C:\Destination\Images\b.txt",
            JournalOperationStatus.Completed);
        var priorUndo = journal.AddRun(JournalRunStatus.Completed, undoOf: original.RunId);
        journal.AddOperation(priorUndo.RunId, 1, @"C:\Destination\Images\a.txt", @"C:\Source\a.txt",
            JournalOperationStatus.Completed);

        var preparation = await CreateService(journal).PrepareAsync(original.RunId, CancellationToken.None);

        Assert.Equal(1, preparation.Eligible);
        Assert.Equal(1, preparation.Skipped);
        var operation = Assert.Single(preparation.Plan.Review.Plan.Operations);
        Assert.Equal(@"C:\Destination\Images\b.txt", operation.Source.FullPath);
        Assert.Equal(@"C:\Source\b.txt", operation.Destination);
    }

    [Fact]
    public async Task A_fully_reversed_run_reports_nothing_left_to_undo()
    {
        var journal = new FakeJournal();
        var original = journal.AddRun(JournalRunStatus.Completed);
        journal.AddOperation(original.RunId, 1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed);
        var priorUndo = journal.AddRun(JournalRunStatus.Completed, undoOf: original.RunId);
        journal.AddOperation(priorUndo.RunId, 1, @"C:\Destination\Images\a.txt", @"C:\Source\a.txt",
            JournalOperationStatus.Completed);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => CreateService(journal).PrepareAsync(original.RunId, CancellationToken.None));

        Assert.Contains("Nothing was changed", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Execute_without_confirmation_is_refused()
    {
        var journal = new FakeJournal();
        var original = journal.AddRun(JournalRunStatus.Completed);
        journal.AddOperation(original.RunId, 1, @"C:\Source\a.txt", @"C:\Destination\Images\a.txt",
            JournalOperationStatus.Completed);
        var preparation = await CreateService(journal).PrepareAsync(original.RunId, CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(journal)
            .ExecuteAsync(preparation, userConfirmed: false, progress: null, CancellationToken.None));
    }

    private static UndoService CreateService(FakeJournal journal) =>
        CreateService(journal, SourceIdentity);

    private static UndoService CreateService(FakeJournal journal, DirectoryIdentity? sourceIdentity) =>
        new(journal, new PlanExecutor(journal, new NeverLease(), new NeverMoveFactory()),
            new FakeIdentities(sourceIdentity, DestinationIdentity), new FixedClock());

    private sealed class FixedClock : IClock
    {
        public DateTimeOffset UtcNow => Now;
    }

    private sealed class FakeIdentities(DirectoryIdentity? source, DirectoryIdentity? destination)
        : IUndoRootIdentitySource
    {
        public Task<DirectoryIdentity?> GetDirectoryIdentityAsync(string directory,
            CancellationToken cancellationToken) => Task.FromResult<DirectoryIdentity?>(
            directory == @"C:\Destination" ? source :
            directory == @"C:\Source" ? destination : null);
    }

    private sealed class NeverLease : IExecutionLeaseProvider
    {
        public IExecutionLease? TryAcquire() => throw new NotSupportedException("Prepare never leases.");
    }

    private sealed class NeverMoveFactory : IPreparedMoveFactory
    {
        public Task<IPreparedMove> PrepareAsync(OrganizationPlan plan, PlannedOperation operation,
            CancellationToken cancellationToken) => throw new NotSupportedException("Prepare never moves.");
    }

    private sealed class FakeJournal : IOperationJournal
    {
        private readonly Dictionary<Guid, JournalRun> runs = [];
        private readonly List<JournalOperation> operations = [];

        public JournalRun AddRun(JournalRunStatus status, Guid? undoOf = null)
        {
            var run = new JournalRun(Guid.NewGuid(), @"C:\Source", @"C:\Destination",
                ConflictPolicy.Skip, status, Now, Now, null, null, undoOf);
            runs[run.RunId] = run;
            return run;
        }

        public JournalOperation AddOperation(Guid runId, int sequence, string original, string destination,
            JournalOperationStatus status) => Add(runId, sequence, original, destination, status, Hash);

        private JournalOperation Add(Guid runId, int sequence, string original, string destination,
            JournalOperationStatus status, string? sha256)
        {
            var operation = new JournalOperation(Guid.NewGuid(), runId, sequence, original, destination,
                "VOL1", "FILE" + sequence, 10, Now, sha256, "Images", status, Now, Now, null, null);
            operations.Add(operation);
            return operation;
        }

        public Task InitializeAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<JournalRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult(runs.TryGetValue(runId, out var run) ? run : null);

        public Task<IReadOnlyList<JournalRun>> GetUndoRunsAsync(Guid originalRunId,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JournalRun>>(
            runs.Values.Where(run => run.UndoOfRunId == originalRunId).OrderBy(run => run.CreatedUtc)
                .ToArray());

        public Task<IReadOnlyList<JournalOperation>> GetOperationsAsync(Guid runId,
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<JournalOperation>>(
            operations.Where(operation => operation.RunId == runId).OrderBy(operation => operation.Sequence)
                .ToArray());

        public Task<JournalRun> BeginRunAsync(NewJournalRun run, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JournalOperation> AppendPendingOperationAsync(NewJournalOperation operation,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<JournalOperation> MarkOperationAsync(Guid operationId, JournalOperationStatus status,
            string? sha256, int? errorCode, string? errorMessage, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<JournalRun> MarkRunAsync(Guid runId, JournalRunStatus status, int? errorCode,
            string? errorMessage, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<JournalRun>> GetUnfinishedRunsAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<JournalOperation>> GetPendingOperationsAsync(
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
