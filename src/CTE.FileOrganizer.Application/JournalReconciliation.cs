using System.ComponentModel;
using System.Security;
using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>
/// Read-only evidence used to reconcile a pending operation. Implementations must inspect paths
/// without modifying them and must return <see cref="PathEvidence.OtherOrUnknown"/> when a match
/// cannot be proven.
/// </summary>
public interface IRecoveryEvidenceSource
{
    Task<PathEvidence> InspectOriginalAsync(JournalOperation operation, CancellationToken cancellationToken);
    Task<PathEvidence> InspectDestinationAsync(JournalOperation operation, CancellationToken cancellationToken);
}

public sealed record ReconciliationOperation(Guid OperationId, Guid RunId, PathEvidence Original,
    PathEvidence Destination, RecoveryOutcome Outcome);

public sealed record ReconciliationRun(Guid RunId, JournalRunStatus Status, int Pending, int Ambiguous,
    int RecoveredCompleted, int NotExecuted);

public sealed record ReconciliationReport(IReadOnlyList<ReconciliationOperation> Operations,
    IReadOnlyList<ReconciliationRun> Runs)
{
    public bool RequiresManualInspection => Runs.Any(run => run.Status == JournalRunStatus.RecoveryRequired);
}

/// <summary>
/// Inspects pending operations and records their evidence-based outcome. It never moves, deletes or
/// retries anything. An unresolved operation keeps its run in <see cref="JournalRunStatus.RecoveryRequired"/>.
/// </summary>
public sealed class JournalReconciliationService(IOperationJournal journal, IRecoveryEvidenceSource evidence)
{
    public async Task<ReconciliationReport> ReconcileAsync(CancellationToken cancellationToken)
    {
        var pending = await journal.GetPendingOperationsAsync(cancellationToken).ConfigureAwait(false);
        var unfinished = await journal.GetUnfinishedRunsAsync(cancellationToken).ConfigureAwait(false);
        var operations = new List<ReconciliationOperation>(pending.Count);
        foreach (var operation in pending)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var original = await InspectAsync(
                () => evidence.InspectOriginalAsync(operation, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            var destination = await InspectAsync(
                () => evidence.InspectDestinationAsync(operation, cancellationToken), cancellationToken)
                .ConfigureAwait(false);
            operations.Add(new(operation.OperationId, operation.RunId, original, destination,
                RecoveryDecision.Classify(original, destination)));
        }

        foreach (var item in operations)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var status = item.Outcome switch
            {
                RecoveryOutcome.NotExecuted => JournalOperationStatus.NotExecuted,
                RecoveryOutcome.RecoveredCompleted => JournalOperationStatus.RecoveredCompleted,
                _ => JournalOperationStatus.Ambiguous
            };
            var ambiguous = item.Outcome == RecoveryOutcome.Ambiguous;
            await journal.MarkOperationAsync(item.OperationId, status, null,
                ambiguous ? JournalErrorCodes.RecoveryIncomplete : null,
                ambiguous ? "The operation could not be classified; manual inspection is required." : null,
                cancellationToken).ConfigureAwait(false);
        }

        var runs = new List<ReconciliationRun>(unfinished.Count);
        foreach (var run in unfinished)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var runOperations = await journal.GetOperationsAsync(run.RunId, cancellationToken)
                .ConfigureAwait(false);
            var pendingCount = runOperations.Count(item => item.Status == JournalOperationStatus.Pending);
            var ambiguous = runOperations.Count(item => item.Status == JournalOperationStatus.Ambiguous);
            var unresolved = pendingCount + ambiguous;
            var target = unresolved == 0 ? JournalRunStatus.Reconciled : JournalRunStatus.RecoveryRequired;
            if (run.Status != target)
                await journal.MarkRunAsync(run.RunId, target,
                    unresolved == 0 ? null : JournalErrorCodes.RecoveryIncomplete,
                    unresolved == 0
                        ? "Startup reconciliation completed without moving files."
                        : "Unresolved operations require manual inspection.", cancellationToken)
                    .ConfigureAwait(false);
            runs.Add(new(run.RunId, target, pendingCount, ambiguous,
                runOperations.Count(item => item.Status == JournalOperationStatus.RecoveredCompleted),
                runOperations.Count(item => item.Status == JournalOperationStatus.NotExecuted)));
        }

        return new(operations.AsReadOnly(), runs.AsReadOnly());
    }

    private static async Task<PathEvidence> InspectAsync(Func<Task<PathEvidence>> inspect,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var result = await inspect().ConfigureAwait(false);
            return Enum.IsDefined(result) ? result : PathEvidence.OtherOrUnknown;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or
                                   NotSupportedException or SecurityException)
        {
            return PathEvidence.OtherOrUnknown;
        }
    }
}
