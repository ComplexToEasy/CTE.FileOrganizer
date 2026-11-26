using CTE.FileOrganizer.Application;
using CTE.FileOrganizer.Core;
using CTE.FileOrganizer.Infrastructure;

namespace CTE.FileOrganizer.IntegrationTests;

public sealed class StartupRecoveryServiceTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "CTE.FileOrganizer.Tests",
        Guid.NewGuid().ToString("N"));
    private readonly MutableClock clock = new(new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero));

    public StartupRecoveryServiceTests() => Directory.CreateDirectory(root);

    private string DatabasePath => Path.Combine(root, "journal.db");

    public void Dispose()
    {
        try { Directory.Delete(root, true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    [Fact]
    public async Task Unavailable_lease_prevents_journal_creation_and_reconciliation()
    {
        using var journal = new SqliteJournal(DatabasePath, clock);
        var leases = new FakeLeaseProvider(available: false);
        var service = new StartupRecoveryService(journal, leases,
            new JournalReconciliationService(journal, new UnknownEvidence()));

        var result = await service.RunAsync(CancellationToken.None);

        Assert.Equal(StartupRecoveryStatus.LeaseUnavailable, result.Status);
        Assert.Null(result.Report);
        Assert.False(File.Exists(DatabasePath));
        Assert.Equal(1, leases.AcquireCount);
    }

    [Fact]
    public async Task Unavailable_journal_returns_a_safe_result_and_releases_the_lease()
    {
        await File.WriteAllTextAsync(DatabasePath, "this is not a SQLite database");
        using var journal = new SqliteJournal(DatabasePath, clock);
        var leases = new FakeLeaseProvider(available: true);
        var service = new StartupRecoveryService(journal, leases,
            new JournalReconciliationService(journal, new UnknownEvidence()));

        var result = await service.RunAsync(CancellationToken.None);

        Assert.Equal(StartupRecoveryStatus.JournalUnavailable, result.Status);
        Assert.Null(result.Report);
        Assert.True(leases.LastLease?.Disposed);
    }

    [Fact]
    public async Task Empty_journal_reports_no_unfinished_runs()
    {
        using var journal = new SqliteJournal(DatabasePath, clock);
        var service = new StartupRecoveryService(journal, new FakeLeaseProvider(available: true),
            new JournalReconciliationService(journal, new UnknownEvidence()));

        var result = await service.RunAsync(CancellationToken.None);

        Assert.Equal(StartupRecoveryStatus.NoUnfinishedRuns, result.Status);
        Assert.Empty(result.Report!.Operations);
        Assert.Empty(result.Report.Runs);
    }

    [Fact]
    public async Task Ambiguous_reconciliation_is_reported_for_manual_inspection()
    {
        using var journal = new SqliteJournal(DatabasePath, clock);
        await journal.InitializeAsync(CancellationToken.None);
        var run = await journal.BeginRunAsync(
            new(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip),
            CancellationToken.None);
        await journal.AppendPendingOperationAsync(new(Guid.NewGuid(), run.RunId,
            @"C:\Source\a.txt", @"C:\Destination\Documents\a.txt",
            @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 12,
            new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), "Documents"), CancellationToken.None);
        var service = new StartupRecoveryService(journal, new FakeLeaseProvider(available: true),
            new JournalReconciliationService(journal, new UnknownEvidence()));

        var result = await service.RunAsync(CancellationToken.None);

        Assert.Equal(StartupRecoveryStatus.ManualInspectionRequired, result.Status);
        Assert.True(result.Report!.RequiresManualInspection);
        Assert.Contains("manual inspection", result.Message, StringComparison.OrdinalIgnoreCase);
        var stored = await journal.GetRunAsync(run.RunId, CancellationToken.None);
        Assert.Equal(JournalRunStatus.RecoveryRequired, stored!.Status);
    }

    [Fact]
    public async Task Resolved_reconciliation_is_reported_without_moving_files()
    {
        using var journal = new SqliteJournal(DatabasePath, clock);
        await journal.InitializeAsync(CancellationToken.None);
        var run = await journal.BeginRunAsync(
            new(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip),
            CancellationToken.None);
        await journal.AppendPendingOperationAsync(new(Guid.NewGuid(), run.RunId,
            @"C:\Source\a.txt", @"C:\Destination\Documents\a.txt",
            @"\\?\Volume{00000000-0000-0000-0000-000000000000}\", "0000000100000002", 12,
            new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero), "Documents"), CancellationToken.None);
        var service = new StartupRecoveryService(journal, new FakeLeaseProvider(available: true),
            new JournalReconciliationService(journal, new NotExecutedEvidence()));

        var result = await service.RunAsync(CancellationToken.None);

        Assert.Equal(StartupRecoveryStatus.Reconciled, result.Status);
        Assert.False(result.Report!.RequiresManualInspection);
        Assert.Contains("without moving files", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(JournalRunStatus.Reconciled,
            (await journal.GetRunAsync(run.RunId, CancellationToken.None))!.Status);
    }

    private sealed class FakeLeaseProvider(bool available) : IExecutionLeaseProvider
    {
        public int AcquireCount { get; private set; }
        public FakeLease? LastLease { get; private set; }

        public IExecutionLease? TryAcquire()
        {
            AcquireCount++;
            if (!available) return null;
            return LastLease = new FakeLease();
        }
    }

    private sealed class FakeLease : IExecutionLease
    {
        public bool IsHeld => !Disposed;
        public bool Disposed { get; private set; }
        public void Dispose() => Disposed = true;
    }

    private sealed class UnknownEvidence : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(PathEvidence.OtherOrUnknown);

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(PathEvidence.OtherOrUnknown);
    }

    private sealed class NotExecutedEvidence : IRecoveryEvidenceSource
    {
        public Task<PathEvidence> InspectOriginalAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(PathEvidence.VerifiedExpectedFile);

        public Task<PathEvidence> InspectDestinationAsync(JournalOperation operation,
            CancellationToken cancellationToken) => Task.FromResult(PathEvidence.Missing);
    }

    private sealed class MutableClock(DateTimeOffset utcNow) : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = utcNow;
    }
}
