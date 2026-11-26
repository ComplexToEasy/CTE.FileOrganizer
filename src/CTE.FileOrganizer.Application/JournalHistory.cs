using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>Read-only summary of one journaled run and its operation counts.</summary>
public sealed record JournalRunSummary(JournalRun Run, int Total, int Completed, int Skipped, int Failed,
    int Pending, int Ambiguous, int RecoveredCompleted, int NotExecuted)
{
    /// <summary>True when the run is unfinished or needs manual inspection.</summary>
    public bool RequiresAttention => Pending > 0 || Ambiguous > 0 ||
        Run.Status is JournalRunStatus.RecoveryRequired or JournalRunStatus.Running;
}

/// <summary>Read-only history access. It never changes journal or user files.</summary>
public interface IJournalHistoryReader
{
    /// <summary>Returns the newest runs first. Implementations must validate the limit.</summary>
    Task<IReadOnlyList<JournalRunSummary>> GetRecentRunsAsync(int limit, CancellationToken cancellationToken);
}
