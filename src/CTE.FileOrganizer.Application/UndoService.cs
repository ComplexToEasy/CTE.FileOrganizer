using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

public sealed record UndoReport(Guid? UndoRunId, ExecutionReport Execution, int Eligible, int Skipped);

/// <summary>A verified reverse plan shown to the user before any confirmation.</summary>
public sealed record UndoPreparation(Guid OriginalRunId, UndoPlan Plan)
{
    public int Eligible => Plan.Eligible;
    public int Skipped => Plan.Skipped;
    public string SourceRoot => Plan.Review.Plan.DestinationRoot;
    public string DestinationRoot => Plan.Review.Plan.SourceRoot;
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
        if (await journal.GetRunByUndoOfAsync(runId, cancellationToken).ConfigureAwait(false) is not null)
            throw new InvalidOperationException("This run has already been undone.");
        var operations = await journal.GetOperationsAsync(runId, cancellationToken).ConfigureAwait(false);
        var sourceIdentity = await identities.GetDirectoryIdentityAsync(run.DestinationRoot,
            cancellationToken).ConfigureAwait(false);
        var destinationIdentity = await identities.GetDirectoryIdentityAsync(run.SourceRoot,
            cancellationToken).ConfigureAwait(false);
        if (sourceIdentity is null || destinationIdentity is null)
            throw new InvalidOperationException("The original folders no longer pass identity checks.");

        var plan = UndoPlanBuilder.Build(run, operations, sourceIdentity, destinationIdentity,
            clock.UtcNow);
        if (plan.Eligible == 0)
            throw new InvalidOperationException(
                "No completed operation has the verified hash required for undo.");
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
