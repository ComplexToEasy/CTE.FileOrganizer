using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

public enum StartupRecoveryStatus
{
    NoUnfinishedRuns,
    Reconciled,
    ManualInspectionRequired,
    LeaseUnavailable,
    JournalUnavailable
}

/// <summary>Outcome of the read-only startup reconciliation pass.</summary>
public sealed record StartupRecoveryResult(StartupRecoveryStatus Status, ReconciliationReport? Report,
    string Message);

/// <summary>
/// Runs startup reconciliation under the single execution/undo lease. It never moves files and never
/// retries an operation. If the lease or journal is unavailable it makes no journal changes.
/// </summary>
public sealed class StartupRecoveryService(IOperationJournal journal, IExecutionLeaseProvider leases,
    JournalReconciliationService reconciliation)
{
    public async Task<StartupRecoveryResult> RunAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = leases.TryAcquire();
        if (lease is null || !lease.IsHeld)
            return new(StartupRecoveryStatus.LeaseUnavailable, null,
                "Another execution or recovery is already active; startup recovery was not run.");

        try
        {
            await journal.InitializeAsync(cancellationToken).ConfigureAwait(false);
            var report = await reconciliation.ReconcileAsync(cancellationToken).ConfigureAwait(false);
            if (report.RequiresManualInspection)
            {
                var unresolved = report.Runs.Sum(run => run.Pending + run.Ambiguous);
                return new(StartupRecoveryStatus.ManualInspectionRequired, report,
                    $"{unresolved} unfinished operation(s) need manual inspection. No files were moved.");
            }
            if (report.Operations.Count == 0 && report.Runs.Count == 0)
                return new(StartupRecoveryStatus.NoUnfinishedRuns, report,
                    "No unfinished runs were found.");
            return new(StartupRecoveryStatus.Reconciled, report,
                $"Startup recovery inspected {report.Operations.Count} unfinished operation(s) " +
                "without moving files.");
        }
        catch (JournalUnavailableException)
        {
            return new(StartupRecoveryStatus.JournalUnavailable, null,
                "The operation journal is unavailable. File changes are disabled for this session.");
        }
    }
}
