using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public class RecoveryDecisionTests
{
    [Theory]
    [InlineData(PathEvidence.VerifiedExpectedFile, PathEvidence.Missing, RecoveryOutcome.NotExecuted)]
    [InlineData(PathEvidence.Missing, PathEvidence.VerifiedExpectedFile, RecoveryOutcome.RecoveredCompleted)]
    [InlineData(PathEvidence.Missing, PathEvidence.Missing, RecoveryOutcome.Ambiguous)]
    [InlineData(PathEvidence.VerifiedExpectedFile, PathEvidence.VerifiedExpectedFile, RecoveryOutcome.Ambiguous)]
    [InlineData(PathEvidence.OtherOrUnknown, PathEvidence.Missing, RecoveryOutcome.Ambiguous)]
    [InlineData(PathEvidence.Missing, PathEvidence.OtherOrUnknown, RecoveryOutcome.Ambiguous)]
    public void Requires_unambiguous_evidence_on_both_sides(PathEvidence original, PathEvidence target, RecoveryOutcome expected)
        => Assert.Equal(expected, RecoveryDecision.Classify(original, target));
}
