using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>The journal could not be opened, written or verified. Callers must stop before mutating files.</summary>
public sealed class JournalUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>
/// Durable record of reviewed execution attempts. Implementations must persist a pending operation
/// before a caller mutates the filesystem and must fail closed when a write cannot be verified.
/// </summary>
public interface IOperationJournal
{
    /// <summary>Creates or upgrades the journal schema. Repeated calls are safe.</summary>
    Task InitializeAsync(CancellationToken cancellationToken);

    Task<JournalRun> BeginRunAsync(NewJournalRun run, CancellationToken cancellationToken);

    /// <summary>Persists an operation as pending before any move is attempted.</summary>
    Task<JournalOperation> AppendPendingOperationAsync(NewJournalOperation operation,
        CancellationToken cancellationToken);

    /// <summary>Moves a pending operation to a terminal or reconciliation status.</summary>
    Task<JournalOperation> MarkOperationAsync(Guid operationId, JournalOperationStatus status,
        string? sha256, int? errorCode, string? errorMessage, CancellationToken cancellationToken);

    Task<JournalRun> MarkRunAsync(Guid runId, JournalRunStatus status, int? errorCode,
        string? errorMessage, CancellationToken cancellationToken);

    Task<JournalRun?> GetRunAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>
    /// Returns every undo run linked to an original run, oldest first. Partial undo may be repeated,
    /// so one original run can have more than one linked undo run.
    /// </summary>
    Task<IReadOnlyList<JournalRun>> GetUndoRunsAsync(Guid originalRunId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<JournalOperation>> GetOperationsAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Returns runs that have not reached a final state.</summary>
    Task<IReadOnlyList<JournalRun>> GetUnfinishedRunsAsync(CancellationToken cancellationToken);

    /// <summary>Returns unresolved operations for startup reconciliation. It never moves anything.</summary>
    Task<IReadOnlyList<JournalOperation>> GetPendingOperationsAsync(CancellationToken cancellationToken);
}
