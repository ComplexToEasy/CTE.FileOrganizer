using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

public sealed record UndoReport(Guid? UndoRunId, ExecutionReport Execution, int Eligible, int Skipped);

/// <summary>Plain-language undo outcome. It never claims a partial undo succeeded.</summary>
public static class UndoReportText
{
    public static string Describe(UndoReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var counts = $"{report.Execution.Moved} moved back, {report.Execution.Skipped} skipped, " +
                     $"{report.Execution.Failed} failed";
        var left = report.Skipped == 0 ? string.Empty
            : $" {report.Skipped} record(s) could not be undone and were left in place.";
        if (report.Execution.RecoveryRequired)
            return $"Stopped: {counts}.{left} Manual recovery is required before another run.";
        if (report.Execution.RootChanged)
            return $"Stopped because the folders changed. {counts}.{left}";
        if (report.Execution.Cancelled)
            return $"Undo was cancelled after {counts}.{left}";
        return $"Undo finished: {counts}.{left}";
    }
}

/// <summary>A verified reverse plan shown to the user before any confirmation.</summary>
public sealed record UndoPreparation(Guid OriginalRunId, UndoPlan Plan)
{
    public int Eligible => Plan.Eligible;
    public int Skipped => Plan.Skipped;

    /// <summary>Where the files are now (the original run's destination).</summary>
    public string SourceRoot => Plan.Review.Plan.SourceRoot;

    /// <summary>Where undo moves them back (the original run's source).</summary>
    public string DestinationRoot => Plan.Review.Plan.DestinationRoot;
}

/// <summary>
/// Reverses one completed run in reverse sequence. The reverse moves are journaled as a new run with
/// an undo link, so they use the same pending/completed/recovery rules and can be reconciled after a
/// crash. The original run is never rewritten. Undo is partial by design and never overwrites.
/// </summary>
public sealed class UndoService(IOperationJournal journal, PlanExecutor executor,
    IUndoRootIdentitySource identities, IClock clock)
{
    /// <summary>Reads the journal and builds the reverse plan without changing any file.</summary>
    public async Task<UndoPreparation> PrepareAsync(Guid runId, CancellationToken cancellationToken)
    {
        if (runId == Guid.Empty) throw new ArgumentException("A run identifier is required.", nameof(runId));
        await journal.InitializeAsync(cancellationToken).ConfigureAwait(false);
        var run = await journal.GetRunAsync(runId, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The selected run does not exist.");
        if (run.Status != JournalRunStatus.Completed)
            throw new InvalidOperationException("Only a completed run can be undone.");
        if (run.UndoOfRunId is not null)
            throw new InvalidOperationException("An undo run cannot itself be undone in this build.");
        var undoRuns = await journal.GetUndoRunsAsync(runId, cancellationToken).ConfigureAwait(false);
        if (undoRuns.Any(previous => previous.Status is JournalRunStatus.Running
                or JournalRunStatus.RecoveryRequired))
            throw new InvalidOperationException(
                "An earlier undo is unfinished. Open Recovery… before undoing again.");
        var alreadyReversed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var previous in undoRuns)
        {
            var previousOperations = await journal.GetOperationsAsync(previous.RunId, cancellationToken)
                .ConfigureAwait(false);
            if (previousOperations.Any(operation => operation.Status == JournalOperationStatus.Ambiguous))
                throw new InvalidOperationException(
                    "An earlier undo has an uncertain outcome. Open Recovery… before undoing again.");
            foreach (var operation in previousOperations)
            {
                if (operation.Status is JournalOperationStatus.Completed
                        or JournalOperationStatus.RecoveredCompleted &&
                    WindowsPathPolicy.TryNormalize(operation.DestinationPath, out var originalPath))
                    alreadyReversed.Add(originalPath);
            }
        }

        var operations = await journal.GetOperationsAsync(runId, cancellationToken).ConfigureAwait(false);
        var sourceIdentity = await identities.GetDirectoryIdentityAsync(run.DestinationRoot,
            cancellationToken).ConfigureAwait(false);
        var destinationIdentity = await identities.GetDirectoryIdentityAsync(run.SourceRoot,
            cancellationToken).ConfigureAwait(false);
        if (sourceIdentity is null || destinationIdentity is null)
            throw new InvalidOperationException("The original folders no longer pass identity checks.");

        var plan = UndoPlanBuilder.Build(run, operations, alreadyReversed, sourceIdentity,
            destinationIdentity, clock.UtcNow);
        if (plan.Eligible == 0)
            throw new InvalidOperationException(
                "No completed operation remains to undo. Nothing was changed.");
        return new(runId, plan);
    }

    public async Task<UndoReport> ExecuteAsync(UndoPreparation preparation, bool userConfirmed,
        IProgress<ExecutionProgress>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        if (!userConfirmed) throw new InvalidOperationException("Undo requires explicit user confirmation.");
        var execution = await executor.ExecuteAsync(preparation.Plan.Review,
            preparation.Plan.Review.SettingsRevision, true, progress, cancellationToken,
            preparation.OriginalRunId).ConfigureAwait(false);
        return new(execution.RunId, execution, preparation.Eligible, preparation.Skipped);
    }
}
