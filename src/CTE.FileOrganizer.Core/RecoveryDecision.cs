namespace CTE.FileOrganizer.Core;

public enum PathEvidence { Missing, VerifiedExpectedFile, OtherOrUnknown }
public enum RecoveryOutcome { NotExecuted, RecoveredCompleted, Ambiguous }

/// <summary>Classifies observed journal evidence without modifying either path.</summary>
public static class RecoveryDecision
{
    public static RecoveryOutcome Classify(PathEvidence originalSide, PathEvidence targetSide) =>
        (originalSide, targetSide) switch
        {
            (PathEvidence.VerifiedExpectedFile, PathEvidence.Missing) => RecoveryOutcome.NotExecuted,
            (PathEvidence.Missing, PathEvidence.VerifiedExpectedFile) => RecoveryOutcome.RecoveredCompleted,
            _ => RecoveryOutcome.Ambiguous
        };
}
