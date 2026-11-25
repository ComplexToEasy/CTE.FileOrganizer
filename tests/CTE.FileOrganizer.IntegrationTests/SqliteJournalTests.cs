using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;
using Microsoft.Data.Sqlite;

namespace CTE.FileOrganizer.IntegrationTests;

public sealed class SqliteJournalTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "CTE.FileOrganizer.Tests",
        Guid.NewGuid().ToString("N"));
    private readonly MutableClock clock = new(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

    public SqliteJournalTests() => Directory.CreateDirectory(root);

    private string DatabasePath => Path.Combine(root, "journal.db");

    public void Dispose()
    {
        try { Directory.Delete(root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Initialize_is_idempotent_and_creates_the_database()
    {
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.InitializeAsync(CancellationToken.None);
        Assert.True(File.Exists(DatabasePath));
    }

    [Fact]
    public async Task Initialize_creates_missing_parent_directories()
    {
        var path = Path.Combine(root, "nested", "deeper", "journal.db");
        using var journal = new SqliteJournal(path, clock);
        await journal.InitializeAsync(CancellationToken.None);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void Default_journal_path_is_app_owned_and_absolute()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = JournalLocations.DefaultDatabasePath;
        Assert.True(Path.IsPathFullyQualified(path));
        Assert.Contains("ComplexToEasy", path);
        Assert.Contains("CTEFileOrganizer", path);
        Assert.EndsWith("journal.db", path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Run_and_pending_operation_survive_reopen()
    {
        var run = NewRun();
        var operation = NewOperation(run.RunId);
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            var storedRun = await journal.BeginRunAsync(run, CancellationToken.None);
            Assert.Equal(JournalRunStatus.Running, storedRun.Status);
            var stored = await journal.AppendPendingOperationAsync(operation,
                CancellationToken.None);
            Assert.Equal(1, stored.Sequence);
            Assert.Equal(JournalOperationStatus.Pending, stored.Status);
        }

        using var reopened = CreateJournal();
        await reopened.InitializeAsync(CancellationToken.None);
        var pending = Assert.Single(await reopened.GetPendingOperationsAsync(CancellationToken.None));
        Assert.Equal(operation.OperationId, pending.OperationId);
        Assert.Equal(operation.OriginalPath, pending.OriginalPath);
        Assert.Equal(operation.DestinationPath, pending.DestinationPath);
        Assert.Equal(operation.SourceVolumeId, pending.SourceVolumeId);
        Assert.Equal(operation.SourceFileId, pending.SourceFileId);
        Assert.Equal(operation.SourceLength, pending.SourceLength);
        Assert.Equal(operation.SourceLastWriteUtc, pending.SourceLastWriteUtc);
        Assert.Equal(operation.MatchedRule, pending.MatchedRule);
        var reloadedRun = await reopened.GetRunAsync(run.RunId, CancellationToken.None);
        Assert.NotNull(reloadedRun);
        Assert.Equal(run.SourceRoot, reloadedRun.SourceRoot);
        Assert.Equal(run.DestinationRoot, reloadedRun.DestinationRoot);
        Assert.Equal(run.ConflictPolicy, reloadedRun.ConflictPolicy);
    }

    [Fact]
    public async Task Appends_are_ordered_and_reopen_preserves_sequence()
    {
        var run = NewRun();
        using (var journal = CreateJournal())
        {
            await journal.InitializeAsync(CancellationToken.None);
            await journal.BeginRunAsync(run, CancellationToken.None);
            var first = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
                CancellationToken.None);
            var second = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
                CancellationToken.None);
            Assert.Equal(1, first.Sequence);
            Assert.Equal(2, second.Sequence);
        }

        using var reopened = CreateJournal();
        await reopened.InitializeAsync(CancellationToken.None);
        var operations = await reopened.GetOperationsAsync(run.RunId, CancellationToken.None);
        Assert.Equal(new[] { 1, 2 }, operations.Select(item => item.Sequence));
    }

    [Fact]
    public async Task Completed_operation_requires_and_normalizes_a_sha256()
    {
        var run = NewRun();
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        var operation = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
            CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentException>(() => journal.MarkOperationAsync(operation.OperationId,
            JournalOperationStatus.Completed, null, null, null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => journal.MarkOperationAsync(operation.OperationId,
            JournalOperationStatus.Completed, "not-a-hash", null, null, CancellationToken.None));

        var hash = new string('A', 64);
        var completed = await journal.MarkOperationAsync(operation.OperationId,
            JournalOperationStatus.Completed, hash, null, null, CancellationToken.None);
        Assert.Equal(JournalOperationStatus.Completed, completed.Status);
        Assert.Equal(hash.ToLowerInvariant(), completed.Sha256);
        Assert.Empty(await journal.GetPendingOperationsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Illegal_operation_and_run_transitions_are_rejected()
    {
        var run = NewRun();
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        var operation = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
            CancellationToken.None);
        await journal.MarkOperationAsync(operation.OperationId, JournalOperationStatus.Skipped, null, 0,
            "Not moved.", CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkOperationAsync(
            operation.OperationId, JournalOperationStatus.Completed, new string('a', 64), null, null,
            CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => journal.MarkOperationAsync(operation.OperationId,
            JournalOperationStatus.Pending, null, null, null, CancellationToken.None));

        await journal.MarkRunAsync(run.RunId, JournalRunStatus.Completed, null, null,
            CancellationToken.None);
        await Assert.ThrowsAsync<ArgumentException>(() => journal.MarkRunAsync(run.RunId,
            JournalRunStatus.Running, null, null, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkRunAsync(run.RunId,
            JournalRunStatus.Failed, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task Run_cannot_complete_while_an_operation_is_pending()
    {
        var run = NewRun();
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        await journal.AppendPendingOperationAsync(NewOperation(run.RunId), CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkRunAsync(run.RunId,
            JournalRunStatus.Completed, null, null, CancellationToken.None));
        var recovery = await journal.MarkRunAsync(run.RunId, JournalRunStatus.RecoveryRequired, 5,
            "The move outcome is uncertain.", CancellationToken.None);
        Assert.Equal(JournalRunStatus.RecoveryRequired, recovery.Status);
        Assert.Equal(5, recovery.ErrorCode);
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.AppendPendingOperationAsync(
            NewOperation(run.RunId), CancellationToken.None));
    }

    [Fact]
    public async Task Ambiguous_operations_block_run_completion()
    {
        var run = NewRun();
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        var operation = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
            CancellationToken.None);
        await journal.MarkOperationAsync(operation.OperationId, JournalOperationStatus.Ambiguous, null, 9,
            "Both paths were observed; manual inspection is required.", CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkRunAsync(run.RunId,
            JournalRunStatus.Completed, null, null, CancellationToken.None));
        await journal.MarkRunAsync(run.RunId, JournalRunStatus.RecoveryRequired, 9,
            "Manual inspection is required.", CancellationToken.None);
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkRunAsync(run.RunId,
            JournalRunStatus.Completed, null, null, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkRunAsync(run.RunId,
            JournalRunStatus.Cancelled, null, null, CancellationToken.None));
    }

    [Fact]
    public async Task Unknown_identifiers_are_rejected_without_creating_records()
    {
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        var unknown = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkOperationAsync(unknown,
            JournalOperationStatus.Skipped, null, null, null, CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkRunAsync(unknown,
            JournalRunStatus.Failed, null, null, CancellationToken.None));
        Assert.Null(await journal.GetRunAsync(unknown, CancellationToken.None));
        Assert.Empty(await journal.GetOperationsAsync(unknown, CancellationToken.None));
    }

    [Fact]
    public async Task Uninitialized_journal_fails_closed()
    {
        using var journal = CreateJournal();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            journal.GetPendingOperationsAsync(CancellationToken.None));
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.BeginRunAsync(NewRun(),
            CancellationToken.None));
    }

    [Fact]
    public async Task Corrupt_database_fails_closed()
    {
        var path = Path.Combine(root, "corrupt.db");
        await File.WriteAllTextAsync(path, "this is not a SQLite database", CancellationToken.None);
        using var journal = new SqliteJournal(path, clock);
        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            journal.InitializeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Newer_schema_version_is_rejected()
    {
        var path = Path.Combine(root, "newer.db");
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync(CancellationToken.None);
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 99;";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }

        using var journal = new SqliteJournal(path, clock);
        await Assert.ThrowsAsync<JournalUnavailableException>(() =>
            journal.InitializeAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Concurrent_appends_receive_unique_sequences()
    {
        var run = NewRun();
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        var tasks = Enumerable.Range(0, 8)
            .Select(_ => journal.AppendPendingOperationAsync(NewOperation(run.RunId),
                CancellationToken.None))
            .ToArray();
        var results = await Task.WhenAll(tasks);
        Assert.Equal(Enumerable.Range(1, 8), results.Select(item => item.Sequence).OrderBy(value => value));
    }

    [Fact]
    public async Task Pending_query_excludes_resolved_operations()
    {
        var run = NewRun();
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        var first = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
            CancellationToken.None);
        var second = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
            CancellationToken.None);
        await journal.MarkOperationAsync(first.OperationId, JournalOperationStatus.Skipped, null, 0,
            "Not moved.", CancellationToken.None);
        var pending = Assert.Single(await journal.GetPendingOperationsAsync(
            CancellationToken.None));
        Assert.Equal(second.OperationId, pending.OperationId);
    }

    [Fact]
    public async Task Unfinished_runs_are_returned_for_reconciliation()
    {
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        var running = NewRun();
        var recovery = NewRun();
        var completed = NewRun();
        await journal.BeginRunAsync(running, CancellationToken.None);
        await journal.BeginRunAsync(recovery, CancellationToken.None);
        await journal.AppendPendingOperationAsync(NewOperation(recovery.RunId), CancellationToken.None);
        await journal.MarkRunAsync(recovery.RunId, JournalRunStatus.RecoveryRequired, 5,
            "Uncertain outcome.", CancellationToken.None);
        await journal.BeginRunAsync(completed, CancellationToken.None);
        await journal.MarkRunAsync(completed.RunId, JournalRunStatus.Completed, null, null,
            CancellationToken.None);

        var unfinished = await journal.GetUnfinishedRunsAsync(CancellationToken.None);
        Assert.Equal(2, unfinished.Count);
        Assert.Contains(unfinished, run => run.RunId == running.RunId && run.Status == JournalRunStatus.Running);
        Assert.Contains(unfinished, run => run.RunId == recovery.RunId &&
                                           run.Status == JournalRunStatus.RecoveryRequired);
        Assert.DoesNotContain(unfinished, run => run.RunId == completed.RunId);
    }

    [Fact]
    public async Task Reconciled_status_is_terminal_and_persists()
    {
        var run = NewRun();
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        await journal.BeginRunAsync(run, CancellationToken.None);
        var reconciled = await journal.MarkRunAsync(run.RunId, JournalRunStatus.Reconciled, null,
            "Startup reconciliation completed without moving files.", CancellationToken.None);
        Assert.Equal(JournalRunStatus.Reconciled, reconciled.Status);
        await Assert.ThrowsAsync<InvalidOperationException>(() => journal.MarkRunAsync(run.RunId,
            JournalRunStatus.Completed, null, null, CancellationToken.None));
        Assert.Empty(await journal.GetUnfinishedRunsAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Timestamps_are_utc_and_updated_on_transition()
    {
        var start = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        var mutable = new MutableClock(start);
        using var journal = new SqliteJournal(DatabasePath, mutable);
        await journal.InitializeAsync(CancellationToken.None);
        var run = await journal.BeginRunAsync(NewRun(), CancellationToken.None);
        Assert.Equal(start, run.CreatedUtc);
        mutable.UtcNow = start.AddMinutes(1);
        var operation = await journal.AppendPendingOperationAsync(NewOperation(run.RunId),
            CancellationToken.None);
        Assert.Equal(start.AddMinutes(1), operation.CreatedUtc);
        mutable.UtcNow = start.AddMinutes(2);
        var updated = await journal.MarkOperationAsync(operation.OperationId, JournalOperationStatus.Skipped,
            null, 0, "Not moved.", CancellationToken.None);
        Assert.Equal(start.AddMinutes(2), updated.UpdatedUtc);
    }

    private SqliteJournal CreateJournal() => new(DatabasePath, clock);

    private static NewJournalRun NewRun() =>
        new(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip);

    private static NewJournalOperation NewOperation(Guid runId) => new(Guid.NewGuid(), runId,
        @"C:\Source\report.txt", @"C:\Destination\Documents\report.txt",
        @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 1_234,
        new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), "Documents");

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}
