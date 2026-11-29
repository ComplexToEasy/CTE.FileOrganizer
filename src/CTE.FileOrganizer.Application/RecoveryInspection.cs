using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.Application;

/// <summary>One journal operation shown for inspection. No path is opened or changed.</summary>
public sealed record RecoveryOperationView(int Sequence, JournalOperationStatus Status, string StatusText,
    string OriginalPath, string DestinationPath, string? MatchedRule, string? ErrorMessage,
    DateTimeOffset UpdatedUtc, bool NeedsAttention);

/// <summary>
/// Read-only summary of an unfinished run. It is derived from journal rows only; the filesystem is
/// never inspected here and nothing is retried.
/// </summary>
public sealed record RecoveryRunView(Guid RunId, JournalRunStatus Status, string StatusText,
    DateTimeOffset CreatedUtc, string SourceRoot, string DestinationRoot, int Unresolved, int Recovered,
    int NotExecuted, string? ErrorMessage, IReadOnlyList<RecoveryOperationView> Operations)
{
    /// <summary>A run is worth showing when it is unfinished or still has unresolved operations.</summary>
    public bool NeedsAttention => Unresolved > 0 ||
                                  Status is JournalRunStatus.Running or JournalRunStatus.RecoveryRequired;

    public string Headline => Unresolved > 0
        ? $"{Unresolved} operation(s) need manual inspection. No files were moved by this view."
        : Status == JournalRunStatus.Running
            ? "This run was interrupted. No unresolved operation remains; nothing will be retried."
            : "This run requires recovery review. No unresolved operation remains.";
}

/// <summary>Pure mapping from journal records to display values.</summary>
public static class RecoveryInspection
{
    /// <summary>Builds a summary for one run and its operations, ordered by journal sequence.</summary>
    public static RecoveryRunView Build(JournalRun run, IReadOnlyList<JournalOperation> operations)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(operations);

        var views = operations
            .OrderBy(operation => operation.Sequence)
            .Select(operation => new RecoveryOperationView(operation.Sequence, operation.Status,
                Describe(operation.Status), operation.OriginalPath, operation.DestinationPath,
                operation.MatchedRule, operation.ErrorMessage, operation.UpdatedUtc,
                operation.Status is JournalOperationStatus.Pending or JournalOperationStatus.Ambiguous))
            .ToArray();

        return new(run.RunId, run.Status, Describe(run.Status), run.CreatedUtc, run.SourceRoot,
            run.DestinationRoot,
            operations.Count(operation => operation.Status is JournalOperationStatus.Pending
                or JournalOperationStatus.Ambiguous),
            operations.Count(operation => operation.Status == JournalOperationStatus.RecoveredCompleted),
            operations.Count(operation => operation.Status == JournalOperationStatus.NotExecuted),
            run.ErrorMessage, Array.AsReadOnly(views));
    }

    public static string Describe(JournalRunStatus status) => status switch
    {
        JournalRunStatus.Running => "Interrupted",
        JournalRunStatus.Completed => "Completed",
        JournalRunStatus.Cancelled => "Cancelled",
        JournalRunStatus.Failed => "Failed",
        JournalRunStatus.RecoveryRequired => "Recovery required",
        JournalRunStatus.Reconciled => "Reconciled",
        _ => status.ToString()
    };

    public static string Describe(JournalOperationStatus status) => status switch
    {
        JournalOperationStatus.Pending => "Pending",
        JournalOperationStatus.Completed => "Completed",
        JournalOperationStatus.Skipped => "Skipped",
        JournalOperationStatus.Failed => "Failed",
        JournalOperationStatus.NotExecuted => "Not executed",
        JournalOperationStatus.RecoveredCompleted => "Recovered (destination present)",
        JournalOperationStatus.Ambiguous => "Ambiguous — inspect manually",
        _ => status.ToString()
    };
}
