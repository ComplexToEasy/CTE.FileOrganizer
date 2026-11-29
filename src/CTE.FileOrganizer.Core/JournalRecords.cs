namespace CTE.FileOrganizer.Core;

/// <summary>
/// A run is a single reviewed execution batch. It may only leave <see cref="Running"/> through an
/// explicit transition. Startup recovery uses <see cref="Reconciled"/> instead of claiming that a
/// partially observed run completed successfully.
/// </summary>
public enum JournalRunStatus { Running, Completed, Cancelled, Failed, RecoveryRequired, Reconciled }

/// <summary>
/// An operation starts as <see cref="Pending"/> and is journaled before any filesystem mutation.
/// A pending operation is reconciled by inspection; it is never assumed to have succeeded.
/// </summary>
public enum JournalOperationStatus
{
    Pending, Completed, Skipped, Failed, NotExecuted, RecoveredCompleted, Ambiguous
}

/// <summary>Immutable input for a new journaled run. The journal assigns timestamps and status.</summary>
public sealed record NewJournalRun(Guid RunId, string SourceRoot, string DestinationRoot,
    ConflictPolicy ConflictPolicy, Guid? UndoOfRunId = null);

/// <summary>Immutable input for a pending operation. The journal assigns its sequence and timestamps.</summary>
public sealed record NewJournalOperation(Guid OperationId, Guid RunId, string OriginalPath,
    string DestinationPath, string SourceVolumeId, string SourceFileId, long SourceLength,
    DateTimeOffset SourceLastWriteUtc, string? MatchedRule);

public sealed record JournalRun(Guid RunId, string SourceRoot, string DestinationRoot,
    ConflictPolicy ConflictPolicy, JournalRunStatus Status, DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc, int? ErrorCode, string? ErrorMessage, Guid? UndoOfRunId = null);

public sealed record JournalOperation(Guid OperationId, Guid RunId, int Sequence, string OriginalPath,
    string DestinationPath, string SourceVolumeId, string SourceFileId, long SourceLength,
    DateTimeOffset SourceLastWriteUtc, string? Sha256, string? MatchedRule, JournalOperationStatus Status,
    DateTimeOffset CreatedUtc, DateTimeOffset UpdatedUtc, int? ErrorCode, string? ErrorMessage);

/// <summary>
/// Application-defined journal error codes. They are not Win32 codes and are never shown to the
/// user as system errors.
/// </summary>
public static class JournalErrorCodes
{
    /// <summary>A run still has pending or ambiguous operations and requires manual inspection.</summary>
    public const int RecoveryIncomplete = 1;

    /// <summary>A reviewed root or ancestor changed, so the batch stopped before the next move.</summary>
    public const int ScopeChanged = 2;
}

/// <summary>Validation and legal transitions shared by journal implementations and callers.</summary>
public static class JournalRules
{
    public const int MaxPathLength = 32_767;
    public const int MaxIdentityLength = 256;
    public const int MaxErrorMessageLength = 4_096;
    public const int MaxMatchedRuleLength = 256;

    public static string? Validate(NewJournalRun run)
    {
        if (run.RunId == Guid.Empty) return "A run identifier is required.";
        if (!IsPath(run.SourceRoot)) return "A valid source root is required.";
        if (!IsPath(run.DestinationRoot)) return "A valid destination root is required.";
        if (!Enum.IsDefined(run.ConflictPolicy)) return "A supported conflict policy is required.";
        if (run.UndoOfRunId == Guid.Empty) return "An undo link cannot be empty.";
        return null;
    }

    public static string? Validate(NewJournalOperation operation)
    {
        if (operation.OperationId == Guid.Empty) return "An operation identifier is required.";
        if (operation.RunId == Guid.Empty) return "A run identifier is required.";
        if (!IsPath(operation.OriginalPath)) return "A valid original path is required.";
        if (!IsPath(operation.DestinationPath)) return "A valid destination path is required.";
        if (string.Equals(operation.OriginalPath, operation.DestinationPath, StringComparison.OrdinalIgnoreCase))
            return "Original and destination paths must differ.";
        if (!IsIdentity(operation.SourceVolumeId)) return "A source volume identity is required.";
        if (!IsIdentity(operation.SourceFileId)) return "A source file identity is required.";
        if (operation.SourceLength < 0) return "The source length cannot be negative.";
        if (operation.MatchedRule is { Length: > MaxMatchedRuleLength }) return "The matched rule name is too long.";
        return null;
    }

    public static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(character =>
            character is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F');

    public static bool CanTransition(JournalRunStatus from, JournalRunStatus to) => (from, to) switch
    {
        (JournalRunStatus.Running, JournalRunStatus.Completed) => true,
        (JournalRunStatus.Running, JournalRunStatus.Cancelled) => true,
        (JournalRunStatus.Running, JournalRunStatus.Failed) => true,
        (JournalRunStatus.Running, JournalRunStatus.RecoveryRequired) => true,
        (JournalRunStatus.Running, JournalRunStatus.Reconciled) => true,
        (JournalRunStatus.RecoveryRequired, JournalRunStatus.Completed) => true,
        (JournalRunStatus.RecoveryRequired, JournalRunStatus.Cancelled) => true,
        (JournalRunStatus.RecoveryRequired, JournalRunStatus.Failed) => true,
        (JournalRunStatus.RecoveryRequired, JournalRunStatus.Reconciled) => true,
        _ => false
    };

    public static bool CanTransition(JournalOperationStatus from, JournalOperationStatus to) =>
        from == JournalOperationStatus.Pending && to is
            JournalOperationStatus.Completed or JournalOperationStatus.Skipped or JournalOperationStatus.Failed or
            JournalOperationStatus.NotExecuted or JournalOperationStatus.RecoveredCompleted or
            JournalOperationStatus.Ambiguous;

    /// <summary>A run may only finish normally when no operation is pending or ambiguous.</summary>
    public static bool AllowsUnresolvedOperations(JournalRunStatus status) =>
        status == JournalRunStatus.RecoveryRequired;

    private static bool IsPath(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= MaxPathLength && !value.Contains('\0');

    private static bool IsIdentity(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= MaxIdentityLength && !value.Contains('\0');
}
