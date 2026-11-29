using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

public enum PreparedMoveOutcome { Ready, Rejected }
public enum MoveCommitOutcome { Moved, Rejected, Uncertain }

/// <summary>
/// The reviewed source or destination root, or a verified ancestor, is no longer the object that was
/// scanned. Executors must stop the whole batch. Adapters may throw this only before any mutation;
/// after a rename has begun they must report <see cref="MoveCommitOutcome.Uncertain"/> instead.
/// </summary>
public sealed class ReviewedRootChangedException(string message, Exception? innerException = null)
    : IOException(message, innerException);

/// <summary>A stable, read-only verified source prepared for one reviewed destination.</summary>
public interface IPreparedMove : IAsyncDisposable
{
    PreparedMoveOutcome Outcome { get; }
    string Reason { get; }
    string? Sha256 { get; }
    /// <summary>Performs a same-volume no-replace rename and verifies the result before returning.</summary>
    Task<MoveCommitOutcome> CommitAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Platform adapter must reopen and revalidate the source/root/destination handles, verify captured
/// identity/metadata and hash the stable source handle. It must never create a path implicitly.
/// </summary>
public interface IPreparedMoveFactory
{
    Task<IPreparedMove> PrepareAsync(OrganizationPlan plan, PlannedOperation operation,
        CancellationToken cancellationToken);
}

public sealed record ExecutionProgress(int Completed, int Total, int Moved, int Skipped, int Failed,
    string? CurrentFile);

public sealed record ExecutionReport(Guid? RunId, JournalRunStatus? Status, int Moved, int Skipped,
    int Failed, bool RecoveryRequired, bool Cancelled)
{
    /// <summary>True when a reviewed root or ancestor changed and the batch stopped before the next move.</summary>
    public bool RootChanged { get; init; }
}

/// <summary>Plain-language execution outcome. It never claims a partial run succeeded.</summary>
public static class ExecutionReportText
{
    public static string Describe(ExecutionReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        var counts = $"{report.Moved} moved, {report.Skipped} skipped, {report.Failed} failed";
        if (report.RecoveryRequired)
            return $"Stopped: {counts}. Manual recovery is required before another run.";
        if (report.RootChanged)
            return $"Stopped because the reviewed folders changed. {counts}. Scan again before continuing.";
        if (report.Cancelled)
            return $"Cancelled after {counts}. Scan again to continue.";
        return $"Finished: {counts}.";
    }
}

/// <summary>Sequential journal-first execution for a fresh, explicitly confirmed reviewed plan.</summary>
public sealed class PlanExecutor(IOperationJournal journal, IExecutionLeaseProvider leases,
    IPreparedMoveFactory moves)
{
    public async Task<ExecutionReport> ExecuteAsync(PlanReview review, Guid currentSettingsRevision,
        bool userConfirmed, IProgress<ExecutionProgress>? progress, CancellationToken cancellationToken,
        Guid? undoOfRunId = null)
    {
        ArgumentNullException.ThrowIfNull(review);
        if (!userConfirmed) throw new InvalidOperationException("Execution requires explicit user confirmation.");
        if (review.IsStale(currentSettingsRevision)) throw new InvalidOperationException("The reviewed plan is stale.");
        var sourceRootIdentity = review.Plan.SourceRootIdentity;
        var destinationRootIdentity = review.Plan.DestinationRootIdentity;
        if (!ValidIdentity(sourceRootIdentity) || !ValidIdentity(destinationRootIdentity))
            throw new InvalidOperationException("The reviewed plan is missing verified root identities.");
        if (!string.Equals(sourceRootIdentity!.VolumeId, destinationRootIdentity!.VolumeId,
                StringComparison.OrdinalIgnoreCase) ||
            !WindowsPathPolicy.TryNormalize(review.Plan.SourceRoot, out var sourceRoot) ||
            !WindowsPathPolicy.TryNormalize(review.Plan.DestinationRoot, out var destinationRoot))
            throw new InvalidOperationException("The reviewed roots are invalid or are not on the same verified volume.");
        var selected = review.IncludedIndexes.Order().Select(index => review.Plan.Operations[index]).ToArray();
        if (selected.Length == 0) throw new InvalidOperationException("The reviewed plan has no included files.");
        if (selected.Any(operation => !IsExecutable(operation, sourceRoot, destinationRoot,
                sourceRootIdentity.VolumeId)))
            throw new InvalidOperationException("The reviewed plan contains an invalid operation.");
        cancellationToken.ThrowIfCancellationRequested();
        using var lease = leases.TryAcquire();
        if (lease is null || !lease.IsHeld) throw new InvalidOperationException("Another operation holds the execution lease.");

        await journal.InitializeAsync(cancellationToken).ConfigureAwait(false);
        var runId = Guid.NewGuid();
        await journal.BeginRunAsync(new(runId, review.Plan.SourceRoot, review.Plan.DestinationRoot,
            review.Plan.ConflictPolicy, undoOfRunId), cancellationToken).ConfigureAwait(false);
        var moved = 0;
        var skipped = 0;
        var failed = 0;
        var completed = 0;
        var recovery = false;
        var cancelled = false;
        var rootChanged = false;
        foreach (var operation in selected)
        {
            if (cancellationToken.IsCancellationRequested) { cancelled = true; break; }
            var source = operation.Source;
            IPreparedMove? prepared = null;
            JournalOperation? pending = null;
            try
            {
                prepared = await moves.PrepareAsync(review.Plan, operation, cancellationToken).ConfigureAwait(false);
                if (prepared.Outcome == PreparedMoveOutcome.Ready && !JournalRules.IsSha256(prepared.Sha256))
                    throw new InvalidDataException("The prepared source hash is invalid.");
                pending = await journal.AppendPendingOperationAsync(new(Guid.NewGuid(), runId,
                    source.FullPath, operation.Destination!, source.VolumeId, source.FileId,
                    source.SizeBytes, source.LastModifiedLocal.ToUniversalTime(), operation.MatchedRule),
                    cancellationToken).ConfigureAwait(false);
                if (prepared.Outcome == PreparedMoveOutcome.Rejected)
                {
                    await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.Skipped,
                        null, null, prepared.Reason, CancellationToken.None).ConfigureAwait(false);
                    skipped++;
                }
                else if (operation.ExpectedSha256 is not null &&
                         !string.Equals(prepared.Sha256, operation.ExpectedSha256,
                             StringComparison.OrdinalIgnoreCase))
                {
                    // Used by undo: the file must still be the exact bytes recorded by the original
                    // run. A mismatch is skipped, never moved, and never treated as success.
                    await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.Skipped,
                        null, null, "The file no longer matches the recorded hash.",
                        CancellationToken.None).ConfigureAwait(false);
                    skipped++;
                }
                else
                {
                    var outcome = await prepared.CommitAsync(CancellationToken.None).ConfigureAwait(false);
                    switch (outcome)
                    {
                        case MoveCommitOutcome.Moved:
                            await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.Completed,
                                prepared.Sha256, null, null, CancellationToken.None).ConfigureAwait(false);
                            moved++;
                            break;
                        case MoveCommitOutcome.Rejected:
                            await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.Skipped,
                                null, null, "The move was rejected by a safety check.", CancellationToken.None).ConfigureAwait(false);
                            skipped++;
                            break;
                        default:
                            await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.Ambiguous,
                                null, JournalErrorCodes.RecoveryIncomplete,
                                "The move outcome is uncertain; inspect both paths before continuing.", CancellationToken.None).ConfigureAwait(false);
                            recovery = true;
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested && pending is null)
            {
                cancelled = true;
                break;
            }
            catch (JournalUnavailableException) { throw; }
            catch (ReviewedRootChangedException)
            {
                // Adapters must only raise this before a mutation begins, so a journaled operation
                // was not executed. Stop the batch instead of failing every remaining file.
                if (pending is null)
                {
                    rootChanged = true;
                    break;
                }
                await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.NotExecuted,
                    null, JournalErrorCodes.ScopeChanged,
                    "The reviewed roots changed; the batch was stopped before the move.",
                    CancellationToken.None).ConfigureAwait(false);
                rootChanged = true;
                break;
            }
            catch (Exception)
            {
                if (pending is null)
                {
                    pending = await journal.AppendPendingOperationAsync(new(Guid.NewGuid(), runId,
                        source.FullPath, operation.Destination!, source.VolumeId, source.FileId,
                        source.SizeBytes, source.LastModifiedLocal.ToUniversalTime(), operation.MatchedRule),
                        CancellationToken.None).ConfigureAwait(false);
                    await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.Failed,
                        null, null, "The operation failed before a verified move.", CancellationToken.None).ConfigureAwait(false);
                    failed++;
                }
                else
                {
                    await journal.MarkOperationAsync(pending.OperationId, JournalOperationStatus.Ambiguous,
                        null, JournalErrorCodes.RecoveryIncomplete,
                        "The operation failed after journaling; inspect both paths before continuing.", CancellationToken.None).ConfigureAwait(false);
                    recovery = true;
                }
            }
            finally
            {
                if (prepared is not null) await prepared.DisposeAsync().ConfigureAwait(false);
            }
            completed++;
            progress?.Report(new(completed, selected.Length, moved, skipped, failed, source.FileName));
            if (recovery || rootChanged) break;
        }

        var status = recovery ? JournalRunStatus.RecoveryRequired
            : rootChanged ? JournalRunStatus.Failed
            : cancelled ? JournalRunStatus.Cancelled
            : failed > 0 && moved == 0 ? JournalRunStatus.Failed
            : JournalRunStatus.Completed;
        int? errorCode = recovery ? JournalErrorCodes.RecoveryIncomplete
            : rootChanged ? JournalErrorCodes.ScopeChanged
            : null;
        var errorMessage = recovery ? "Manual recovery is required before another execution."
            : rootChanged ? "The reviewed roots changed; the batch was stopped before the next move."
            : null;
        await journal.MarkRunAsync(runId, status, errorCode, errorMessage,
            CancellationToken.None).ConfigureAwait(false);
        return new(runId, status, moved, skipped, failed, recovery, cancelled) { RootChanged = rootChanged };
    }

    private static bool ValidIdentity(DirectoryIdentity? identity) =>
        identity is { FileId.Length: > 0 and <= JournalRules.MaxIdentityLength,
            VolumeId.Length: > 0 and <= JournalRules.MaxIdentityLength };

    private static bool IsExecutable(PlannedOperation operation, string sourceRoot,
        string destinationRoot, string expectedVolume) =>
        operation.Status == PlanStatus.Ready && !string.IsNullOrWhiteSpace(operation.Destination) &&
        WindowsPathPolicy.TryNormalize(operation.Source.FullPath, out var sourcePath) &&
        WindowsPathPolicy.TryNormalize(operation.Destination, out var destinationPath) &&
        WindowsPathPolicy.IsSameOrDescendant(sourcePath, sourceRoot) &&
        !string.Equals(sourcePath, sourceRoot, StringComparison.OrdinalIgnoreCase) &&
        WindowsPathPolicy.IsSameOrDescendant(destinationPath, destinationRoot) &&
        !string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(Path.GetFileName(sourcePath), operation.Source.FileName, StringComparison.Ordinal) &&
        string.Equals(operation.Source.VolumeId, expectedVolume, StringComparison.OrdinalIgnoreCase) &&
        !string.IsNullOrWhiteSpace(operation.Source.FileId) &&
        (operation.ExpectedSha256 is null || JournalRules.IsSha256(operation.ExpectedSha256));
}
