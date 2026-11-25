using CTE.FileOrganizer.Core;

namespace CTE.FileOrganizer.UnitTests;

public sealed class JournalRulesTests
{
    [Fact]
    public void Run_transitions_are_limited_to_the_documented_states()
    {
        Assert.True(JournalRules.CanTransition(JournalRunStatus.Running, JournalRunStatus.Completed));
        Assert.True(JournalRules.CanTransition(JournalRunStatus.Running, JournalRunStatus.Cancelled));
        Assert.True(JournalRules.CanTransition(JournalRunStatus.Running, JournalRunStatus.Failed));
        Assert.True(JournalRules.CanTransition(JournalRunStatus.Running, JournalRunStatus.RecoveryRequired));
        Assert.True(JournalRules.CanTransition(JournalRunStatus.Running, JournalRunStatus.Reconciled));
        Assert.True(JournalRules.CanTransition(JournalRunStatus.RecoveryRequired, JournalRunStatus.Completed));
        Assert.True(JournalRules.CanTransition(JournalRunStatus.RecoveryRequired, JournalRunStatus.Reconciled));
        Assert.False(JournalRules.CanTransition(JournalRunStatus.Completed, JournalRunStatus.Running));
        Assert.False(JournalRules.CanTransition(JournalRunStatus.Failed, JournalRunStatus.Completed));
        Assert.False(JournalRules.CanTransition(JournalRunStatus.Cancelled, JournalRunStatus.Failed));
        Assert.False(JournalRules.CanTransition(JournalRunStatus.Reconciled, JournalRunStatus.Completed));
        Assert.False(JournalRules.CanTransition(JournalRunStatus.Running, JournalRunStatus.Running));
    }

    [Fact]
    public void Only_pending_operations_may_transition()
    {
        foreach (var target in Enum.GetValues<JournalOperationStatus>())
        {
            Assert.Equal(target != JournalOperationStatus.Pending,
                JournalRules.CanTransition(JournalOperationStatus.Pending, target));
            if (target == JournalOperationStatus.Pending) continue;
            foreach (var source in Enum.GetValues<JournalOperationStatus>()
                         .Where(status => status != JournalOperationStatus.Pending))
                Assert.False(JournalRules.CanTransition(source, target));
        }
    }

    [Fact]
    public void Only_recovery_required_may_keep_unresolved_operations()
    {
        Assert.True(JournalRules.AllowsUnresolvedOperations(JournalRunStatus.RecoveryRequired));
        Assert.False(JournalRules.AllowsUnresolvedOperations(JournalRunStatus.Completed));
        Assert.False(JournalRules.AllowsUnresolvedOperations(JournalRunStatus.Cancelled));
        Assert.False(JournalRules.AllowsUnresolvedOperations(JournalRunStatus.Failed));
        Assert.False(JournalRules.AllowsUnresolvedOperations(JournalRunStatus.Running));
        Assert.False(JournalRules.AllowsUnresolvedOperations(JournalRunStatus.Reconciled));
    }

    [Fact]
    public void New_run_validation_requires_identifiers_and_paths()
    {
        var run = new NewJournalRun(Guid.NewGuid(), @"C:\Source", @"C:\Destination", ConflictPolicy.Skip);
        Assert.Null(JournalRules.Validate(run));
        Assert.NotNull(JournalRules.Validate(run with { RunId = Guid.Empty }));
        Assert.NotNull(JournalRules.Validate(run with { SourceRoot = " " }));
        Assert.NotNull(JournalRules.Validate(run with { DestinationRoot = new string('a', JournalRules.MaxPathLength + 1) }));
        Assert.NotNull(JournalRules.Validate(run with { ConflictPolicy = (ConflictPolicy)99 }));
    }

    [Fact]
    public void New_operation_validation_requires_identity_and_distinct_paths()
    {
        var operation = new NewJournalOperation(Guid.NewGuid(), Guid.NewGuid(), @"C:\Source\a.txt",
            @"C:\Destination\a.txt", @"\\?\Volume{1}\", "0000000100000002", 1,
            DateTimeOffset.UnixEpoch, "Documents");
        Assert.Null(JournalRules.Validate(operation));
        Assert.NotNull(JournalRules.Validate(operation with { OperationId = Guid.Empty }));
        Assert.NotNull(JournalRules.Validate(operation with { RunId = Guid.Empty }));
        Assert.NotNull(JournalRules.Validate(operation with { OriginalPath = string.Empty }));
        Assert.NotNull(JournalRules.Validate(operation with { DestinationPath = @"C:\Source\A.TXT" }));
        Assert.NotNull(JournalRules.Validate(operation with { SourceVolumeId = " " }));
        Assert.NotNull(JournalRules.Validate(operation with { SourceFileId = " " }));
        Assert.NotNull(JournalRules.Validate(operation with { SourceLength = -1 }));
    }

    [Fact]
    public void Sha256_validation_accepts_only_sixty_four_hexadecimal_characters()
    {
        Assert.True(JournalRules.IsSha256(new string('0', 64)));
        Assert.True(JournalRules.IsSha256(new string('F', 64)));
        Assert.False(JournalRules.IsSha256(null));
        Assert.False(JournalRules.IsSha256(new string('0', 63)));
        Assert.False(JournalRules.IsSha256(new string('g', 64)));
        Assert.False(JournalRules.IsSha256(" " + new string('0', 63)));
    }
}
