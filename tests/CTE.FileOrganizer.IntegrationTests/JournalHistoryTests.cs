using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.IntegrationTests;

public sealed class JournalHistoryTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "CTE.FileOrganizer.Tests",
        Guid.NewGuid().ToString("N"));
    private readonly MutableClock clock = new(new DateTimeOffset(2026, 5, 1, 9, 0, 0, TimeSpan.Zero));

    public JournalHistoryTests() => Directory.CreateDirectory(root);

    private string DatabasePath => Path.Combine(root, "journal.db");

    public void Dispose()
    {
        try { Directory.Delete(root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Recent_runs_are_ordered_newest_first_with_operation_counts()
    {
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        var older = await journal.BeginRunAsync(NewRun("older"), CancellationToken.None);
        var completed = await journal.AppendPendingOperationAsync(NewOperation(older.RunId),
            CancellationToken.None);
        await journal.MarkOperationAsync(completed.OperationId, JournalOperationStatus.Completed,
            new string('a', 64), null, null, CancellationToken.None);
        await journal.MarkRunAsync(older.RunId, JournalRunStatus.Completed, null, null,
            CancellationToken.None);

        clock.UtcNow = clock.UtcNow.AddMinutes(1);
        var newer = await journal.BeginRunAsync(NewRun("newer"), CancellationToken.None);
        var pending = await journal.AppendPendingOperationAsync(NewOperation(newer.RunId),
            CancellationToken.None);
        var skipped = await journal.AppendPendingOperationAsync(NewOperation(newer.RunId),
            CancellationToken.None);
        await journal.MarkOperationAsync(skipped.OperationId, JournalOperationStatus.Skipped, null, 0,
            "Dry-run collision.", CancellationToken.None);
        await journal.MarkRunAsync(newer.RunId, JournalRunStatus.RecoveryRequired, 1,
            "Manual inspection required.", CancellationToken.None);

        var runs = await journal.GetRecentRunsAsync(10, CancellationToken.None);

        Assert.Equal(new[] { newer.RunId, older.RunId }, runs.Select(item => item.Run.RunId));
        var newest = runs[0];
        Assert.Equal(2, newest.Total);
        Assert.Equal(0, newest.Completed);
        Assert.Equal(1, newest.Skipped);
        Assert.Equal(1, newest.Pending);
        Assert.True(newest.RequiresAttention);
        var oldest = runs[1];
        Assert.Equal(1, oldest.Total);
        Assert.Equal(1, oldest.Completed);
        Assert.False(oldest.RequiresAttention);
        Assert.Equal(1, pending.Sequence);
    }

    [Fact]
    public async Task Limit_is_applied_and_invalid_limits_are_rejected()
    {
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        for (var index = 0; index < 3; index++)
        {
            clock.UtcNow = clock.UtcNow.AddMinutes(1);
            await journal.BeginRunAsync(NewRun($"run-{index}"), CancellationToken.None);
        }

        var limited = await journal.GetRecentRunsAsync(2, CancellationToken.None);

        Assert.Equal(2, limited.Count);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            journal.GetRecentRunsAsync(0, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            journal.GetRecentRunsAsync(1_001, CancellationToken.None));
    }

    [Fact]
    public async Task Empty_journal_returns_no_runs()
    {
        using var journal = CreateJournal();
        await journal.InitializeAsync(CancellationToken.None);
        Assert.Empty(await journal.GetRecentRunsAsync(10, CancellationToken.None));
    }

    private SqliteJournal CreateJournal() => new(DatabasePath, clock);

    private static NewJournalRun NewRun(string name) =>
        new(Guid.NewGuid(), $@"C:\Source\{name}", $@"C:\Destination\{name}", ConflictPolicy.Skip);

    private static NewJournalOperation NewOperation(Guid runId) => new(Guid.NewGuid(), runId,
        $@"C:\Source\{Guid.NewGuid():N}.txt", $@"C:\Destination\Documents\{Guid.NewGuid():N}.txt",
        @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 1_234,
        new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), "Documents");

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}
